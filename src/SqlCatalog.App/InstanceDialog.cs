// ============================================================
//  InstanceDialog.cs  --  edit one SQL instance
//
//  Everything about connecting to it: server address (and the machines
//  that reach it by another address), host machine, which machines can
//  reach it, sign-in, password on this machine, encryption, timeouts.
//  A new password is only stored when OK is pressed; Test connection
//  uses what is on screen, so it can be tried before saving.
//
//  2026-12-04  LDB/Claude - Original
// ============================================================

namespace SqlCatalog.App;

internal sealed class InstanceDialog : Form
{
    private readonly CatalogStore _store;
    private readonly SqlInstanceDef _inst;
    private readonly bool _isNew;

    private readonly TextBox _name = new() { Width = 260 };
    private readonly TextBox _friendly = new() { Width = 260 };
    private readonly NumericUpDown _order = new() { Width = 90, Minimum = -100000, Maximum = 100000, Increment = 10 };
    private readonly TextBox _server = new() { Width = 460 };
    private readonly DataGridView _overrides = new();
    private readonly ComboBox _host = new() { Width = 260, DropDownStyle = ComboBoxStyle.DropDown };
    private readonly CheckedListBox _reachable = new() { Width = 460, Height = 90, CheckOnClick = true, IntegralHeight = false };
    private readonly TextBox _database = new() { Width = 260 };
    private readonly ComboBox _auth = new() { Width = 260, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _user = new() { Width = 260 };
    private readonly TextBox _secretName = new() { Width = 260 };
    private readonly Label _pwState = new() { AutoSize = true, Padding = new Padding(0, 6, 8, 0) };
    private readonly ComboBox _encrypt = new() { Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _trust = new() { Text = "Trust the server certificate", AutoSize = true };
    private readonly NumericUpDown _connectTimeout = new() { Width = 90, Minimum = 1, Maximum = 600 };
    private readonly NumericUpDown _commandTimeout = new() { Width = 90, Minimum = 0, Maximum = 86400 };
    private readonly TextBox _notes = new() { Width = 460, Height = 60, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical };

    private string? _newPassword;          // set by "Set password...", stored on OK
    private SecretScope _newScope = SecretScope.CurrentUser;
    private bool _clearPassword;           // "Clear" pressed, applied on OK

    private static readonly SqlAuthMode[] AuthModes =
        { SqlAuthMode.Sql, SqlAuthMode.Windows, SqlAuthMode.EntraInteractive, SqlAuthMode.EntraIntegrated, SqlAuthMode.EntraPassword };

    private InstanceDialog(CatalogStore store, SqlInstanceDef inst, bool isNew)
    {
        _store = store;
        _inst = inst.Clone();
        _isNew = isNew;
        Ui.Dialog(this, isNew ? $"New SQL instance - {inst.Name}" : $"SQL instance - {inst.DisplayName}", 760, 820);

        var machines = store.LoadSqlDanceMachines();

        // ---- Values -------------------------------------------------------------
        _name.Text = _inst.Name;
        _name.ReadOnly = true;              // set when created; use Rename to change it
        _friendly.Text = _inst.FriendlyName;
        _order.Value = Math.Clamp(_inst.DisplayOrder, (int)_order.Minimum, (int)_order.Maximum);
        _server.Text = _inst.Server;

        _host.Items.Add("(none -- Azure SQL Database)");
        foreach (var m in machines) _host.Items.Add(m.MachineName);
        if (_inst.Machine.Trim().Length > 0 && !machines.Any(m => m.MachineName.Equals(_inst.Machine.Trim(), StringComparison.OrdinalIgnoreCase)))
            _host.Items.Add(_inst.Machine.Trim());
        _host.Text = _inst.Machine.Trim().Length == 0 ? (string)_host.Items[0]! : _inst.Machine.Trim();

        var reachNames = machines.Select(m => m.MachineName).ToList();
        foreach (var r in _inst.ReachableFrom)
            if (!reachNames.Contains(r.Trim(), StringComparer.OrdinalIgnoreCase)) reachNames.Add(r.Trim());
        foreach (var n in reachNames)
            _reachable.Items.Add(n, _inst.ReachableFrom.Any(r => r.Trim().Equals(n, StringComparison.OrdinalIgnoreCase)));

        _database.Text = _inst.Database;
        foreach (var a in AuthModes) _auth.Items.Add(InstancesPage.AuthText(a));
        _auth.SelectedIndex = Math.Max(0, Array.IndexOf(AuthModes, _inst.Auth));
        _user.Text = _inst.Username;
        _secretName.Text = _inst.PasswordSecret;
        _encrypt.Items.AddRange(new object[] { "Optional", "Mandatory", "Strict" });
        _encrypt.SelectedItem = _encrypt.Items.Cast<string>().FirstOrDefault(x => x.Equals(_inst.Encrypt?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Optional";
        _trust.Checked = _inst.TrustServerCertificate;
        _connectTimeout.Value = Math.Clamp(_inst.ConnectTimeoutSeconds <= 0 ? 30 : _inst.ConnectTimeoutSeconds, 1, 600);
        _commandTimeout.Value = Math.Clamp(_inst.CommandTimeoutSeconds, 0, 86400);
        _notes.Text = _inst.Notes;

        SetupOverrides(machines);

        // ---- Layout -------------------------------------------------------------
        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            AutoScroll = true,
            Padding = new Padding(12, 8, 12, 0)
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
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
        void Section(string title)
        {
            var l = new Label { Text = title, Font = Ui.Bold, AutoSize = true, Padding = new Padding(0, 12, 0, 2) };
            form.Controls.Add(l);
            form.SetColumnSpan(l, 2);
        }

        Section("Name");
        Row("Name", _name, isNew ? "Set when it was created. Use Rename on the list to change it." : "Use Rename on the list to change it.");
        Row("Friendly name", _friendly, "A readable label shown beside the name, e.g. ADS DEV.");
        Row("Order in lists", _order);

        Section("Where it is");
        Row("Server", _server, "As SSMS takes it, as most machines reach it: VM-NAME, host\\INSTANCE,1433, xyz.database.windows.net,1433");
        var ovPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        ovPanel.Controls.Add(_overrides);
        ovPanel.Controls.Add(Ui.Hint("Only for machines that reach it by another address (localhost on its own host, a vnet address ...). Leave empty otherwise."));
        Row("Server per machine", ovPanel);
        Row("Host machine", _host, "The machine this SQL Server runs on. (none) for Azure SQL Database.");
        Row("Reachable from", _reachable, "Tick the only machines that can connect (e.g. those on its vnet). None ticked = every machine.");
        Row("Default database", _database, "master, or for an Azure SQL Database the database itself.");

        Section("Sign-in");
        Row("Sign-in", _auth);
        Row("Login", _user);
        Row("Password name", _secretName, "The name the password is kept under, e.g. DevTarget.Password. Instances can share one.");
        var pwRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        pwRow.Controls.Add(_pwState);
        pwRow.Controls.Add(Ui.Button("Set password...", (_, _) => SetPassword()));
        pwRow.Controls.Add(Ui.Button("Clear", (_, _) => ClearPassword()));
        Row("Password on this machine", pwRow);

        Section("Connection");
        Row("Encrypt", _encrypt, "Optional | Mandatory | Strict. Azure SQL Database needs Mandatory.");
        Row("", _trust);
        Row("Connect timeout (s)", _connectTimeout);
        Row("Command timeout (s)", _commandTimeout, "How long a SqlDance step may run. 0 = no limit.");
        Row("Notes", _notes);

        var test = Ui.Button("Test connection", async (_, _) => await TestAsync(this, _store, Collect(), PasswordForTest()));
        var bottom = Ui.OkCancel(this, onOk: Save);
        bottom.Controls.Add(test);         // left of OK / Cancel

        Controls.Add(form);
        Controls.Add(bottom);

        _auth.SelectedIndexChanged += (_, _) => UpdateSignIn();
        _secretName.TextChanged += (_, _) => UpdatePasswordState();
        UpdateSignIn();
    }

    private void SetupOverrides(List<MachineDef> machines)
    {
        Ui.StyleGrid(_overrides);
        _overrides.Width = 460;
        _overrides.Height = 110;
        _overrides.AllowUserToAddRows = true;
        _overrides.AllowUserToDeleteRows = true;
        _overrides.RowHeadersWidth = 28;
        _overrides.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _overrides.BackgroundColor = SystemColors.Window;

        var machineCol = new DataGridViewComboBoxColumn { HeaderText = "Machine", FillWeight = 40, FlatStyle = FlatStyle.Flat };
        var names = machines.Select(m => m.MachineName).ToList();
        foreach (var o in _inst.ServerOverrides)
            if (o.Machine.Trim().Length > 0 && !names.Contains(o.Machine.Trim(), StringComparer.OrdinalIgnoreCase)) names.Add(o.Machine.Trim());
        machineCol.Items.AddRange(names.Cast<object>().ToArray());
        _overrides.Columns.Add(machineCol);
        _overrides.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Server from that machine", FillWeight = 60 });
        _overrides.DataError += (_, e) => e.ThrowException = false;

        foreach (var o in _inst.ServerOverrides)
        {
            string m = names.FirstOrDefault(n => n.Equals(o.Machine.Trim(), StringComparison.OrdinalIgnoreCase)) ?? o.Machine.Trim();
            _overrides.Rows.Add(m, o.Server);
        }
    }

    private SqlAuthMode SelectedAuth => AuthModes[Math.Max(0, _auth.SelectedIndex)];

    private void UpdateSignIn()
    {
        bool needsPw = SelectedAuth is SqlAuthMode.Sql or SqlAuthMode.EntraPassword;
        bool hasUser = SelectedAuth is SqlAuthMode.Sql or SqlAuthMode.EntraPassword or SqlAuthMode.EntraInteractive;
        _user.Enabled = hasUser;
        _secretName.Enabled = needsPw;
        if (needsPw && _secretName.Text.Trim().Length == 0) _secretName.Text = _inst.Name + ".Password";
        UpdatePasswordState();
    }

    private void UpdatePasswordState()
    {
        bool needsPw = SelectedAuth is SqlAuthMode.Sql or SqlAuthMode.EntraPassword;
        string name = _secretName.Text.Trim();
        if (!needsPw) { Show("(no password needed)", Ui.Muted); return; }
        if (name.Length == 0) { Show("Enter a password name first", Ui.Bad); return; }
        if (_newPassword != null) { Show("NEW password -- stored when you press OK", Ui.Warn); return; }
        if (_clearPassword) { Show("will be CLEARED when you press OK", Ui.Warn); return; }
        if (!_store.Secrets.Has(name)) { Show("NOT SET on this machine", Ui.Bad); return; }
        if (!_store.Secrets.CanRead(name)) { Show("set, but this Windows user can't read it", Ui.Bad); return; }
        var e = _store.Secrets.Entry(name)!;
        Show($"set ({e.UpdatedUtc.ToLocalTime():yyyy-MM-dd HH:mm})", Ui.Good);

        void Show(string text, Color color) { _pwState.Text = text; _pwState.ForeColor = color; }
    }

    private void SetPassword()
    {
        if (_secretName.Text.Trim().Length == 0) { Ui.Error(this, "Enter a password name first."); return; }
        var result = PasswordDialog.Ask(this, $"Password for {_inst.Name}", _secretName.Text.Trim(), _store.Secrets.Entry(_secretName.Text)?.Scope ?? SecretScope.CurrentUser);
        if (result == null) return;
        _newPassword = result.Value.Password;
        _newScope = result.Value.Scope;
        _clearPassword = false;
        UpdatePasswordState();
    }

    private void ClearPassword()
    {
        string name = _secretName.Text.Trim();
        if (_newPassword != null) { _newPassword = null; UpdatePasswordState(); return; }
        if (!_store.Secrets.Has(name)) return;
        var users = _store.LoadInstances(out _).Where(i => !i.Name.Equals(_inst.Name, StringComparison.OrdinalIgnoreCase) &&
                                                           i.PasswordSecret.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        string also = users.Count == 0 ? "" : $"\r\n\r\nIt is also used by: {string.Join(", ", users.Select(u => u.Name))}.";
        if (!Ui.Ask(this, $"Clear the password {name} on this machine when you press OK?{also}")) return;
        _clearPassword = true;
        UpdatePasswordState();
    }

    private string? PasswordForTest() => _newPassword;

    /// <summary>The instance as it is on screen.</summary>
    private SqlInstanceDef Collect()
    {
        var x = _inst.Clone();
        x.FriendlyName = _friendly.Text.Trim();
        x.DisplayOrder = (int)_order.Value;
        x.Server = _server.Text.Trim();
        x.ServerOverrides = _overrides.Rows.Cast<DataGridViewRow>()
            .Where(r => !r.IsNewRow)
            .Select(r => new ServerOverride { Machine = Convert.ToString(r.Cells[0].Value)?.Trim() ?? "", Server = Convert.ToString(r.Cells[1].Value)?.Trim() ?? "" })
            .Where(o => o.Machine.Length > 0 && o.Server.Length > 0).ToList();
        x.Machine = _host.SelectedIndex == 0 || _host.Text.StartsWith("(none", StringComparison.OrdinalIgnoreCase) ? "" : _host.Text.Trim();
        x.ReachableFrom = _reachable.CheckedItems.Cast<object>().Select(o => o.ToString()!).ToList();
        x.Database = _database.Text.Trim().Length == 0 ? "master" : _database.Text.Trim();
        x.Auth = SelectedAuth;
        x.Username = _user.Text.Trim();
        x.PasswordSecret = _secretName.Text.Trim();
        x.Encrypt = _encrypt.SelectedItem?.ToString() ?? "Optional";
        x.TrustServerCertificate = _trust.Checked;
        x.ConnectTimeoutSeconds = (int)_connectTimeout.Value;
        x.CommandTimeoutSeconds = (int)_commandTimeout.Value;
        x.Notes = _notes.Text.Trim();
        return x;
    }

    private bool Save()
    {
        var x = Collect();
        if (x.Server.Length == 0) { Ui.Error(this, "Enter the Server."); _server.Focus(); return false; }
        if (x.NeedsPassword && x.Username.Length == 0) { Ui.Error(this, "Enter the Login."); _user.Focus(); return false; }
        if (x.NeedsPassword && x.PasswordSecret.Length == 0) { Ui.Error(this, "Enter a password name."); _secretName.Focus(); return false; }
        foreach (var o in x.ServerOverrides.GroupBy(o => o.Machine, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            Ui.Error(this, $"{o.Key} is listed more than once under Server per machine.");
            return false;
        }
        try
        {
            if (_isNew) _store.CreateInstance(x); else _store.SaveInstance(x);
            if (_newPassword != null) _store.Secrets.Set(x.PasswordSecret, _newPassword, _newScope);
            else if (_clearPassword) _store.Secrets.Remove(x.PasswordSecret);

            if (x.NeedsPassword && !_store.Secrets.Has(x.PasswordSecret))
                Ui.Info(this, $"Saved. Note: the password {x.PasswordSecret} is not set on this machine yet, so nothing here can connect to {x.Name} until it is.");
            return true;
        }
        catch (Exception ex)
        {
            Ui.Error(this, "Saving failed: " + ex.Message);
            return false;
        }
    }

    // ---- Test connection (also used by the list's button) ---------------------------------

    /// <summary>Connects to the instance as this machine would; no message (Test ALL uses this).</summary>
    /// <param name="password">A password not stored yet; null = the stored one.</param>
    public static async Task<ConnectionTestResult> TestQuietAsync(CatalogStore store, SqlInstanceDef inst, string? password)
    {
        string cs;
        try
        {
            cs = CatalogConnections.Build(inst, inst.ServerFor(store.MachineName), null, "SqlCatalog (test)",
                                          () => password ?? store.Secrets.Get(inst.PasswordSecret));
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult(false, ex.Message, TimeSpan.Zero);
        }
        return await CatalogConnections.TestAsync(cs);
    }

    /// <summary>Connects to the instance as this machine would and shows the result (also returned).</summary>
    /// <param name="password">A password not stored yet; null = the stored one.</param>
    public static async Task<ConnectionTestResult> TestAsync(IWin32Window owner, CatalogStore store, SqlInstanceDef inst, string? password)
    {
        string server = inst.ServerFor(store.MachineName);
        var cursor = Cursor.Current;
        Cursor.Current = Cursors.WaitCursor;
        if (owner is Control c) c.Enabled = false;
        ConnectionTestResult result;
        try { result = await TestQuietAsync(store, inst, password); }
        finally
        {
            if (owner is Control c2) c2.Enabled = true;
            Cursor.Current = cursor;
        }

        string where = $"{inst.Name} at {server} (as reached from {store.MachineName}), {result.Took.TotalSeconds:0.0} s";
        string reach = inst.IsReachableFrom(store.MachineName) ? "" :
            $"\r\n\r\nNote: {store.MachineName} is not in this instance's Reachable from list.";
        if (result.Ok) Ui.Info(owner, $"{result.Message}\r\n\r\n{where}{reach}", "Test connection - OK");
        else Ui.Error(owner, $"Could not connect.\r\n\r\n{result.Message}\r\n\r\n{where}{reach}", "Test connection - FAILED");
        return result;
    }

    public static bool Edit(IWin32Window owner, CatalogStore store, SqlInstanceDef inst, bool isNew)
    {
        using var f = new InstanceDialog(store, inst, isNew);
        return f.ShowDialog(owner) == DialogResult.OK;
    }
}
