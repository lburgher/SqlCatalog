// ============================================================
//  AppsPage.cs  --  the "Apps" tab
//
//  One row per apps\<App>.json: which databases that app may show.
//  An app with no file may show every database. New, Edit, Rename,
//  Delete, and "See its databases" (what the app would list right now).
//
//  Also AppDialog (edit one app) and DatabasesPreview.
//
//  2026-12-04  LDB/Claude - Original
//  2026-12-04  LDB/Claude - Ribbon (Whole list / Selected row); Open JSON; drop-downs in the
//                            app window (name, databases listed by hand)
// ============================================================

namespace SqlCatalog.App;

internal sealed class AppsPage : UserControl, IPage
{
    private readonly CatalogStore _store;
    private readonly ListView _list = Ui.List(
        ("App", 170), ("Description", 330), ("Allowed", 180), ("Not allowed", 120), ("Opens with", 120),
        ("Previous copies", 120), ("Listed by hand", 110));
    private readonly Label _problems = new() { AutoSize = true, ForeColor = Ui.Bad, Dock = DockStyle.Bottom };

    public AppsPage(CatalogStore store)
    {
        _store = store;
        var buttons = new Ribbon();
        var all = buttons.Group("Whole list");
        all.Add("New", Glyph.New, (_, _) => New(), tip: "Add an app's access list");
        all.Add("Open Folder", Glyph.OpenFolder, (_, _) => Ui.OpenFolder(_store.AppsFolder));
        var row = buttons.Group("Selected row");
        row.Add("Edit", Glyph.Edit, (_, _) => Edit());
        row.Add("Rename", Glyph.Rename, (_, _) => Rename());
        row.Add("Delete", Glyph.Delete, (_, _) => Delete(), Icons.Red);
        row.Add("See Databases", Glyph.View, async (_, _) => await Preview(), tip: "The databases this app would list right now");
        row.Add("Open JSON", Glyph.Json, (_, _) => { if (Ui.SelectedKey(_list) is { } n) Ui.OpenFile(this, _store.AppPath(n)); },
                tip: "Open its apps\\<App>.json file");
        row.Enabled = false;
        _list.SelectedIndexChanged += (_, _) => row.Enabled = _list.SelectedItems.Count > 0;
        WindowLayout.RememberColumns(_list, "Apps");
        _list.DoubleClick += (_, _) => Edit();

        var hint = Ui.Hint("Each app that uses SqlCatalog (e.g. CommMgrDashboard) can be limited to some databases. " +
                           "Patterns are Track.Environment, * matches anything: ADS.*  ADS.Live  *.Dev. An app with no file here may show every database.");
        hint.Dock = DockStyle.Top;
        Controls.Add(_list);
        Controls.Add(_problems);
        Controls.Add(hint);
        Controls.Add(buttons);
    }

