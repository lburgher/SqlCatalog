// ============================================================
//  SettingsTransferDialogs.cs  --  File > Export All Settings / Import Settings
//
//  Export: every setting of every app, ticked by app and item. Select All,
//  Select Recommended (leaves out what belongs to this machine: window
//  layout, drive letters, personal machines) and Select None. With any
//  passwords ticked, the file is locked with a passphrase.
//
//  Import: opens a .sqlsettings file and lists everything in it with how
//  it compares with this machine: New, Same, or Differs. New ones are
//  ticked; ones that differ are not (ticking them replaces this machine's
//  setting -- a copy is kept first). When this machine has no colors yet
//  and the file has color sets, it asks which colors to start with.
//
//  The logic is in SqlCatalog's SettingsTransfer.cs; these are the windows.
//
//  2026-12-18  LDB/Claude - Original
// ============================================================

using System.Security.Cryptography;

namespace SqlCatalog.App;

/// <summary>A tree of apps and their items, with tick boxes; ticking an app ticks its items.</summary>
internal sealed class CheckTree : TreeView
{
    private bool _busy;

    public CheckTree()
    {
        CheckBoxes = true;
        Dock = DockStyle.Fill;
        HideSelection = false;
        ShowNodeToolTips = true;
        AfterCheck += (_, e) =>
        {
            if (_busy || e.Action == TreeViewAction.Unknown) return;
            _busy = true;
            try
            {
                SetChildren(e.Node!, e.Node!.Checked);
                if (e.Node.Parent is { } parent) SyncParent(parent);
            }
            finally { _busy = false; }
        };
    }

    private static void SetChildren(TreeNode node, bool on)
    {
        foreach (TreeNode child in node.Nodes)
        {
            child.Checked = on;
            SetChildren(child, on);
        }
    }

    private static void SyncParent(TreeNode parent)
    {
        parent.Checked = parent.Nodes.Cast<TreeNode>().Any(n => n.Checked);
        if (parent.Parent is { } up) SyncParent(up);
    }

    /// <summary>Ticks exactly the leaves <paramref name="want"/> says yes to (and their apps).</summary>
    public void Select(Func<TreeNode, bool> want)
    {
        _busy = true;
        try
        {
            foreach (TreeNode app in Nodes)
            {
                foreach (TreeNode leaf in Leaves(app)) leaf.Checked = want(leaf);
                foreach (TreeNode child in app.Nodes) if (child.Nodes.Count > 0) child.Checked = child.Nodes.Cast<TreeNode>().Any(n => n.Checked);
                app.Checked = app.Nodes.Cast<TreeNode>().Any(n => n.Checked);
            }
        }
        finally { _busy = false; }
    }

    public IEnumerable<TreeNode> AllLeaves() => Nodes.Cast<TreeNode>().SelectMany(Leaves);

    private static IEnumerable<TreeNode> Leaves(TreeNode node) =>
        node.Nodes.Count == 0 ? new[] { node } : node.Nodes.Cast<TreeNode>().SelectMany(Leaves);
}

internal static class SelectButtons
{
    /// <summary>Select All / Select Recommended / Select None, left of OK and Cancel.</summary>
    public static void AddTo(FlowLayoutPanel bottom, CheckTree tree, Func<TreeNode, bool> all, Func<TreeNode, bool> recommended, Action changed)
    {
        bottom.Controls.Add(Ui.Button("Select None", (_, _) => { tree.Select(_ => false); changed(); }));
        bottom.Controls.Add(Ui.Button("Select Recommended", (_, _) => { tree.Select(recommended); changed(); }));
        bottom.Controls.Add(Ui.Button("Select All", (_, _) => { tree.Select(all); changed(); }));
    }
}

// ============================================================
//  Export
// ============================================================

internal sealed class ExportSettingsDialog : Form
{
    private readonly CatalogStore _store;
    private readonly SettingsPlaces _places;
    private readonly List<SettingsItem> _items;
    private readonly CheckTree _tree = new();
    private readonly Label _summary = new() { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };

