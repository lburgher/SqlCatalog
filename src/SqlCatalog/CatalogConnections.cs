// ============================================================
//  CatalogConnections.cs
//
//  Builds a connection string for a SQL instance, and tests one.
//  Used by SqlCatalogService (apps), the SqlCatalog editor's Test
//  button, and anything else that has an instance and a password.
//
//  2026-12-04  LDB/Claude - Original (moved out of SqlCatalogService)
// ============================================================

using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace SqlCatalog;

/// <summary>What a connection test found.</summary>
public sealed record ConnectionTestResult(bool Ok, string Message, TimeSpan Took);

public static class CatalogConnections
{
    /// <summary>
    /// A connection string for <paramref name="instance"/> at <paramref name="server"/> (the address this machine uses).
    /// <paramref name="password"/> is asked only when the login needs one.
    /// </summary>
    public static string Build(SqlInstanceDef instance, string server, string? database, string applicationName, Func<string> password)
    {
        if (string.IsNullOrWhiteSpace(server))
            throw new InvalidOperationException($"SQL instance '{instance.Name}' has no Server. Set it in SqlCatalog.");

        var b = new SqlConnectionStringBuilder
        {
            DataSource = server.Trim(),
            InitialCatalog = string.IsNullOrWhiteSpace(database)
                ? (string.IsNullOrWhiteSpace(instance.Database) ? "master" : instance.Database.Trim())
                : database.Trim(),
            TrustServerCertificate = instance.TrustServerCertificate,
            ConnectTimeout = instance.ConnectTimeoutSeconds > 0 ? instance.ConnectTimeoutSeconds : 30,
            ApplicationName = applicationName,
            Encrypt = (instance.Encrypt ?? "").Trim().ToLowerInvariant() switch
            {
                "mandatory" or "true" => SqlConnectionEncryptOption.Mandatory,
                "strict" => SqlConnectionEncryptOption.Strict,
                _ => SqlConnectionEncryptOption.Optional
            }
        };

        switch (instance.Auth)
        {
            case SqlAuthMode.Sql:
                b.UserID = instance.Username;
                b.Password = password();
                break;
            case SqlAuthMode.Windows:
                b.IntegratedSecurity = true;
                break;
            case SqlAuthMode.EntraInteractive:
                b.Authentication = SqlAuthenticationMethod.ActiveDirectoryInteractive;
                if (!string.IsNullOrWhiteSpace(instance.Username)) b.UserID = instance.Username;
                break;
            case SqlAuthMode.EntraIntegrated:
                b.Authentication = SqlAuthenticationMethod.ActiveDirectoryIntegrated;
                break;
            case SqlAuthMode.EntraPassword:
#pragma warning disable CS0618, CS0612 // deprecated by Microsoft but still works
                b.Authentication = SqlAuthenticationMethod.ActiveDirectoryPassword;
#pragma warning restore CS0618, CS0612
                b.UserID = instance.Username;
                b.Password = password();
                break;
        }

        return b.ConnectionString;
    }

    /// <summary>Connects, and reports the server's name, version and how many databases it has.</summary>
    public static async Task<ConnectionTestResult> TestAsync(string connectionString, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(ct);
            const string sql =
                "SELECT CAST(SERVERPROPERTY('ServerName') AS nvarchar(256)), " +
                "CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(64)), " +
                "CAST(SERVERPROPERTY('Edition') AS nvarchar(256)), " +
                "DB_NAME(), (SELECT COUNT(*) FROM sys.databases);";
            await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 30 };
            await using var r = await cmd.ExecuteReaderAsync(ct);
            string text = "Connected.";
            if (await r.ReadAsync(ct))
                text = $"Connected to {Str(r, 0)} (SQL Server {Str(r, 1)}, {Str(r, 2)}).\r\n" +
                       $"Current database: {Str(r, 3)}. Databases on the server: {Str(r, 4)}.";
            return new ConnectionTestResult(true, text, sw.Elapsed);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return new ConnectionTestResult(false, ex.Message, sw.Elapsed);
        }

        static string Str(SqlDataReader r, int i) => r.IsDBNull(i) ? "?" : Convert.ToString(r.GetValue(i)) ?? "?";
    }
}
