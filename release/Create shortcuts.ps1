# PrecisionVnc - remote desktop viewer for Macs and VNC servers
# Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
# SPDX-License-Identifier: MIT
# Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

# Creates PrecisionVnc shortcuts (Start menu + desktop) pointing at this folder.
# Run again if you move the folder.
$dir = $PSScriptRoot
$ps = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
$shell = New-Object -ComObject WScript.Shell
$targets = @(
    (Join-Path ([Environment]::GetFolderPath('Programs')) 'PrecisionVnc.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Desktop')) 'PrecisionVnc.lnk')
)
foreach ($lnk in $targets) {
    $s = $shell.CreateShortcut($lnk)
    $s.TargetPath = $ps
    $s.Arguments = "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$dir\PrecisionVnc.ps1`""
    $s.WorkingDirectory = $dir
    $s.WindowStyle = 7
    $s.IconLocation = "$dir\PrecisionVnc.ico,0"
    $s.Description = 'PrecisionVnc - remote desktop viewer for Macs and VNC servers'
    $s.Save()
    "Created $lnk"
}