    private ExportSettingsDialog(CatalogStore store)
    {
        _store = store;
        _places = new SettingsPlaces(store);
        _items = SettingsCatalog.Discover(_places);

        Ui.Dialog(this, "Export All Settings", 820, 640);
        foreach (var app in SettingsCatalog.Apps)
        {
            var mine = _items.Where(i => i.App == app).ToList();
            if (mine.Count == 0) continue;
            var appNode = _tree.Nodes.Add(app);
            foreach (var item in mine)
            {
                string files = item.Kind == SettingsItemKind.Files && item.Files.Count > 1 ? $"  ({item.Files.Count} files)" : "";
                string note = item.Note.Length > 0 ? $"  -- {item.Note}" : "";
                var node = appNode.Nodes.Add(item.Label + files + note);
                node.Tag = item;
                node.ToolTipText = string.Join("\r\n", item.Files.Take(30).Select(f => _places.PathOf(f.Location, f.Path))) +
                                   (item.Files.Count > 30 ? $"\r\n... and {item.Files.Count - 30} more" : "");
                if (!item.Recommended) node.ForeColor = Ui.Muted;
            }
            appNode.Expand();
        }
        _tree.Select(Recommended);
        _tree.AfterCheck += (_, _) => UpdateSummary();

        var top = Ui.Hint("Tick what goes into the settings file. Select Recommended leaves out what belongs to this machine " +
                          "(grey: window layout, drive letters, personal machines). With passwords ticked, the file is locked with a passphrase.");
        top.Dock = DockStyle.Top;
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        middle.Controls.Add(_tree);
        middle.Controls.Add(_summary);
        var bottom = Ui.OkCancel(this, "Export...", onOk: Export);
        SelectButtons.AddTo(bottom, _tree, _ => true, Recommended, UpdateSummary);
        Controls.Add(middle);
        Controls.Add(top);
        Controls.Add(bottom);
        UpdateSummary();
    }

    private static bool Recommended(TreeNode n) => n.Tag is SettingsItem { Recommended: true };

    private List<SettingsItem> Chosen() =>
        _tree.AllLeaves().Where(n => n.Checked && n.Tag is SettingsItem).Select(n => (SettingsItem)n.Tag!).ToList();

    private void UpdateSummary()
    {
        var chosen = Chosen();
        _summary.Text = $"{chosen.Count} of {_items.Count} item(s) ticked, {chosen.Sum(i => i.Files.Count)} file(s)" +
                        (chosen.Any(i => i.Secret) ? ".  Passwords included: the file will be locked with a passphrase." : ".  No passwords.");
    }

    private bool Export()
    {
        var chosen = Chosen();
        if (chosen.Count == 0) { Ui.Info(this, "Nothing is ticked."); return false; }

        string? pass = null;
        if (chosen.Any(i => i.Secret))
        {
            pass = PassphraseDialog.Ask(this, twice: true,
                "The file holds passwords, so it is locked with a passphrase. Tell it to whoever imports the file " +
                "by phone or text, not in the same e-mail as the file.");
            if (pass == null) return false;
        }

        using var save = new SaveFileDialog
        {
            Title = "Save the settings file",
            Filter = $"Settings files (*{SettingsBundle.Extension})|*{SettingsBundle.Extension}",
            FileName = $"SqlTools-Settings-{Environment.MachineName}-{DateTime.Now:yyyy-MM-dd}{SettingsBundle.Extension}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
        };
        if (save.ShowDialog(this) != DialogResult.OK) return false;

        try
        {
            Cursor = Cursors.WaitCursor;
            File.WriteAllBytes(save.FileName, SettingsBundle.Export(chosen, _places, pass));
        }
        catch (Exception ex) { Ui.Error(this, "Export failed: " + ex.Message); return false; }
        finally { Cursor = Cursors.Default; }

        Ui.Info(this, $"Saved {chosen.Count} item(s) to:\r\n{save.FileName}\r\n\r\n" +
                      "On the other machine: SqlCatalog > File > Import Settings (or give the file to SQL Tools Setup)." +
                      (pass != null ? "\r\n\r\nIt holds passwords: keep it safe, and delete it once it has been imported." : ""));
        return true;
    }

    public static void Show(IWin32Window owner, CatalogStore store)
    {
        using var f = new ExportSettingsDialog(store);
        f.ShowDialog(owner);
    }
}

// ============================================================
//  Import
// ============================================================

