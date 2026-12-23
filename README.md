# SqlCatalog

One list of SQL instances and databases, with their passwords, for all of Larry's apps.
Enter a password once (in SqlCatalog) and every app on that computer can use it.

SqlCatalog **owns** the SQL connection settings and the SQL passwords. SqlDance, CommMgr Dashboard
and any later app read them from here. (Until December 2026 they lived in SqlDance's folder; the
first start of SqlCatalog or of the new SqlDance on each machine moves them over -- see *Moving from SqlDance*.)

## Solution layout

```
SqlCatalog.slnx
Directory.Build.props         AppVersion
src\SqlCatalog\               the library (SqlCatalog.Core.dll, namespace SqlCatalog), used by every app
src\SqlCatalog.App\           the editor (SqlCatalog.exe)
settings\                     the MASTER COPY of the settings (in Git; no passwords)
tools\                        update steps (package, install, guided PC / VM scripts)
Update SqlCatalog on THIS PC.cmd
HOW TO UPDATE SQLCATALOG.txt
```

## The editor (SqlCatalog.exe)

| Tab | What it does |
|---|---|
| **SQL Instances** | New, Edit, Duplicate, Rename, Delete, Test connection. Edit covers the server address, per-machine addresses, host machine, which machines can reach it, sign-in, the password on this machine, encryption and timeouts. Rename also updates every file that names the instance (SqlDance's pipelines, tracks, machine files and slots file; SqlCatalog's apps and colors), each with a .bak copy. |
| **Passwords** | This machine's passwords: Set, Clear, **Export / Import** (a passphrase-protected file, to give another machine the same passwords). Import also reads files exported from SqlDance (.sdsecrets). |
| **Apps** | Which databases each app may show (`apps\<App>.json`); **See its databases** shows what the app would list right now. |
| **Colors** | Colors for environments, SQL instances and single databases (`colors.json`). |

Command line: `SqlCatalog.exe --instance DevTarget` opens that instance; `--passwords` opens the Passwords tab.
SqlDance's Configure menu opens it the same way.

## Where things are

| What | Where |
|---|---|
| Settings (shared by every machine) | `%SQLCATALOG_HOME%`, else `%APPDATA%\SqlCatalog` |
| `sqlinstances\<Name>.json` | one SQL instance per file: server, per-machine addresses, login, password name |
| `apps\<App>.json` | which databases one app may show (no file = every database) |
| `colors.json` | colors |
| **Passwords** | always `%APPDATA%\SqlCatalog\secrets.json` -- this Windows user on this machine only |
| Read from SqlDance | `environments\`, `tracks\`, `naming.json`, `machines\` (names) in `%SQLDANCE_CONFIG%` / `%APPDATA%\SqlDance` |
| SqlDance's own part of an instance | `slots\<Name>.json` in SqlDance's folder: restore slots and SlotMode (edited in SqlDance) |

On Larry's PC, `SQLCATALOG_HOME` points at the master copy (`R:\Apps\SqlCatalog\settings`), so what the
editor saves there goes straight into Git. The *Update SqlCatalog on THIS PC* steps offer to set it.

## Passwords

Encrypted with Windows DPAPI (the same encryption SqlDance used, so they move over as they are):
only the same Windows user on the same computer can read them -- or every user of that computer,
if "Every user of this machine" is chosen when setting one (for an app that runs under another account,
such as a web site's app pool). Each computer needs its passwords once: they move over from SqlDance
automatically, or use Passwords > Export on one machine and Import on the other.

They are never in Git and never in an update package.

## Moving from SqlDance

The first time SqlCatalog (or SqlDance 3.12 or later) starts on a machine, it:

1. copies each SQL instance from SqlDance's `sqlinstances\` that SqlCatalog doesn't have yet, puts its
   restore slots in SqlDance's `slots\<Name>.json`, and renames SqlDance's old folder
   `sqlinstances.moved-to-SqlCatalog` (kept, no longer read);
2. moves each SQL password from SqlDance's `secrets.json` to SqlCatalog's, and takes it out of
   SqlDance's file (the old file is kept as `secrets.json.before-SqlCatalog`). SqlDance keeps its other
   secrets (blob SAS tokens, the SendGrid key).

After that there is nothing to move, so it does nothing. File > *Move SqlDance's SQL settings again*
runs it by hand.

## Updating the VMs

See **HOW TO UPDATE SQLCATALOG.txt**: *Update SqlCatalog on THIS PC*, copy 2 files to the VM
(or use the copies in OneDrive, `#INS\LARRY_CustomApps\SqlCatalog`, made each time the package is made),
*Update SqlCatalog on the VM*. The editor goes to `G:\Apps\SqlCatalog`, the settings to
`%APPDATA%\SqlCatalog`. When SqlDance is updated at the same time, do SqlCatalog first.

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

To read or change the settings themselves, use `CatalogStore` (instances, apps, colors, `Secrets`).

The project is referenced by path: `..\..\SqlCatalog\src\SqlCatalog\SqlCatalog.csproj` from an app's project folder under `R:\Apps`
(SqlDance: `..\..\..\SqlCatalog\src\SqlCatalog\SqlCatalog.csproj` from `src\SqlDance.Core`).
