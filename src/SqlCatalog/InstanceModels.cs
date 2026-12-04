// ============================================================
//  InstanceModels.cs
//
//  SqlCatalog's own SQL instance settings and passwords:
//
//    <settings folder>\sqlinstances\<Name>.json   SqlInstanceDef
//    %APPDATA%\SqlCatalog\secrets.json             SecretEntry (DPAPI-encrypted values)
//
//  These used to live in SqlDance's folder. SqlCatalog owns them now and
//  SqlDance reads them from here. The field names are the ones SqlDance
//  used, so files moved over keep working unchanged.
//
//  SqlDance-only settings of an instance (restore slots, SlotMode) stay in
//  SqlDance's folder (slots\<Name>.json).
//
//  2026-12-04  LDB/Claude - Moved here from SqlDanceModels.cs; ReachableFrom added;
//                            SqlCatalog owns these files now
// ============================================================

using System.Text.Json.Serialization;

namespace SqlCatalog;

public enum SqlAuthMode
{
    /// <summary>SQL Server login; password comes from PasswordSecret.</summary>
    Sql,
    /// <summary>Integrated security as the Windows user running the app.</summary>
    Windows,
    /// <summary>Microsoft Entra ID, interactive sign-in prompt.</summary>
    EntraInteractive,
    /// <summary>Microsoft Entra ID, integrated.</summary>
    EntraIntegrated,
    /// <summary>Microsoft Entra ID, user name + password from PasswordSecret.</summary>
    EntraPassword
}

/// <summary>One SQL instance (sqlinstances\&lt;Name&gt;.json).</summary>
public sealed class SqlInstanceDef
{
    /// <summary>The name apps and SqlDance pipelines use, e.g. DevTarget. It is the file name.</summary>
    public string Name { get; set; } = "";

    /// <summary>A readable label, e.g. "ADS DEV". Can change at any time.</summary>
    public string FriendlyName { get; set; } = "";

    /// <summary>Position in lists, ascending.</summary>
    public int DisplayOrder { get; set; }

    /// <summary>The machine (SqlDance MachineName) the instance runs on; blank for Azure SQL Database.</summary>
    public string Machine { get; set; } = "";

    /// <summary>The only machines that can connect (e.g. those on its vnet). Empty = every machine.</summary>
    public List<string> ReachableFrom { get; set; } = new();

    /// <summary>Server address as SSMS takes it, as most machines reach it.</summary>
    public string Server { get; set; } = "";

    /// <summary>Machines that reach it by another address (localhost on its own host, a vnet address ...).</summary>
    public List<ServerOverride> ServerOverrides { get; set; } = new();

    /// <summary>Default database: master, or for an Azure SQL Database the database itself.</summary>
    public string Database { get; set; } = "master";

    public SqlAuthMode Auth { get; set; } = SqlAuthMode.Windows;
    public string Username { get; set; } = "";

    /// <summary>Name of the password in secrets.json, e.g. "DevTarget.Password".</summary>
    public string PasswordSecret { get; set; } = "";

    public bool TrustServerCertificate { get; set; } = true;

    /// <summary>Optional | Mandatory | Strict</summary>
    public string Encrypt { get; set; } = "Optional";

    public int ConnectTimeoutSeconds { get; set; } = 30;
    public int CommandTimeoutSeconds { get; set; } = 3600;
    public string Notes { get; set; } = "";

    /// <summary>The address this machine uses: its override, else Server.</summary>
    public string ServerFor(string machineName) =>
        ServerOverrides?.FirstOrDefault(o => o.Machine.Trim().Equals(machineName.Trim(), StringComparison.OrdinalIgnoreCase)
                                             && o.Server.Trim().Length > 0)?.Server.Trim() ?? Server;

    /// <summary>True when <paramref name="machineName"/> can connect (ReachableFrom empty, or it is listed).</summary>
    public bool IsReachableFrom(string machineName) =>
        ReachableFrom == null || ReachableFrom.Count == 0 ||
        ReachableFrom.Any(m => m.Trim().Equals(machineName.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the login needs a password from secrets.json.</summary>
    [JsonIgnore]
    public bool NeedsPassword => Auth is SqlAuthMode.Sql or SqlAuthMode.EntraPassword;

    /// <summary>True for *.database.windows.net (Azure SQL Database or Managed Instance).</summary>
    [JsonIgnore]
    public bool IsAzure => Server.Contains(".database.windows.net", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public string DisplayName => Label(FriendlyName, Name);

    internal static string Label(string friendly, string name) =>
        string.IsNullOrWhiteSpace(friendly) || friendly.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)
            ? name : $"{friendly.Trim()} ({name})";

    /// <summary>A copy, so an edit can be cancelled.</summary>
    public SqlInstanceDef Clone() => new()
    {
        Name = Name, FriendlyName = FriendlyName, DisplayOrder = DisplayOrder, Machine = Machine,
        ReachableFrom = new List<string>(ReachableFrom ?? new()),
        Server = Server,
        ServerOverrides = (ServerOverrides ?? new()).Select(o => new ServerOverride { Machine = o.Machine, Server = o.Server }).ToList(),
        Database = Database, Auth = Auth, Username = Username, PasswordSecret = PasswordSecret,
        TrustServerCertificate = TrustServerCertificate, Encrypt = Encrypt,
        ConnectTimeoutSeconds = ConnectTimeoutSeconds, CommandTimeoutSeconds = CommandTimeoutSeconds, Notes = Notes
    };
}

public sealed class ServerOverride
{
    public string Machine { get; set; } = "";
    public string Server { get; set; } = "";
}

public enum SecretScope { CurrentUser, LocalMachine }

/// <summary>One entry of secrets.json.</summary>
public sealed class SecretEntry
{
    public SecretScope Scope { get; set; } = SecretScope.CurrentUser;
    public string Value { get; set; } = "";
    public DateTime UpdatedUtc { get; set; }
}
