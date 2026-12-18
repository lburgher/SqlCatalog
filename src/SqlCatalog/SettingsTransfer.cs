// ============================================================
//  SettingsTransfer.cs  --  File > Export All Settings / Import Settings
//
//  Puts the settings of all of Larry's SQL tools into one file
//  (.sqlsettings) and brings them into another machine:
//
//    SqlCatalog   SQL instances, app access lists, colors, color sets,
//                 window layout, SQL passwords
//    SqlDance     environments/tracks/naming, pipelines/steps, shared
//                 folders/blob containers, restore slots, each machine,
//                 window layout, SqlDance's own passwords
//    SqlSleuth    settings.json, by section (servers, folders, layout, ...)
//    SQL Surgeon  settings.json by section, and library.json
//    CommMgr Dashboard   saved queries
//    SSMS Startup        startup.json
//
//  Every item is offered; each says whether it is Recommended (most
//  useful on another machine) or belongs to this machine (window layout,
//  drive letters, personal machines). "Select Recommended" ticks only the
//  first kind, "Select All" ticks everything.
//
//  The file is a zip:
//    manifest.json                       what is in it (BundleManifest)
//    files/<Location>/<path>             whole settings files
//    sections/<Location>/<path>/<id>.json  one section of a JSON file
//    secrets/<Location>/<path>           passwords, decrypted (name -> value)
//  With passwords in it, the whole zip is encrypted with a passphrase
//  (AES-256-GCM, key from PBKDF2-HMAC-SHA256 -- as SecretBundle), file
//  starting "SQLSETTINGS1"; without, it is the plain zip.
//
//  Importing compares each setting with this machine's (New / Same /
//  Differs). Every file it replaces is first copied into
//  %APPDATA%\SqlCatalog\import-backups\<date time>\.
//
//  2026-12-18  LDB/Claude - Original
// ============================================================

using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SqlCatalog;

/// <summary>Where a setting lives; resolved to a folder on each machine by <see cref="SettingsPlaces"/>.</summary>
public enum SettingsLocation
{
    /// <summary>SqlCatalog's settings folder (SQL instances, apps, colors, color sets).</summary>
    SqlCatalog,
    /// <summary>%APPDATA%\SqlCatalog: this user's own files (passwords, window layout).</summary>
    SqlCatalogUser,
    /// <summary>SqlDance's config folder.</summary>
    SqlDance,
    /// <summary>%APPDATA%\SqlSleuth.</summary>
    SqlSleuth,
    /// <summary>%APPDATA%\SQL Surgeon.</summary>
    SqlSurgeon,
    /// <summary>SQL Surgeon's work folder (library.json).</summary>
    SqlSurgeonWork,
    /// <summary>The folder of CommMgr Dashboard's saved queries.</summary>
    Dashboard,
    /// <summary>The folder of SSMS Startup's startup.json.</summary>
    SsmsStartup
}

/// <summary>The folders the settings are in on this machine.</summary>
public sealed class SettingsPlaces
{
    private readonly CatalogStore _store;

    public SettingsPlaces(CatalogStore store) => _store = store;

    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public string Folder(SettingsLocation location) => location switch
    {
        SettingsLocation.SqlCatalog => _store.SettingsFolder,
        SettingsLocation.SqlCatalogUser => CatalogOptions.UserFolder,
        SettingsLocation.SqlDance => _store.SqlDanceFolder,
        SettingsLocation.SqlSleuth => Path.Combine(AppData, "SqlSleuth"),
        SettingsLocation.SqlSurgeon => Path.Combine(AppData, "SQL Surgeon"),
        SettingsLocation.SqlSurgeonWork => SqlSurgeonWorkFolder(),
        SettingsLocation.Dashboard => DashboardFolder(),
        SettingsLocation.SsmsStartup => SsmsStartupFolder(),
        _ => throw new ArgumentOutOfRangeException(nameof(location))
    };

