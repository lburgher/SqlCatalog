// ============================================================
//  WindowLayout.cs
//
//  Remembers where each window was and how big, and the widths of
//  the list columns, for this Windows user on this computer:
//  %APPDATA%\SqlCatalog\ui.json (never in the settings master copy).
//
//    WindowLayout.Remember(form, "Main")          position and size
//    WindowLayout.RememberColumns(list, "Apps")   column widths
//
//  A window saved on a screen that is no longer there opens where it
//  normally would. Only resizable windows are remembered.
//
//  2026-12-04  LDB/Claude - Original
// ============================================================

using System.Text.Json;

namespace SqlCatalog.App;

internal static class WindowLayout
{
    private sealed class Bounds
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool Maximized { get; set; }
    }

    private sealed class State
    {
        public Dictionary<string, Bounds> Windows { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<int>> Columns { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly string File = Path.Combine(CatalogOptions.UserFolder, "ui.json");
    private static State? _state;

    private static State Data
    {
        get
        {
            if (_state != null) return _state;
            try
            {
                var s = System.IO.File.Exists(File)
                    ? JsonSerializer.Deserialize<State>(System.IO.File.ReadAllText(File)) : null;
                _state = new State
                {
                    Windows = new(s?.Windows ?? new(), StringComparer.OrdinalIgnoreCase),
                    Columns = new(s?.Columns ?? new(), StringComparer.OrdinalIgnoreCase)
                };
            }
            catch { _state = new State(); }        // unreadable: start fresh
            return _state;
        }
    }

    /// <summary>Writes ui.json (called when a remembered window closes).</summary>
    public static void Save()
    {
        if (_state == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllText(File, JsonSerializer.Serialize(_state, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* not important enough to bother anyone */ }
    }

    /// <summary>Puts the window back where it was last time, and remembers it when it closes.</summary>
    public static void Remember(Form form, string key)
    {
        form.Load += (_, _) =>
        {
            if (form.FormBorderStyle != FormBorderStyle.Sizable) return;      // fixed-size dialogs: leave as designed
            if (!Data.Windows.TryGetValue(key, out var b) || b.Width < 200 || b.Height < 150) return;
            var rect = new Rectangle(b.X, b.Y, b.Width, b.Height);
            // Only if most of its title bar is on a screen that is there now
            var title = new Rectangle(rect.X + 40, rect.Y + 5, Math.Max(40, rect.Width - 80), 20);
            if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(title))) return;
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = rect;
            if (b.Maximized) form.WindowState = FormWindowState.Maximized;
        };
        form.FormClosing += (_, _) =>
        {
            if (form.FormBorderStyle != FormBorderStyle.Sizable) return;
            var r = form.WindowState == FormWindowState.Normal ? form.Bounds : form.RestoreBounds;
            Data.Windows[key] = new Bounds
            {
                X = r.X, Y = r.Y, Width = r.Width, Height = r.Height,
                Maximized = form.WindowState == FormWindowState.Maximized
            };
            Save();
        };
    }

    /// <summary>Gives the list its column widths from last time, and remembers changes.</summary>
    public static void RememberColumns(ListView list, string key)
    {
        if (Data.Columns.TryGetValue(key, out var widths) && widths.Count == list.Columns.Count)
            for (int i = 0; i < widths.Count; i++)
                if (widths[i] >= 20) list.Columns[i].Width = widths[i];

        list.ColumnWidthChanged += (_, _) =>
            Data.Columns[key] = list.Columns.Cast<ColumnHeader>().Select(c => c.Width).ToList();
        // Saved to the file when the window holding the list closes (Remember), or when the app ends
        list.HandleDestroyed += (_, _) => Save();
    }
}
