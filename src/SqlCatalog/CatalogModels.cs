// ============================================================
//  CatalogModels.cs
//
//  SqlCatalog's own files (in its settings folder, not SqlDance's):
//
//    apps\<AppName>.json   AppAccess:  which databases one app may show
//    colors.json           CatalogColors: server / database / environment colors
//
//  And CatalogDatabase: one database an app can connect to.
// ============================================================

using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SqlCatalog;

/// <summary>
/// apps\&lt;AppName&gt;.json: the databases one app may show. With no file, the app may show every database.
/// </summary>
public sealed class AppAccess
{
    public string App { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>
    /// Track.Environment patterns that are allowed; * matches anything. Examples: "ADS.*", "ADS.Live", "*.Dev".
    /// Empty = everything.
    /// </summary>
    public List<string> Allow { get; set; } = new();

    /// <summary>Track.Environment patterns that are never shown, even when Allow matches.</summary>
    public List<string> Deny { get; set; } = new();

    /// <summary>Also list previous copies (Prev1, Prev2 ...) that exist on the server.</summary>
    public bool IncludePrevious { get; set; } = true;

    /// <summary>The Track.Environment to open when nothing has been chosen yet, e.g. "ADS.Live".</summary>
    public string Default { get; set; } = "";

    /// <summary>Databases that no naming rule describes, listed by hand.</summary>
    public List<ExtraDatabase> Extra { get; set; } = new();

    /// <summary>True when Track.Environment is allowed for this app.</summary>
    public bool Allows(string track, string environment)
    {
        string key = $"{track}.{environment}";
        bool allowed = Allow.Count == 0 || Allow.Any(p => Matches(p, key));
        return allowed && !Deny.Any(p => Matches(p, key));
    }

    private static bool Matches(string pattern, string key)
    {
        var rx = "^" + Regex.Escape(pattern.Trim()).Replace("\\*", ".*") + "$";
        return Regex.IsMatch(key, rx, RegexOptions.IgnoreCase);
    }
}

/// <summary>A database listed by hand in an app's access file.</summary>
public sealed class ExtraDatabase
{
    /// <summary>Shown in pickers. Blank = the database name.</summary>
    public string Label { get; set; } = "";

    public string Track { get; set; } = "";

    /// <summary>Its environment (for colors and the Protected flag), e.g. Live.</summary>
    public string Environment { get; set; } = "";

    public string SqlInstance { get; set; } = "";
    public string Database { get; set; } = "";
}

/// <summary>
/// colors.json: colors as "#RRGGBB", the way SqlSleuth stores them. A database's color is looked up
/// in this order: Databases here, SqlSleuth's color for that database, Environments here, a built-in default.
/// </summary>
public sealed class CatalogColors
{
    /// <summary>By SQL instance name, e.g. "AdsProd": "#C62828".</summary>
    public Dictionary<string, string> Instances { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>By "Instance/Database", e.g. "DevTarget/IATSE720_Dev": "#2E7D32".</summary>
    public Dictionary<string, string> Databases { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>By environment name, used when a database has no color of its own.</summary>
    public Dictionary<string, string> Environments { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Also use the server and database colors chosen in SqlSleuth.</summary>
    public bool UseSqlSleuthColors { get; set; } = true;

    /// <summary>Used when nothing else gives an environment a color.</summary>
    public static readonly IReadOnlyDictionary<string, string> BuiltInEnvironmentColors =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Live"] = "#C62828",   // red: real production
            ["Work"] = "#6A1B9A",   // purple
            ["Prod"] = "#E65100",   // orange: future production
            ["Stage"] = "#F9A825",  // amber
            ["Dev"] = "#2E7D32"     // green
        };

    public const string FallbackColor = "#546E7A";  // blue-grey
}

/// <summary>One database an app can connect to.</summary>
public sealed class CatalogDatabase
{
    /// <summary>"Instance/Database": unique, and what apps pass around (e.g. ?db=AdsProd/DispatchProdDB01).</summary>
    public string Key => MakeKey(Instance.Name, Database);

    public string Track { get; init; } = "";
    public string TrackLabel { get; init; } = "";

    public string Environment { get; init; } = "";

    /// <summary>The environment's friendly name, e.g. "LIVE PROD".</summary>
    public string EnvironmentLabel { get; init; } = "";

    public int EnvironmentOrder { get; init; }

    /// <summary>The environment is marked Protected in SqlDance (real production).</summary>
    public bool Protected { get; init; }

    /// <summary>0 = the active database, 1 = Prev1 (newest previous) ..., -1 = listed by hand (Extra).</summary>
    public int Copy { get; init; }

    public bool IsPrevious => Copy > 0;

    public SqlInstanceDef Instance { get; init; } = new();
    public string Database { get; init; } = "";

    /// <summary>The label for pickers, e.g. "LIVE PROD - DispatchProdDB01" or "DEV - IATSE720_PREV2 (previous 2)".</summary>
    public string Label { get; init; } = "";

    /// <summary>"#RRGGBB" for this database.</summary>
    public string Color { get; init; } = CatalogColors.FallbackColor;

    /// <summary>"#RRGGBB" for its SQL instance.</summary>
    public string InstanceColor { get; init; } = CatalogColors.FallbackColor;

    [JsonIgnore]
    public string ServerAddress { get; init; } = "";

    public static string MakeKey(string instance, string database) => $"{instance.Trim()}/{database.Trim()}";
}

/// <summary>Where SqlCatalog finds its files. Blank values use the defaults shown.</summary>
public sealed class CatalogOptions
{
    /// <summary>SqlDance's config folder. Blank = %SQLDANCE_CONFIG%, else %APPDATA%\SqlDance (as SqlDance itself).</summary>
    public string SqlDanceConfigFolder { get; set; } = "";

    /// <summary>SqlCatalog's own folder (apps\, colors.json). Blank = %SQLCATALOG_HOME%, else %APPDATA%\SqlCatalog.</summary>
    public string SettingsFolder { get; set; } = "";

    /// <summary>SqlSleuth's settings.json, for its colors. Blank = %APPDATA%\SqlSleuth\settings.json.</summary>
    public string SqlSleuthSettingsFile { get; set; } = "";

    /// <summary>This machine's name, for per-machine server addresses. Blank = the computer name.</summary>
    public string MachineName { get; set; } = "";

    /// <summary>How long the list of previous copies found on a server is kept before asking again.</summary>
    public int DiscoveryCacheMinutes { get; set; } = 5;

    public const string SqlDanceEnvVar = "SQLDANCE_CONFIG";
    public const string CatalogEnvVar = "SQLCATALOG_HOME";

    internal string ResolveSqlDanceFolder() =>
        FirstNonBlank(SqlDanceConfigFolder, System.Environment.GetEnvironmentVariable(SqlDanceEnvVar))
        ?? Path.Combine(AppData, "SqlDance");

    internal string ResolveSettingsFolder() =>
        FirstNonBlank(SettingsFolder, System.Environment.GetEnvironmentVariable(CatalogEnvVar))
        ?? Path.Combine(AppData, "SqlCatalog");

    internal string ResolveSqlSleuthFile() =>
        FirstNonBlank(SqlSleuthSettingsFile) ?? Path.Combine(AppData, "SqlSleuth", "settings.json");

    internal string ResolveMachineName() => FirstNonBlank(MachineName) ?? System.Environment.MachineName;

    private static string AppData => System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData);

    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
