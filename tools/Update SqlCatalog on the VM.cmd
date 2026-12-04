@echo off
rem ==================================================================
rem  Update SqlCatalog on the VM.cmd
rem  Guided SqlCatalog update, part 2 of 2 (a VM). Keep it on the VM's
rem  Desktop. It finds the newest SqlCatalog-Update*.zip (beside this
rem  file, on the Desktop or in Downloads), takes Update-SqlCatalogThisVM.ps1 out
rem  of the zip and runs it, so the steps are always the newest ones.
rem  2026-12-04  LDB/Claude - Original (from SqlDance's)
rem ==================================================================
title Update SqlCatalog - part 2 of 2 - this VM
powershell -NoProfile -ExecutionPolicy Bypass -Command "& { $places = @('%~dp0', [Environment]::GetFolderPath('Desktop'), (Join-Path $env:USERPROFILE 'Downloads')) | Where-Object { Test-Path -LiteralPath $_ }; $z = Get-ChildItem -LiteralPath $places -Filter 'SqlCatalog-Update*.zip' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1; if (-not $z) { Write-Host ''; Write-Host '  PROBLEM: SqlCatalog-Update.zip is not on the Desktop or in Downloads.' -ForegroundColor Red; Write-Host '  Copy it here from your PC first.'; exit 1 }; Add-Type -AssemblyName System.IO.Compression.FileSystem; $t = Join-Path $env:TEMP 'SqlCatalog-Update-ThisVM.ps1'; $a = [IO.Compression.ZipFile]::OpenRead($z.FullName); try { $e = $a.GetEntry('Update-SqlCatalogThisVM.ps1'); if ($e) { [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $t, $true) } } finally { $a.Dispose() }; if (-not $e) { Write-Host ''; Write-Host '  PROBLEM: that SqlCatalog-Update.zip is an older kind. Make a new one on your PC.' -ForegroundColor Red; exit 1 }; & $t -Package $z.FullName }"
echo.
pause