    public string PathOf(SettingsLocation location, string relative) =>
        Path.Combine(Folder(location), relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>SQL Surgeon's WorkFolder setting, else Documents\SQL Surgeon (its default).</summary>
    private static string SqlSurgeonWorkFolder()
    {
        try
        {
            string file = Path.Combine(AppData, "SQL Surgeon", "settings.json");
            if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file), documentOptions: Doc)?["WorkFolder"]?.GetValue<string>() is { Length: > 0 } w)
                return Environment.ExpandEnvironmentVariables(w);
        }
        catch { /* unreadable: the default */ }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SQL Surgeon");
    }

    /// <summary>
    /// The dashboard's saved queries: where its Windows service is told to keep them (Dashboard__QueriesFile in
    /// the service's environment), else %ProgramData%\CommMgrDashboard.
    /// </summary>
    private static string DashboardFolder()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\CommMgrDashboard");
                if (key?.GetValue("Environment") is string[] env)
                    foreach (var line in env)
                        if (line.StartsWith("Dashboard__QueriesFile=", StringComparison.OrdinalIgnoreCase))
                        {
                            string file = Environment.ExpandEnvironmentVariables(line.Substring("Dashboard__QueriesFile=".Length).Trim());
                            if (file.Length > 0 && Path.GetDirectoryName(file) is { Length: > 0 } dir) return dir;
                        }
            }
        }
        catch { /* not readable: the default */ }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CommMgrDashboard");
    }

    /// <summary>%SSMS_STARTUP_CONFIG%'s folder, else %APPDATA%\SsmsStartup.</summary>
    private static string SsmsStartupFolder()
    {
        var env = Environment.GetEnvironmentVariable("SSMS_STARTUP_CONFIG");
        if (!string.IsNullOrWhiteSpace(env) && Path.GetDirectoryName(Environment.ExpandEnvironmentVariables(env.Trim('"'))) is { Length: > 0 } dir)
            return dir;
        return Path.Combine(AppData, "SsmsStartup");
    }

    internal static readonly JsonDocumentOptions Doc = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
}

// ---- What can be exported -----------------------------------------------------------------

public enum SettingsItemKind { Files, Section, Secrets }

/// <summary>One file of an item: a location and a path inside it ("pipelines/X.json").</summary>
public sealed class BundleFile
{
    public SettingsLocation Location { get; set; }
    public string Path { get; set; } = "";
}

/// <summary>One tickable thing in the Export / Import lists.</summary>
public sealed class SettingsItem
{
    public string App { get; set; } = "";
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>Why it is or isn't recommended, shown beside it.</summary>
    public string Note { get; set; } = "";
    public bool Recommended { get; set; }
    public SettingsItemKind Kind { get; set; }
    public List<BundleFile> Files { get; set; } = new();

    /// <summary>Section items: the section's id, and the JSON paths it holds ("FileSearch.Folders").</summary>
    public string SectionId { get; set; } = "";
    public List<string> SectionPaths { get; set; } = new();
    /// <summary>Section items: "the rest of the file" -- everything except these paths.</summary>
    public bool SectionIsRest { get; set; }
    public List<string> RestExcludes { get; set; } = new();

    public bool Secret => Kind == SettingsItemKind.Secrets;
}

/// <summary>A JSON file split into sections (SqlSleuth's and SQL Surgeon's settings.json).</summary>
internal sealed record JsonSection(string Id, string Label, string Note, bool Recommended, string[] Paths);

internal sealed record SectionedFile(string App, SettingsLocation Location, string Path, string[] Never, JsonSection[] Sections)
{
    /// <summary>Every path a named section claims, plus the never-exported ones: what "the rest" leaves out.</summary>
    public List<string> RestExcludes() => Sections.Where(s => s.Paths.Length > 0).SelectMany(s => s.Paths).Concat(Never).ToList();
}

public static class SettingsCatalog
{
    public const string AppSqlCatalog = "SqlCatalog";
    public const string AppSqlDance = "SqlDance";
    public const string AppSqlSleuth = "SqlSleuth";
    public const string AppSqlSurgeon = "SQL Surgeon";
    public const string AppDashboard = "CommMgr Dashboard";
    public const string AppSsmsStartup = "SSMS Startup";

    public static readonly string[] Apps = { AppSqlCatalog, AppSqlDance, AppSqlSleuth, AppSqlSurgeon, AppDashboard, AppSsmsStartup };

    private static readonly string[] SkipFiles = { "*.bak", "*.tmp", "*.old", "*.part" };

    internal static readonly SectionedFile[] Sectioned =
    {
        new(AppSqlSleuth, SettingsLocation.SqlSleuth, "settings.json",
            Never: new[] { "MovedToSqlCatalog", "ColorsMovedToSqlCatalog" },
            Sections: new JsonSection[]
            {
                new("servers", "Servers: friendly names and custom colors", "", true, new[] { "KnownServers", "CustomColors" }),
                new("folders", "Folders: copy targets, test library, code repository, file-search folders",
                    "drive letters of this machine", false,
                    new[] { "CopyTargetFolders", "ActiveCopyTarget", "TestLibraryPath", "CodeRepoPath", "FileSearch.Folders", "FileSearch.ExcludeFolders", "FileSearch.RipgrepPath" }),
                new("layout", "Window and column layout", "this machine's screens", false,
                    new[] { "FormWidth", "FormHeight", "FormMaximized", "LeftColumnWidths", "RightColumnWidths", "FileSearch.Window", "FindWindowBounds" }),
                new("state", "Last-used choices: servers, searches, filters", "this machine's last session", false,
                    new[] { "LeftServer", "RightServer", "LeftTimeFilterIndex", "RightTimeFilterIndex", "LeftSearchText", "RightSearchText",
                            "LeftObjectTypeChecks", "RightObjectTypeChecks", "FileSearch.SearchText", "FileSearch.RecentSearches" }),
                new("options", "Other options", "", true, Array.Empty<string>())
            }),
        new(AppSqlSurgeon, SettingsLocation.SqlSurgeon, "settings.json",
            Never: Array.Empty<string>(),
            Sections: new JsonSection[]
            {
                new("workfolder", "Work folder location", "a folder of this machine", false, new[] { "WorkFolder" }),
                new("profiles", "Old connection profiles (replaced by SqlCatalog)", "no longer used", false, new[] { "Profiles", "LastProfile" }),
                new("layout", "Window and column layout", "this machine's screens", false, new[] { "Windows", "Layout" }),
                new("options", "Options: scan classes, trial compile check, last recipe", "", true, Array.Empty<string>())
            })
    };

