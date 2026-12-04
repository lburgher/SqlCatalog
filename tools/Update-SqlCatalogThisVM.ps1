<#
.SYNOPSIS
    Guided SqlCatalog update, PART 2 of 2: on a VM.

.DESCRIPTION
    Travels inside SqlCatalog-Update.zip. "Update SqlCatalog on the VM.cmd"
    (on the VM's Desktop) finds the newest zip, takes this script out of
    it and runs it with -Package. One step at a time:

      1. Shows when and where the update file was made; if it is more
         than a day old, asks whether to use it anyway
      2. The SqlCatalog editor must be closed (waits until it is)
      3. Installs: the editor into G:\Apps\SqlCatalog, the settings into
         %APPDATA%\SqlCatalog (Install-SqlCatalogPackage.ps1, from the
         same zip). If a settings file was changed on this VM, asks before
         replacing it (a backup is made first).
      4. Puts a "SqlCatalog" shortcut on the Desktop (first time), and
         offers to start SqlCatalog -- the first start moves this VM's SQL
         passwords over from SqlDance, so nothing has to be typed again.

.PARAMETER Package
    The update zip. Default: the newest SqlCatalog-Update*.zip on the
    Desktop, in Downloads or beside this script.

.PARAMETER AppFolder
    Where the editor goes. Default G:\Apps\SqlCatalog.

.NOTES
    2026-12-04  LDB/Claude - Original (from SqlDance's Update-ThisVM.ps1)
#>
[CmdletBinding()]
param(
    [string]$Package,
    [string]$AppFolder = 'G:\Apps\SqlCatalog'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# --- Helpers ------------------------------------------------------------------

function Show-Title([string]$Text) {
    Write-Host ''
    Write-Host ('=' * 66) -ForegroundColor Cyan
    Write-Host "  $Text" -ForegroundColor Cyan
    Write-Host ('=' * 66) -ForegroundColor Cyan
}
function Show-Step([int]$N, [int]$Of, [string]$Text) {
    Write-Host ''
    Write-Host ''
    Write-Host "--- STEP $N of $Of :  $Text ---" -ForegroundColor Cyan
    Write-Host ''
}
function Say([string]$Text)  { Write-Host "  $Text" }
function Good([string]$Text) { Write-Host "  OK: $Text" -ForegroundColor Green }
function Note([string]$Text) { Write-Host "  $Text" -ForegroundColor Yellow }
function Ask-YesNo([string]$Question) {
    while ($true) {
        $a = (Read-Host "  $Question  Type Y or N, then press Enter").Trim()
        if ($a -match '^(y|yes)$') { return $true }
        if ($a -match '^(n|no)$')  { return $false }
        Note 'Please type Y or N.'
    }
}
function Wait-SqlCatalogClosed {
    while (Get-Process -Name 'SqlCatalog' -ErrorAction SilentlyContinue) {
        Note 'SqlCatalog is open on this VM.'
        Read-Host '  Please close it, then press Enter' | Out-Null
    }
    Good 'SqlCatalog is closed.'
}
function Stop-WithProblem([string]$Message) {
    Write-Host ''
    Write-Host "  PROBLEM: $Message" -ForegroundColor Red
    Write-Host ''
    Say 'Nothing more was done. A screenshot of this window is all Claude needs.'
    exit 1
}
function Read-ZipEntry([string]$ZipPath, [string]$Entry, [string]$SaveTo) {
    $a = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
    try {
        $e = $a.GetEntry($Entry)
        if (-not $e) { return $null }
        if ($SaveTo) {
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($e, $SaveTo, $true)
            return $SaveTo
        }
        $r = New-Object System.IO.StreamReader($e.Open())
        try { return $r.ReadToEnd() } finally { $r.Dispose() }
    } finally { $a.Dispose() }
}

# --- Start --------------------------------------------------------------------

Show-Title "Update SqlCatalog  --  PART 2 of 2:  on the VM ($env:COMPUTERNAME)"

# --- 1. The update file -------------------------------------------------------

Show-Step 1 4 'Check the update file'
if (-not $Package) {
    $places = @([Environment]::GetFolderPath('Desktop'), (Join-Path $env:USERPROFILE 'Downloads'), $PSScriptRoot) |
              Where-Object { $_ -and (Test-Path -LiteralPath $_) }
    $found = @(Get-ChildItem -LiteralPath $places -Filter 'SqlCatalog-Update*.zip' -File -ErrorAction SilentlyContinue)
    if (-not $found) { Stop-WithProblem 'No SqlCatalog-Update.zip on the Desktop or in Downloads. Copy it here from your PC first.' }
    $Package = ($found | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}
if (-not (Test-Path -LiteralPath $Package)) { Stop-WithProblem "The update file is not there: $Package" }

$manifestText = Read-ZipEntry $Package 'package.json' $null
if (-not $manifestText) { Stop-WithProblem "$Package is not a SqlCatalog update file." }
$m = $manifestText | ConvertFrom-Json

Say "File:  $Package"
Say "Made:  $($m.Created)  on $($m.BuiltOn)"
try {
    $made = [DateTimeOffset]::ParseExact($m.Created, 'yyyy-MM-dd HH:mm:ss zzz', [Globalization.CultureInfo]::InvariantCulture)
    $age  = [DateTimeOffset]::Now - $made
    if ($age.TotalHours -gt 24) {
        Write-Host ''
        Note ("This update file is {0:N0} day(s) old." -f [math]::Floor($age.TotalDays))
        Note 'If you just made a new one on your PC, the new one did not get copied here.'
        if (-not (Ask-YesNo 'Use this older file anyway?')) {
            Write-Host ''
            Say 'Stopped: nothing was changed. Copy the new SqlCatalog-Update.zip to this Desktop'
            Say '(choose "Replace" when Windows asks), then double-click "Update SqlCatalog on the VM" again.'
            exit 0
        }
    } else {
        Good 'The update file is recent.'
    }
} catch {
    # Date not readable: carry on, it is only a check
}

# --- 2. Close SQL Dance -------------------------------------------------------

Show-Step 2 4 'Close SqlCatalog'
Wait-SqlCatalogClosed

# --- 3. Install ---------------------------------------------------------------

Show-Step 3 4 'Install the update'
$installer = Join-Path $env:TEMP 'SqlCatalog-Install-Package.ps1'
if (-not (Read-ZipEntry $Package 'Install-SqlCatalogPackage.ps1' $installer)) {
    Stop-WithProblem 'The update file has no installer in it. Make a new one on your PC.'
}
$common = @{ Package = $Package; AppFolder = $AppFolder; PassThru = $true }
try {
    $result = & $installer @common | Select-Object -Last 1
    if ($result -eq 'Blocked') {
        Write-Host ''
        Note 'Some settings on this VM were changed HERE, not in the master copy on your PC (listed above).'
        Say  'If you do not remember changing settings on the VM, it is usually safe to replace them.'
        Say  'A backup of this VM''s settings is made before anything is replaced.'
        Write-Host ''
        if (Ask-YesNo 'Replace them with the master copy?') {
            $result = & $installer @common -Force | Select-Object -Last 1
        } else {
            Write-Host ''
            Say 'Stopped: nothing was changed.'
            Say 'If those changes on the VM matter: make the same changes in SqlCatalog on your PC'
            Say '(the master copy), then make a new update file.'
            exit 0
        }
    }
} catch {
    Stop-WithProblem "Installing failed: $($_.Exception.Message)"
}

Write-Host ''
switch ($result) {
    'Done'        { Good 'SqlCatalog on this VM is up to date.' }
    'NothingToDo' { Good 'This VM already had this update.' }
    default       { Note "The install ended with: $result" }
}

# --- 4. Shortcut and first start ----------------------------------------------

Show-Step 4 4 'Start SqlCatalog'
$exe = Join-Path $AppFolder 'SqlCatalog.exe'
try {
    $lnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'SqlCatalog.lnk'
    if ((Test-Path -LiteralPath $exe) -and -not (Test-Path -LiteralPath $lnk)) {
        $ws = New-Object -ComObject WScript.Shell
        $s = $ws.CreateShortcut($lnk)
        $s.TargetPath       = $exe
        $s.WorkingDirectory = $AppFolder
        $s.Description      = 'SqlCatalog: SQL instances and passwords for all apps'
        $s.Save()
        Good 'A "SqlCatalog" shortcut is now on the Desktop.'
    }
} catch { }

if (($result -eq 'Done' -or $result -eq 'NothingToDo') -and (Test-Path -LiteralPath $exe)) {
    Say 'Starting SqlCatalog once moves this VM''s SQL passwords over from SqlDance'
    Say '(nothing to type). It shows what it moved. Do this BEFORE the next SqlDance run.'
    Write-Host ''
    if (Ask-YesNo 'Start SqlCatalog now?') {
        Start-Process -FilePath $exe -WorkingDirectory $AppFolder
        Good 'SqlCatalog is starting.'
    }
}
Write-Host ''
Say 'All done. You can close this window.'
Write-Host ''
