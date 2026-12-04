<#
.SYNOPSIS
    Installs a SqlCatalog update package (made by New-SqlCatalogPackage.ps1)
    on this computer: the editor into G:\Apps\SqlCatalog, the settings into
    SqlCatalog's settings folder. Passwords are never touched.

.DESCRIPTION
    1. Finds the package: -Package, or else the newest SqlCatalog-Update*.zip
       beside this script or in your Downloads folder.
    2. Stops if the SqlCatalog editor is running.
    3. Finds the settings folder the way SqlCatalog does: %SQLCATALOG_HOME%,
       else %APPDATA%\SqlCatalog (created if missing).
    4. Compares file by file, and lists:
         New        a settings file this computer does not have yet
         Changed    changed in the master; this computer's copy is still the
                    one the last install wrote, so replacing it loses nothing
         Edited     changed HERE (in the editor on this computer) since the
                    last install -- an edit not in the master copy
         Differs    differs, and there is no record of a previous install
         Only on this computer   files the master copy does not have (kept)
       If any file is Edited or Differs, the install stops before changing
       anything (or replaces them with -Force).
    5. Backs up first: the settings folder to a zip in
       %APPDATA%\SqlCatalog backups; app files being replaced to
       G:\Apps\SqlCatalog\_previous.
    6. Copies what is New or Changed. Nothing is deleted. secrets.json is
       never touched (the package has none).
    7. Adds a line to G:\Apps\SqlCatalog\update-history.log.

.PARAMETER Package
    The zip to install. Default: the newest SqlCatalog-Update*.zip beside
    this script or in Downloads.

.PARAMETER AppFolder
    Where the editor goes. Default G:\Apps\SqlCatalog.

.PARAMETER ConfigFolder
    Override the settings folder SqlCatalog would use.

.PARAMETER Preview
    Show what would happen; change nothing.

.PARAMETER Force
    Replace settings marked Edited or Differs (they stay in the backup).

.PARAMETER SettingsOnly
    Install only the settings, not the editor.

.PARAMETER StateFolder
    Where the record of the last install (_installed\settings) and
    update-history.log go. Default: AppFolder.

.PARAMETER PassThru
    Output one word at the end, for the guided scripts: Done, NothingToDo,
    Blocked or Preview.

