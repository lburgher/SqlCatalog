// ============================================================
//  CatalogJson.cs
//
//  JSON settings shared by everything that reads or writes SqlCatalog's
//  files, and a safe way to write a file (temp file, then swap), so a
//  crash part-way never leaves a half-written settings file.
//
//  2026-12-04  LDB/Claude - Original
// ============================================================

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SqlCatalog;

public static class CatalogJson
{
    /// <summary>For reading: tolerant of case, // comments and trailing commas (same as SqlDance).</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>For writing: indented, enums as names.</summary>
    public static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>Writes the text to a temp file beside <paramref name="file"/>, then puts it in place.</summary>
    public static void WriteAtomically(string file, string text)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
        Directory.CreateDirectory(folder);
        string tmp = file + ".tmp";
        File.WriteAllText(tmp, text, Utf8NoBom);
        if (File.Exists(file))
            File.Replace(tmp, file, null);
        else
            File.Move(tmp, file);
    }

    /// <summary>Saves a copy of the file as file.bak (replacing an older .bak).</summary>
    public static void Backup(string file)
    {
        if (File.Exists(file)) File.Copy(file, file + ".bak", overwrite: true);
    }

    public static T? Read<T>(string file) where T : class =>
        File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), Options) : null;
}
