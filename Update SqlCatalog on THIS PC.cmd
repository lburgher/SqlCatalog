@echo off
rem ==================================================================
rem  Update SqlCatalog on THIS PC.cmd
rem  Guided SqlCatalog update, part 1 of 2 (Larry's PC).
rem  Runs tools\Update-SqlCatalogThisPC.ps1. A Desktop shortcut to this
rem  file is made the first time.
rem  2026-12-04  LDB/Claude - Original
rem ==================================================================
title Update SqlCatalog - part 1 of 2 - this PC
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Update-SqlCatalogThisPC.ps1"
echo.
pause
