@echo off
rem MELTY BLOOD: TYPE LUMINA title unlocker - graphical launcher.
setlocal
cd /d "%~dp0"
if not exist "bin\MBTLSaveGui.exe" (
  echo bin\MBTLSaveGui.exe not found. Run build.ps1 first.
  pause
  exit /b 1
)
start "" "bin\MBTLSaveGui.exe"
endlocal