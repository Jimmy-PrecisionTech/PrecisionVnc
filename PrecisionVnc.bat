@echo off
rem Launches PrecisionVnc without a console window (works even if Smart App Control blocks the .exe).
start "" powershell.exe -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File "%~dp0PrecisionVnc.ps1" %*
