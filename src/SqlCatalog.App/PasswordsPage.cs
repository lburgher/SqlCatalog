// ============================================================
//  PasswordsPage.cs  --  the "Passwords" tab
//
//  This machine's passwords (%APPDATA%\SqlCatalog\secrets.json): every
//  password a SQL instance names, plus any others stored here. Set,
//  Clear, and Export / Import to carry them to another machine in a
//  passphrase-protected file (Windows encryption can't travel).
//
//  Import also takes files exported from SqlDance (.sdsecrets).
//
//  2026-12-04  LDB/Claude - Original
//  2026-12-04  LDB/Claude - Ribbon (Whole list / Selected row); Open JSON (secrets.json)
// ============================================================

namespace SqlCatalog.App;

internal sealed class PasswordsPage : UserControl, IPage
{
    private readonly CatalogStore _store;
    private readonly Action _changed;
    private readonly ListView _list = Ui.List(
        ("Password name", 200), ("Used by", 280), ("On this machine", 200), ("Who may read it", 150), ("Last set", 150));

    public PasswordsPage(CatalogStore store, Action changed)
    {
        _store = store;
        _changed = changed;

        var buttons = new Ribbon();
        var all = buttons.Group("Whole list");
        all.Add("Import", Glyph.Import, (_, _) => Import(), tip: "Store passwords from a passwords file (exported on another machine)");
        all.Add("Export", Glyph.Export, (_, _) => Export(), tip: "Save passwords to a passphrase-protected file for another machine");
        all.Add("Open Folder", Glyph.OpenFolder, (_, _) => Ui.OpenFolder(Path.GetDirectoryName(_store.SecretsFile)!));
        all.Add("Open JSON", Glyph.Json, (_, _) => Ui.OpenFile(this, _store.SecretsFile),
                tip: "Open secrets.json (the values in it are encrypted)");
        var row = buttons.Group("Selected row");
        row.Add("Set", Glyph.Set, (_, _) => SetSelected(), tip: "Set this password on this machine");
        row.Add("Clear", Glyph.Clear, (_, _) => ClearSelected(), Icons.Red, "Remove this password from this machine");
        row.Enabled = false;
        _list.SelectedIndexChanged += (_, _) => row.Enabled = _list.SelectedItems.Count > 0;

        WindowLayout.RememberColumns(_list, "Passwords");
        _list.DoubleClick += (_, _) => SetSelected();

        var hint = Ui.Hint("Passwords are kept on each machine, encrypted by Windows for this Windows user, and never go into Git or update packages. " +
                           "To give another machine the same passwords: Export here, copy the file across, Import there (with the passphrase).");
        hint.Dock = DockStyle.Top;
        Controls.Add(_list);
        Controls.Add(hint);
        Controls.Add(buttons);
    }

