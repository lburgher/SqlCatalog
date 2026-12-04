<#
.SYNOPSIS
    Guided SqlCatalog update, PART 1 of 2: on Larry's PC.

.DESCRIPTION
    Started by "Update SqlCatalog on THIS PC.cmd" (in R:\Apps\SqlCatalog,
    and a shortcut on the Desktop). One step at a time:

      1. The SqlCatalog editor must be closed (waits until it is)
      2. Makes the update file ($Package\SqlCatalog-Update.zip) with
         New-SqlCatalogPackage.ps1: the published editor plus the master
         settings (never passwords)
      3. This PC's settings. Recommended: SqlCatalog on this PC uses the
         master copy (R:\Apps\SqlCatalog\settings) directly, through the
         SQLCATALOG_HOME environment variable -- then what you save in the
         editor goes straight into the master copy (and Git). Asked once.
         If you'd rather not, the master copy is copied to %APPDATA%\SqlCatalog.
      4. Offers to start SqlCatalog (the first start moves this PC's SQL
         passwords over from SqlDance), and puts a shortcut on the Desktop.
      5. Opens the $Package folder, which holds the 2 files the VM needs,
         and says how to copy them across.

.NOTES
    2026-12-04  LDB/Claude - Original (from SqlDance's Update-ThisPC.ps1)
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$ScriptDir   = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$RepoRoot    = Split-Path -Parent $ScriptDir
$Deliverable = Join-Path $RepoRoot '$Deliverable'
$PackageDir  = Join-Path $RepoRoot '$Package'
$Master      = Join-Path $RepoRoot 'settings'
$Zip         = Join-Path $PackageDir 'SqlCatalog-Update.zip'
$Exe         = Join-Path $Deliverable 'SqlCatalog.exe'
$VmCmdName   = 'Update SqlCatalog on the VM.cmd'
$PcCmd       = Join-Path $RepoRoot 'Update SqlCatalog on THIS PC.cmd'
$StateFolder = Join-Path $env:LOCALAPPDATA 'SqlCatalog\install-state'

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
function Stop-WithProblem([string]$Message) {
    Write-Host ''
    Write-Host "  PROBLEM: $Message" -ForegroundColor Red
    Write-Host ''
    Say 'Nothing more was done. A screenshot of this window is all Claude needs.'
    exit 1
}
function Same-Folder([string]$A, [string]$B) {
    if (-not $A -or -not $B) { return $false }
    try {
        $fa = [IO.Path]::GetFullPath($A).TrimEnd('\')
        $fb = [IO.Path]::GetFullPath($B).TrimEnd('\')
        return $fa -ieq $fb
    } catch { return $false }
}

# --- Start --------------------------------------------------------------------

Show-Title 'Update SqlCatalog  --  PART 1 of 2:  on THIS PC'
Say 'This gets the newest SqlCatalog ready for the VM, and sets up this PC.'
Say 'Just follow the prompts.'

# --- 1. Close the editor ------------------------------------------------------

Show-Step 1 5 'Close SqlCatalog'
while (Get-Process -Name 'SqlCatalog' -ErrorAction SilentlyContinue) {
    Note 'SqlCatalog is open on this computer.'
    Read-Host '  Please close it, then press Enter' | Out-Null
}
Good 'SqlCatalog is closed.'

# --- 2. Make the update file --------------------------------------------------

Show-Step 2 5 'Make the update file'
if (-not (Test-Path -LiteralPath $Exe)) {
    Stop-WithProblem "There is no published SqlCatalog in $Deliverable. In Visual Studio: right-click SqlCatalog.App > Publish, then run this again."
}
try {
    & (Join-Path $ScriptDir 'New-SqlCatalogPackage.ps1')
} catch {
    Stop-WithProblem "Making the update file failed: $($_.Exception.Message)"
}
Good 'The update file is made.'

# --- 3. This PC's settings ----------------------------------------------------

Show-Step 3 5 'Settings on this PC'
$current = [Environment]::GetEnvironmentVariable('SQLCATALOG_HOME', 'User')
if (Same-Folder $current $Master) {
    Good "This PC uses the master copy directly ($Master)."
    Say  'What you save in SqlCatalog here goes straight into it. Nothing to copy.'
} else {
    Say 'Recommended: let SqlCatalog on this PC use the master copy directly:'
    Say "    $Master"
    Say 'Then whatever you change in the SqlCatalog editor here IS the master copy'
    Say '(commit it in Git when convenient), and the VMs get it from the update file.'
    Say 'Passwords are not affected: they always stay in %APPDATA%\SqlCatalog.'
    Write-Host ''
    if (Ask-YesNo 'Use the master copy directly on this PC?') {
        [Environment]::SetEnvironmentVariable('SQLCATALOG_HOME', $Master, 'User')
        $env:SQLCATALOG_HOME = $Master
        Good "SQLCATALOG_HOME is now $Master (for your Windows user)."
        Note 'Close and reopen Visual Studio (and SqlDance) so they see it.'
    } else {
        Say 'Then the master copy is copied to %APPDATA%\SqlCatalog instead.'
        $installer = Join-Path $ScriptDir 'Install-SqlCatalogPackage.ps1'
        $common = @{ Package = $Zip; SettingsOnly = $true; StateFolder = $StateFolder; PassThru = $true }
        try {
            $result = & $installer @common | Select-Object -Last 1
            if ($result -eq 'Blocked') {
                Write-Host ''
                Note 'Some settings on this PC differ from the master copy (listed above).'
                if (Ask-YesNo 'Replace them with the master copy? (a backup is made first)') {
                    $result = & $installer @common -Force | Select-Object -Last 1
                } else { $result = 'Skipped' }
            }
        } catch {
            Stop-WithProblem "Installing the settings on this PC failed: $($_.Exception.Message)"
        }
        switch ($result) {
            'Done'        { Good 'This PC now has the newest settings.' }
            'NothingToDo' { Good 'This PC already had the newest settings.' }
            'Skipped'     { Note 'This PC''s settings were left as they were.' }
            default       { Note "The settings step ended with: $result" }
        }
    }
}

# --- 4. Start SqlCatalog here -------------------------------------------------

Show-Step 4 5 'SqlCatalog on this PC'
try {
    $lnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'SqlCatalog.lnk'
    if (-not (Test-Path -LiteralPath $lnk)) {
        $ws = New-Object -ComObject WScript.Shell
        $s = $ws.CreateShortcut($lnk)
        $s.TargetPath       = $Exe
        $s.WorkingDirectory = $Deliverable
        $s.Description      = 'SqlCatalog: SQL instances and passwords for all apps'
        $s.Save()
        Good 'A "SqlCatalog" shortcut is now on your Desktop.'
    }
} catch { }
Say 'The first start of SqlCatalog moves this PC''s SQL passwords over from SqlDance'
Say '(nothing to type) and shows what it moved.'
Write-Host ''
if (Ask-YesNo 'Start SqlCatalog now?') {
    Start-Process -FilePath $Exe -WorkingDirectory $Deliverable
    Good 'SqlCatalog is starting.'
}

# --- 5. Ready for the VM ------------------------------------------------------

Show-Step 5 5 'Get the update ready for the VM'
try {
    Copy-Item -LiteralPath (Join-Path $ScriptDir $VmCmdName) -Destination (Join-Path $PackageDir $VmCmdName) -Force
} catch {
    Stop-WithProblem "Could not copy '$VmCmdName' into $PackageDir : $($_.Exception.Message)"
}
Start-Process explorer.exe -ArgumentList "`"$PackageDir`""

Say 'A folder window has opened. It holds these 2 files:'
Write-Host ''
Write-Host '        SqlCatalog-Update.zip'       -ForegroundColor White
Write-Host "        $VmCmdName"                  -ForegroundColor White
Write-Host ''
Say 'Now:'
Say '  1. Click in that folder window. Press Ctrl+A (select both), then Ctrl+C (copy).'
Say '  2. Switch to the VM (Remote Desktop) and click on its Desktop.'
Say '  3. Press Ctrl+V (paste). If Windows asks, choose "Replace".'
Say '  4. On the VM, double-click  "Update SqlCatalog on the VM".'
Say '     It walks you through the rest.'
Write-Host ''
Note 'When SqlDance is updated too: update SqlCatalog on the VM FIRST, then SqlDance.'

# --- Extras -------------------------------------------------------------------

try {
    $desktop = [Environment]::GetFolderPath('Desktop')
    $lnk = Join-Path $desktop 'Update SqlCatalog on THIS PC.lnk'
    if ((Test-Path -LiteralPath $PcCmd) -and -not (Test-Path -LiteralPath $lnk)) {
        $ws = New-Object -ComObject WScript.Shell
        $s = $ws.CreateShortcut($lnk)
        $s.TargetPath       = $PcCmd
        $s.WorkingDirectory = $RepoRoot
        $s.Description      = 'SqlCatalog update, part 1 of 2 (this PC)'
        $s.Save()
        Write-Host ''
        Good 'A shortcut "Update SqlCatalog on THIS PC" is now on your Desktop, for next time.'
    }
} catch { }

try {
    $st = & git -C $RepoRoot status --porcelain -- settings 2>$null
    if ($LASTEXITCODE -eq 0 -and $st) {
        Write-Host ''
        Note 'Reminder for later (no rush): the settings folder has changes not yet committed in Git.'
    }
} catch { }

Write-Host ''
