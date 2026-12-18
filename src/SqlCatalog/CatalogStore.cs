// ============================================================
//  CatalogStore.cs
//
//  Reads and writes SqlCatalog's settings, for the SqlCatalog editor
//  (and SqlDance, which reads SQL instances through it):
//
//    <settings>\sqlinstances\<Name>.json   SQL instances (Name = file name)
//    <settings>\apps\<App>.json            which databases each app may show
//    <settings>\colors.json                colors
//    %APPDATA%\SqlCatalog\secrets.json     this machine's passwords (Secrets)
//
//  Renaming a SQL instance also updates every file that names it: in
//  SqlDance's folder (pipelines, library steps, machine files, tracks,
//  its slots file) and in SqlCatalog's (apps, colors). Each changed file
//  gets a .bak copy first.
//
//  2026-12-04  LDB/Claude - Original
// ============================================================

using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SqlCatalog;

public sealed partial class CatalogStore
{
    public CatalogStore(CatalogOptions? options = null)
    {
        Options = options ?? new CatalogOptions();
        SettingsFolder = Options.ResolveSettingsFolder();
        SqlDanceFolder = Options.ResolveSqlDanceFolder();
        SecretsFile = Options.ResolveSecretsFile();
        MachineName = Options.ResolveMachineName();
    }

    public CatalogOptions Options { get; }
    public string SettingsFolder { get; }
    public string SqlDanceFolder { get; }
    public string SecretsFile { get; }
    public string MachineName { get; }

    public string InstancesFolder => Path.Combine(SettingsFolder, "sqlinstances");
    public string AppsFolder => Path.Combine(SettingsFolder, "apps");
    public string ColorsFile => Path.Combine(SettingsFolder, "colors.json");

    /// <summary>SqlDance's own per-instance file (restore slots), renamed along with the instance.</summary>
    public string SqlDanceSlotsFolder => Path.Combine(SqlDanceFolder, "slots");

    public string InstancePath(string name) => Path.Combine(InstancesFolder, name.Trim() + ".json");
    public string AppPath(string name) => Path.Combine(AppsFolder, name.Trim() + ".json");

    private SecretStore? _secrets;

    /// <summary>This machine's passwords (loaded on first use).</summary>
    [SupportedOSPlatform("windows")]
    public SecretStore Secrets => _secrets ??= new SecretStore(SecretsFile);

    // ============================================================
    // SQL instances
    // ============================================================

