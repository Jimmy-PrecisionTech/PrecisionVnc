@echo off
rem PrecisionVnc - remote desktop viewer for Macs and VNC servers
rem Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
rem SPDX-License-Identifier: MIT
rem Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.
rem Launches PrecisionVnc without a console window (works even if Smart App Control blocks the .exe).
start "" powershell.exe -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File "%~dp0PrecisionVnc.ps1" %*
