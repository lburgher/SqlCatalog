<#
.SYNOPSIS
    Builds the SqlCatalog update package: the published editor plus the
    master settings, in one zip. Never any passwords.

.DESCRIPTION
    The publish runs it for you (target MakeUpdatePackageAfterPublish in
    SqlCatalog.App.csproj); "Update SqlCatalog on THIS PC" runs it too.

    The zip ($Package\SqlCatalog-Update.zip beside the solution) holds:

        app\                              the publish folder ($Deliverable),
                                          except zips, password files, backups
        settings\                         the master settings (settings\ in the repo):
                                          sqlinstances\, apps\, colors.json
                                          (not README.md, secrets.json, *.bak, deleted\)
        package.json                      what is in it: version, when, which commit
        Install-SqlCatalogPackage.ps1     the installer
        Update-SqlCatalogThisVM.ps1       the guided VM update ("Update SqlCatalog on
                                          the VM.cmd" takes it out of the zip and runs it)

.PARAMETER RepoRoot
    The SqlCatalog solution folder. Default: the parent of this script's folder.

.PARAMETER DeliverableFolder
    The publish folder. Default: <RepoRoot>\$Deliverable.

.PARAMETER OutputFolder
    Where the zip is written. Default: <RepoRoot>\$Package (git-ignored).

.NOTES
    2026-12-04  LDB/Claude - Original (from SqlDance's New-VmPackage.ps1)
#>
[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$DeliverableFolder,
    [string]$OutputFolder,
    [string]$PackageName = 'SqlCatalog-Update.zip'
)

$ErrorActionPreference = 'Stop'

# Worked out here, not in param(): Windows PowerShell 5.1 leaves $PSScriptRoot empty there
$ScriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $RepoRoot) { $RepoRoot = Split-Path -Parent $ScriptDir }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Never packaged
$AppExclude      = @('*.zip', '*.sqlsecrets', '*.sdsecrets', 'secrets.json', '*.bak', '*.tmp', '*.pdb')
$SettingsExclude = @('README.md', 'secrets.json', '*.bak', '*.tmp', '*.sqlsecrets', '*.sdsecrets')

if (-not $DeliverableFolder) { $DeliverableFolder = Join-Path $RepoRoot '$Deliverable' }
if (-not $OutputFolder)      { $OutputFolder      = Join-Path $RepoRoot '$Package' }
$SettingsFolder = Join-Path $RepoRoot 'settings'
$Installer      = Join-Path $ScriptDir 'Install-SqlCatalogPackage.ps1'
$VmGuide        = Join-Path $ScriptDir 'Update-SqlCatalogThisVM.ps1'
$Exe            = Join-Path $DeliverableFolder 'SqlCatalog.exe'

if (-not (Test-Path -LiteralPath $Exe))            { throw "No SqlCatalog.exe in $DeliverableFolder -- publish SqlCatalog.App first." }
if (-not (Test-Path -LiteralPath $SettingsFolder)) { throw "No settings folder at $SettingsFolder." }
if (-not (Test-Path -LiteralPath $Installer))      { throw "Install-SqlCatalogPackage.ps1 is missing from $ScriptDir." }
if (-not (Test-Path -LiteralPath $VmGuide))        { throw "Update-SqlCatalogThisVM.ps1 is missing from $ScriptDir." }

function Get-PackageFiles([string]$Root, [string[]]$Exclude, [string]$Prefix) {
    $rootFull = (Resolve-Path -LiteralPath $Root).ProviderPath.TrimEnd('\')
    Get-ChildItem -LiteralPath $rootFull -Recurse -File -Force | Where-Object {
        $name = $_.Name
        $rel  = $_.FullName.Substring($rootFull.Length + 1)
        -not ($Exclude | Where-Object { $name -like $_ }) -and
        -not (($rel -split '\\') -contains 'deleted')                 # editor's backups of deleted items
    } | ForEach-Object {
        [pscustomobject]@{
            File  = $_.FullName
            Entry = $Prefix + $_.FullName.Substring($rootFull.Length + 1).Replace('\', '/')
        }
    }
}

$appFiles      = @(Get-PackageFiles $DeliverableFolder $AppExclude      'app/')
$settingsFiles = @(Get-PackageFiles $SettingsFolder    $SettingsExclude 'settings/')

$exeInfo = Get-Item -LiteralPath $Exe
$commit  = $null
$settingsUncommitted = $null
try {
    $c = & git -C $RepoRoot rev-parse --short HEAD 2>$null
    if ($LASTEXITCODE -eq 0 -and $c) {
        $commit = "$c".Trim()
        $st = & git -C $RepoRoot status --porcelain -- settings 2>$null
        $settingsUncommitted = [bool]$st
    }
} catch { }

$manifest = [ordered]@{
    Package             = 'SqlCatalog update'
    Created             = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss zzz')
    BuiltOn             = $env:COMPUTERNAME
    BuiltBy             = "$env:USERDOMAIN\$env:USERNAME"
    AppVersion          = $exeInfo.VersionInfo.ProductVersion
    ExeWritten          = $exeInfo.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
    GitCommit           = $commit
    SettingsUncommitted = $settingsUncommitted
    AppFiles            = $appFiles.Count
    SettingsFiles       = $settingsFiles.Count
}

New-Item -ItemType Directory -Force -Path $OutputFolder | Out-Null
$final = Join-Path $OutputFolder $PackageName
$temp  = "$final.tmp"
if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force }

$zip = [System.IO.Compression.ZipFile]::Open($temp, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    $level = [System.IO.Compression.CompressionLevel]::Optimal
    foreach ($f in $appFiles + $settingsFiles) {
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.File, $f.Entry, $level)
    }
    [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $Installer, 'Install-SqlCatalogPackage.ps1', $level)
    [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $VmGuide,   'Update-SqlCatalogThisVM.ps1',   $level)

    $entry  = $zip.CreateEntry('package.json')
    $writer = New-Object System.IO.StreamWriter($entry.Open(), (New-Object System.Text.UTF8Encoding($false)))
    try     { $writer.Write(($manifest | ConvertTo-Json)) }
    finally { $writer.Dispose() }
}
finally {
    $zip.Dispose()
}
Move-Item -LiteralPath $temp -Destination $final -Force

$sizeMb = [math]::Round((Get-Item -LiteralPath $final).Length / 1MB, 1)
Write-Host ''
Write-Host "SqlCatalog package: $final  ($sizeMb MB)"
Write-Host "  Version $($manifest.AppVersion), exe written $($manifest.ExeWritten)"
Write-Host "  $($appFiles.Count) app file(s), $($settingsFiles.Count) settings file(s)"
if ($commit) { Write-Host "  Commit $commit" }
if ($settingsUncommitted) {
    Write-Warning "settings\ has uncommitted changes. They are in the package; commit them so Git matches what the VMs get."
}