    public void Reload()
    {
        string? keep = Ui.SelectedKey(_list);
        var apps = _store.LoadApps(out var errors);
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var a in apps)
            _list.Items.Add(new ListViewItem(new[]
            {
                a.App, a.Description,
                a.Allow.Count == 0 ? "(everything)" : string.Join("  ", a.Allow),
                string.Join("  ", a.Deny),
                a.Default,
                a.IncludePrevious ? "yes" : "no",
                a.Extra.Count == 0 ? "" : a.Extra.Count.ToString()
            }) { Name = a.App });
        _list.EndUpdate();
        Ui.Select(_list, keep);
        _problems.Text = errors.Count == 0 ? "" : "Could not read: " + string.Join("; ", errors);
    }

    private AppAccess? Selected()
    {
        string? name = Ui.SelectedKey(_list);
        if (name == null) { Ui.Info(this, "Select an app first."); return null; }
        return _store.FindApp(name);
    }

    /// <summary>Larry's apps, offered when adding one (those that have no access list yet).</summary>
    internal static readonly string[] KnownApps = { "SqlDance", "SqlSleuth", "SqlSurgeon", "CommMgrDashboard", "SsmsStartup" };

    private void New()
    {
        var have = _store.LoadApps(out _).Select(a => a.App).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string? name = TextPrompt.Ask(this, "New app",
            "The app's name, exactly as the app asks SqlCatalog for it (pick one, or type a new one):",
            check: n => _store.CheckAppName(n), suggestions: KnownApps.Where(a => !have.Contains(a)));
        if (name == null) return;
        var app = new AppAccess { App = name, IncludePrevious = true };
        if (AppDialog.Edit(this, _store, app)) { Reload(); Ui.Select(_list, name); }
    }

    private void Edit()
    {
        var app = Selected();
        if (app != null && AppDialog.Edit(this, _store, app)) Reload();
    }

    private void Rename()
    {
        var app = Selected();
        if (app == null) return;
        string? name = TextPrompt.Ask(this, "Rename app",
            $"New name for {app.App}. The app itself must then ask SqlCatalog for the new name (it is set in the app's own code or settings).",
            app.App, n => _store.CheckAppName(n, except: app.App));
        if (name == null || name == app.App) return;
        try { _store.RenameApp(app.App, name); Reload(); Ui.Select(_list, name); }
        catch (Exception ex) { Ui.Error(this, "Rename failed: " + ex.Message); }
    }

    private void Delete()
    {
        var app = Selected();
        if (app == null) return;
        if (!Ui.Ask(this, $"Delete the access list of {app.App}?\r\n\r\nWith no list, {app.App} may show EVERY database. " +
                          $"A copy is kept in {Path.Combine(_store.AppsFolder, "deleted")}.")) return;
        _store.DeleteApp(app.App);
        Reload();
    }

    private async Task Preview()
    {
        var app = Selected();
        if (app != null) await DatabasesPreview.ShowAsync(this, _store, app);
    }
}

internal sealed class AppDialog : Form
{
    private readonly CatalogStore _store;
    private readonly AppAccess _app;

    private readonly TextBox _name = new() { Width = 300, ReadOnly = true };
    private readonly TextBox _description = new() { Width = 560 };
    private readonly PatternList _allow;
    private readonly PatternList _deny;
    private readonly ComboBox _default = new() { Width = 300, DropDownStyle = ComboBoxStyle.DropDown };
    private readonly CheckBox _previous = new() { Text = "Also list the previous copies found on the servers (Prev1, Prev2 ...)", AutoSize = true };
    private readonly DataGridView _extra = new();

