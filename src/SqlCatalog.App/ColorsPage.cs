// ============================================================
//  ColorsPage.cs  --  the "Colors" tab (colors.json)
//
//  Three grids: environments, SQL instances, single databases. A color
//  is #RRGGBB; type it or press Pick. Clear (or the Delete key on the
//  color) = no color of its own (the next rule decides: SqlSleuth's
//  color, the environment's, a built-in). "Import from SqlSleuth" copies
//  the colors chosen in SqlSleuth into the grids. Changes are kept until
//  Save; leaving the tab with unsaved changes asks.
//
//  2026-12-04  LDB/Claude - Original
//  2026-12-04  LDB/Claude - Clear button / Delete key; Import from SqlSleuth; bold headings
//  2026-12-04  LDB/Claude - Ribbon with Save / Undo, the same two buttons at the bottom right;
//                            Import from SqlSleuth moved to the File menu
//  2026-12-18  LDB/Claude - Color sets: Apply a set, Save as a set, Reverse red/green (ColorSets.cs)
// ============================================================

namespace SqlCatalog.App;

internal sealed class ColorsPage : UserControl, IPage
{
    private readonly CatalogStore _store;
    private readonly CheckBox _sleuth = new() { Text = "Also use the server and database colors chosen in SqlSleuth", AutoSize = true };
    private readonly DataGridView _envs;
    private readonly DataGridView _instances;
    private readonly DataGridView _databases;
    private readonly ToolStripButton _save;
    private readonly Button _saveBottom;
    private bool _dirty;
    private bool _loading;