    /// <summary>Everything this machine has that can be exported, grouped by app in <see cref="Apps"/> order.</summary>
    public static List<SettingsItem> Discover(SettingsPlaces places)
    {
        var items = new List<SettingsItem>();

        // --- SqlCatalog ---
        AddFolders(items, places, AppSqlCatalog, "sqlcatalog/instances", "SQL instances", true, "", SettingsLocation.SqlCatalog, "sqlinstances");
        AddFolders(items, places, AppSqlCatalog, "sqlcatalog/apps", "App access lists", true, "", SettingsLocation.SqlCatalog, "apps");
        AddFile(items, places, AppSqlCatalog, "sqlcatalog/colors", "Colors", true, "", SettingsLocation.SqlCatalog, "colors.json");
        AddFolders(items, places, AppSqlCatalog, "sqlcatalog/colorsets", "Color sets", true, "", SettingsLocation.SqlCatalog, "colorsets");
        AddFile(items, places, AppSqlCatalog, "sqlcatalog/ui", "Window sizes and column widths", false, "this machine's screens", SettingsLocation.SqlCatalogUser, "ui.json");
        AddSecrets(items, places, AppSqlCatalog, "sqlcatalog/passwords", "SQL passwords", SettingsLocation.SqlCatalogUser, "secrets.json");

        // --- SqlDance ---
        AddFolders(items, places, AppSqlDance, "sqldance/tracks", "Environments, tracks and naming", true, "", SettingsLocation.SqlDance, "environments", "tracks", "naming.json");
        AddFolders(items, places, AppSqlDance, "sqldance/pipelines", "Pipelines and library steps", true, "", SettingsLocation.SqlDance, "pipelines", "steps");
        AddFolders(items, places, AppSqlDance, "sqldance/folders", "Shared folders and blob containers", true, "", SettingsLocation.SqlDance, "folders", "blobstores");
        AddFolders(items, places, AppSqlDance, "sqldance/slots", "Restore slots", true, "", SettingsLocation.SqlDance, "slots");
        string machines = places.PathOf(SettingsLocation.SqlDance, "machines");
        if (Directory.Exists(machines))
            foreach (var file in Directory.GetFiles(machines, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                bool personal = IsPersonalMachine(file);
                items.Add(new SettingsItem
                {
                    App = AppSqlDance, Id = "sqldance/machine/" + name.ToLowerInvariant(), Kind = SettingsItemKind.Files,
                    Label = "Machine: " + name, Recommended = !personal, Note = personal ? "a personal machine" : "",
                    Files = { new BundleFile { Location = SettingsLocation.SqlDance, Path = "machines/" + Path.GetFileName(file) } }
                });
            }
        AddFolders(items, places, AppSqlDance, "sqldance/ui", "Window sizes and layout", false, "this machine's screens", SettingsLocation.SqlDance, "ui.json", "windows.json");
        AddSecrets(items, places, AppSqlDance, "sqldance/passwords", "SqlDance's own passwords (blob storage keys, e-mail)", SettingsLocation.SqlDance, "secrets.json");

        // --- SqlSleuth, SQL Surgeon (sections), SQL Surgeon's library ---
        foreach (var sf in Sectioned.Where(s => s.App == AppSqlSleuth)) AddSections(items, places, sf);
        foreach (var sf in Sectioned.Where(s => s.App == AppSqlSurgeon)) AddSections(items, places, sf);
        AddFile(items, places, AppSqlSurgeon, "sqlsurgeon/library", "Constructs and recipes (library.json)", true, "", SettingsLocation.SqlSurgeonWork, "library.json");

        // --- CommMgr Dashboard, SSMS Startup ---
        AddFile(items, places, AppDashboard, "dashboard/queries", "Saved queries", true, "", SettingsLocation.Dashboard, "queries.json");
        AddFile(items, places, AppSsmsStartup, "ssmsstartup/startup", "Startup list (startup.json)", false,
                "names this machine's registered servers and files", SettingsLocation.SsmsStartup, "startup.json");

        return items;
    }

    private static bool IsPersonalMachine(string file)
    {
        try { return JsonNode.Parse(File.ReadAllText(file), documentOptions: SettingsPlaces.Doc)?["Personal"]?.GetValue<bool>() == true; }
        catch { return false; }
    }

    /// <summary>An item made of whole files: folders (all their *.json files) and single files.</summary>
    private static void AddFolders(List<SettingsItem> items, SettingsPlaces places, string app, string id, string label, bool recommended,
                                   string note, SettingsLocation location, params string[] parts)
    {
        var item = new SettingsItem { App = app, Id = id, Label = label, Recommended = recommended, Note = note, Kind = SettingsItemKind.Files };
        string root = places.Folder(location);
        foreach (var part in parts)
        {
            string full = Path.Combine(root, part);
            if (Directory.Exists(full))
            {
                foreach (var file in Directory.GetFiles(full, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                    if (rel.Split('/').Any(p => p.Equals("deleted", StringComparison.OrdinalIgnoreCase))) continue;
                    if (SkipFiles.Any(p => FileSystemName(Path.GetFileName(file), p))) continue;
                    item.Files.Add(new BundleFile { Location = location, Path = rel });
                }
            }
            else if (File.Exists(full))
                item.Files.Add(new BundleFile { Location = location, Path = part.Replace('\\', '/') });
        }
        if (item.Files.Count > 0) items.Add(item);
    }

    private static void AddFile(List<SettingsItem> items, SettingsPlaces places, string app, string id, string label, bool recommended,
                                string note, SettingsLocation location, string path) =>
        AddFolders(items, places, app, id, label, recommended, note, location, path);

    private static void AddSecrets(List<SettingsItem> items, SettingsPlaces places, string app, string id, string label,
                                   SettingsLocation location, string path)
    {
        string file = places.PathOf(location, path);
        if (!File.Exists(file)) return;
        items.Add(new SettingsItem
        {
            App = app, Id = id, Label = label, Recommended = true, Kind = SettingsItemKind.Secrets,
            Note = "passwords: the file is locked with a passphrase",
            Files = { new BundleFile { Location = location, Path = path } }
        });
    }

    private static void AddSections(List<SettingsItem> items, SettingsPlaces places, SectionedFile sf)
    {
        string file = places.PathOf(sf.Location, sf.Path);
        if (!File.Exists(file)) return;
        JsonObject? doc;
        try { doc = JsonNode.Parse(File.ReadAllText(file), documentOptions: SettingsPlaces.Doc) as JsonObject; }
        catch { return; }
        if (doc == null) return;
        string appKey = sf.App.Replace(" ", "").ToLowerInvariant();
        foreach (var s in sf.Sections)
        {
            var item = new SettingsItem
            {
                App = sf.App, Id = $"{appKey}/{sf.Path}#{s.Id}", Label = s.Label, Note = s.Note, Recommended = s.Recommended,
                Kind = SettingsItemKind.Section, SectionId = s.Id,
                SectionPaths = s.Paths.ToList(), SectionIsRest = s.Paths.Length == 0,
                RestExcludes = s.Paths.Length == 0 ? sf.RestExcludes() : new List<string>(),
                Files = { new BundleFile { Location = sf.Location, Path = sf.Path } }
            };
            var part = JsonSections.Extract(doc, item);
            if (part.Count > 0) items.Add(item);
        }
    }

    private static bool FileSystemName(string name, string pattern) =>
        System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true);
}

// ---- JSON sections ------------------------------------------------------------------------------

public static class JsonSections
{
    /// <summary>The part of <paramref name="doc"/> that <paramref name="item"/>'s section holds (a new object).</summary>
    public static JsonObject Extract(JsonObject doc, SettingsItem item)
    {
        if (item.SectionIsRest)
        {
            var rest = (JsonObject)doc.DeepClone();
            foreach (var path in item.RestExcludes) Remove(rest, path);
            RemoveEmptyObjects(rest, doc);
            return rest;
        }
        var result = new JsonObject();
        foreach (var path in item.SectionPaths)
            if (Get(doc, path) is { } value) Set(result, path, value.DeepClone());
            else if (HasNull(doc, path)) Set(result, path, null);
        return result;
    }

