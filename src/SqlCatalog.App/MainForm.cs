// ============================================================
//  MainForm.cs
//
//  The SqlCatalog editor's main window: four tabs
//
//    SQL Instances   servers, logins, per-machine addresses (InstancesPage)
//    Passwords       this machine's passwords; export / import (PasswordsPage)
//    Apps            which databases each app may show (AppsPage)
//    Colors          server / database / environment colors (ColorsPage)
//
//  The status bar says which settings folder and passwords file are used.
//
//  2026-12-04  LDB/Claude - Original
// ============================================================

namespace SqlCatalog.App;

internal sealed class MainForm : Form
{
    private readonly CatalogStore _store;
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly InstancesPage _instances;
    private readonly PasswordsPage _passwords;
    private readonly AppsPage _apps;
    private readonly ColorsPage _colors;

    public MainForm(CatalogStore store, string? openInstance, bool openPasswords)
    {
        _store = store;
        Text = $"SqlCatalog {BuildInfo.Version}  --  {store.MachineName}";
        Font = Ui.Font;
        Icon = Ui.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1180, 720);
        MinimumSize = new Size(820, 480);
        AutoScaleMode = AutoScaleMode.Dpi;
        WindowLayout.Remember(this, "Main");

        _instances = new InstancesPage(store, Changed);
        _passwords = new PasswordsPage(store, Changed);
        _apps = new AppsPage(store);
        _colors = new ColorsPage(store);

        Ui.StyleTabs(_tabs);
        _tabs.TabPages.Add(Page("SQL Instances", _instances));
        _tabs.TabPages.Add(Page("Passwords", _passwords));
        _tabs.TabPages.Add(Page("Apps", _apps));
        _tabs.TabPages.Add(Page("Colors", _colors));
        _tabs.Deselecting += (_, e) =>
        {
            if (e.TabPage?.Controls.Count > 0 && e.TabPage.Controls[0] is ColorsPage cp && !cp.ConfirmLeave())
                e.Cancel = true;
        };
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            if (_tabs.SelectedTab?.Controls.Count > 0 && _tabs.SelectedTab.Controls[0] is IPage p) p.Reload();
        };

        Controls.Add(_tabs);
        Controls.Add(StatusBar());
        MainMenuStrip = BuildMenu();
        Controls.Add(MainMenuStrip);

        FormClosing += (_, e) => { if (!_colors.ConfirmLeave()) e.Cancel = true; };

        Shown += (_, _) =>
        {
            _instances.Reload();
            if (openPasswords) _tabs.SelectedIndex = 1;
            else if (!string.IsNullOrWhiteSpace(openInstance)) _instances.EditByName(openInstance);
        };
    }

    private static TabPage Page(string title, Control content)
    {
        var page = new TabPage(title) { Padding = new Padding(10), UseVisualStyleBackColor = true };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content);
        return page;
    }

    /// <summary>Something changed that other tabs show (instances or passwords).</summary>
    private void Changed()
    {
        // Pages reload themselves when shown; nothing else to do.
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip { Font = Ui.Font };
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add("Open the &settings folder", null, (_, _) => Ui.OpenFolder(_store.SettingsFolder));
        file.DropDownItems.Add("Open the &passwords folder", null, (_, _) => Ui.OpenFolder(Path.GetDirectoryName(_store.SecretsFile)!));
        file.DropDownItems.Add("Open &SqlDance's settings folder", null, (_, _) => Ui.OpenFolder(_store.SqlDanceFolder));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("&Reload everything", null, (_, _) =>
        {
            if (_tabs.SelectedTab?.Controls[0] is IPage p) p.Reload();
        });
        file.DropDownItems.Add("&Import Colors from SqlSleuth...", null, (_, _) =>
        {
            _tabs.SelectedIndex = 3;                         // the Colors tab: the colors land in its grids
            if (_tabs.SelectedIndex == 3) _colors.ImportFromSqlSleuth();
        });
        file.DropDownItems.Add("Move SqlDance's SQL settings &again...", null, (_, _) => MoveAgain());
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("&Export All Settings...", null, (_, _) => ExportSettingsDialog.Show(this, _store));
        file.DropDownItems.Add("I&mport Settings...", null, (_, _) =>
        {
            if (!ImportSettingsDialog.Run(this, _store)) return;
            foreach (TabPage tab in _tabs.TabPages)
                if (tab.Controls.Count > 0 && tab.Controls[0] is IPage p) p.Reload();
        });
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("E&xit", null, (_, _) => Close());

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add("&Where things are...", null, (_, _) => TextReport.Show(this, "SqlCatalog - where things are", WhereThingsAre()));
        help.DropDownItems.Add("&About SqlCatalog", null, (_, _) =>
            Ui.Info(this, $"SqlCatalog {BuildInfo.Version} (built {BuildInfo.BuildDate})\r\n" +
                          $"Library: {CatalogInfo.Line}\r\n\r\n" +
                          "One list of SQL instances, databases and passwords for all of Larry's apps."));

        menu.Items.Add(file);
        menu.Items.Add(help);
        menu.Dock = DockStyle.Top;
        return menu;
    }

    private void MoveAgain()
    {
        var report = CatalogMigration.Run(_store);
        TextReport.Show(this, "SqlCatalog - move from SqlDance",
            report.AnythingDone || report.Problems.Count > 0 || report.Notes.Count > 0
                ? Program.Describe(report)
                : "There was nothing left in SqlDance's folder to move.");
        _instances.Reload();
        _passwords.Reload();
    }

    private string WhereThingsAre() => string.Join("\r\n", new[]
    {
        "SETTINGS (shared by every machine; no passwords)",
        $"  {_store.SettingsFolder}",
        $"  chosen by: {_store.Options.SettingsFolderSource()}",
        "    sqlinstances\\<Name>.json   one file per SQL instance",
        "    apps\\<App>.json            which databases each app may show",
        "    colors.json                colors",
        "",
        "PASSWORDS (this Windows user on this machine only)",
        $"  {_store.SecretsFile}",
        "  Encrypted by Windows. To move them to another machine use Passwords > Export / Import.",
        "",
        "READ FROM SQLDANCE (SqlDance owns these)",
        $"  {_store.SqlDanceFolder}",
        "    environments\\, tracks\\, naming.json, machines\\ (names only)",
        "    slots\\<Name>.json         restore slots of each SQL instance (edited in SqlDance)",
        "",
        "THE MASTER COPY (in Git)",
        "  R:\\Apps\\SqlCatalog\\settings",
        "  On Larry's PC the environment variable SQLCATALOG_HOME can point there, so what you",
        "  save here goes straight into the master copy. Other machines get it from the",
        "  'Update SqlCatalog' steps."
    });

    private StatusStrip StatusBar()
    {
        var bar = new StatusStrip { Font = Ui.Small, SizingGrip = true };
        bar.Items.Add(new ToolStripStatusLabel($"Settings: {_store.SettingsFolder}  ({_store.Options.SettingsFolderSource()})"));
        bar.Items.Add(new ToolStripStatusLabel("   |   "));
        bar.Items.Add(new ToolStripStatusLabel($"Passwords: {_store.SecretsFile}"));
        bar.Items.Add(new ToolStripStatusLabel("   |   "));
        bar.Items.Add(new ToolStripStatusLabel($"This machine: {_store.MachineName}"));
        return bar;
    }
}

/// <summary>A tab page that can re-read its files.</summary>
internal interface IPage
{
    void Reload();
}