    public ColorsPage(CatalogStore store)
    {
        _store = store;
        _envs = Grid("Environment", fixedNames: true);
        _instances = Grid("SQL instance", fixedNames: true);
        _databases = Grid("Instance/Database (e.g. DevTarget/IATSE720_Dev)", fixedNames: false);

        var buttons = new Ribbon();
        var g = buttons.Group("Changes");
        _save = g.Add("Save", Glyph.Save, (_, _) => Save(), tip: "Save colors.json");
        g.Add("Undo", Glyph.Undo, (_, _) => Undo(), tip: "Throw away the changes not saved yet");
        var sets = buttons.Group("Color sets");
        sets.Add("Apply Set", Glyph.ColorSet, (_, _) => ApplySet(), tip: "Put a ready-made color set into the grids (Save to keep it)");
        sets.Add("Save as Set", Glyph.Save, (_, _) => SaveAsSet(), tip: "Save the colors in the grids as a color set (changes the set for future setups)");
        sets.Add("Reverse", Glyph.Reverse, (_, _) => ReverseColors(), tip: "Swap red and green (and orange / yellow-green) in the grids; blues and purples stay");

        // The same two at the bottom right, and the SqlSleuth box at the bottom left
        _saveBottom = Ui.Button("Save", (_, _) => Save(), 100);
        var undoBottom = Ui.Button("Undo", (_, _) => Undo(), 100);
        var right = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Right, WrapContents = false };
        right.Controls.Add(undoBottom);
        right.Controls.Add(_saveBottom);
        _sleuth.Margin = new Padding(0, 8, 0, 0);
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(0, 6, 0, 0) };
        bottom.Controls.Add(_sleuth);
        bottom.Controls.Add(right);
        _sleuth.Location = new Point(0, 12);
        _sleuth.CheckedChanged += (_, _) => MarkDirty();

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2 };
        for (int i = 0; i < 3; i++) layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, i == 2 ? 40 : 30));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(Title("Environments"), 0, 0);
        layout.Controls.Add(Title("SQL instances"), 1, 0);
        layout.Controls.Add(Title("Single databases (add a row at the bottom)"), 2, 0);
        layout.Controls.Add(_envs, 0, 1);
        layout.Controls.Add(_instances, 1, 1);
        layout.Controls.Add(_databases, 2, 1);

        var hint = Ui.Hint("A database's color is the first of: its own color here, SqlSleuth's color for it, its environment's color here, a built-in color. " +
                           "A SQL instance's color: its own color here, then SqlSleuth's server color. " +
                           "Clear (or select the color and press Delete) = no color of its own. A single database row: select it and press Delete to remove it.");
        hint.Dock = DockStyle.Top;
        Controls.Add(layout);
        Controls.Add(bottom);
        Controls.Add(hint);
        Controls.Add(buttons);
    }

    private void Undo()
    {
        _dirty = false;
        Reload();
    }

    private static Label Title(string text) => new() { Text = text, Font = Ui.Bold, AutoSize = true, Padding = new Padding(0, 4, 0, 4) };

    private DataGridView Grid(string nameHeader, bool fixedNames)
    {
        var g = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = !fixedNames,
            AllowUserToDeleteRows = !fixedNames,
            RowHeadersWidth = 28,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = SystemColors.Window,
            SelectionMode = DataGridViewSelectionMode.CellSelect,
            Margin = new Padding(0, 0, 10, 0)
        };
        Ui.StyleGrid(g);
        g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = nameHeader, FillWeight = 50, ReadOnly = fixedNames });
        g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Color", FillWeight = 24 });
        g.Columns.Add(new DataGridViewButtonColumn { HeaderText = "", Text = "Pick", UseColumnTextForButtonValue = true, FillWeight = 13 });
        g.Columns.Add(new DataGridViewButtonColumn { HeaderText = "", Text = "Clear", UseColumnTextForButtonValue = true, FillWeight = 13 });

        g.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 1 || e.CellStyle == null) return;
            if (Ui.ParseHex(Convert.ToString(e.Value)) is { } c)
            {
                e.CellStyle.BackColor = c;
                e.CellStyle.ForeColor = c.GetBrightness() < 0.55f ? Color.White : Color.Black;
                e.CellStyle.SelectionBackColor = c;
                e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
            }
            else if (Convert.ToString(e.Value)?.Trim().Length > 0)
            {
                e.CellStyle.ForeColor = Ui.Bad;          // not #RRGGBB
            }
        };
        g.CellContentClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 2) return;
            if (e.ColumnIndex == 3)                              // Clear: no color of its own
            {
                if (g.Rows[e.RowIndex].IsNewRow) return;
                g.Rows[e.RowIndex].Cells[1].Value = "";
                MarkDirty();
                return;
            }
            if (g.Rows[e.RowIndex].IsNewRow) { Ui.Info(this, "Type the Instance/Database first, then pick its color."); return; }
            using var dlg = new ColorDialog { FullOpen = true, AnyColor = true };
            if (Ui.ParseHex(Convert.ToString(g.Rows[e.RowIndex].Cells[1].Value)) is { } now) dlg.Color = now;
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            g.Rows[e.RowIndex].Cells[1].Value = Ui.ToHex(dlg.Color);
            MarkDirty();
        };
        g.CellValueChanged += (_, _) => MarkDirty();
        g.KeyDown += (_, e) =>
        {
            // Delete on a color clears it (on a single database's name, the grid deletes the row as usual)
            if (e.KeyCode is not (Keys.Delete or Keys.Back) || g.IsCurrentCellInEditMode || g.CurrentCell == null) return;
            if (g.CurrentCell.ColumnIndex != 1 || g.CurrentRow is not { IsNewRow: false } row) return;
            row.Cells[1].Value = "";
            MarkDirty();
            e.Handled = true;
        };
        g.UserDeletedRow += (_, _) => MarkDirty();
        return g;
    }

    private void MarkDirty()
    {
        if (_loading) return;
        _dirty = true;
        _save.Text = "Save *";
        _saveBottom.Text = "Save *";
    }

    public void Reload()
    {
        if (_dirty) return;                  // keep unsaved edits when coming back to the tab
        _loading = true;
        try
        {
            ShowColors(_store.LoadColors());
        }
        finally
        {
            _loading = false;
            _dirty = false;
            _save.Text = "Save";
            _saveBottom.Text = "Save";
        }
    }

    /// <summary>Fills the grids with these colors (marks nothing as changed).</summary>
    private void ShowColors(CatalogColors colors)
    {
        bool was = _loading;
        _loading = true;
        try
        {
            _sleuth.Checked = colors.UseSqlSleuthColors;

            var envNames = _store.LoadSqlDanceEnvironments().Select(e => e.Name)
                .Concat(CatalogColors.BuiltInEnvironmentColors.Keys).Concat(colors.Environments.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Fill(_envs, envNames, colors.Environments);

            var instNames = _store.LoadInstances(out _).Select(i => i.Name).Concat(colors.Instances.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Fill(_instances, instNames, colors.Instances);

            Fill(_databases, colors.Databases.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(), colors.Databases);
        }
        finally { _loading = was; }
    }

    // ---- Color sets ----------------------------------------------------------------------

    /// <summary>Apply Set: a set's colors go into the grids, as a change to Save (or Undo).</summary>
    private void ApplySet()
    {
        var sets = _store.LoadColorSets(out var problems);
        if (sets.Count == 0)
        {
            Ui.Info(this, $"There are no color sets yet ({_store.ColorSetsFolder}).\r\n\r\nUse Save as Set to make one from the colors here." +
                          (problems.Count > 0 ? "\r\n\r\nUnreadable:\r\n" + string.Join("\r\n", problems) : ""));
            return;
        }
        var set = ColorSetChooser.Ask(this, "Apply a color set", "Which colors should the grids get? They replace the colors shown now; Save keeps them, Undo goes back.", sets);
        if (set == null) return;
        ShowColors(set.ToColors(_sleuth.Checked));
        MarkDirty();
    }

    /// <summary>Save as Set: the colors in the grids become a color set (new, or replacing one).</summary>
    private void SaveAsSet()
    {
        if (ReadGrids(out var colors) is { } problem) { Ui.Error(this, problem); return; }
        var existing = _store.LoadColorSets(out _);
        string? name = TextPrompt.Ask(this, "Save as a color set",
            "Name of the color set. Pick an existing name to replace that set (its old file is kept as .bak).",
            existing.FirstOrDefault()?.Name ?? ColorSet.TrafficLightName,
            check: n => n.Trim().Length == 0 ? "Type a name." : null,
            suggestions: existing.Select(s => s.Name).Concat(new[] { ColorSet.TrafficLightName, ColorSet.ReversedName })
                                 .Distinct(StringComparer.OrdinalIgnoreCase));
        if (name == null) return;
        var old = existing.FirstOrDefault(s => s.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (old != null && !Ui.Ask(this, $"Replace the color set \"{old.Name}\" with the colors shown here?")) return;
        try
        {
            string file = _store.SaveColorSet(ColorSet.From(name, old?.Description ?? "", colors));
            Ui.Info(this, $"Saved the color set \"{name.Trim()}\":\r\n{file}\r\n\r\n" +
                          "Future setups and settings files carry it. Your own colors were not changed (Save does that).");
        }
        catch (Exception ex) { Ui.Error(this, "Saving the color set failed: " + ex.Message); }
    }

    /// <summary>Reverse: red and green swap places in the grids (see ColorMath.Reverse), as a change to Save or Undo.</summary>
    private void ReverseColors()
    {
        if (ReadGrids(out var colors) is { } problem) { Ui.Error(this, problem); return; }
        var reversed = ColorMath.Reverse(ColorSet.From("", "", colors), "", "");
        ShowColors(reversed.ToColors(_sleuth.Checked));
        MarkDirty();
    }

    /// <summary>The colors in the grids, or a problem to show (a color that isn't #RRGGBB, a database without Instance/).</summary>
    private string? ReadGrids(out CatalogColors colors)
    {
        _envs.EndEdit(); _instances.EndEdit(); _databases.EndEdit();
        colors = new CatalogColors
        {
            UseSqlSleuthColors = _sleuth.Checked,
            Environments = Read(_envs, out var b1),
            Instances = Read(_instances, out var b2),
            Databases = Read(_databases, out var b3)
        };
        var bad = b1.Concat(b2).Concat(b3).ToList();
        if (bad.Count > 0)
            return "These are not colors like #2E7D32:\r\n\r\n" + string.Join("\r\n", bad);
        var noSlash = colors.Databases.Keys.Where(k => !k.Contains('/')).ToList();
        if (noSlash.Count > 0)
            return "Single databases are written Instance/Database, e.g. DevTarget/IATSE720_Dev:\r\n\r\n" + string.Join("\r\n", noSlash);
        return null;
    }

    private static void Fill(DataGridView g, List<string> names, Dictionary<string, string> colors)
    {
        g.Rows.Clear();
        foreach (var n in names)
            g.Rows.Add(n, colors.TryGetValue(n, out var c) ? c : "");
    }

    // ---- Import from SqlSleuth ------------------------------------------------------

    /// <summary>File > Import Colors from SqlSleuth.</summary>
    internal void ImportFromSqlSleuth()
    {
        string file = _store.Options.ResolveSqlSleuthFile();
        if (!File.Exists(file))
        {
            using var open = new OpenFileDialog
            {
                Title = "Where is SqlSleuth's settings.json?",
                Filter = "SqlSleuth settings (settings.json)|settings.json|JSON files (*.json)|*.json",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            };
            if (open.ShowDialog(this) != DialogResult.OK) return;
            file = open.FileName;
        }

        SleuthImportResult found;
        try { found = SqlSleuthImport.Read(file, _store.LoadInstances(out _)); }
        catch (Exception ex) { Ui.Error(this, "Could not read SqlSleuth's colors: " + ex.Message); return; }

        _instances.EndEdit(); _databases.EndEdit();
        var now = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (g, isDb) in new[] { (_instances, false), (_databases, true) })
            foreach (DataGridViewRow r in g.Rows)
                if (!r.IsNewRow && Convert.ToString(r.Cells[0].Value)?.Trim() is { Length: > 0 } k)
                    now[(isDb ? "D|" : "I|") + k] = Convert.ToString(r.Cells[1].Value)?.Trim() ?? "";

        var offered = found.Colors.Where(c =>
            !(now.TryGetValue((c.IsDatabase ? "D|" : "I|") + c.Key, out var cur) && cur.Equals(c.Color, StringComparison.OrdinalIgnoreCase))).ToList();
        string unmatched = found.Unmatched.Count == 0 ? "" :
            "\r\n\r\nThese SqlSleuth servers match no SQL instance here (by address), so their colors are left out:\r\n  " +
            string.Join("\r\n  ", found.Unmatched);
        if (offered.Count == 0)
        {
            Ui.Info(this, (found.Colors.Count == 0 ? "SqlSleuth has no colors for these SQL instances." : "The colors here already match SqlSleuth's.") + unmatched);
            return;
        }

        var choices = offered.Select(c =>
        {
            now.TryGetValue((c.IsDatabase ? "D|" : "I|") + c.Key, out var cur);
            string label = $"{(c.IsDatabase ? "Database" : "SQL instance")}  {c.Key}   {c.Color}" +
                           (string.IsNullOrEmpty(cur) ? "" : $"   (replaces {cur})") + $"   [SqlSleuth: {c.SleuthServer}]";
            return ((c.IsDatabase ? "D|" : "I|") + c.Key, label, true);
        }).ToList();
        var chosen = ChooseDialog.Ask(this, "Import colors from SqlSleuth",
            $"Colors found in {file}. Tick the ones to copy here (then press Save to keep them).{unmatched}", choices);
        if (chosen == null || chosen.Count == 0) return;

        var pick = chosen.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var c in offered.Where(c => pick.Contains((c.IsDatabase ? "D|" : "I|") + c.Key)))
            SetColor(c.IsDatabase ? _databases : _instances, c.Key, c.Color);
        MarkDirty();
        Ui.Info(this, $"{chosen.Count} color(s) copied from SqlSleuth. Press Save to keep them (Undo changes to drop them).");
    }

    /// <summary>Sets the color on the row named <paramref name="key"/>, adding the row if there is none.</summary>
    private static void SetColor(DataGridView g, string key, string color)
    {
        foreach (DataGridViewRow r in g.Rows)
            if (!r.IsNewRow && string.Equals(Convert.ToString(r.Cells[0].Value)?.Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                r.Cells[1].Value = color;
                return;
            }
        g.Rows.Add(key, color);
    }

    private static Dictionary<string, string> Read(DataGridView g, out List<string> bad)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bad = new List<string>();
        foreach (DataGridViewRow r in g.Rows)
        {
            if (r.IsNewRow) continue;
            string name = Convert.ToString(r.Cells[0].Value)?.Trim() ?? "";
            string color = Convert.ToString(r.Cells[1].Value)?.Trim() ?? "";
            if (name.Length == 0 || color.Length == 0) continue;
            if (!SqlCatalogService.IsHex(color)) { bad.Add($"{name}: {color}"); continue; }
            d[name] = color.ToUpperInvariant();
        }
        return d;
    }

    private bool Save()
    {
        if (ReadGrids(out var colors) is { } problem)
        {
            Ui.Error(this, problem);
            return false;
        }
        try
        {
            CatalogJson.Backup(_store.ColorsFile);
            _store.SaveColors(colors);
            _dirty = false;
            Reload();
            return true;
        }
        catch (Exception ex) { Ui.Error(this, "Saving failed: " + ex.Message); return false; }
    }

    /// <summary>Before leaving the tab or closing: offer to save unsaved changes. False = stay.</summary>
    public bool ConfirmLeave()
    {
        if (!_dirty) return true;
        var answer = Ui.AskYesNoCancel(this, "Save the color changes?\r\n\r\nYes = save.  No = throw them away.  Cancel = stay here.");
        if (answer == DialogResult.Cancel) return false;
        if (answer == DialogResult.Yes) return Save();
        _dirty = false;
        Reload();
        return true;
    }
}

