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
//
//  2026-12-04  LDB/Claude - Original
//  2026-12-05  LDB/Claude - --import-passwords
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
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--instance", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) instance = args[++i];
            else if (args[i].Equals("--passwords", StringComparison.OrdinalIgnoreCase)) passwords = true;
            else if (args[i].Equals("--import-passwords", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) importFile = args[++i];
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

        Application.Run(new MainForm(store, instance, passwords));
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