    /// <summary>Every sqlinstances\*.json, in display order. Files that can't be read go to <paramref name="errors"/>.</summary>
    public List<SqlInstanceDef> LoadInstances(out List<string> errors)
    {
        errors = new List<string>();
        var list = new List<SqlInstanceDef>();
        if (!Directory.Exists(InstancesFolder)) return list;
        foreach (string file in Directory.GetFiles(InstancesFolder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try { list.Add(LoadInstanceFile(file)); }
            catch (Exception ex) { errors.Add($"sqlinstances\\{Path.GetFileName(file)}: {ex.Message}"); }
        }
        return list.OrderBy(i => i.DisplayOrder).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public SqlInstanceDef? FindInstance(string name)
    {
        string file = InstancePath(name);
        return File.Exists(file) ? LoadInstanceFile(file) : null;
    }

    /// <summary>One instance file. Its Name is always the file name.</summary>
    public static SqlInstanceDef LoadInstanceFile(string file)
    {
        var inst = JsonSerializer.Deserialize<SqlInstanceDef>(File.ReadAllText(file), CatalogJson.Options) ?? new SqlInstanceDef();
        inst.Name = Path.GetFileNameWithoutExtension(file);
        inst.ServerOverrides ??= new();
        inst.ReachableFrom ??= new();
        return inst;
    }

    /// <summary>Writes an instance to sqlinstances\&lt;inst.Name&gt;.json (blank overrides dropped).</summary>
    public void SaveInstance(SqlInstanceDef inst)
    {
        inst.Name = inst.Name.Trim();
        inst.ServerOverrides = (inst.ServerOverrides ?? new())
            .Where(o => o.Machine.Trim().Length > 0 && o.Server.Trim().Length > 0)
            .Select(o => new ServerOverride { Machine = o.Machine.Trim(), Server = o.Server.Trim() }).ToList();
        inst.ReachableFrom = (inst.ReachableFrom ?? new()).Select(m => m.Trim()).Where(m => m.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        CatalogJson.WriteAtomically(InstancePath(inst.Name), JsonSerializer.Serialize(inst, CatalogJson.WriteOptions));
    }

    /// <summary>Why <paramref name="name"/> can't be a new SQL instance name, or null if it can.</summary>
    public string? CheckInstanceName(string name, string? except = null)
    {
        name = name.Trim();
        if (name.Length == 0) return "Enter a name.";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') || name.Contains("..") || name.StartsWith('@'))
            return $"'{name}' can't be used as a name (it must be a valid file name and not start with @).";
        if (File.Exists(InstancePath(name)) && !(except != null && except.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
            return $"There is already a SQL instance named {name}.";
        return null;
    }

    public void CreateInstance(SqlInstanceDef inst)
    {
        if (CheckInstanceName(inst.Name) is { } problem) throw new InvalidOperationException(problem);
        SaveInstance(inst);
    }

    /// <summary>Removes an instance file (a .bak copy is kept in the folder's "deleted" subfolder).</summary>
    public void DeleteInstance(string name)
    {
        string file = InstancePath(name);
        if (!File.Exists(file)) return;
        string bin = Path.Combine(InstancesFolder, "deleted");
        Directory.CreateDirectory(bin);
        File.Copy(file, Path.Combine(bin, $"{name.Trim()}.{DateTime.Now:yyyyMMdd-HHmmss}.json"), overwrite: true);
        File.Delete(file);
    }

    // ---- References (for Rename and Delete) ------------------------------------

    /// <summary>One file that names a SQL instance, and how many times.</summary>
    public sealed record Reference(string File, string Where, int Count);

    private static Regex JsonReferencePattern(string name) =>
        new("(\"(?:Endpoint|SqlInstance|Target|Viewer)\"\\s*:\\s*)\"" + Regex.Escape(name) + "\"", RegexOptions.IgnoreCase);

    /// <summary>
    /// Every file that refers to the instance: SqlDance's pipelines, steps, machine files and tracks, and
    /// SqlCatalog's app files ("SqlInstance": "Name") and colors.json (its key).
    /// </summary>
    public List<Reference> References(string name)
    {
        var result = new List<Reference>();
        var re = JsonReferencePattern(name.Trim());

        IEnumerable<string> Files(string folder) =>
            Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json") : Enumerable.Empty<string>();

        foreach (string sub in new[] { "pipelines", "steps", "machines", "tracks" })
            foreach (string f in Files(Path.Combine(SqlDanceFolder, sub)))
            {
                int n = re.Matches(File.ReadAllText(f)).Count;
                if (n > 0) result.Add(new Reference(f, $"SqlDance {sub}\\{Path.GetFileName(f)}", n));
            }

        foreach (string f in Files(AppsFolder))
        {
            int n = re.Matches(File.ReadAllText(f)).Count;
            if (n > 0) result.Add(new Reference(f, $"SqlCatalog apps\\{Path.GetFileName(f)}", n));
        }

        var colors = LoadColors();
        int c = colors.Instances.Keys.Count(k => k.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
              + colors.Databases.Keys.Count(k => k.StartsWith(name.Trim() + "/", StringComparison.OrdinalIgnoreCase));
        if (c > 0) result.Add(new Reference(ColorsFile, "SqlCatalog colors.json", c));

        foreach (var set in LoadColorSets(out _))
        {
            int sc = set.Instances.Keys.Count(k => k.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
                   + set.Databases.Keys.Count(k => k.StartsWith(name.Trim() + "/", StringComparison.OrdinalIgnoreCase));
            if (sc > 0) result.Add(new Reference(set.File, $"SqlCatalog color set \"{set.Name}\"", sc));
        }

        string slots = Path.Combine(SqlDanceSlotsFolder, name.Trim() + ".json");
        if (File.Exists(slots)) result.Add(new Reference(slots, $"SqlDance slots\\{name.Trim()}.json (restore slots)", 1));

        return result;
    }

    /// <summary>
    /// Renames an instance. With <paramref name="updateReferences"/>, every file that names it is updated too
    /// (each gets a .bak copy) and SqlDance's slots file follows the new name. Returns what was changed.
    /// The password keeps its name unless <paramref name="renamePassword"/> and it was "Old.Password".
    /// </summary>
    [SupportedOSPlatform("windows")]
    public List<string> RenameInstance(string oldName, string newName, bool updateReferences, bool renamePassword)
    {
        oldName = oldName.Trim();
        newName = newName.Trim();
        if (CheckInstanceName(newName, except: oldName) is { } problem) throw new InvalidOperationException(problem);
        var inst = FindInstance(oldName) ?? throw new FileNotFoundException($"There is no SQL instance named {oldName}.");
        var changed = new List<string>();

        if (renamePassword && inst.PasswordSecret.Trim().Equals(oldName + ".Password", StringComparison.OrdinalIgnoreCase))
        {
            string newSecret = newName + ".Password";
            if (Secrets.Rename(inst.PasswordSecret, newSecret))
                changed.Add($"Password on this machine: {inst.PasswordSecret} -> {newSecret} (other machines: renamed when their passwords are next set or imported)");
            inst.PasswordSecret = newSecret;
        }

        string oldFile = InstancePath(oldName);
        inst.Name = newName;
        if (oldName.Equals(newName, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(oldFile);                              // only the case changes
            SaveInstance(inst);
        }
        else
        {
            SaveInstance(inst);
            File.Delete(oldFile);
        }
        changed.Add($"sqlinstances\\{oldName}.json -> {newName}.json");

        if (!updateReferences || oldName.Equals(newName, StringComparison.Ordinal)) return changed;

        var re = JsonReferencePattern(oldName);
        foreach (var r in References(oldName))
        {
            if (r.File.Equals(ColorsFile, StringComparison.OrdinalIgnoreCase))
            {
                var colors = LoadColors();
                RenameKeys(colors.Instances, k => k.Equals(oldName, StringComparison.OrdinalIgnoreCase) ? newName : null);
                RenameKeys(colors.Databases, k => k.StartsWith(oldName + "/", StringComparison.OrdinalIgnoreCase) ? newName + k[oldName.Length..] : null);
                CatalogJson.Backup(ColorsFile);
                SaveColors(colors);
                changed.Add($"{r.Where} ({r.Count})");
            }
            else if (Path.GetDirectoryName(r.File)!.Equals(ColorSetsFolder, StringComparison.OrdinalIgnoreCase))
            {
                var set = LoadColorSets(out _).FirstOrDefault(x => x.File.Equals(r.File, StringComparison.OrdinalIgnoreCase));
                if (set == null) continue;
                RenameKeys(set.Instances, k => k.Equals(oldName, StringComparison.OrdinalIgnoreCase) ? newName : null);
                RenameKeys(set.Databases, k => k.StartsWith(oldName + "/", StringComparison.OrdinalIgnoreCase) ? newName + k[oldName.Length..] : null);
                SaveColorSet(set);
                changed.Add($"{r.Where} ({r.Count})");
            }
            else if (Path.GetDirectoryName(r.File)!.Equals(SqlDanceSlotsFolder, StringComparison.OrdinalIgnoreCase))
            {
                string target = Path.Combine(SqlDanceSlotsFolder, newName + ".json");
                if (!File.Exists(target) || oldName.Equals(newName, StringComparison.OrdinalIgnoreCase))
                {
                    string text = File.ReadAllText(r.File);
                    File.Delete(r.File);
                    CatalogJson.WriteAtomically(target, text);
                    changed.Add($"SqlDance slots\\{oldName}.json -> {newName}.json");
                }
            }
            else
            {
                string before = File.ReadAllText(r.File);
                string after = re.Replace(before, m => m.Groups[1].Value + JsonSerializer.Serialize(newName));
                if (after == before) continue;
                File.WriteAllText(r.File + ".bak", before, new System.Text.UTF8Encoding(false));
                CatalogJson.WriteAtomically(r.File, after);
                changed.Add($"{r.Where} ({r.Count})");
            }
        }
        return changed;
    }

    private static void RenameKeys(Dictionary<string, string> d, Func<string, string?> map)
    {
        foreach (var key in d.Keys.ToList())
            if (map(key) is { } nk && nk != key)
            {
                string v = d[key];
                d.Remove(key);
                d[nk] = v;
            }
    }

    // ============================================================
    // Apps
    // ============================================================

    public List<AppAccess> LoadApps(out List<string> errors)
    {
        errors = new List<string>();
        var list = new List<AppAccess>();
        if (!Directory.Exists(AppsFolder)) return list;
        foreach (string file in Directory.GetFiles(AppsFolder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var a = CatalogJson.Read<AppAccess>(file) ?? new AppAccess();
                a.App = Path.GetFileNameWithoutExtension(file);
                list.Add(a);
            }
            catch (Exception ex) { errors.Add($"apps\\{Path.GetFileName(file)}: {ex.Message}"); }
        }
        return list;
    }

    public AppAccess? FindApp(string name)
    {
        string file = AppPath(name);
        if (!File.Exists(file)) return null;
        var a = CatalogJson.Read<AppAccess>(file) ?? new AppAccess();
        a.App = name.Trim();
        return a;
    }

    public string? CheckAppName(string name, string? except = null)
    {
        name = name.Trim();
        if (name.Length == 0) return "Enter the app's name.";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.'))
            return $"'{name}' can't be used as an app name (it must be a valid file name).";
        if (File.Exists(AppPath(name)) && !(except != null && except.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
            return $"There is already an app named {name}.";
        return null;
    }

    public void SaveApp(AppAccess app)
    {
        app.App = app.App.Trim();
        app.Allow = Clean(app.Allow);
        app.Deny = Clean(app.Deny);
        app.Extra = (app.Extra ?? new()).Where(e => e.SqlInstance.Trim().Length > 0 && e.Database.Trim().Length > 0).ToList();
        CatalogJson.WriteAtomically(AppPath(app.App), JsonSerializer.Serialize(app, CatalogJson.WriteOptions));
    }

    /// <summary>Renames an app file (the app itself must then ask for the new name).</summary>
    public void RenameApp(string oldName, string newName)
    {
        if (CheckAppName(newName, except: oldName) is { } problem) throw new InvalidOperationException(problem);
        var app = FindApp(oldName) ?? throw new FileNotFoundException($"There is no app named {oldName}.");
        File.Delete(AppPath(oldName));
        app.App = newName.Trim();
        SaveApp(app);
    }

    public void DeleteApp(string name)
    {
        string file = AppPath(name);
        if (!File.Exists(file)) return;
        string bin = Path.Combine(AppsFolder, "deleted");
        Directory.CreateDirectory(bin);
        File.Copy(file, Path.Combine(bin, $"{name.Trim()}.{DateTime.Now:yyyyMMdd-HHmmss}.json"), overwrite: true);
        File.Delete(file);
    }

    private static List<string> Clean(List<string>? list) =>
        (list ?? new()).Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // ============================================================
    // Colors
    // ============================================================

    public CatalogColors LoadColors()
    {
        var c = CatalogJson.Read<CatalogColors>(ColorsFile);
        return c == null ? new CatalogColors() : new CatalogColors
        {
            Instances = new(c.Instances ?? new(), StringComparer.OrdinalIgnoreCase),
            Databases = new(c.Databases ?? new(), StringComparer.OrdinalIgnoreCase),
            Environments = new(c.Environments ?? new(), StringComparer.OrdinalIgnoreCase),
            UseSqlSleuthColors = c.UseSqlSleuthColors
        };
    }

    public void SaveColors(CatalogColors colors)
    {
        static Dictionary<string, string> Sorted(Dictionary<string, string> d) =>
            d.Where(kv => kv.Key.Trim().Length > 0 && SqlCatalogService.IsHex(kv.Value))
             .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
             .ToDictionary(kv => kv.Key.Trim(), kv => kv.Value.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase);

        var clean = new CatalogColors
        {
            UseSqlSleuthColors = colors.UseSqlSleuthColors,
            Environments = Sorted(colors.Environments),
            Instances = Sorted(colors.Instances),
            Databases = Sorted(colors.Databases)
        };
        CatalogJson.WriteAtomically(ColorsFile, JsonSerializer.Serialize(clean, CatalogJson.WriteOptions));
    }

    // ============================================================
    // Read from SqlDance (for pickers)
    // ============================================================

    /// <summary>SqlDance's machine files (machines\*.json): their names, for Host machine and per-machine addresses.</summary>
    public List<MachineDef> LoadSqlDanceMachines()
    {
        var list = new List<MachineDef>();
        string folder = Path.Combine(SqlDanceFolder, "machines");
        if (!Directory.Exists(folder)) return list;
        foreach (string file in Directory.GetFiles(folder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var m = new MachineDef { MachineName = Path.GetFileNameWithoutExtension(file) };
            try
            {
                if (JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions
                    { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is JsonObject o)
                    m.FriendlyName = o["FriendlyName"]?.GetValue<string>() ?? "";
            }
            catch { /* the name alone will do */ }
            list.Add(m);
        }
        return list;
    }

    public List<EnvironmentDef> LoadSqlDanceEnvironments()
    {
        var list = ReadFolder<EnvironmentDef>(Path.Combine(SqlDanceFolder, "environments"), (x, n) => x.Name = n);
        return list.OrderBy(e => e.Order).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public List<TrackDef> LoadSqlDanceTracks() =>
        ReadFolder<TrackDef>(Path.Combine(SqlDanceFolder, "tracks"), (x, n) => x.Name = n);

    private static List<T> ReadFolder<T>(string folder, Action<T, string> setName) where T : class
    {
        var list = new List<T>();
        if (!Directory.Exists(folder)) return list;
        foreach (string file in Directory.GetFiles(folder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (CatalogJson.Read<T>(file) is { } item)
                {
                    setName(item, Path.GetFileNameWithoutExtension(file));
                    list.Add(item);
                }
            }
            catch { /* shown by SqlDance */ }
        }
        return list;
    }
}
