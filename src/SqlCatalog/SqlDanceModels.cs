// ============================================================
//  SqlDanceModels.cs
//
//  The parts of SqlDance's settings SqlCatalog still reads from SqlDance's
//  folder. Field names match SqlDance's JSON files exactly:
//
//    environments\<Name>.json   EnvironmentDef
//    tracks\<Name>.json         TrackDef + TrackEnvironment
//    naming.json                NamingDef       (SqlDance: SharedNaming)
//    machines\<Name>.json       MachineDef      (only the names, for pickers)
//
//  SQL instances and their passwords are SqlCatalog's own now (InstanceModels.cs).
//
//  2026-12-04  LDB/Claude - SQL instances and secrets moved to InstanceModels.cs;
//                            MachineDef added
// ============================================================

namespace SqlCatalog;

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

/// <summary>A SqlDance machine file (machines\&lt;MachineName&gt;.json): only its names are used.</summary>
public sealed class MachineDef
{
    /// <summary>The computer's Windows name; it is the file name.</summary>
    public string MachineName { get; set; } = "";
    public string FriendlyName { get; set; } = "";

    /// <summary>Someone's own computer, not the client's: left out of Export All Settings' recommended choice.</summary>
    public bool Personal { get; set; }

    public string DisplayName => SqlInstanceDef.Label(FriendlyName, MachineName);
}
