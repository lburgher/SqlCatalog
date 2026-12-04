// ============================================================
//  InstancesPage.cs  --  the "SQL Instances" tab
//
//  One row per sqlinstances\<Name>.json. New, Edit, Duplicate, Rename,
//  Delete, Test connection. Rename and Delete look for every file that
//  names the instance (SqlDance's pipelines, tracks, machine files, its
//  slots file; SqlCatalog's apps and colors) and say so first.
//
//  2026-12-04  LDB/Claude - Original
//  2026-12-04  LDB/Claude - Ribbon (Whole list / Selected row); Test ALL and a Test column; Open JSON
// ============================================================

namespace SqlCatalog.App;

internal sealed class InstancesPage : UserControl, IPage
{
    private readonly CatalogStore _store;
    private readonly Action _changed;
    private readonly ListView _list = Ui.List(
        ("Name", 130), ("Friendly name", 160), ("Server (from this machine)", 300), ("Sign-in", 110),
        ("Login", 130), ("Password here", 120), ("Host machine", 120), ("Order", 60), ("Test", 260));
    private const int TestColumn = 8;

    /// <summary>The last test of each instance (by name), shown in the Test column.</summary>
    private readonly Dictionary<string, ConnectionTestResult?> _tests = new(StringComparer.OrdinalIgnoreCase);
    private readonly RibbonGroup _rowGroup;
    private readonly ToolStripButton _testAll;
    private readonly Label _problems = new() { AutoSize = true, ForeColor = Ui.Bad, Dock = DockStyle.Bottom, Padding = new Padding(0, 6, 0, 0) };

    public InstancesPage(CatalogStore store, Action changed)
    {
        _store = store;
        _changed = changed;

        var ribbon = new Ribbon();
        var all = ribbon.Group("Whole list");
        all.Add("New", Glyph.New, (_, _) => New(), tip: "Add a SQL instance");
        all.Add("Open Folder", Glyph.OpenFolder, (_, _) => Ui.OpenFolder(_store.InstancesFolder), tip: "Open the sqlinstances folder");
        _testAll = all.Add("Test ALL", Glyph.TestAll, async (_, _) => await TestAll(), Icons.Green, "Connect to every SQL instance from this machine");
        _rowGroup = ribbon.Group("Selected row");
        _rowGroup.Add("Edit", Glyph.Edit, (_, _) => Edit());
        _rowGroup.Add("Rename", Glyph.Rename, (_, _) => Rename());
        _rowGroup.Add("Duplicate", Glyph.Duplicate, (_, _) => Duplicate());
        _rowGroup.Add("Delete", Glyph.Delete, (_, _) => Delete(), Icons.Red);
        _rowGroup.Add("Test", Glyph.Test, async (_, _) => await TestSelected(), Icons.Green, "Connect to this SQL instance from this machine");
        _rowGroup.Add("Open JSON", Glyph.Json, (_, _) => OpenJson(), tip: "Open its sqlinstances\\<Name>.json file");
        _list.SelectedIndexChanged += (_, _) => _rowGroup.Enabled = _list.SelectedItems.Count > 0;

        WindowLayout.RememberColumns(_list, "Instances");
        _list.DoubleClick += (_, _) => Edit();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { Edit(); e.Handled = true; }
            else if (e.KeyCode == Keys.Delete) { Delete(); e.Handled = true; }
            else if (e.KeyCode == Keys.F2) { Rename(); e.Handled = true; }
        };