internal sealed class ImportSettingsDialog : Form
{
    private readonly SettingsBundle _bundle;
    private readonly SettingsPlaces _places;
    private readonly List<ImportCandidate> _candidates;
    private readonly CheckTree _tree = new();
    private readonly Label _summary = new() { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    private readonly List<ColorSet> _sets;
    private readonly List<RadioButton> _setChoices = new();
    private RadioButton? _fileColors;

    /// <summary>What was imported (null when nothing was).</summary>
    public ImportReport? Report { get; private set; }

    private ImportSettingsDialog(SettingsBundle bundle, CatalogStore store, string fileName)
    {
        _bundle = bundle;
        _places = new SettingsPlaces(store);
        _candidates = SettingsImport.Compare(bundle, _places);

        var m = bundle.Manifest;
        Ui.Dialog(this, "Import Settings - " + Path.GetFileName(fileName), 880, 700);

        foreach (var app in SettingsCatalog.Apps.Concat(_candidates.Select(c => c.Item.App)).Distinct())
        {
            var mine = _candidates.Where(c => c.Item.App == app).ToList();
            if (mine.Count == 0) continue;
            var appNode = _tree.Nodes.Add(app);
            foreach (var group in mine.GroupBy(c => c.Item.Id))
            {
                var item = group.First().Item;
                var list = group.ToList();
                TreeNode parent = appNode;
                if (list.Count > 1 || item.Kind != SettingsItemKind.Section)
                {
                    parent = appNode.Nodes.Add(item.Label + (item.Note.Length > 0 ? $"  -- {item.Note}" : ""));
                    if (!item.Recommended) parent.ForeColor = Ui.Muted;
                }
                foreach (var c in list)
                {
                    string label = c.Item.Kind == SettingsItemKind.Section ? item.Label + (item.Note.Length > 0 ? $"  -- {item.Note}" : "") : c.Label;
                    var node = parent.Nodes.Add($"[{StatusText(c.Status)}]  {label}");
                    node.Tag = c;
                    node.ToolTipText = c.TargetPath;
                    node.ForeColor = c.Status switch
                    {
                        ImportStatus.Differs => Ui.Warn,
                        ImportStatus.Same => Ui.Muted,
                        _ => item.Recommended ? SystemColors.WindowText : Ui.Muted
                    };
                }
                if (parent != appNode && list.All(c => c.Status == ImportStatus.Same)) parent.Collapse(); else parent.Expand();
            }
            appNode.Expand();
        }
        _tree.Select(DefaultChoice);
        _tree.AfterCheck += (_, _) => UpdateSummary();

        var top = Ui.Hint($"From {m.Machine} ({m.User}), exported {m.ExportedLocal:yyyy-MM-dd HH:mm}. " +
                          "New = not on this machine yet (ticked).  Differs = this machine has its own (not ticked: ticking replaces it; a copy is kept).  " +
                          "Same = nothing to do.  Grey items belong to the machine they came from.");
        top.Dock = DockStyle.Top;

        // First time on this machine (no colors yet) and the file has color sets: which colors to start with?
        _sets = bundle.ColorSets();
        bool firstColors = !File.Exists(_places.PathOf(SettingsLocation.SqlCatalog, "colors.json"));
        Control? colorPanel = null;
        if (firstColors && _sets.Count > 0)
        {
            var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(10, 6, 10, 0) };
            flow.Controls.Add(new Label { Text = "This machine has no colors yet. Which colors should it start with? (They can be changed on the Colors tab later.)", AutoSize = true, Font = Ui.Bold });
            foreach (var set in _sets)
            {
                var rb = new RadioButton { Text = set.Name + (set.Description.Length > 0 ? " -- " + set.Description : ""), AutoSize = true, MaximumSize = new Size(820, 0), Tag = set };
                _setChoices.Add(rb);
                flow.Controls.Add(rb);
            }
            if (_candidates.Any(c => c.Item.Id == "sqlcatalog/colors"))
            {
                _fileColors = new RadioButton { Text = $"The colors in this file, exactly as on {m.Machine}", AutoSize = true };
                flow.Controls.Add(_fileColors);
            }
            (_setChoices.FirstOrDefault(r => ((ColorSet)r.Tag!).Name == ColorSet.TrafficLightName) ?? _setChoices[0]).Checked = true;
            colorPanel = flow;
        }

        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        middle.Controls.Add(_tree);
        middle.Controls.Add(_summary);
        var bottom = Ui.OkCancel(this, "Import", onOk: Import);
        SelectButtons.AddTo(bottom, _tree,
            all: n => n.Tag is ImportCandidate { Status: not ImportStatus.Same },
            recommended: DefaultChoice, UpdateSummary);
        Controls.Add(middle);
        if (colorPanel != null) Controls.Add(colorPanel);
        Controls.Add(top);
        Controls.Add(bottom);
        UpdateSummary();
    }

    private static string StatusText(ImportStatus s) => s switch
    {
        ImportStatus.New => "New",
        ImportStatus.Same => "Same",
        _ => "Differs"
    };

    /// <summary>Recommended and new on this machine.</summary>
    private static bool DefaultChoice(TreeNode n) => n.Tag is ImportCandidate { Status: ImportStatus.New, Item.Recommended: true };

