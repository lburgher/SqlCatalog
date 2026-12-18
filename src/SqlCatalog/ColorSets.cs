// ============================================================
//  ColorSets.cs
//
//  Named, ready-made color choices ("color sets"), kept in
//  <settings folder>\colorsets\<file>.json:
//
//    Traffic light (red = production)   red = stop and think, green = go
//    Reversed (green = production)      the same with red and green swapped
//
//  A set is never changed by editing colors: applying one copies it into
//  colors.json, which the user can then adjust. Saving the current colors
//  as a set (Colors tab) is how the sets are changed for future setups;
//  on Larry's PC they are in the master copy, so Git and every Setup and
//  settings file carry them.
//
//  ColorMath.Reverse makes the opposite of a color: hues from red through
//  green are mirrored around yellow (red <-> green, orange <-> yellow-green,
//  amber <-> lime); blues, purples, greys, black and white stay as they are.
//
//  2026-12-18  LDB/Claude - Original
// ============================================================

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SqlCatalog;

/// <summary>One color set (colorsets\&lt;file&gt;.json).</summary>
public sealed class ColorSet
{
    public const string TrafficLightName = "Traffic light (red = production)";
    public const string ReversedName = "Reversed (green = production)";

    /// <summary>The file it was read from (blank for a new set).</summary>
    [JsonIgnore]
    public string File { get; set; } = "";

    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    public Dictionary<string, string> Environments { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Instances { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Databases { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A set made from colors. Environments without a color of their own get the built-in one,
    /// so the set says every environment's color outright.
    /// </summary>
    public static ColorSet From(string name, string description, CatalogColors colors)
    {
        var envs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in CatalogColors.BuiltInEnvironmentColors) envs[kv.Key] = kv.Value;
        foreach (var kv in colors.Environments) envs[kv.Key] = kv.Value;
        return new ColorSet
        {
            Name = name.Trim(),
            Description = description.Trim(),
            Environments = envs,
            Instances = new(colors.Instances, StringComparer.OrdinalIgnoreCase),
            Databases = new(colors.Databases, StringComparer.OrdinalIgnoreCase)
        };
    }

    /// <summary>The colors this set gives (keeping the "also use SqlSleuth's colors" choice as it was).</summary>
    public CatalogColors ToColors(bool useSqlSleuthColors) => new()
    {
        Environments = new(Environments ?? new(), StringComparer.OrdinalIgnoreCase),
        Instances = new(Instances ?? new(), StringComparer.OrdinalIgnoreCase),
        Databases = new(Databases ?? new(), StringComparer.OrdinalIgnoreCase),
        UseSqlSleuthColors = useSqlSleuthColors
    };

    /// <summary>A file name for a set's name: letters, digits, spaces, - and _ only.</summary>
    public static string FileNameFor(string name)
    {
        var chars = name.Trim().Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : ' ').ToArray();
        string s = string.Join(" ", new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return (s.Length == 0 ? "Color set" : s) + ".json";
    }
}

public static class ColorMath
{
    /// <summary>The opposite of "#RRGGBB" (see the file header); anything else comes back unchanged.</summary>
    public static string Reverse(string hex)
    {
        if (!SqlCatalogService.IsHex(hex)) return hex;
        int rgb = int.Parse(hex.Trim().Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        double r = ((rgb >> 16) & 255) / 255.0, g = ((rgb >> 8) & 255) / 255.0, b = (rgb & 255) / 255.0;

        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2, d = max - min;
        if (d < 1e-9) return hex.Trim().ToUpperInvariant();                   // grey, black, white
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0)
                 : max == g ? (b - r) / d + 2
                 : (r - g) / d + 4;
        h *= 60;                                                              // 0..360

        // Red (0) .. green (120), with a little room either side, mirrored around yellow (60).
        double fromRed = h >= 330 ? h - 360 : h;                              // -30 .. 330
        if (fromRed > 150) return hex.Trim().ToUpperInvariant();              // blue, purple, cyan: unchanged
        double nh = 120 - fromRed;
        if (nh < 0) nh += 360;

        return ToHex(nh / 360, s, l);
    }

    /// <summary>Every color reversed (environments, instances, databases).</summary>
    public static ColorSet Reverse(ColorSet set, string name, string description) => new()
    {
        Name = name,
        Description = description,
        Environments = set.Environments.ToDictionary(kv => kv.Key, kv => Reverse(kv.Value), StringComparer.OrdinalIgnoreCase),
        Instances = set.Instances.ToDictionary(kv => kv.Key, kv => Reverse(kv.Value), StringComparer.OrdinalIgnoreCase),
        Databases = set.Databases.ToDictionary(kv => kv.Key, kv => Reverse(kv.Value), StringComparer.OrdinalIgnoreCase)
    };

    private static string ToHex(double h, double s, double l)
    {
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        int R = Channel(p, q, h + 1.0 / 3), G = Channel(p, q, h), B = Channel(p, q, h - 1.0 / 3);
        return $"#{R:X2}{G:X2}{B:X2}";
    }

    private static int Channel(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        double v = t < 1.0 / 6 ? p + (q - p) * 6 * t
                 : t < 0.5 ? q
                 : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6
                 : p;
        return (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
    }
}

public sealed partial class CatalogStore
{
    /// <summary>colorsets\ in the settings folder.</summary>
    public string ColorSetsFolder => Path.Combine(SettingsFolder, "colorsets");

    /// <summary>Every color set, by name. Unreadable files are listed in <paramref name="problems"/>.</summary>
    public List<ColorSet> LoadColorSets(out List<string> problems)
    {
        problems = new List<string>();
        var list = new List<ColorSet>();
        if (!Directory.Exists(ColorSetsFolder)) return list;
        foreach (var file in Directory.GetFiles(ColorSetsFolder, "*.json"))
        {
            try
            {
                var set = JsonSerializer.Deserialize<ColorSet>(System.IO.File.ReadAllText(file), CatalogJson.Options);
                if (set == null) continue;
                set.File = file;
                if (string.IsNullOrWhiteSpace(set.Name)) set.Name = Path.GetFileNameWithoutExtension(file);
                set.Environments = new(set.Environments ?? new(), StringComparer.OrdinalIgnoreCase);
                set.Instances = new(set.Instances ?? new(), StringComparer.OrdinalIgnoreCase);
                set.Databases = new(set.Databases ?? new(), StringComparer.OrdinalIgnoreCase);
                list.Add(set);
            }
            catch (Exception ex) { problems.Add($"{file}: {ex.Message}"); }
        }
        return list.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Saves a set (replacing a set of the same name, whose old file is kept as .bak). Returns the file.</summary>
    public string SaveColorSet(ColorSet set)
    {
        var existing = LoadColorSets(out _).FirstOrDefault(s => s.Name.Equals(set.Name.Trim(), StringComparison.OrdinalIgnoreCase));
        string file = existing?.File is { Length: > 0 } f ? f : Path.Combine(ColorSetsFolder, ColorSet.FileNameFor(set.Name));
        static Dictionary<string, string> Clean(Dictionary<string, string> d) =>
            d.Where(kv => kv.Key.Trim().Length > 0 && SqlCatalogService.IsHex(kv.Value))
             .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
             .ToDictionary(kv => kv.Key.Trim(), kv => kv.Value.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase);
        var clean = new ColorSet
        {
            Name = set.Name.Trim(),
            Description = set.Description.Trim(),
            Environments = Clean(set.Environments),
            Instances = Clean(set.Instances),
            Databases = Clean(set.Databases)
        };
        CatalogJson.Backup(file);
        CatalogJson.WriteAtomically(file, JsonSerializer.Serialize(clean, CatalogJson.WriteOptions));
        return file;
    }

    /// <summary>Copies a set into colors.json (the old colors.json is kept as colors.json.bak).</summary>
    public void ApplyColorSet(ColorSet set)
    {
        bool sleuth = LoadColors().UseSqlSleuthColors;
        CatalogJson.Backup(ColorsFile);
        SaveColors(set.ToColors(sleuth));
    }
}