        Controls.Add(_list);
        Controls.Add(_problems);
        Controls.Add(Ui.Hint("Every app (SqlDance, CommMgr Dashboard ...) gets its SQL Servers and passwords from here. " +
                             "Double-click a row to edit it. Restore slots are SqlDance's own: edit them in SqlDance (Configure > SQL Instances)."));
        Controls[^1].Dock = DockStyle.Top;
        Controls.Add(ribbon);
    }

    public void Reload()
    {
        string? keep = Ui.SelectedKey(_list);
        var instances = _store.LoadInstances(out var errors);
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var i in instances)
        {
            var item = new ListViewItem(new[]
            {
                i.Name, i.FriendlyName, i.ServerFor(_store.MachineName), AuthText(i.Auth), i.Username,
                PasswordState(i), i.Machine, i.DisplayOrder.ToString(), TestText(i.Name)
            }) { Name = i.Name, UseItemStyleForSubItems = false };
            if (!i.IsReachableFrom(_store.MachineName))
            {
                for (int c = 0; c < TestColumn; c++) item.SubItems[c].ForeColor = Ui.Muted;
                item.ToolTipText = "This machine is not in the instance's Reachable from list.";
            }
            if (_tests.TryGetValue(i.Name, out var t))
                item.SubItems[TestColumn].ForeColor = t == null ? Ui.Muted : t.Ok ? Ui.Good : Ui.Bad;
            _list.Items.Add(item);
        }
        _list.EndUpdate();
        _list.ShowItemToolTips = true;
        Ui.Select(_list, keep);
        if (_list.SelectedItems.Count == 0 && _list.Items.Count > 0) _list.Items[0].Selected = true;

        _rowGroup.Enabled = _list.SelectedItems.Count > 0;
        _problems.Text = errors.Count == 0 ? "" : "Could not read: " + string.Join("; ", errors);
        if (instances.Count == 0 && errors.Count == 0)
            _problems.Text = $"There are no SQL instances yet in {_store.InstancesFolder}. Use New, or install the settings with the 'Update SqlCatalog' steps.";
    }

    internal static string AuthText(SqlAuthMode a) => a switch
    {
        SqlAuthMode.Sql => "SQL login",
        SqlAuthMode.Windows => "Windows",
        SqlAuthMode.EntraInteractive => "Entra (prompt)",
        SqlAuthMode.EntraIntegrated => "Entra (integrated)",
        SqlAuthMode.EntraPassword => "Entra (password)",
        _ => a.ToString()
    };

    private string PasswordState(SqlInstanceDef i)
    {
        if (!i.NeedsPassword) return "(not needed)";
        if (string.IsNullOrWhiteSpace(i.PasswordSecret)) return "NO NAME";
        if (!_store.Secrets.Has(i.PasswordSecret)) return "NOT SET";
        return _store.Secrets.CanRead(i.PasswordSecret) ? "set" : "can't read";
    }

    private SqlInstanceDef? Selected()
    {
        string? name = Ui.SelectedKey(_list);
        if (name == null) { Ui.Info(this, "Select a SQL instance first."); return null; }
        var inst = _store.FindInstance(name);
        if (inst == null) { Ui.Error(this, $"{name} is no longer there."); Reload(); }
        return inst;
    }

    /// <summary>Opens the editor on an instance by name (from the command line).</summary>
    public void EditByName(string name)
    {
        Ui.Select(_list, name);
        if (Ui.SelectedKey(_list)?.Equals(name, StringComparison.OrdinalIgnoreCase) == true) Edit();
    }

    // ---- Actions ----------------------------------------------------------------------

    private void New()
    {
        string? name = TextPrompt.Ask(this, "New SQL instance",
            "Name of the new SQL instance (used by pipelines and apps, e.g. DevTarget). It can be renamed later.",
            check: n => _store.CheckInstanceName(n));
        if (name == null) return;

        var existing = _store.LoadInstances(out _);
        var inst = new SqlInstanceDef
        {
            Name = name,
            Auth = SqlAuthMode.Sql,
            Username = "SQLAdmin",
            PasswordSecret = name + ".Password",
            Encrypt = "Mandatory",
            DisplayOrder = existing.Count == 0 ? 10 : existing.Max(i => i.DisplayOrder) + 10
        };
        if (InstanceDialog.Edit(this, _store, inst, isNew: true))
        {
            Reload();
            Ui.Select(_list, name);
            _changed();
        }
    }

    private void Edit()
    {
        var inst = Selected();
        if (inst == null) return;
        if (InstanceDialog.Edit(this, _store, inst, isNew: false))
        {
            Reload();
            _changed();
        }
    }

    private void Duplicate()
    {
        var inst = Selected();
        if (inst == null) return;
        string? name = TextPrompt.Ask(this, "Duplicate SQL instance",
            $"Name of the copy of {inst.Name}:", inst.Name + "2", n => _store.CheckInstanceName(n));
        if (name == null) return;

        var copy = inst.Clone();
        copy.Name = name;
        if (copy.PasswordSecret.Equals(inst.Name + ".Password", StringComparison.OrdinalIgnoreCase))
        {
            bool same = Ui.Ask(this, $"Should {name} use the same password as {inst.Name} ({inst.PasswordSecret})?\r\n\r\n" +
                                     $"Yes = same password.\r\nNo = its own password, {name}.Password (set it in the next window).");
            if (!same) copy.PasswordSecret = name + ".Password";
        }
        if (InstanceDialog.Edit(this, _store, copy, isNew: true))
        {
            Reload();
            Ui.Select(_list, name);
            _changed();
        }
    }

    private void Rename()
    {
        var inst = Selected();
        if (inst == null) return;
        string old = inst.Name;
        string? name = TextPrompt.Ask(this, "Rename SQL instance",
            $"New name for {old}:", old, n => _store.CheckInstanceName(n, except: old));
        if (name == null || name.Equals(old, StringComparison.Ordinal)) return;

        var refs = _store.References(old);
        bool update = false;
        if (refs.Count > 0)
        {
            var answer = Ui.AskYesNoCancel(this,
                $"These files name {old}:\r\n\r\n" + string.Join("\r\n", refs.Select(r => $"  {r.Where} ({r.Count})")) +
                $"\r\n\r\nChange them to {name} too? (Each gets a .bak copy first.)\r\n\r\n" +
                "Yes = rename and update them (recommended).\r\nNo = rename only; they will no longer find it.\r\nCancel = do nothing.");
            if (answer == DialogResult.Cancel) return;
            update = answer == DialogResult.Yes;
        }

        bool renamePassword = false;
        if (inst.PasswordSecret.Equals(old + ".Password", StringComparison.OrdinalIgnoreCase))
            renamePassword = Ui.Ask(this,
                $"Its password is named {inst.PasswordSecret}. Rename it to {name}.Password as well?\r\n\r\n" +
                "Only this machine's password can be renamed here. On other machines it is renamed when the new " +
                "settings arrive and you set or import the password there. If unsure, choose No: the old name keeps working.");

        try
        {
            var changed = _store.RenameInstance(old, name, update, renamePassword);
            Reload();
            Ui.Select(_list, name);
            _changed();
            TextReport.Show(this, "Renamed", $"{old} is now {name}.\r\n\r\n" + string.Join("\r\n", changed.Select(c => "  " + c)));
        }
        catch (Exception ex)
        {
            Ui.Error(this, "The rename failed: " + ex.Message);
            Reload();
        }
    }

    private void Delete()
    {
        var inst = Selected();
        if (inst == null) return;
        var refs = _store.References(inst.Name);
        string text = $"Delete the SQL instance {inst.DisplayName}?";
        if (refs.Count > 0)
            text += $"\r\n\r\nWARNING -- these files still name it and would stop working:\r\n\r\n" +
                    string.Join("\r\n", refs.Select(r => $"  {r.Where} ({r.Count})"));
        text += $"\r\n\r\nA copy is kept in {Path.Combine(_store.InstancesFolder, "deleted")}. Its password stays on this machine (Passwords tab).";
        if (!Ui.Ask(this, text)) return;
        try
        {
            _store.DeleteInstance(inst.Name);
            Reload();
            _changed();
        }
        catch (Exception ex) { Ui.Error(this, "Delete failed: " + ex.Message); }
    }

    private async Task TestSelected()
    {
        var inst = Selected();
        if (inst == null) return;
        _tests[inst.Name] = await InstanceDialog.TestAsync(this, _store, inst, password: null);
        ShowTest(inst.Name);
    }

    /// <summary>Tests every instance at once from this machine; each result appears in the Test column as it comes in.</summary>
    private async Task TestAll()
    {
        var instances = _store.LoadInstances(out _);
        if (instances.Count == 0) return;
        _testAll.Enabled = false;
        try
        {
            var tasks = new List<Task>();
            foreach (var inst in instances)
            {
                if (!inst.IsReachableFrom(_store.MachineName))
                {
                    _tests[inst.Name] = new ConnectionTestResult(false, $"not tried: {_store.MachineName} is not in its Reachable from list", TimeSpan.Zero);
                    ShowTest(inst.Name);
                    continue;
                }
                _tests[inst.Name] = null;                          // "testing..."
                ShowTest(inst.Name);
                var one = inst;
                tasks.Add(Task.Run(() => InstanceDialog.TestQuietAsync(_store, one, null)).ContinueWith(t =>
                {
                    var r = t.IsCompletedSuccessfully ? t.Result : new ConnectionTestResult(false, t.Exception?.GetBaseException().Message ?? "failed", TimeSpan.Zero);
                    BeginInvoke(() => { _tests[one.Name] = r; ShowTest(one.Name); });
                }));
            }
            await Task.WhenAll(tasks);
        }
        finally { _testAll.Enabled = true; }
    }

    private string TestText(string name)
    {
        if (!_tests.TryGetValue(name, out var t)) return "";
        if (t == null) return "testing...";
        string first = t.Message.Split('\r', '\n')[0];
        return t.Ok ? $"OK  {t.Took.TotalSeconds:0.0} s  {first}" : $"FAILED  {first}";
    }

    private void ShowTest(string name)
    {
        foreach (ListViewItem item in _list.Items)
            if (item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                var cell = item.SubItems[TestColumn];
                cell.Text = TestText(name);
                cell.ForeColor = _tests.TryGetValue(name, out var t) && t != null ? (t.Ok ? Ui.Good : Ui.Bad) : Ui.Muted;
                item.ToolTipText = _tests.TryGetValue(name, out var tt) && tt != null ? tt.Message : item.ToolTipText;
            }
    }

    private void OpenJson()
    {
        string? name = Ui.SelectedKey(_list);
        if (name != null) Ui.OpenFile(this, _store.InstancePath(name));
    }
}