    private List<ImportCandidate> Chosen() =>
        _tree.AllLeaves().Where(n => n.Checked && n.Tag is ImportCandidate).Select(n => (ImportCandidate)n.Tag!).ToList();

    private void UpdateSummary()
    {
        var chosen = Chosen();
        int replace = chosen.Count(c => c.Status == ImportStatus.Differs);
        _summary.Text = $"{chosen.Count} ticked: {chosen.Count(c => c.Status == ImportStatus.New)} new, {replace} replacing this machine's own" +
                        $"   ({_candidates.Count(c => c.Status == ImportStatus.Differs)} differ, {_candidates.Count(c => c.Status == ImportStatus.Same)} already the same).";
        _summary.ForeColor = replace > 0 ? Ui.Warn : SystemColors.ControlText;
    }

    private bool Import()
    {
        var chosen = Chosen();
        ColorSet? startSet = _setChoices.FirstOrDefault(r => r.Checked)?.Tag as ColorSet;
        if (chosen.Count == 0 && startSet == null) { Ui.Info(this, "Nothing is ticked."); return false; }

        var replacing = chosen.Where(c => c.Status == ImportStatus.Differs).ToList();
        if (replacing.Count > 0)
        {
            string list = string.Join("\r\n", replacing.Take(15).Select(c => $"  {c.Item.App}: {c.Label}")) +
                          (replacing.Count > 15 ? $"\r\n  ... and {replacing.Count - 15} more" : "");
            if (!Ui.Ask(this, $"These {replacing.Count} setting(s) on this machine will be replaced by the ones in the file:\r\n\r\n{list}\r\n\r\n" +
                              "A copy of each file is kept first (SqlCatalog's folder, import-backups). Replace them?"))
                return false;
        }

        try
        {
            Cursor = Cursors.WaitCursor;
            Report = SettingsImport.Apply(_bundle, _places, chosen, startSet);
        }
        catch (Exception ex) { Ui.Error(this, "Import failed: " + ex.Message); return false; }
        finally { Cursor = Cursors.Default; }

        var lines = new List<string> { $"Imported {Report.Done.Count} setting(s).", "" };
        lines.AddRange(Report.Done.Select(d => "  " + d));
        if (Report.Problems.Count > 0) { lines.Add(""); lines.Add("PROBLEMS:"); lines.AddRange(Report.Problems.Select(p => "  " + p)); }
        if (Report.BackupFolder.Length > 0) { lines.Add(""); lines.Add("Copies of the replaced files: " + Report.BackupFolder); }
        lines.Add("");
        lines.Add("Apps that are open now see the new settings after they are restarted.");
        TextReport.Show(this, "Import Settings - done", string.Join("\r\n", lines));
        return true;
    }

    /// <summary>
    /// Asks for a file (unless given), its passphrase when it holds passwords, then shows the import list.
    /// True when anything was imported.
    /// </summary>
    public static bool Run(IWin32Window? owner, CatalogStore store, string? file = null)
    {
        if (file == null)
        {
            using var open = new OpenFileDialog
            {
                Title = "Open a settings file",
                Filter = $"Settings files (*{SettingsBundle.Extension})|*{SettingsBundle.Extension}|All files (*.*)|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            };
            if (open.ShowDialog(owner) != DialogResult.OK) return false;
            file = open.FileName;
        }

        byte[] data;
        try { data = File.ReadAllBytes(file); }
        catch (Exception ex) { Ui.Error(owner, "Could not read the file: " + ex.Message); return false; }

        SettingsBundle bundle;
        if (SettingsBundle.IsLocked(data))
        {
            while (true)
            {
                string? pass = PassphraseDialog.Ask(owner!, twice: false, $"{Path.GetFileName(file)} holds passwords. Its passphrase:");
                if (pass == null) return false;
                try { bundle = SettingsBundle.Open(data, pass); break; }
                catch (CryptographicException ex) { Ui.Error(owner, ex.Message + "\r\n\r\nCheck the passphrase and try again."); }
                catch (Exception ex) { Ui.Error(owner, "Could not open the file: " + ex.Message); return false; }
            }
        }
        else
        {
            try { bundle = SettingsBundle.Open(data, null); }
            catch (Exception ex) { Ui.Error(owner, "Could not open the file: " + ex.Message); return false; }
        }

        using var f = new ImportSettingsDialog(bundle, store, file);
        return f.ShowDialog(owner) == DialogResult.OK && f.Report != null;
    }
}
