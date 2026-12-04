// ============================================================
//  CatalogMigration.cs
//
//  Moves the SQL connection settings and SQL passwords from SqlDance's
//  folder to SqlCatalog, on the machine it runs on. Run at start by both
//  SqlCatalog and SqlDance; it does nothing once the move is done, so it
//  is safe to run every time.
//
//  1. SQL instances. If SqlDance's folder still has sqlinstances\*.json
//     (the old layout):
//       - each instance SqlCatalog doesn't have yet is copied to
//         SqlCatalog's sqlinstances\ (connection settings only);
//       - its restore slots and SlotMode go to SqlDance's slots\<Name>.json
//         (unless that file is already there);
//       - the old folder is renamed sqlinstances.moved-to-SqlCatalog, so
//         nothing is lost and SqlDance no longer reads it.
//
//  2. Passwords. Each SQL instance's PasswordSecret that SqlDance's
//     secrets.json holds and SqlCatalog's doesn't is copied over as it is
//     (same DPAPI encryption, so nothing has to be typed again). Then the
//     SQL passwords are taken out of SqlDance's secrets.json; a copy of
//     the file as it was is kept as secrets.json.before-SqlCatalog.
//     SqlDance's other secrets (blob SAS tokens, the SendGrid key) stay.
//
//  2026-12-04  LDB/Claude - Original
// ============================================================

using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SqlCatalog;

public sealed class MigrationReport
{
    /// <summary>What was moved, one line each. Empty when there was nothing to do.</summary>
    public List<string> Done { get; } = new();

    /// <summary>Things worth knowing that needed no action (e.g. an instance kept SqlCatalog's version).</summary>
    public List<string> Notes { get; } = new();

    /// <summary>Problems; the move carries on past them.</summary>
    public List<string> Problems { get; } = new();

    public bool AnythingDone => Done.Count > 0;
}

public static class CatalogMigration
{
    public const string MovedFolderName = "sqlinstances.moved-to-SqlCatalog";
    public const string SecretsBackupName = "secrets.json.before-SqlCatalog";

    /// <summary>
    /// Moves what is still in SqlDance's folder. <paramref name="sqlDanceFolder"/> = SqlDance's config folder
    /// (blank = the store's default, %SQLDANCE_CONFIG% or %APPDATA%\SqlDance).
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static MigrationReport Run(CatalogStore store, string? sqlDanceFolder = null)
    {
        var report = new MigrationReport();
        string dance = string.IsNullOrWhiteSpace(sqlDanceFolder) ? store.SqlDanceFolder : sqlDanceFolder.Trim();
        if (!Directory.Exists(dance)) return report;

        try { MoveInstances(store, dance, report); }
        catch (Exception ex) { report.Problems.Add($"Moving the SQL instances failed: {ex.Message}"); }

        try { MovePasswords(store, dance, report); }
        catch (Exception ex) { report.Problems.Add($"Moving the passwords failed: {ex.Message}"); }

        return report;
    }