/// <summary>Pick one color set from a list (with each set's description). Null when cancelled.</summary>
internal sealed class ColorSetChooser : Form
{
    private readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Label _about = new() { Dock = DockStyle.Bottom, AutoSize = false, Height = 60, Padding = new Padding(0, 6, 0, 0) };

    private ColorSetChooser(string title, string text, IReadOnlyList<ColorSet> sets)
    {
        Ui.Dialog(this, title, 560, 360);
        foreach (var s in sets) _list.Items.Add(s.Name);
        _list.SelectedIndexChanged += (_, _) =>
            _about.Text = _list.SelectedIndex >= 0 ? sets[_list.SelectedIndex].Description : "";
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        _list.DoubleClick += (_, _) => { if (_list.SelectedIndex >= 0) { DialogResult = DialogResult.OK; Close(); } };
        var top = new Label { Text = text, Dock = DockStyle.Top, AutoSize = true, MaximumSize = new Size(530, 0), Padding = new Padding(0, 0, 0, 8) };
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 0) };
        middle.Controls.Add(_list);
        middle.Controls.Add(_about);
        middle.Controls.Add(top);
        Controls.Add(middle);
        Controls.Add(Ui.OkCancel(this, onOk: () => _list.SelectedIndex >= 0));
    }

    public static ColorSet? Ask(IWin32Window owner, string title, string text, IReadOnlyList<ColorSet> sets)
    {
        using var f = new ColorSetChooser(title, text, sets);
        return f.ShowDialog(owner) == DialogResult.OK && f._list.SelectedIndex >= 0 ? sets[f._list.SelectedIndex] : null;
    }
}
