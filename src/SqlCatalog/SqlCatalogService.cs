// ============================================================
//  SqlCatalogService.cs
//
//  The one class apps use:
//
//    var catalog = new SqlCatalogService(new CatalogOptions());
//    var dbs  = await catalog.GetDatabasesAsync("CommMgrDashboard");
//    var conn = catalog.BuildConnectionString(dbs[0], "CommMgr Dashboard");
//
//  It reads SqlDance's settings (SQL instances, environments, tracks, naming,
//  secrets) and SqlCatalog's own (apps\*.json, colors.json), and finds the
//  previous copies (Prev1, Prev2 ...) that actually exist on each server.
//  Files are re-read when they change; nothing is ever written.
//
//  Thread-safe: one instance can serve a whole web app.
// ============================================================

using System.Collections.Concurrent;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace SqlCatalog;

/// <summary>Everything read from the settings files at one moment.</summary>
public sealed class CatalogSnapshot
{
    public string SqlDanceFolder { get; init; } = "";
    public string SettingsFolder { get; init; } = "";
    public string MachineName { get; init; } = "";

    public Dictionary<string, SqlInstanceDef> Instances { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, EnvironmentDef> Environments { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<TrackDef> Tracks { get; init; } = new();
    public NamingDef Naming { get; init; } = new();
    public Dictionary<string, SecretEntry> Secrets { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public CatalogColors Colors { get; init; } = new();
    public Dictionary<string, AppAccess> Apps { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    internal SqlSleuthColors SleuthColors { get; init; } = new();

    /// <summary>Files that could not be read, and other things worth showing the user.</summary>
    public List<string> Problems { get; init; } = new();

    internal DateTime Stamp { get; init; }
}

public sealed class SqlCatalogService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly CatalogOptions _options;
    private readonly object _lock = new();
    private CatalogSnapshot? _snapshot;
    private DateTime _lastCheckUtc;

    // "Instance" -> (when, database names on that server)
    private readonly ConcurrentDictionary<string, (DateTime When, List<string> Names)> _serverDatabases =
        new(StringComparer.OrdinalIgnoreCase);

    public SqlCatalogService(CatalogOptions? options = null)
    {
        _options = options ?? new CatalogOptions();
    }

    // ============================================================
    // Loading
    // ============================================================

    /// <summary>The settings as they are now. Re-read when any file has changed (checked at most every 5 seconds).</summary>
    public CatalogSnapshot Snapshot
    {
        get
        {
            lock (_lock)
            {
                if (_snapshot == null || (DateTime.UtcNow - _lastCheckUtc).TotalSeconds >= 5)
                {
                    _lastCheckUtc = DateTime.UtcNow;
                    var stamp = LatestWrite();
                    if (_snapshot == null || stamp != _snapshot.Stamp)
                        _snapshot = Load(stamp);
                }
                return _snapshot;
            }
        }
    }

    private DateTime LatestWrite()
    {
        var latest = DateTime.MinValue;
        foreach (var folder in new[] { _options.ResolveSqlDanceFolder(), _options.ResolveSettingsFolder() })
        {
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories))
            {
                var t = File.GetLastWriteTimeUtc(file);
                if (t > latest) latest = t;
            }
        }
        var sleuth = _options.ResolveSqlSleuthFile();
        if (File.Exists(sleuth))
        {
            var t = File.GetLastWriteTimeUtc(sleuth);
            if (t > latest) latest = t;
        }
        return latest;
    }

    private CatalogSnapshot Load(DateTime stamp)
    {
        var problems = new List<string>();
        string danceFolder = _options.ResolveSqlDanceFolder();
        string settingsFolder = _options.ResolveSettingsFolder();

        if (!Directory.Exists(danceFolder))
            problems.Add($"SqlDance's settings folder was not found: {danceFolder}");

        var instances = ReadFolder<SqlInstanceDef>(Path.Combine(danceFolder, "sqlinstances"), problems, (x, n) => x.Name = n);
        var environments = ReadFolder<EnvironmentDef>(Path.Combine(danceFolder, "environments"), problems, (x, n) => x.Name = n);
        var tracks = ReadFolder<TrackDef>(Path.Combine(danceFolder, "tracks"), problems, (x, n) => x.Name = n);
        var apps = ReadFolder<AppAccess>(Path.Combine(settingsFolder, "apps"), problems, (x, n) => x.App = n);

        return new CatalogSnapshot
        {
            SqlDanceFolder = danceFolder,
            SettingsFolder = settingsFolder,
            MachineName = _options.ResolveMachineName(),
            Instances = instances.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase),
            Environments = environments.ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase),
            Tracks = tracks,
            Naming = ReadFile<NamingDef>(Path.Combine(danceFolder, "naming.json"), problems) ?? new NamingDef(),
            Secrets = ReadFile<Dictionary<string, SecretEntry>>(Path.Combine(danceFolder, "secrets.json"), problems)
                      is { } s ? new(s, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase),
            Colors = CaseInsensitive(ReadFile<CatalogColors>(Path.Combine(settingsFolder, "colors.json"), problems)),
            Apps = apps.ToDictionary(a => a.App, StringComparer.OrdinalIgnoreCase),
            SleuthColors = SqlSleuthColors.Read(_options.ResolveSqlSleuthFile(), problems),
            Problems = problems,
            Stamp = stamp
        };
    }

    /// <summary>JSON reading drops the dictionaries' case-insensitive comparer; put it back.</summary>
    private static CatalogColors CaseInsensitive(CatalogColors? c) => c == null ? new CatalogColors() : new CatalogColors
    {
        Instances = new(c.Instances, StringComparer.OrdinalIgnoreCase),
        Databases = new(c.Databases, StringComparer.OrdinalIgnoreCase),
        Environments = new(c.Environments, StringComparer.OrdinalIgnoreCase),
        UseSqlSleuthColors = c.UseSqlSleuthColors
    };

    /// <summary>Every *.json in a folder; the file name (without .json) is the item's name.</summary>
    private static List<T> ReadFolder<T>(string folder, List<string> problems, Action<T, string> setName) where T : class
    {
        var list = new List<T>();
        if (!Directory.Exists(folder)) return list;

        foreach (var file in Directory.GetFiles(folder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (ReadFile<T>(file, problems) is { } item)
            {
                setName(item, Path.GetFileNameWithoutExtension(file));
                list.Add(item);
            }
        }
        return list;
    }

    private static T? ReadFile<T>(string file, List<string> problems) where T : class
    {
        if (!File.Exists(file)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(file), JsonOptions);
        }
        catch (Exception ex)
        {
            problems.Add($"{file}: {ex.Message}");
            return null;
        }
    }

    // ============================================================
    // Databases for an app
    // ============================================================

    /// <summary>The app's access file, or null when it has none (the app may then show everything).</summary>
    public AppAccess? GetAppAccess(string appName) =>
        Snapshot.Apps.TryGetValue(appName, out var a) ? a : null;

    /// <summary>
    /// Every database the app may show: each allowed track's active database per environment, the
    /// previous copies that exist on the server (unless the app's file turns them off, or
    /// <paramref name="findPrevious"/> is false), and any databases listed by hand.
    /// Ordered by environment, then track, then copy.
    /// </summary>
    public async Task<List<CatalogDatabase>> GetDatabasesAsync(
        string appName,
        bool findPrevious = true,
        CancellationToken ct = default)
    {
        var snap = Snapshot;
        var access = GetAppAccess(appName) ?? new AppAccess { App = appName };
        var result = new List<CatalogDatabase>();

        var rows = (from track in snap.Tracks
                    from row in track.Environments
                    where row.Environment.Trim().Length > 0
                          && access.Allows(track.Name, row.Environment)
                          && snap.Instances.ContainsKey(row.SqlInstance.Trim())
                    select (Track: track, Row: row, Instance: snap.Instances[row.SqlInstance.Trim()])).ToList();

        // Ask every server at once for its database names, so one slow server doesn't hold up the rest.
        var serverNames = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (findPrevious && access.IncludePrevious)
        {
            var distinct = rows.Select(r => r.Instance).DistinctBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var lists = await Task.WhenAll(distinct.Select(i => GetServerDatabasesAsync(snap, i, ct)));
            for (int i = 0; i < distinct.Count; i++)
                serverNames[distinct[i].Name] = lists[i];
        }

        foreach (var (track, row, instance) in rows)
        {
            string active = ActiveName(snap, track, row);
            result.Add(Make(snap, track, row.Environment, instance, active, 0));

            if (serverNames.TryGetValue(instance.Name, out var names))
                foreach (var (name, n) in MatchPrevious(snap, track, row, active, names))
                    result.Add(Make(snap, track, row.Environment, instance, name, n));
        }

        foreach (var extra in access.Extra)
        {
            if (!snap.Instances.TryGetValue(extra.SqlInstance.Trim(), out var instance)) continue;
            var track = snap.Tracks.FirstOrDefault(t => t.Name.Equals(extra.Track, StringComparison.OrdinalIgnoreCase))
                        ?? new TrackDef { Name = extra.Track };
            result.Add(Make(snap, track, extra.Environment, instance, extra.Database.Trim(), -1, extra.Label));
        }

        return result
            .GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(d => d.EnvironmentOrder)
            .ThenBy(d => d.Track, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Copy < 0 ? int.MaxValue : d.Copy)
            .ThenBy(d => d.Database, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// The database with this key ("Instance/Database") if the app may use it, else null.
    /// Checks against the app's access file, so a made-up key cannot reach another database.
    /// </summary>
    public async Task<CatalogDatabase?> FindAsync(string appName, string key, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;

        // Cheap first: the active databases and the hand-listed ones.
        var quick = await GetDatabasesAsync(appName, findPrevious: false, ct);
        var hit = quick.FirstOrDefault(d => d.Key.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));
        if (hit != null) return hit;

        var all = await GetDatabasesAsync(appName, findPrevious: true, ct);
        return all.FirstOrDefault(d => d.Key.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The app's default database: its file's Default (Track.Environment), else the first one listed.</summary>
    public async Task<CatalogDatabase?> GetDefaultAsync(string appName, CancellationToken ct = default)
    {
        var list = await GetDatabasesAsync(appName, findPrevious: false, ct);
        var wanted = GetAppAccess(appName)?.Default?.Trim() ?? "";

        return list.FirstOrDefault(d => d.Copy == 0 &&
                                        $"{d.Track}.{d.Environment}".Equals(wanted, StringComparison.OrdinalIgnoreCase))
               ?? list.FirstOrDefault(d => d.Copy == 0)
               ?? list.FirstOrDefault();
    }

    // ============================================================
    // Connections
    // ============================================================

    /// <summary>A connection string for this database, with the password from SqlDance's secrets.</summary>
    /// <param name="applicationName">Shown as program_name in sys.dm_exec_sessions, e.g. "CommMgr Dashboard".</param>
    [SupportedOSPlatform("windows")]
    public string BuildConnectionString(CatalogDatabase database, string applicationName) =>
        BuildConnectionString(database.Instance, database.Database, applicationName);

    [SupportedOSPlatform("windows")]
    public string BuildConnectionString(SqlInstanceDef instance, string? database, string applicationName)
    {
        var snap = Snapshot;
        string server = instance.ServerFor(snap.MachineName);
        if (string.IsNullOrWhiteSpace(server))
            throw new InvalidOperationException($"SQL instance '{instance.Name}' has no Server in SqlDance's settings.");

        var b = new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = string.IsNullOrWhiteSpace(database)
                ? (string.IsNullOrWhiteSpace(instance.Database) ? "master" : instance.Database)
                : database,
            TrustServerCertificate = instance.TrustServerCertificate,
            ConnectTimeout = instance.ConnectTimeoutSeconds > 0 ? instance.ConnectTimeoutSeconds : 30,
            ApplicationName = applicationName,
            Encrypt = (instance.Encrypt ?? "").Trim().ToLowerInvariant() switch
            {
                "mandatory" or "true" => SqlConnectionEncryptOption.Mandatory,
                "strict" => SqlConnectionEncryptOption.Strict,
                _ => SqlConnectionEncryptOption.Optional
            }
        };

        switch (instance.Auth)
        {
            case SqlAuthMode.Sql:
                b.UserID = instance.Username;
                b.Password = GetSecret(snap, instance.PasswordSecret, instance.Name);
                break;
            case SqlAuthMode.Windows:
                b.IntegratedSecurity = true;
                break;
            case SqlAuthMode.EntraInteractive:
                b.Authentication = SqlAuthenticationMethod.ActiveDirectoryInteractive;
                if (!string.IsNullOrWhiteSpace(instance.Username)) b.UserID = instance.Username;
                break;
            case SqlAuthMode.EntraIntegrated:
                b.Authentication = SqlAuthenticationMethod.ActiveDirectoryIntegrated;
                break;
            case SqlAuthMode.EntraPassword:
#pragma warning disable CS0618 // deprecated by Microsoft but still works
                b.Authentication = SqlAuthenticationMethod.ActiveDirectoryPassword;
#pragma warning restore CS0618
                b.UserID = instance.Username;
                b.Password = GetSecret(snap, instance.PasswordSecret, instance.Name);
                break;
        }

        return b.ConnectionString;
    }

    /// <summary>True when the instance's password is in secrets.json (or none is needed).</summary>
    public bool HasSecretFor(SqlInstanceDef instance) =>
        instance.Auth is not (SqlAuthMode.Sql or SqlAuthMode.EntraPassword)
        || Snapshot.Secrets.ContainsKey(instance.PasswordSecret.Trim());

    [SupportedOSPlatform("windows")]
    private static string GetSecret(CatalogSnapshot snap, string name, string instanceName)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException(
                $"SQL instance '{instanceName}' uses a SQL login but names no PasswordSecret in SqlDance's settings.");

        if (!snap.Secrets.TryGetValue(name.Trim(), out var entry))
            throw new KeyNotFoundException(
                $"The password '{name}' for '{instanceName}' is not set on this machine. " +
                "Add it in SqlDance: Configure > Secrets.");

        return Dpapi.Unprotect(entry.Value);
    }

    // ============================================================
    // Names and previous copies (the same rules as SqlDance's DbNames)
    // ============================================================

    private static string ActiveTemplate(CatalogSnapshot s) =>
        string.IsNullOrWhiteSpace(s.Naming.Active) ? "{Base}_{Env}" : s.Naming.Active.Trim();

    private static string PreviousTemplate(CatalogSnapshot s) =>
        string.IsNullOrWhiteSpace(s.Naming.Previous) ? "{Base}_{Env}Prev{n}" : s.Naming.Previous.Trim();

    private static string ActiveName(CatalogSnapshot s, TrackDef t, TrackEnvironment row) =>
        !string.IsNullOrWhiteSpace(row.Database) ? row.Database.Trim() : Fill(ActiveTemplate(s), t, row.Environment, "", "");

    private static string Fill(string template, TrackDef t, string env, string n, string database) =>
        template.Replace("{Database}", database, StringComparison.OrdinalIgnoreCase)
                .Replace("{Base}", t.Base, StringComparison.OrdinalIgnoreCase)
                .Replace("{Env}", env, StringComparison.OrdinalIgnoreCase)
                .Replace("{n}", n, StringComparison.OrdinalIgnoreCase)
                .Replace("{Track}", t.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The databases on the server that are previous copies of this track's environment, with their number.
    /// A PreviousName without {n} (e.g. IATSE720_PREV) means: the name alone is copy 1, then IATSE720_PREV2, 3 ...
    /// </summary>
    private static IEnumerable<(string Name, int Copy)> MatchPrevious(
        CatalogSnapshot s, TrackDef t, TrackEnvironment row, string active, List<string> serverNames)
    {
        string own = row.PreviousName?.Trim() ?? "";
        Regex rx;
        bool bareIsOne;

        if (own.Length > 0 && !own.Contains("{n}", StringComparison.OrdinalIgnoreCase))
        {
            string literal = Regex.Escape(Fill(own, t, row.Environment, "", active));
            rx = new Regex($"^{literal}(?<n>\\d*)$", RegexOptions.IgnoreCase);
            bareIsOne = true;
        }
        else
        {
            string template = own.Length > 0 ? own : PreviousTemplate(s);
            string marker = "\u0001";
            string filled = Fill(template, t, row.Environment, marker, active);
            string pattern = Regex.Escape(filled).Replace(Regex.Escape(marker), "(?<n>\\d+)");
            rx = new Regex($"^{pattern}$", RegexOptions.IgnoreCase);
            bareIsOne = false;
        }

        foreach (var name in serverNames)
        {
            if (name.Equals(active, StringComparison.OrdinalIgnoreCase)) continue;
            var m = rx.Match(name);
            if (!m.Success) continue;

            string digits = m.Groups["n"].Value;
            int n = digits.Length == 0 ? (bareIsOne ? 1 : 0) : int.Parse(digits);
            if (n >= 1) yield return (name, n);
        }
    }

    /// <summary>The database names on an instance, cached for DiscoveryCacheMinutes. Empty when it can't be reached.</summary>
    private async Task<List<string>> GetServerDatabasesAsync(CatalogSnapshot snap, SqlInstanceDef instance, CancellationToken ct)
    {
        if (_serverDatabases.TryGetValue(instance.Name, out var cached) &&
            (DateTime.UtcNow - cached.When).TotalMinutes < Math.Max(1, _options.DiscoveryCacheMinutes))
            return cached.Names;

        var names = new List<string>();
        if (OperatingSystem.IsWindows() && HasSecretFor(instance))
        {
            try
            {
                var b = new SqlConnectionStringBuilder(BuildConnectionString(instance, "master", "SqlCatalog"))
                {
                    ConnectTimeout = 10
                };
                await using var conn = new SqlConnection(b.ConnectionString);
                await conn.OpenAsync(ct);
                await using var cmd = new SqlCommand("SELECT name FROM sys.databases ORDER BY name;", conn) { CommandTimeout = 15 };
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                    names.Add(reader.GetString(0));
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Unreachable right now: show only the active databases. Try again after the cache time.
            }
        }

        _serverDatabases[instance.Name] = (DateTime.UtcNow, names);
        return names;
    }

    /// <summary>Forget the previous copies found on servers, so the next request asks again.</summary>
    public void ClearDiscoveryCache() => _serverDatabases.Clear();

    // ============================================================
    // Building entries
    // ============================================================

    private static CatalogDatabase Make(
        CatalogSnapshot s, TrackDef track, string environment, SqlInstanceDef instance, string database, int copy,
        string? label = null)
    {
        s.Environments.TryGetValue(environment.Trim(), out var env);
        string envLabel = env != null && !string.IsNullOrWhiteSpace(env.FriendlyName) ? env.FriendlyName.Trim() : environment.Trim();
        string server = instance.ServerFor(s.MachineName);

        string dbColor = ColorForDatabase(s, instance, server, database, environment);
        string instanceColor = ColorForInstance(s, instance, server) ?? dbColor;

        return new CatalogDatabase
        {
            Track = track.Name,
            TrackLabel = SqlInstanceDef.Label(track.FriendlyName, track.Name),
            Environment = environment.Trim(),
            EnvironmentLabel = envLabel,
            EnvironmentOrder = env?.Order ?? 1000,
            Protected = env?.Protected == true,
            Copy = copy,
            Instance = instance,
            Database = database,
            ServerAddress = server,
            Label = !string.IsNullOrWhiteSpace(label)
                ? label.Trim()
                : copy > 0 ? $"{envLabel} - {database} (previous {copy})" : $"{envLabel} - {database}",
            Color = dbColor,
            InstanceColor = instanceColor
        };
    }

    private static string ColorForDatabase(CatalogSnapshot s, SqlInstanceDef instance, string server, string database, string environment)
    {
        if (s.Colors.Databases.TryGetValue(CatalogDatabase.MakeKey(instance.Name, database), out var own) && IsHex(own))
            return own.Trim();

        if (s.Colors.UseSqlSleuthColors && s.SleuthColors.Database(server, instance.Server, database) is { } sleuth)
            return sleuth;

        if (s.Colors.Environments.TryGetValue(environment.Trim(), out var envColor) && IsHex(envColor))
            return envColor.Trim();

        return CatalogColors.BuiltInEnvironmentColors.TryGetValue(environment.Trim(), out var builtIn)
            ? builtIn : CatalogColors.FallbackColor;
    }

    private static string? ColorForInstance(CatalogSnapshot s, SqlInstanceDef instance, string server)
    {
        if (s.Colors.Instances.TryGetValue(instance.Name, out var own) && IsHex(own))
            return own.Trim();

        return s.Colors.UseSqlSleuthColors ? s.SleuthColors.Server(server, instance.Server) : null;
    }

    internal static bool IsHex(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Regex.IsMatch(value.Trim(), "^#[0-9A-Fa-f]{6}$");
}

/// <summary>
/// The server and database colors chosen in SqlSleuth (its settings.json, KnownServers),
/// matched by server address. Read only.
/// </summary>
internal sealed class SqlSleuthColors
{
    private readonly Dictionary<string, Profile> _byServer = new(StringComparer.OrdinalIgnoreCase);

    private sealed class SettingsFile
    {
        public List<Profile> KnownServers { get; set; } = new();
    }

    private sealed class Profile
    {
        public string Server { get; set; } = "";
        public string Color { get; set; } = "";
        public Dictionary<string, string> DatabaseColors { get; set; } = new();
    }

    public static SqlSleuthColors Read(string file, List<string> problems)
    {
        var result = new SqlSleuthColors();
        if (!File.Exists(file)) return result;
        try
        {
            var settings = JsonSerializer.Deserialize<SettingsFile>(File.ReadAllText(file),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true, AllowTrailingCommas = true });
            foreach (var p in settings?.KnownServers ?? new())
                result._byServer[Normalize(p.Server)] = p;
        }
        catch (Exception ex)
        {
            problems.Add($"SqlSleuth colors could not be read from {file}: {ex.Message}");
        }
        return result;
    }

    public string? Server(params string[] addresses) =>
        Find(addresses) is { } p && SqlCatalogService.IsHex(p.Color) ? p.Color.Trim() : null;

    public string? Database(string address1, string address2, string database)
    {
        var p = Find(address1, address2);
        if (p == null) return null;
        foreach (var kv in p.DatabaseColors)
            if (kv.Key.Equals(database, StringComparison.OrdinalIgnoreCase) && SqlCatalogService.IsHex(kv.Value))
                return kv.Value.Trim();
        return null;
    }

    private Profile? Find(params string[] addresses)
    {
        foreach (var a in addresses)
            if (!string.IsNullOrWhiteSpace(a) && _byServer.TryGetValue(Normalize(a), out var p))
                return p;
        return null;
    }

    /// <summary>"tcp:Server.Name,1433" and "server.name" are the same server.</summary>
    private static string Normalize(string server)
    {
        var s = server.Trim();
        if (s.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        if (s.EndsWith(",1433", StringComparison.Ordinal)) s = s[..^5];
        return s.ToLowerInvariant();
    }
}
