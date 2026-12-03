@echo off
rem ---------------------------------------------------------------
rem  Build the installer and portable zip from the sources here.
rem  Output goes to WH_BUILD (default: the _build folder next to repo).
rem  This file must stay pure ASCII (cmd.exe mangles UTF-8 in .bat).
rem ---------------------------------------------------------------
setlocal
set "SRC=%~dp0"
cd /d "%SRC%"

where python >nul 2>nul
if errorlevel 1 (
  echo [ERROR] python not found in PATH.
  pause
  exit /b 1
)

python build_all.py
if errorlevel 1 (
  echo.
  echo [ERROR] build failed.
  pause
  exit /b 1
)

echo.
echo Done.
pause
