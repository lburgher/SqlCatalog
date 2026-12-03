# SqlCatalog

One list of SQL instances and databases, with their passwords, for all of Larry's apps.
Enter a password once (in SqlDance) and every app on that computer can use it.

**Phase 1 (now):** SqlCatalog only *reads* SqlDance's settings. SqlDance is not changed, and SqlCatalog never writes anything.
**Phase 2 (later):** SqlDance itself uses this library, so the code lives in one place.

## What it reads

From **SqlDance's settings folder** (`%SQLDANCE_CONFIG%`, else `%APPDATA%\SqlDance`, the same folder SqlDance uses):

| File | What it gives |
|---|---|
| `sqlinstances\*.json` | Server address (with per-machine overrides), login, and which secret holds the password |
| `environments\*.json` | Live, Work, Prod, Stage, Dev: friendly names, order, and **Protected** (real production) |
| `tracks\*.json` | Which SQL instance and database each track (ADS, MTP) uses in each environment |
| `naming.json` | How previous copies are named |
| `secrets.json` | The passwords, encrypted by Windows (DPAPI) |

From **SqlCatalog's own settings folder** (`%SQLCATALOG_HOME%`, else `%APPDATA%\SqlCatalog`; the master copy is `settings\` here):

| File | What it gives |
|---|---|
| `apps\<AppName>.json` | Which databases one app may show (see below). With no file, the app may show every database. |
| `colors.json` | Colors for servers, databases and environments |

And SqlSleuth's `%APPDATA%\SqlSleuth\settings.json`, for the server and database colors chosen there.

## Passwords

They are read from SqlDance's `secrets.json`. Windows only lets **the same Windows user on the same computer** decrypt them,
so each computer needs its passwords entered once, in SqlDance: **Configure > Secrets**.

## App access lists: `apps\<AppName>.json`

```json
{
  "App": "CommMgrDashboard",
  "Allow": [ "ADS.*" ],
  "Deny": [],
  "IncludePrevious": true,
  "Default": "ADS.Live",
  "Extra": []
}
```

- **Allow / Deny**: `Track.Environment` patterns; `*` matches anything (`"ADS.*"`, `"*.Dev"`, `"ADS.Live"`).
- **IncludePrevious**: also list the previous copies that exist on the server (found by SqlDance's naming rules).
- **Default**: what opens when nothing has been chosen yet.
- **Extra**: databases no naming rule describes, listed by hand:
  `{ "Label": "Live copy Nov 1", "Track": "ADS", "Environment": "Live", "SqlInstance": "AdsProd", "Database": "DispatchProdDB01_1101" }`

## Colors: `colors.json`

Colors are `#RRGGBB`, as in SqlSleuth. A database's color is the first of:
`Databases["Instance/Database"]` here, the color chosen for it in SqlSleuth, `Environments[...]` here, a built-in color per environment.
A SQL instance's color: `Instances[...]` here, then SqlSleuth's server color, then its database's color.

## Using it from an app

```csharp
var catalog = new SqlCatalogService(new CatalogOptions());           // blank options = the default folders
var databases = await catalog.GetDatabasesAsync("CommMgrDashboard");  // what this app may show
var connectionString = catalog.BuildConnectionString(databases[0], "CommMgr Dashboard");
```

A database's **Key** is `Instance/Database` (for example `AdsProd/DispatchProdDB01`). `FindAsync(app, key)` returns it only
if that app may use it, so a made-up key cannot reach another database.

The project is referenced by path: `..\..\SqlCatalog\src\SqlCatalog\SqlCatalog.csproj` from an app's project folder under `R:\Apps`.