.NOTES
    2026-12-04  LDB/Claude - Original (from SqlDance's Install-VmPackage.ps1)
#>
[CmdletBinding()]
param(
    [string]$Package,
    [string]$AppFolder = 'G:\Apps\SqlCatalog',
    [string]$ConfigFolder,
    [switch]$Preview,
    [switch]$Force,
    [switch]$SettingsOnly,
    [string]$StateFolder,
    [switch]$PassThru
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
if (-not $StateFolder) { $StateFolder = $AppFolder }

# One word for the guided scripts (only with -PassThru)
function Out-Result([string]$Word) { if ($PassThru) { Write-Output $Word } }

# --- Helpers ------------------------------------------------------------------

# Same content? Text files ignore line endings and a UTF-8 BOM, so a file
# that only went through Git's CRLF conversion does not count as changed.
$TextExt = @('.json', '.md', '.txt', '.sql', '.ps1', '.xml', '.config')
function Test-SameContent([string]$A, [string]$B) {
    if ($TextExt -contains [IO.Path]::GetExtension($A).ToLowerInvariant()) {
        $ta = [IO.File]::ReadAllText($A).TrimStart([char]0xFEFF).Replace("`r`n", "`n")
        $tb = [IO.File]::ReadAllText($B).TrimStart([char]0xFEFF).Replace("`r`n", "`n")
        return $ta -ceq $tb
    }
    $fa = Get-Item -LiteralPath $A
    $fb = Get-Item -LiteralPath $B
    if ($fa.Length -ne $fb.Length) { return $false }
    return (Get-FileHash -LiteralPath $A).Hash -eq (Get-FileHash -LiteralPath $B).Hash
}

# One row per file in the package folder: New, Changed or Same
function Get-Plan([string]$SourceRoot, [string]$TargetRoot) {
    if (-not (Test-Path -LiteralPath $SourceRoot)) { return @() }
    $src = (Resolve-Path -LiteralPath $SourceRoot).ProviderPath.TrimEnd('\')
    foreach ($f in Get-ChildItem -LiteralPath $src -Recurse -File -Force) {
        $rel    = $f.FullName.Substring($src.Length + 1)
        $target = Join-Path $TargetRoot $rel
        $action = if (-not (Test-Path -LiteralPath $target))      { 'New' }
                  elseif (Test-SameContent $f.FullName $target)   { 'Same' }
                  else                                            { 'Changed' }
        [pscustomobject]@{ Rel = $rel; Source = $f.FullName; Target = $target; Action = $action }
    }
}

function Copy-Planned($Rows) {
    foreach ($r in $Rows) {
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $r.Target) | Out-Null
        Copy-Item -LiteralPath $r.Source -Destination $r.Target -Force
    }
}

function Write-Rows([string]$Title, $Rows) {
    if (-not $Rows) { return }
    Write-Host ''
    Write-Host $Title
    foreach ($r in $Rows) { Write-Host ("    {0,-8} {1}" -f $r.Action, $r.Rel) }
}

# --- 1. The package -----------------------------------------------------------

if (-not $Package) {
    $places = @($PSScriptRoot, (Join-Path $env:USERPROFILE 'Downloads'))
    $found  = @(foreach ($p in $places) {
        if (Test-Path -LiteralPath $p) { Get-ChildItem -LiteralPath $p -Filter 'SqlCatalog-Update*.zip' -File }
    })
    if (-not $found) { throw "No SqlCatalog-Update*.zip beside this script or in Downloads. Pass -Package <zip>." }
    $Package = ($found | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}
if (-not (Test-Path -LiteralPath $Package)) { throw "Package not found: $Package" }

$work = Join-Path ([IO.Path]::GetTempPath()) "SqlCatalogUpdate_$Stamp"
try {
    [System.IO.Compression.ZipFile]::ExtractToDirectory($Package, $work)

    $manifestFile = Join-Path $work 'package.json'
    if (-not (Test-Path -LiteralPath $manifestFile)) { throw "$Package is not a SqlCatalog update package (no package.json)." }
    $m = Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json

    Write-Host ''
    Write-Host "Package:  $Package"
    Write-Host "          made $($m.Created) on $($m.BuiltOn), app version $($m.AppVersion)$(if ($m.GitCommit) { ', commit ' + $m.GitCommit })"
    if ($m.SettingsUncommitted) { Write-Host '          (its settings were not yet committed in Git when it was made)' }

    # --- 2. The editor must be closed -----------------------------------------

    $running = @(Get-Process -Name 'SqlCatalog' -ErrorAction SilentlyContinue)
    if ($running) {
        $msg = "SqlCatalog is running (PID $(($running | ForEach-Object Id) -join ', ')). Close it, then run this again."
        if ($Preview) { Write-Warning $msg } else { throw $msg }
    }

    # --- 3. Settings folder, found the way SqlCatalog finds it ----------------

    if ($ConfigFolder) {
        $cfg = $ConfigFolder; $why = '-ConfigFolder'
    } elseif ($env:SQLCATALOG_HOME) {
        $cfg = $env:SQLCATALOG_HOME; $why = '%SQLCATALOG_HOME%'
    } else {
        $cfg = Join-Path $env:APPDATA 'SqlCatalog'; $why = '%APPDATA% default'
    }
    if (-not (Test-Path -LiteralPath $cfg)) {
        if ($Preview) { Write-Host "Would create $cfg" }
        else { New-Item -ItemType Directory -Force -Path $cfg | Out-Null }
    }
    if ($SettingsOnly) { Write-Host "App:      (not installed here -- settings only)" }
    else               { Write-Host "App:      $AppFolder" }
    Write-Host "Settings: $cfg  ($why)"

    # --- 4. Compare -----------------------------------------------------------

    $appPlan = if ($SettingsOnly) { @() } else { @(Get-Plan (Join-Path $work 'app') $AppFolder) }
    $setPlan = @(Get-Plan (Join-Path $work 'settings') $cfg)

    $appTodo = @($appPlan | Where-Object Action -ne 'Same')
    $setTodo = @($setPlan | Where-Object Action -ne 'Same')

    # A settings file that differs: changed in the master (safe to replace), or
    # edited on this VM since the last install? The last install's copy decides.
    $installedRoot = Join-Path $StateFolder '_installed\settings'
    foreach ($r in $setPlan | Where-Object Action -eq 'Changed') {
        $last = Join-Path $installedRoot $r.Rel
        if (-not (Test-Path -LiteralPath $last))     { $r.Action = 'Differs' }
        elseif (-not (Test-SameContent $r.Target $last)) { $r.Action = 'Edited' }
    }
    $setBlocked = @($setPlan | Where-Object { $_.Action -eq 'Edited' -or $_.Action -eq 'Differs' })

    # Files in the settings folder the master copy does not have (kept)
    $cfgFull = if (Test-Path -LiteralPath $cfg) { (Resolve-Path -LiteralPath $cfg).ProviderPath.TrimEnd('\') } else { $cfg }
    $inPackage = @{}
    foreach ($r in $setPlan) { $inPackage[$r.Rel.ToLowerInvariant()] = $true }
    $onlyHere = @(Get-ChildItem -LiteralPath $cfgFull -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object {
        $rel = $_.FullName.Substring($cfgFull.Length + 1)
        if ($_.Name -ieq 'secrets.json' -or $_.Name -ieq 'ui.json' -or $_.Name -like '*.bak' -or $_.Name -like '*.tmp') { return }   # ui.json: this user's window layout
        if (($rel -split '\\') -contains 'deleted') { return }               # the editor's backups of deleted items
        if (-not $inPackage.ContainsKey($rel.ToLowerInvariant())) { [pscustomobject]@{ Action = 'Kept'; Rel = $rel } }
    })

    Write-Rows "App files to copy ($($appTodo.Count) of $($appPlan.Count)):" $appTodo
    Write-Rows "Settings to copy ($($setTodo.Count) of $($setPlan.Count)):" $setTodo
    Write-Rows 'Only on this computer, not in the master copy (kept as they are):' $onlyHere
    if (-not $appTodo -and -not $setTodo) {
        Write-Host ''
        Write-Host 'Nothing to do: this computer already matches the package.'
        Out-Result 'NothingToDo'
        return
    }

    if ($setBlocked) {
        Write-Host ''
        Write-Host "$($setBlocked.Count) settings file(s) marked Edited or Differs above may hold changes made on this computer"
        Write-Host 'that are not in the master copy. Installing would replace them (they would stay in the backup).'
        if ($Force) {
            Write-Host '-Force: they will be replaced.'
        } elseif (-not $Preview) {
            Write-Host 'Stopped: nothing was changed. Either make the same edits in the master copy (SqlCatalog on your PC)'
            Write-Host 'or run again with -Force to replace them.'
            Out-Result 'Blocked'
            return
        }
    }

    if ($Preview) {
        Write-Host ''
        Write-Host 'Preview only: nothing was changed.'
        Out-Result 'Preview'
        return
    }

    # --- 5. Backups -----------------------------------------------------------

    $backupDir = Join-Path $env:APPDATA 'SqlCatalog backups'
    New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
    $backupZip = Join-Path $backupDir "before-update-$Stamp.zip"
    $bz = [System.IO.Compression.ZipFile]::Open($backupZip, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($f in Get-ChildItem -LiteralPath $cfgFull -Recurse -File -Force) {
            $rel = $f.FullName.Substring($cfgFull.Length + 1)
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $bz, $f.FullName, 'settings/' + $rel.Replace('\', '/'), [System.IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $bz.Dispose() }
    Write-Host ''
    Write-Host "Settings backed up to $backupZip"

    $replacing = @($appTodo | Where-Object Action -eq 'Changed')
    if ($replacing) {
        $prev = Join-Path $AppFolder '_previous'
        if (Test-Path -LiteralPath $prev) { Remove-Item -LiteralPath $prev -Recurse -Force }
        foreach ($r in $replacing) {
            $dest = Join-Path $prev $r.Rel
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
            Copy-Item -LiteralPath $r.Target -Destination $dest -Force
        }
        Write-Host "Replaced app files saved in $prev"
    }

    # --- 6. Copy --------------------------------------------------------------

    if (-not $SettingsOnly) { New-Item -ItemType Directory -Force -Path $AppFolder | Out-Null }
    Copy-Planned $appTodo
    Copy-Planned $setTodo
    Write-Host "Copied $($appTodo.Count) app file(s) and $($setTodo.Count) settings file(s)."

    # Record what this install wrote: the next install compares against it
    # to tell a master change (Changed) from an edit made here (Edited)
    if (Test-Path -LiteralPath $installedRoot) { Remove-Item -LiteralPath $installedRoot -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $installedRoot | Out-Null
    Copy-Planned @(Get-Plan (Join-Path $work 'settings') $installedRoot)

    # Keep this installer current: the package carries the latest copy
    $newInstaller = Join-Path $work 'Install-SqlCatalogPackage.ps1'
    if ($PSCommandPath -and (Test-Path -LiteralPath $newInstaller) -and
        -not (Test-SameContent $newInstaller $PSCommandPath)) {
        Copy-Item -LiteralPath $newInstaller -Destination $PSCommandPath -Force
        Write-Host "This installer was updated from the package: $PSCommandPath"
    }
    # ... and the copy in the app folder (the guided VM script runs one from the zip)
    if (-not $SettingsOnly -and (Test-Path -LiteralPath $newInstaller)) {
        $appCopy = Join-Path $AppFolder 'Install-SqlCatalogPackage.ps1'
        if (-not (Test-Path -LiteralPath $appCopy) -or -not (Test-SameContent $newInstaller $appCopy)) {
            Copy-Item -LiteralPath $newInstaller -Destination $appCopy -Force
        }
    }

    # --- 7. History -----------------------------------------------------------

    $line = '{0}  package {1} (made {2}, v{3}{4})  app {5} file(s), settings {6} file(s)  by {7}' -f
        (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), (Split-Path -Leaf $Package), $m.Created, $m.AppVersion,
        $(if ($m.GitCommit) { ', ' + $m.GitCommit } else { '' }), $appTodo.Count, $setTodo.Count, "$env:USERDOMAIN\$env:USERNAME"
    New-Item -ItemType Directory -Force -Path $StateFolder | Out-Null
    Add-Content -LiteralPath (Join-Path $StateFolder 'update-history.log') -Value $line -Encoding ASCII

    Write-Host ''
    Write-Host 'Done.'
    Out-Result 'Done'
}
finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
}
