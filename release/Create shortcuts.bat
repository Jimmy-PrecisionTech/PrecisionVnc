@echo off
rem Adds PrecisionVnc to the Start menu and the desktop.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Create shortcuts.ps1"
pause