    /// <summary>True when SqlDance's folder still holds something to move (cheap check, no changes).</summary>
    public static bool IsNeeded(CatalogStore store, string? sqlDanceFolder = null)
    {
        string dance = string.IsNullOrWhiteSpace(sqlDanceFolder) ? store.SqlDanceFolder : sqlDanceFolder.Trim();
        if (Directory.Exists(Path.Combine(dance, "sqlinstances")) &&
            Directory.GetFiles(Path.Combine(dance, "sqlinstances"), "*.json").Length > 0)
            return true;

        string danceSecrets = Path.Combine(dance, "secrets.json");
        if (!File.Exists(danceSecrets)) return false;
        try
        {
            var names = ReadSecrets(danceSecrets).Keys;
            var wanted = store.LoadInstances(out _).Select(i => i.PasswordSecret.Trim()).Where(n => n.Length > 0);
            return wanted.Any(w => names.Contains(w, StringComparer.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    // ---- 1. SQL instances ---------------------------------------------------------

    private static void MoveInstances(CatalogStore store, string dance, MigrationReport report)
    {
        string oldFolder = Path.Combine(dance, "sqlinstances");
        if (!Directory.Exists(oldFolder)) return;
        var files = Directory.GetFiles(oldFolder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0) return;

        string slotsFolder = Path.Combine(dance, "slots");
        bool allGood = true;

        foreach (string file in files)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            try
            {
                string text = File.ReadAllText(file);

                // Connection settings -> SqlCatalog
                if (store.FindInstance(name) == null)
                {
                    var inst = JsonSerializer.Deserialize<SqlInstanceDef>(text, CatalogJson.Options) ?? new SqlInstanceDef();
                    inst.Name = name;
                    store.SaveInstance(inst);
                    report.Done.Add($"SQL instance {name}: moved to SqlCatalog.");
                }
                else
                {
                    report.Notes.Add($"SQL instance {name}: SqlCatalog already has it -- kept SqlCatalog's settings.");
                }

                // Restore slots -> SqlDance's slots\<Name>.json
                string slotsFile = Path.Combine(slotsFolder, name + ".json");
                if (!File.Exists(slotsFile))
                {
                    var node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions
                        { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject;
                    var slots = new JsonObject
                    {
                        ["SlotMode"] = Prop(node, "SlotMode")?.DeepClone() ?? JsonValue.Create("Swap"),
                        ["Slots"] = SlotsWithoutEndpoint(Prop(node, "Slots") as JsonArray)
                    };
                    CatalogJson.WriteAtomically(slotsFile, slots.ToJsonString(CatalogJson.WriteOptions));
                    report.Done.Add($"SQL instance {name}: restore slots kept in SqlDance (slots\\{name}.json).");
                }
            }
            catch (Exception ex)
            {
                allGood = false;
                report.Problems.Add($"SQL instance {name}: not moved -- {ex.Message}");
            }
        }

        if (!allGood)
        {
            report.Problems.Add($"{oldFolder} was left where it is, because of the problems above.");
            return;
        }

        string moved = Path.Combine(dance, MovedFolderName);
        if (Directory.Exists(moved)) moved += "." + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        Directory.Move(oldFolder, moved);
        report.Done.Add($"SqlDance's old sqlinstances folder is kept as {Path.GetFileName(moved)} (no longer read).");
    }

    private static JsonNode? Prop(JsonObject? o, string name) =>
        o?.FirstOrDefault(kv => kv.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

    private static JsonArray SlotsWithoutEndpoint(JsonArray? slots)
    {
        var result = new JsonArray();
        foreach (var s in slots ?? new JsonArray())
        {
            if (s?.DeepClone() is not JsonObject o) continue;
            foreach (var key in o.Select(kv => kv.Key).Where(k => k.Equals("Endpoint", StringComparison.OrdinalIgnoreCase)).ToList())
                o.Remove(key);
            result.Add(o);
        }
        return result;
    }

    // ---- 2. Passwords -------------------------------------------------------------

    [SupportedOSPlatform("windows")]
    private static void MovePasswords(CatalogStore store, string dance, MigrationReport report)
    {
        string danceFile = Path.Combine(dance, "secrets.json");
        if (!File.Exists(danceFile)) return;

        var danceSecrets = ReadSecrets(danceFile);
        var wanted = store.LoadInstances(out _)
            .Select(i => i.PasswordSecret.Trim()).Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var toRemove = new List<string>();
        foreach (string name in wanted)
        {
            string? key = danceSecrets.Keys.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (key == null) continue;

            if (!store.Secrets.Has(name))
            {
                store.Secrets.AddEncrypted(name, danceSecrets[key]);
                report.Done.Add($"Password {name}: moved to SqlCatalog.");
            }
            toRemove.Add(key);
        }
        if (toRemove.Count == 0) return;

        string backup = Path.Combine(dance, SecretsBackupName);
        if (!File.Exists(backup)) File.Copy(danceFile, backup);
        foreach (string key in toRemove) danceSecrets.Remove(key);
        CatalogJson.WriteAtomically(danceFile, JsonSerializer.Serialize(danceSecrets, CatalogJson.WriteOptions));
        report.Done.Add($"SQL passwords taken out of SqlDance's secrets.json ({toRemove.Count}); the old file is kept as {SecretsBackupName}.");
    }

    private static Dictionary<string, SecretEntry> ReadSecrets(string file) =>
        JsonSerializer.Deserialize<Dictionary<string, SecretEntry>>(File.ReadAllText(file), CatalogJson.Options)
            is { } d ? new(d, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
}