    /// <summary>Puts a section into <paramref name="target"/>: its values replace the target's (objects merged).</summary>
    public static void Merge(JsonObject target, JsonObject section)
    {
        foreach (var (name, value) in section.ToList())
        {
            if (value is JsonObject obj && target[name] is JsonObject existing) Merge(existing, obj);
            else target[name] = value?.DeepClone();
        }
    }

    private static JsonNode? Get(JsonObject doc, string path)
    {
        JsonNode? node = doc;
        foreach (var part in path.Split('.'))
        {
            if (node is not JsonObject o || !TryGet(o, part, out var next)) return null;
            node = next;
        }
        return node;
    }

    private static bool HasNull(JsonObject doc, string path)
    {
        var parts = path.Split('.');
        JsonNode? node = doc;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (node is not JsonObject o || !TryGet(o, parts[i], out var next)) return false;
            node = next;
        }
        return node is JsonObject last && TryGet(last, parts[^1], out var v) && v == null;
    }

    private static void Set(JsonObject doc, string path, JsonNode? value)
    {
        var parts = path.Split('.');
        JsonObject node = doc;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (!TryGet(node, parts[i], out var next) || next is not JsonObject o)
            {
                o = new JsonObject();
                node[parts[i]] = o;
            }
            node = o;
        }
        node[parts[^1]] = value;
    }

    private static void Remove(JsonObject doc, string path)
    {
        var parts = path.Split('.');
        JsonObject node = doc;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (!TryGet(node, parts[i], out var next) || next is not JsonObject o) return;
            node = o;
        }
        var key = node.Select(kv => kv.Key).FirstOrDefault(k => k.Equals(parts[^1], StringComparison.OrdinalIgnoreCase));
        if (key != null) node.Remove(key);
    }

    /// <summary>Drops objects emptied by Remove (e.g. FileSearch when all its parts went to other sections).</summary>
    private static void RemoveEmptyObjects(JsonObject rest, JsonObject original)
    {
        foreach (var (name, value) in rest.ToList())
            if (value is JsonObject o)
            {
                if (original[name] is JsonObject orig) RemoveEmptyObjects(o, orig);
                if (o.Count == 0 && original[name] is JsonObject { Count: > 0 }) rest.Remove(name);
            }
    }

    private static bool TryGet(JsonObject o, string name, out JsonNode? value)
    {
        foreach (var (k, v) in o)
            if (k.Equals(name, StringComparison.OrdinalIgnoreCase)) { value = v; return true; }
        value = null;
        return false;
    }
}

