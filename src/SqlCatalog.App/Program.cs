// ============================================================
//  Program.cs  --  SqlCatalog editor (SqlCatalog.exe)
//
//  On start, moves anything still in SqlDance's folder (SQL instances,
//  SQL passwords) to SqlCatalog -- once per machine; after that there is
//  nothing to move -- then opens the main window.
//
//  Command line:
//    SqlCatalog.exe                     open the editor
//    SqlCatalog.exe --instance <Name>   open the editor on that SQL instance
//    SqlCatalog.exe --passwords         open the editor on the Passwords tab
//    SqlCatalog.exe --import-passwords <file>
//                                       import a passwords file (asks for its passphrase),
//                                       then exit; used by the colleague Setup
//    SqlCatalog.exe --import-settings <file>
//                                       import a settings file (.sqlsettings: File > Export All
//                                       Settings), then exit; used by the colleague Setup
//
//  2026-12-04  LDB/Claude - Original
//  2026-12-05  LDB/Claude - --import-passwords
//  2026-12-18  LDB/Claude - --import-settings
// ============================================================

namespace SqlCatalog.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        string? instance = null;
        bool passwords = false;
        string? importFile = null;
        string? settingsFile = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--instance", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) instance = args[++i];
            else if (args[i].Equals("--passwords", StringComparison.OrdinalIgnoreCase)) passwords = true;
            else if (args[i].Equals("--import-passwords", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) importFile = args[++i];
            else if (args[i].Equals("--import-settings", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) settingsFile = args[++i];
        }

        var store = new CatalogStore(new CatalogOptions());

        try
        {
            if (CatalogMigration.IsNeeded(store))
            {
                var report = CatalogMigration.Run(store);
                if (report.AnythingDone || report.Problems.Count > 0)
                    TextReport.Show(null!, "SqlCatalog - settings moved from SqlDance", Describe(report));
            }
        }
        catch (Exception ex)
        {
            Ui.Error(null, "Moving SqlDance's SQL settings to SqlCatalog failed:\r\n\r\n" + ex.Message);
        }

        if (settingsFile != null)
        {
            if (!File.Exists(settingsFile))
            {
                Ui.Error(null, "The settings file was not found:\r\n" + settingsFile);
                Environment.ExitCode = 2;
                return;
            }
            Environment.ExitCode = ImportSettingsDialog.Run(null, store, settingsFile) ? 0 : 1;
            return;
        }

        if (importFile != null)
        {
            if (!File.Exists(importFile))
            {
                Ui.Error(null, "The passwords file was not found:\r\n" + importFile);
                Environment.ExitCode = 2;
                return;
            }
            Environment.ExitCode = PasswordsPage.ImportFile(null, store, importFile) ? 0 : 1;
            return;
        }

        ChooseStartingColors(store);
        Application.Run(new MainForm(store, instance, passwords));
    }

    /// <summary>
    /// First start on a machine with no colors yet (a new install): which color set should it start with?
    /// Cancel = no colors file (built-in environment colors) and the question comes again next time.
    /// </summary>
    private static void ChooseStartingColors(CatalogStore store)
    {
        try
        {
            if (File.Exists(store.ColorsFile)) return;
            var sets = store.LoadColorSets(out _);
            if (sets.Count == 0) return;
            var set = ColorSetChooser.Ask(null!, "SqlCatalog - colors",
                "This machine has no colors yet. Which colors should it start with? They can be changed on the Colors tab later, " +
                "and a set can be applied again there (Apply Set).",
                sets.OrderBy(x => x.Name == ColorSet.TrafficLightName ? 0 : 1).ToList());
            if (set != null) store.ApplyColorSet(set);
        }
        catch (Exception ex) { Ui.Error(null, "The colors could not be set up: " + ex.Message); }
    }

    internal static string Describe(MigrationReport r)
    {
        var lines = new List<string>
        {
            "SqlCatalog now keeps the SQL instances and their passwords for this machine.",
            "SqlDance reads them from SqlCatalog from now on.",
            ""
        };
        if (r.Done.Count > 0) { lines.Add("Done:"); lines.AddRange(r.Done.Select(d => "  " + d)); lines.Add(""); }
        if (r.Notes.Count > 0) { lines.Add("Notes:"); lines.AddRange(r.Notes.Select(d => "  " + d)); lines.Add(""); }
        if (r.Problems.Count > 0) { lines.Add("PROBLEMS:"); lines.AddRange(r.Problems.Select(d => "  " + d)); lines.Add(""); }
        return string.Join("\r\n", lines);
    }
}
