// ============================================================
//  SqlSleuthImport.cs
//
//  Reads the server and database colors chosen in SqlSleuth
//  (%APPDATA%\SqlSleuth\settings.json, KnownServers[].Color and
//  .DatabaseColors) and works out which of SqlCatalog's SQL instances
//  each SqlSleuth server is, so they can be copied into colors.json:
//
//    a server's color          -> Instances["<Instance>"]
//    a database's color        -> Databases["<Instance>/<Database>"]
//
//  A SqlSleuth server is matched to an instance by name (SQL Sleuth
//  4.1 and later keep SqlCatalog's instance names) or by address: the
//  instance's Server, or any machine's address for it (Server per
//  machine). "tcp:" and ",1433" are ignored, and case. Servers that
//  match no instance are reported, not imported.
//
//  Only reads; the Colors tab decides what to copy and saves.
//
//  2026-12-04  LDB/Claude - Original
// ============================================================

using System.Text.Json;

namespace SqlCatalog;

/// <summary>One color found in SqlSleuth, ready for colors.json.</summary>
/// <param name="IsDatabase">True: Databases["Instance/Database"]; false: Instances["Instance"].</param>
/// <param name="Key">"DevTarget" or "DevTarget/IATSE720_Dev".</param>
/// <param name="Color">"#RRGGBB" (upper case).</param>
/// <param name="SleuthServer">The server address as SqlSleuth has it.</param>
public sealed record SleuthColor(bool IsDatabase, string Key, string Color, string SleuthServer);

public sealed class SleuthImportResult
{
    public string File { get; init; } = "";
    public List<SleuthColor> Colors { get; } = new();

    /// <summary>SqlSleuth servers with colors that match no SQL instance (address only).</summary>
    public List<string> Unmatched { get; } = new();
}

public static class SqlSleuthImport
{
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

    /// <summary>
    /// Reads <paramref name="settingsFile"/> (SqlSleuth's settings.json) and matches its servers to
    /// <paramref name="instances"/>. Throws when the file is missing or can't be read.
    /// </summary>
    public static SleuthImportResult Read(string settingsFile, IEnumerable<SqlInstanceDef> instances)
    {
        if (!File.Exists(settingsFile)) throw new FileNotFoundException($"SqlSleuth's settings were not found: {settingsFile}", settingsFile);
        var settings = JsonSerializer.Deserialize<SettingsFile>(File.ReadAllText(settingsFile),
                           new JsonSerializerOptions { PropertyNameCaseInsensitive = true, AllowTrailingCommas = true })
                       ?? new SettingsFile();

        // Every address each instance is known by
        var byAddress = new Dictionary<string, SqlInstanceDef>(StringComparer.OrdinalIgnoreCase);
        foreach (var inst in instances)
        {
            byAddress.TryAdd(Normalize(inst.Name), inst);          // SQL Sleuth 4.1+ keys its servers by instance name
            foreach (var a in new[] { inst.Server }.Concat((inst.ServerOverrides ?? new()).Select(o => o.Server)))
                if (!string.IsNullOrWhiteSpace(a)) byAddress.TryAdd(Normalize(a), inst);
        }

        var result = new SleuthImportResult { File = settingsFile };
        foreach (var p in settings.KnownServers ?? new())
        {
            bool hasColor = SqlCatalogService.IsHex(p.Color) || (p.DatabaseColors ?? new()).Values.Any(SqlCatalogService.IsHex);
            if (!hasColor) continue;
            if (!byAddress.TryGetValue(Normalize(p.Server), out var inst))
            {
                result.Unmatched.Add(p.Server);
                continue;
            }
            if (SqlCatalogService.IsHex(p.Color))
                result.Colors.Add(new SleuthColor(false, inst.Name, p.Color.Trim().ToUpperInvariant(), p.Server));
            foreach (var kv in p.DatabaseColors ?? new())
                if (kv.Key.Trim().Length > 0 && SqlCatalogService.IsHex(kv.Value))
                    result.Colors.Add(new SleuthColor(true, CatalogDatabase.MakeKey(inst.Name, kv.Key), kv.Value.Trim().ToUpperInvariant(), p.Server));
        }

        // The same key from two SqlSleuth entries (e.g. two addresses of one server): keep the first
        var unique = result.Colors.GroupBy(c => (c.IsDatabase, c.Key.ToUpperInvariant())).Select(g => g.First()).ToList();
        result.Colors.Clear();
        result.Colors.AddRange(unique);
        return result;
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