// ---- The file ---------------------------------------------------------------------------------------

public sealed class BundleManifest
{
    public const string CurrentFormat = "SqlToolsSettings/1";
    public string Format { get; set; } = CurrentFormat;
    public string Machine { get; set; } = "";
    public string User { get; set; } = "";
    public DateTime ExportedLocal { get; set; }
    public bool HasPasswords { get; set; }
    public List<SettingsItem> Items { get; set; } = new();
}

/// <summary>A settings file opened for import: the manifest and every stored part, by zip entry name.</summary>
public sealed class SettingsBundle
{
    public const string Extension = ".sqlsettings";
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("SQLSETTINGS1");
    private const int SaltSize = 16, NonceSize = 12, TagSize = 16, KeySize = 32, Iterations = 600_000;

    public BundleManifest Manifest { get; private set; } = new();
    public Dictionary<string, byte[]> Parts { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static string FilePart(BundleFile f) => $"files/{f.Location}/{f.Path}";
    public static string SectionPart(BundleFile f, string sectionId) => $"sections/{f.Location}/{f.Path}/{sectionId}.json";
    public static string SecretsPart(BundleFile f) => $"secrets/{f.Location}/{f.Path}";

    /// <summary>True when the file needs a passphrase (it holds passwords).</summary>
    public static bool IsLocked(byte[] data) => data.Length > Magic.Length && data.AsSpan(0, Magic.Length).SequenceEqual(Magic);

    // ---- Export ----

    /// <summary>
    /// Makes the file's bytes for these items. Passwords are decrypted here (Windows DPAPI, this user only)
    /// and the whole file is then locked with <paramref name="passphrase"/>; it is required when any item is a password item.
    /// </summary>
    public static byte[] Export(IReadOnlyList<SettingsItem> items, SettingsPlaces places, string? passphrase)
    {
        bool secrets = items.Any(i => i.Secret);
        if (secrets && (passphrase == null || passphrase.Length < SecretBundle.MinPassphraseLength))
            throw new ArgumentException($"Passwords need a passphrase of at least {SecretBundle.MinPassphraseLength} characters.");

        var manifest = new BundleManifest
        {
            Machine = Environment.MachineName,
            User = $"{Environment.UserDomainName}\\{Environment.UserName}",
            ExportedLocal = DateTime.Now,
            HasPasswords = secrets,
            Items = items.ToList()
        };

        byte[] zip;
        using (var ms = new MemoryStream())
        {
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var item in items)
                    foreach (var f in item.Files)
                    {
                        string full = places.PathOf(f.Location, f.Path);
                        switch (item.Kind)
                        {
                            case SettingsItemKind.Files:
                                if (File.Exists(full)) Add(archive, FilePart(f), File.ReadAllBytes(full));
                                break;
                            case SettingsItemKind.Section:
                                var doc = JsonNode.Parse(File.ReadAllText(full), documentOptions: SettingsPlaces.Doc) as JsonObject ?? new JsonObject();
                                Add(archive, SectionPart(f, item.SectionId),
                                    Encoding.UTF8.GetBytes(JsonSections.Extract(doc, item).ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
                                break;
                            case SettingsItemKind.Secrets:
                                Add(archive, SecretsPart(f), JsonSerializer.SerializeToUtf8Bytes(ReadPlainSecrets(full)));
                                break;
                        }
                    }
                Add(archive, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest, CatalogJson.WriteOptions));
            }
            zip = ms.ToArray();
        }

        if (!secrets) return zip;
        try { return Lock(zip, passphrase!); }
        finally { CryptographicOperations.ZeroMemory(zip); }
    }

