// ============================================================
//  CatalogInfo.cs
//
//  The version and build date of this SqlCatalog library, for the
//  Help > About boxes of the apps that use it (SqlDance, SqlSleuth,
//  SQL Surgeon, CommMgr Dashboard). Version = AppVersion in
//  SqlCatalog\Directory.Build.props; BuildDate = when this copy of the
//  library was compiled (stamped by SqlCatalog.csproj).
//
//  2026-12-20  LDB/Claude - Original
// ============================================================

using System.Reflection;

namespace SqlCatalog;

public static class CatalogInfo
{
    private static readonly Assembly Asm = typeof(CatalogInfo).Assembly;

    /// <summary>e.g. "2.0.1".</summary>
    public static string Version =>
        Asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? Asm.GetName().Version?.ToString(3) ?? "?";

    /// <summary>e.g. "2026-12-20 10:15 UTC".</summary>
    public static string BuildDate =>
        Asm.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "BuildDate")?.Value ?? "unknown";

    /// <summary>"SqlCatalog 2.0.1 (built 2026-12-20 10:15 UTC)".</summary>
    public static string Line => $"SqlCatalog {Version} (built {BuildDate})";
}