    private AppDialog(CatalogStore store, AppAccess app)
    {
        _store = store;
        _app = app;
        Ui.Dialog(this, $"App - {app.App}", 820, 760);

        var tracks = store.LoadSqlDanceTracks();
        var envs = store.LoadSqlDanceEnvironments();
        var instances = store.LoadInstances(out _);

        // Suggestions: TRACK.*, TRACK.ENV for each track's environments, *.ENV
        var suggestions = new List<string> { "*.*" };
        foreach (var t in tracks)
        {
            suggestions.Add($"{t.Name}.*");
            suggestions.AddRange(t.Environments.Where(e => e.Environment.Trim().Length > 0).Select(e => $"{t.Name}.{e.Environment.Trim()}"));
        }
        suggestions.AddRange(envs.Select(e => $"*.{e.Name}"));
        suggestions = suggestions.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        _allow = new PatternList(suggestions, app.Allow);
        _deny = new PatternList(suggestions, app.Deny);

        _name.Text = app.App;
        _description.Text = app.Description;
        _default.Items.Add("");
        foreach (var t in tracks)
            foreach (var e in t.Environments.Where(e => e.Environment.Trim().Length > 0))
                _default.Items.Add($"{t.Name}.{e.Environment.Trim()}");
        _default.Text = app.Default;
        _previous.Checked = app.IncludePrevious;

        SetupExtra(tracks, envs, instances);

        var form = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(12, 8, 12, 0) };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string label, Control c, string? hint = null)
        {
            form.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            if (hint == null) { form.Controls.Add(c); return; }
            var stack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            stack.Controls.Add(c);
            stack.Controls.Add(Ui.Hint(hint));
            form.Controls.Add(stack);
        }

        Row("App", _name);
        Row("Description", _description);
        Row("Allowed", _allow, "Track.Environment patterns it may show; * matches anything. Empty = everything.");
        Row("Not allowed", _deny, "Never shown, even when Allowed matches.");
        Row("Opens with", _default, "What the app opens when nothing has been chosen yet (Track.Environment).");
        Row("", _previous);
        Row("Listed by hand", _extra, "Databases that no naming rule describes (e.g. a one-off copy). Track and Environment give the label and color.");

        var preview = Ui.Button("See its databases...", async (_, _) => await DatabasesPreview.ShowAsync(this, _store, Collect()));
        var bottom = Ui.OkCancel(this, onOk: Save);
        bottom.Controls.Add(preview);
        Controls.Add(form);
        Controls.Add(bottom);
    }

    private void SetupExtra(List<TrackDef> tracks, List<EnvironmentDef> envs, List<SqlInstanceDef> instances)
    {
        Ui.StyleGrid(_extra);
        _extra.Width = 600;
        _extra.Height = 180;
        _extra.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _extra.RowHeadersWidth = 28;
        _extra.BackgroundColor = SystemColors.Window;
        _extra.DataError += (_, e) => e.ThrowException = false;

        DataGridViewComboBoxColumn Combo(string header, IEnumerable<string> values, IEnumerable<string> existing, int weight)
        {
            var col = new DataGridViewComboBoxColumn { HeaderText = header, FillWeight = weight, FlatStyle = FlatStyle.Flat };
            col.Items.AddRange(values.Concat(existing).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
            return col;
        }

        _extra.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Label", FillWeight = 30 });
        _extra.Columns.Add(Combo("Track", tracks.Select(t => t.Name), _app.Extra.Select(x => x.Track.Trim()), 14));
        _extra.Columns.Add(Combo("Environment", envs.Select(e => e.Name), _app.Extra.Select(x => x.Environment.Trim()), 16));
        _extra.Columns.Add(Combo("SQL instance", instances.Select(i => i.Name), _app.Extra.Select(x => x.SqlInstance.Trim()), 18));
        var databases = tracks.SelectMany(t => t.Environments.Select(e => e.Database.Trim()))
            .Concat(tracks.Select(t => t.Base.Trim())).Where(d => d.Length > 0).OrderBy(d => d, StringComparer.OrdinalIgnoreCase);
        _extra.Columns.Add(Combo("Database", databases, _app.Extra.Select(x => x.Database.Trim()), 22));
        Ui.EditableCombos(_extra, 1, 2, 3, 4);              // pick from the list, or type another (e.g. a dated copy)
        foreach (var x in _app.Extra)
            _extra.Rows.Add(x.Label, x.Track.Trim(), x.Environment.Trim(), x.SqlInstance.Trim(), x.Database.Trim());
    }

    private AppAccess Collect() => new()
    {
        App = _app.App,
        Description = _description.Text.Trim(),
        Allow = _allow.Patterns,
        Deny = _deny.Patterns,
        Default = _default.Text.Trim(),
        IncludePrevious = _previous.Checked,
        Extra = _extra.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow).Select(r => new ExtraDatabase
        {
            Label = Cell(r, 0), Track = Cell(r, 1), Environment = Cell(r, 2), SqlInstance = Cell(r, 3), Database = Cell(r, 4)
        }).Where(x => x.SqlInstance.Length > 0 || x.Database.Length > 0).ToList()
    };

    private static string Cell(DataGridViewRow r, int i) => Convert.ToString(r.Cells[i].Value)?.Trim() ?? "";

    private bool Save()
    {
        var a = Collect();
        var half = a.Extra.FirstOrDefault(x => x.SqlInstance.Length == 0 || x.Database.Length == 0);
        if (half != null) { Ui.Error(this, "Each database listed by hand needs a SQL instance and a Database."); return false; }
        try { _store.SaveApp(a); return true; }
        catch (Exception ex) { Ui.Error(this, "Saving failed: " + ex.Message); return false; }
    }

    public static bool Edit(IWin32Window owner, CatalogStore store, AppAccess app)
    {
        using var f = new AppDialog(store, app);
        return f.ShowDialog(owner) == DialogResult.OK;
    }
}

