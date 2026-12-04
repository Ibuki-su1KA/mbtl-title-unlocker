@echo off
rem MELTY BLOOD: TYPE LUMINA title unlocker - double click launcher.
rem Keep this file ASCII only: cmd.exe handles UTF-8 poorly, the Chinese UI lives in the .ps1.
setlocal
chcp 65001 >nul
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Unlock-Titles.ps1" %*
if errorlevel 1 pause
endlocal