    public void Reload()
    {
        string? keep = Ui.SelectedKey(_list);
        _store.Secrets.Reload();
        var instances = _store.LoadInstances(out _);
        var usedBy = instances.Where(i => i.NeedsPassword && i.PasswordSecret.Trim().Length > 0)
            .GroupBy(i => i.PasswordSecret.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(i => i.Name).ToList(), StringComparer.OrdinalIgnoreCase);
        var names = usedBy.Keys.Concat(_store.Secrets.Names).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var name in names)
        {
            var e = _store.Secrets.Entry(name);
            string state = e == null ? "NOT SET" : _store.Secrets.CanRead(name) ? "set" : "can't read (other user?)";
            var item = new ListViewItem(new[]
            {
                name,
                usedBy.TryGetValue(name, out var u) ? string.Join(", ", u) : "(no SQL instance)",
                state,
                e == null ? "" : e.Scope == SecretScope.LocalMachine ? "every user" : "only me",
                e == null ? "" : e.UpdatedUtc == default ? "" : e.UpdatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            }) { Name = name };
            if (e == null && usedBy.ContainsKey(name)) item.ForeColor = Ui.Bad;
            else if (!usedBy.ContainsKey(name)) item.ForeColor = Ui.Muted;
            _list.Items.Add(item);
        }
        _list.EndUpdate();
        Ui.Select(_list, keep);
    }

    private string? SelectedName()
    {
        string? n = Ui.SelectedKey(_list);
        if (n == null) Ui.Info(this, "Select a password first.");
        return n;
    }

    private void SetSelected()
    {
        string? name = SelectedName();
        if (name == null) return;
        var r = PasswordDialog.Ask(this, "Set password", name, _store.Secrets.Entry(name)?.Scope ?? SecretScope.CurrentUser);
        if (r == null) return;
        try
        {
            _store.Secrets.Set(name, r.Value.Password, r.Value.Scope);
            Reload();
            _changed();
        }
        catch (Exception ex) { Ui.Error(this, "Could not store the password: " + ex.Message); }
    }

    private void ClearSelected()
    {
        string? name = SelectedName();
        if (name == null || !_store.Secrets.Has(name)) return;
        if (!Ui.Ask(this, $"Clear the password {name} on this machine?\r\n\r\nApps on this machine can then no longer sign in with it until it is set again.")) return;
        _store.Secrets.Remove(name);
        Reload();
        _changed();
    }

    // ---- Export / Import ------------------------------------------------------------

    private void Export()
    {
        var readable = _store.Secrets.Names.Where(n => _store.Secrets.CanRead(n)).ToList();
        if (readable.Count == 0) { Ui.Info(this, "There are no passwords on this machine to export."); return; }

        var chosen = ChooseDialog.Ask(this, "Export passwords", "Which passwords should go in the file?",
            readable.Select(n => (n, n, true)).ToList());
        if (chosen == null || chosen.Count == 0) return;

        string? pass = PassphraseDialog.Ask(this, twice: true,
            "The file is locked with this passphrase. You need it again on the other machine. " +
            $"At least {SecretBundle.MinPassphraseLength} characters. Don't keep it in the same place as the file.");
        if (pass == null) return;

        using var save = new SaveFileDialog
        {
            Title = "Save the passwords file",
            Filter = $"SqlCatalog passwords (*{SecretBundle.Extension})|*{SecretBundle.Extension}",
            FileName = $"SqlCatalog-passwords-{_store.MachineName}-{DateTime.Now:yyyyMMdd}{SecretBundle.Extension}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
        };
        if (save.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var secrets = chosen.Select(n => new BundledSecret
            {
                Name = n,
                Value = _store.Secrets.Get(n),
                Scope = _store.Secrets.Entry(n)?.Scope ?? SecretScope.CurrentUser
            }).ToList();
            File.WriteAllBytes(save.FileName, SecretBundle.Write(secrets, pass));
            Ui.Info(this, $"{secrets.Count} password(s) saved to\r\n{save.FileName}\r\n\r\n" +
                          "Copy the file to the other machine and use Import there. Delete the file once it has been imported.");
        }
        catch (Exception ex) { Ui.Error(this, "Export failed: " + ex.Message); }
    }

    private void Import()
    {
        using var open = new OpenFileDialog
        {
            Title = "Open a passwords file",
            Filter = $"Passwords files (*{SecretBundle.Extension};*{SecretBundle.SqlDanceExtension})|*{SecretBundle.Extension};*{SecretBundle.SqlDanceExtension}|All files (*.*)|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
        };
        if (open.ShowDialog(this) != DialogResult.OK) return;

        if (ImportFile(this, _store, open.FileName))
        {
            Reload();
            _changed();
        }
    }

    /// <summary>
    /// Asks for the file's passphrase (again after a wrong one), lets the user pick which passwords to store,
    /// and stores them. True when any were stored. Also used by "SqlCatalog.exe --import-passwords" (Setup).
    /// </summary>
    internal static bool ImportFile(IWin32Window? owner, CatalogStore store, string file)
    {
        SecretBundleContent content;
        while (true)
        {
            string? pass = PassphraseDialog.Ask(owner!, twice: false, $"Passphrase for {Path.GetFileName(file)}:");
            if (pass == null) return false;
            try
            {
                content = SecretBundle.Read(File.ReadAllBytes(file), pass);
                break;
            }
            catch (Exception ex)
            {
                Ui.Error(owner, "Could not open the file: " + ex.Message + "\r\n\r\nCheck the passphrase and try again.");
            }
        }

        var used = store.LoadInstances(out _).Select(i => i.PasswordSecret.Trim()).Where(n => n.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var choices = content.Secrets.Where(s => s.Name.Trim().Length > 0 && s.Value.Length > 0).Select(s =>
        {
            string note = used.Contains(s.Name) ? "" : "   (no SQL instance uses it -- probably SqlDance's own)";
            if (store.Secrets.Has(s.Name)) note += "   (replaces the one here)";
            return (s.Name, s.Name + note, used.Contains(s.Name));
        }).ToList();
        if (choices.Count == 0) { Ui.Info(owner, "The file holds no passwords."); return false; }

        var chosen = ChooseDialog.Ask(owner!, "Import passwords",
            $"From {content.Machine} ({content.User}), exported {content.ExportedLocal:yyyy-MM-dd HH:mm}. Which ones should be stored here?",
            choices);
        if (chosen == null || chosen.Count == 0) return false;

        try
        {
            foreach (var s in content.Secrets.Where(s => chosen.Contains(s.Name, StringComparer.OrdinalIgnoreCase)))
                store.Secrets.Set(s.Name, s.Value, s.Scope);
            Ui.Info(owner, $"{chosen.Count} password(s) stored on this machine.\r\n\r\nYou can delete {Path.GetFileName(file)} now.");
            return true;
        }
        catch (Exception ex)
        {
            Ui.Error(owner, "Import failed: " + ex.Message);
            return false;
        }
    }
}

/// <summary>Tick the items to use. Returns the chosen keys, or null when cancelled.</summary>
internal sealed class ChooseDialog : Form
{
    private readonly CheckedListBox _box = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    private readonly List<string> _keys = new();

    private ChooseDialog(string title, string text, List<(string Key, string Label, bool Checked)> items)
    {
        Ui.Dialog(this, title, 640, 420);
        foreach (var (key, label, on) in items)
        {
            _keys.Add(key);
            _box.Items.Add(label, on);
        }
        var top = new Label { Text = text, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8), MaximumSize = new Size(620, 0) };
        var all = Ui.Button("All", (_, _) => { for (int i = 0; i < _box.Items.Count; i++) _box.SetItemChecked(i, true); });
        var none = Ui.Button("None", (_, _) => { for (int i = 0; i < _box.Items.Count; i++) _box.SetItemChecked(i, false); });
        var bottom = Ui.OkCancel(this);
        bottom.Controls.Add(none);
        bottom.Controls.Add(all);
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 8, 0) };
        middle.Controls.Add(_box);
        Controls.Add(middle);
        Controls.Add(top);
        Controls.Add(bottom);
    }

    public static List<string>? Ask(IWin32Window owner, string title, string text, List<(string Key, string Label, bool Checked)> items)
    {
        using var f = new ChooseDialog(title, text, items);
        if (f.ShowDialog(owner) != DialogResult.OK) return null;
        return f._box.CheckedIndices.Cast<int>().Select(i => f._keys[i]).ToList();
    }
}