    private static void Add(ZipArchive archive, string name, byte[] data)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var s = entry.Open();
        s.Write(data);
    }

    /// <summary>A secrets.json's values, decrypted: name -> (scope, value). Values that can't be decrypted are left out.</summary>
    private static Dictionary<string, PlainSecret> ReadPlainSecrets(string file)
    {
        var result = new Dictionary<string, PlainSecret>(StringComparer.OrdinalIgnoreCase);
        var entries = JsonSerializer.Deserialize<Dictionary<string, SecretEntry>>(File.ReadAllText(file), CatalogJson.Options) ?? new();
        foreach (var (name, e) in entries)
        {
            try { result[name] = new PlainSecret { Scope = e.Scope, Value = OperatingSystem.IsWindows() ? Dpapi.Unprotect(e.Value) : "" }; }
            catch { /* stored by another user or machine: can't be carried */ }
        }
        return result;
    }

    public sealed class PlainSecret
    {
        public SecretScope Scope { get; set; }
        public string Value { get; set; } = "";
    }

    // ---- Import ----

    /// <summary>
    /// Opens a settings file. A locked one needs <paramref name="passphrase"/>: CryptographicException when it is
    /// wrong; InvalidDataException for a file that is not a settings file.
    /// </summary>
    public static SettingsBundle Open(byte[] data, string? passphrase)
    {
        byte[] zip = data;
        if (IsLocked(data))
        {
            if (string.IsNullOrEmpty(passphrase)) throw new CryptographicException("This settings file holds passwords: it needs its passphrase.");
            zip = Unlock(data, passphrase);
        }
        var bundle = new SettingsBundle();
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                using var s = entry.Open();
                using var copy = new MemoryStream();
                s.CopyTo(copy);
                bundle.Parts[entry.FullName] = copy.ToArray();
            }
        }
        catch (InvalidDataException) { throw new InvalidDataException("This is not a settings file exported from SqlCatalog."); }
        if (!bundle.Parts.TryGetValue("manifest.json", out var m))
            throw new InvalidDataException("This is not a settings file exported from SqlCatalog.");
        bundle.Manifest = JsonSerializer.Deserialize<BundleManifest>(m, CatalogJson.Options) ?? new BundleManifest();
        if (!bundle.Manifest.Format.StartsWith("SqlToolsSettings/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("This is not a settings file exported from SqlCatalog.");
        return bundle;
    }

    public Dictionary<string, PlainSecret> Secrets(BundleFile f) =>
        Parts.TryGetValue(SecretsPart(f), out var b)
            ? JsonSerializer.Deserialize<Dictionary<string, PlainSecret>>(b, CatalogJson.Options) ?? new()
            : new();

    /// <summary>The color sets in the file (from its colorsets\ files).</summary>
    public List<ColorSet> ColorSets()
    {
        var list = new List<ColorSet>();
        foreach (var (name, data) in Parts)
        {
            if (!name.StartsWith($"files/{SettingsLocation.SqlCatalog}/colorsets/", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var set = JsonSerializer.Deserialize<ColorSet>(data, CatalogJson.Options);
                if (set == null) continue;
                if (string.IsNullOrWhiteSpace(set.Name)) set.Name = Path.GetFileNameWithoutExtension(name);
                set.Environments = new(set.Environments ?? new(), StringComparer.OrdinalIgnoreCase);
                set.Instances = new(set.Instances ?? new(), StringComparer.OrdinalIgnoreCase);
                set.Databases = new(set.Databases ?? new(), StringComparer.OrdinalIgnoreCase);
                list.Add(set);
            }
            catch { /* not a color set */ }
        }
        return list.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ---- Passphrase lock (same scheme as SecretBundle) ----

    private static byte[] Lock(byte[] plain, string passphrase)
    {
        byte[] header = new byte[Magic.Length + 4 + SaltSize];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(Magic.Length, 4), Iterations);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        salt.CopyTo(header, Magic.Length + 4);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] key = DeriveKey(passphrase, salt, Iterations);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[TagSize];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plain, cipher, tag, associatedData: header);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
        using var ms = new MemoryStream();
        ms.Write(header);
        ms.Write(nonce);
        ms.Write(tag);
        ms.Write(cipher);
        return ms.ToArray();
    }

    private static byte[] Unlock(byte[] data, string passphrase)
    {
        int headerSize = Magic.Length + 4 + SaltSize;
        if (data.Length < headerSize + NonceSize + TagSize) throw new InvalidDataException("This settings file is damaged.");
        int iterations = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(Magic.Length, 4));
        if (iterations < 1000 || iterations > 10_000_000) throw new InvalidDataException("This settings file is damaged.");
        byte[] header = data.AsSpan(0, headerSize).ToArray();
        byte[] salt = data.AsSpan(Magic.Length + 4, SaltSize).ToArray();
        var nonce = data.AsSpan(headerSize, NonceSize);
        var tag = data.AsSpan(headerSize + NonceSize, TagSize);
        var cipher = data.AsSpan(headerSize + NonceSize + TagSize);
        byte[] key = DeriveKey(passphrase, salt, iterations);
        byte[] plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            try { aes.Decrypt(nonce, cipher, tag, plain, associatedData: header); }
            catch (AuthenticationTagMismatchException) { throw new CryptographicException("Wrong passphrase, or the file has been changed."); }
            return plain;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static byte[] DeriveKey(string passphrase, byte[] salt, int iterations)
    {
        byte[] pass = Encoding.UTF8.GetBytes(passphrase);
        try { return Rfc2898DeriveBytes.Pbkdf2(pass, salt, iterations, HashAlgorithmName.SHA256, KeySize); }
        finally { CryptographicOperations.ZeroMemory(pass); }
    }
}

