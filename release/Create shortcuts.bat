@echo off
rem PrecisionVnc - remote desktop viewer for Macs and VNC servers
rem Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
rem SPDX-License-Identifier: MIT
rem Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.
rem Adds PrecisionVnc to the Start menu and the desktop.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Create shortcuts.ps1"
pause