/// <summary>A small list of patterns with a box (with suggestions) to add one and a Remove button.</summary>
internal sealed class PatternList : FlowLayoutPanel
{
    private readonly ListBox _list = new() { Width = 300, Height = 90, IntegralHeight = false };
    private readonly ComboBox _add = new() { Width = 200, DropDownStyle = ComboBoxStyle.DropDown };

    public PatternList(IEnumerable<string> suggestions, IEnumerable<string> patterns)
    {
        FlowDirection = FlowDirection.LeftToRight;
        AutoSize = true;
        WrapContents = false;
        Margin = Padding.Empty;
        foreach (var p in patterns) _list.Items.Add(p);
        _add.Items.AddRange(suggestions.Cast<object>().ToArray());

        var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        side.Controls.Add(_add);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        row.Controls.Add(Ui.Button("Add", (_, _) => Add()));
        row.Controls.Add(Ui.Button("Remove", (_, _) => { if (_list.SelectedIndex >= 0) _list.Items.RemoveAt(_list.SelectedIndex); }));
        side.Controls.Add(row);
        Controls.Add(_list);
        Controls.Add(side);
        _add.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Add(); e.SuppressKeyPress = true; } };
    }

    private void Add()
    {
        string p = _add.Text.Trim();
        if (p.Length == 0) return;
        if (!p.Contains('.')) { Ui.Error(this, "A pattern is Track.Environment, e.g. ADS.Live, ADS.* or *.Dev."); return; }
        if (!_list.Items.Cast<string>().Contains(p, StringComparer.OrdinalIgnoreCase)) _list.Items.Add(p);
        _add.Text = "";
    }

    public List<string> Patterns => _list.Items.Cast<string>().ToList();
}

/// <summary>Shows the databases an app would list now (asks the servers for previous copies).</summary>
internal static class DatabasesPreview
{
    public static async Task ShowAsync(IWin32Window owner, CatalogStore store, AppAccess app)
    {
        var service = new SqlCatalogService(store.Options);
        var cursor = Cursor.Current;
        Cursor.Current = Cursors.WaitCursor;
        List<CatalogDatabase> list;
        try { list = await service.GetDatabasesAsync(app, findPrevious: true); }
        catch (Exception ex) { Ui.Error(owner, "Could not list the databases: " + ex.Message); return; }
        finally { Cursor.Current = cursor; }

        using var f = new Form();
        Ui.Dialog(f, $"{app.App} - its databases", 900, 520, layoutKey: "DatabasesPreview");
        var lv = Ui.List(("Label", 330), ("Key (Instance/Database)", 300), ("Color", 90), ("Protected", 80), ("Password here", 110));
        WindowLayout.RememberColumns(lv, "DatabasesPreview");
        lv.DrawSubItem += (_, e) =>              // after Ui.List's own handler: the Color column gets a swatch
        {
            if (e.ColumnIndex == 2 && Ui.ParseHex(e.SubItem?.Text) is { } c)
            {
                e.DrawDefault = false;
                e.DrawBackground();
                using var b = new SolidBrush(c);
                e.Graphics.FillRectangle(b, e.Bounds.X + 3, e.Bounds.Y + 3, 22, e.Bounds.Height - 6);
                TextRenderer.DrawText(e.Graphics, e.SubItem!.Text, lv.Font, new Point(e.Bounds.X + 28, e.Bounds.Y + 2), lv.ForeColor);
            }
        };
        foreach (var d in list)
            lv.Items.Add(new ListViewItem(new[]
            {
                d.Label, d.Key, d.Color, d.Protected ? "yes" : "", service.HasSecretFor(d.Instance) ? "yes" : "NO"
            }));
        var top = new Label
        {
            Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8),
            Text = $"{list.Count} database(s). Previous copies are found by asking each server, so a server that can't be reached shows only its active database." +
                   (service.Snapshot.Problems.Count > 0 ? "\r\nProblems: " + string.Join("; ", service.Snapshot.Problems) : "")
        };
        f.Controls.Add(lv);
        f.Controls.Add(top);
        f.ShowDialog(owner);
    }
}
