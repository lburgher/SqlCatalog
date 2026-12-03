// ============================================================
//  SqlDanceModels.cs
//
//  The parts of SqlDance's settings this library reads. Field names match
//  SqlDance's JSON files exactly, so the files are read as they are:
//
//    sqlinstances\<Name>.json   SqlInstanceDef  (SqlDance: SqlEndpoint)
//    environments\<Name>.json   EnvironmentDef
//    tracks\<Name>.json         TrackDef + TrackEnvironment
//    naming.json                NamingDef       (SqlDance: SharedNaming)
//    secrets.json               SecretEntry     (DPAPI-encrypted values)
//
//  Only reading: nothing here writes to SqlDance's folder.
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
    public string Name { get; set; } = "";
    public string FriendlyName { get; set; } = "";
    public int DisplayOrder { get; set; }
    public string Machine { get; set; } = "";
    public string Server { get; set; } = "";
    public List<ServerOverride> ServerOverrides { get; set; } = new();
    public string Database { get; set; } = "master";
    public SqlAuthMode Auth { get; set; } = SqlAuthMode.Windows;
    public string Username { get; set; } = "";
    public string PasswordSecret { get; set; } = "";
    public bool TrustServerCertificate { get; set; } = true;
    public string Encrypt { get; set; } = "Optional";
    public int ConnectTimeoutSeconds { get; set; } = 30;
    public int CommandTimeoutSeconds { get; set; } = 3600;
    public string Notes { get; set; } = "";

    /// <summary>The address this machine uses: its override, else Server.</summary>
    public string ServerFor(string machineName) =>
        ServerOverrides?.FirstOrDefault(o => o.Machine.Trim().Equals(machineName.Trim(), StringComparison.OrdinalIgnoreCase)
                                             && o.Server.Trim().Length > 0)?.Server.Trim() ?? Server;

    /// <summary>True for *.database.windows.net (Azure SQL Database or Managed Instance).</summary>
    [JsonIgnore]
    public bool IsAzure => Server.Contains(".database.windows.net", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public string DisplayName => Label(FriendlyName, Name);

    internal static string Label(string friendly, string name) =>
        string.IsNullOrWhiteSpace(friendly) || friendly.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)
            ? name : $"{friendly.Trim()} ({name})";
}

public sealed class ServerOverride
{
    public string Machine { get; set; } = "";
    public string Server { get; set; } = "";
}

/// <summary>One environment (environments\&lt;Name&gt;.json): Live, Prod, Stage, Dev ...</summary>
public sealed class EnvironmentDef
{
    public string Name { get; set; } = "";
    public string FriendlyName { get; set; } = "";
    public string Description { get; set; } = "";
    public int Order { get; set; } = 100;

    /// <summary>SqlDance never writes to these (real production).</summary>
    public bool Protected { get; set; }

    public int KeepPrevious { get; set; } = 1;
}

/// <summary>One track (tracks\&lt;Name&gt;.json): a family of databases (ADS, MTP) across environments.</summary>
public sealed class TrackDef
{
    public string Name { get; set; } = "";
    public string FriendlyName { get; set; } = "";
    public string Description { get; set; } = "";
    public string Base { get; set; } = "";
    public List<TrackEnvironment> Environments { get; set; } = new();
}

/// <summary>Where a track lives in one environment.</summary>
public sealed class TrackEnvironment
{
    public string Environment { get; set; } = "";
    public string SqlInstance { get; set; } = "";
    public string Database { get; set; } = "";
    public int? KeepPrevious { get; set; }
    public string PreviousName { get; set; } = "";
}

/// <summary>naming.json: templates for generated database names. Blank = SqlDance's default.</summary>
public sealed class NamingDef
{
    public string Active { get; set; } = "";
    public string Previous { get; set; } = "";
}

public enum SecretScope { CurrentUser, LocalMachine }

/// <summary>One entry of secrets.json.</summary>
public sealed class SecretEntry
{
    public SecretScope Scope { get; set; } = SecretScope.CurrentUser;
    public string Value { get; set; } = "";
    public DateTime UpdatedUtc { get; set; }
}