// ---- Comparing and importing ------------------------------------------------------------------------

public enum ImportStatus { New, Same, Differs }

/// <summary>One thing an import can change: a file, a section of a JSON file, or one password.</summary>
public sealed class ImportCandidate
{
    public SettingsItem Item { get; init; } = new();
    public BundleFile File { get; init; } = new();
    /// <summary>For password items: the password's name.</summary>
    public string SecretName { get; init; } = "";
    public string Label { get; init; } = "";
    public ImportStatus Status { get; init; }
    /// <summary>Where it goes on this machine.</summary>
    public string TargetPath { get; init; } = "";
}

public sealed class ImportReport
{
    public List<string> Done { get; } = new();
    public List<string> Problems { get; } = new();
    public string BackupFolder { get; set; } = "";
}

public static class SettingsImport
{
    /// <summary>Everything in the file, compared with this machine.</summary>
    public static List<ImportCandidate> Compare(SettingsBundle bundle, SettingsPlaces places)
    {
        var list = new List<ImportCandidate>();
        foreach (var item in bundle.Manifest.Items)
            foreach (var f in item.Files)
            {
                string target = places.PathOf(f.Location, f.Path);
                switch (item.Kind)
                {
                    case SettingsItemKind.Files:
                        if (!bundle.Parts.TryGetValue(SettingsBundle.FilePart(f), out var data)) break;
                        list.Add(new ImportCandidate
                        {
                            Item = item, File = f, Label = f.Path, TargetPath = target,
                            Status = !System.IO.File.Exists(target) ? ImportStatus.New
                                   : SameContent(System.IO.File.ReadAllBytes(target), data) ? ImportStatus.Same : ImportStatus.Differs
                        });
                        break;

                    case SettingsItemKind.Section:
                        if (!bundle.Parts.TryGetValue(SettingsBundle.SectionPart(f, item.SectionId), out var part)) break;
                        var incoming = JsonNode.Parse(part, documentOptions: SettingsPlaces.Doc) as JsonObject ?? new JsonObject();
                        var here = ReadObject(target);
                        var mine = here == null ? null : JsonSections.Extract(here, item);
                        list.Add(new ImportCandidate
                        {
                            Item = item, File = f, Label = $"{f.Path}: {item.Label}", TargetPath = target,
                            Status = mine == null || mine.Count == 0 ? ImportStatus.New
                                   : JsonNode.DeepEquals(mine, incoming) ? ImportStatus.Same : ImportStatus.Differs
                        });
                        break;

                    case SettingsItemKind.Secrets:
                        var store = System.IO.File.Exists(target) && OperatingSystem.IsWindows() ? new SecretStore(target) : null;
                        foreach (var (name, secret) in bundle.Secrets(f).OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                        {
                            string? current = store?.TryGet(name);
                            list.Add(new ImportCandidate
                            {
                                Item = item, File = f, SecretName = name, Label = name, TargetPath = target,
                                Status = current == null ? ImportStatus.New : current == secret.Value ? ImportStatus.Same : ImportStatus.Differs
                            });
                        }
                        break;
                }
            }
        return list;
    }

    /// <summary>
    /// Writes the chosen candidates. Every file changed is first copied under
    /// %APPDATA%\SqlCatalog\import-backups\&lt;date time&gt;\&lt;Location&gt;\&lt;path&gt;.
    /// With <paramref name="startingColorSet"/>, colors.json is made from that set instead of being copied.
    /// </summary>
    public static ImportReport Apply(SettingsBundle bundle, SettingsPlaces places, IReadOnlyList<ImportCandidate> chosen,
                                     ColorSet? startingColorSet = null)
    {
        var report = new ImportReport
        {
            BackupFolder = Path.Combine(CatalogOptions.UserFolder, "import-backups", DateTime.Now.ToString("yyyy-MM-dd_HHmmss"))
        };
        var backedUp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Backup(BundleFile f, string target)
        {
            if (!System.IO.File.Exists(target) || !backedUp.Add(target)) return;
            string copy = Path.Combine(report.BackupFolder, f.Location.ToString(), f.Path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            System.IO.File.Copy(target, copy, overwrite: true);
        }

        // Sections of the same file are merged one after another into one document, then written once.
        var docs = new Dictionary<string, (BundleFile File, JsonObject Doc)>(StringComparer.OrdinalIgnoreCase);

        foreach (var c in chosen)
        {
            try
            {
                if (startingColorSet != null && c.Item.Id == "sqlcatalog/colors") continue;     // made from the set below
                switch (c.Item.Kind)
                {
                    case SettingsItemKind.Files:
                        Backup(c.File, c.TargetPath);
                        Directory.CreateDirectory(Path.GetDirectoryName(c.TargetPath)!);
                        System.IO.File.WriteAllBytes(c.TargetPath, bundle.Parts[SettingsBundle.FilePart(c.File)]);
                        report.Done.Add($"{c.Item.App}: {c.File.Path}");
                        break;

                    case SettingsItemKind.Section:
                        if (!docs.TryGetValue(c.TargetPath, out var entry))
                            entry = (c.File, ReadObject(c.TargetPath) ?? new JsonObject());
                        var part = JsonNode.Parse(bundle.Parts[SettingsBundle.SectionPart(c.File, c.Item.SectionId)], documentOptions: SettingsPlaces.Doc) as JsonObject;
                        if (part != null) JsonSections.Merge(entry.Doc, part);
                        docs[c.TargetPath] = entry;
                        report.Done.Add($"{c.Item.App}: {c.Label}");
                        break;

                    case SettingsItemKind.Secrets:
                        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Passwords can only be stored on Windows.");
                        Backup(c.File, c.TargetPath);
                        var secret = bundle.Secrets(c.File)[c.SecretName];
                        new SecretStore(c.TargetPath).Set(c.SecretName, secret.Value, secret.Scope);
                        report.Done.Add($"{c.Item.App}: password {c.SecretName}");
                        break;
                }
            }
            catch (Exception ex) { report.Problems.Add($"{c.Item.App}: {c.Label}: {ex.Message}"); }
        }

        foreach (var (target, (file, doc)) in docs)
        {
            try
            {
                Backup(file, target);
                CatalogJson.WriteAtomically(target, doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex) { report.Problems.Add($"{target}: {ex.Message}"); }
        }

        if (startingColorSet != null)
        {
            try
            {
                string colors = places.PathOf(SettingsLocation.SqlCatalog, "colors.json");
                Backup(new BundleFile { Location = SettingsLocation.SqlCatalog, Path = "colors.json" }, colors);
                CatalogJson.WriteAtomically(colors, JsonSerializer.Serialize(startingColorSet.ToColors(true), CatalogJson.WriteOptions));
                report.Done.Add($"SqlCatalog: colors from the color set \"{startingColorSet.Name}\"");
            }
            catch (Exception ex) { report.Problems.Add("Colors: " + ex.Message); }
        }

        if (backedUp.Count == 0) report.BackupFolder = "";
        return report;
    }

    private static JsonObject? ReadObject(string file)
    {
        if (!System.IO.File.Exists(file)) return null;
        try { return JsonNode.Parse(System.IO.File.ReadAllText(file), documentOptions: SettingsPlaces.Doc) as JsonObject; }
        catch { return null; }
    }

    /// <summary>Same bytes, or the same JSON (whatever the spacing and line endings).</summary>
    private static bool SameContent(byte[] a, byte[] b)
    {
        if (a.AsSpan().SequenceEqual(b)) return true;
        try
        {
            var ja = JsonNode.Parse(StripBom(a), documentOptions: SettingsPlaces.Doc);
            var jb = JsonNode.Parse(StripBom(b), documentOptions: SettingsPlaces.Doc);
            return JsonNode.DeepEquals(ja, jb);
        }
        catch
        {
            static string Norm(byte[] x) => Encoding.UTF8.GetString(StripBom(x)).Replace("\r\n", "\n").TrimEnd();
            return Norm(a) == Norm(b);
        }
    }

    private static byte[] StripBom(byte[] x) =>
        x.Length >= 3 && x[0] == 0xEF && x[1] == 0xBB && x[2] == 0xBF ? x[3..] : x;
}
