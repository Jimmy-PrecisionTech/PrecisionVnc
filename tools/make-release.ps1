# PrecisionVnc - remote desktop viewer for Macs and VNC servers
# Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
# SPDX-License-Identifier: MIT
# Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

# Builds PrecisionVnc and packages dist\PrecisionVnc-<version>.zip
# Usage: powershell -ExecutionPolicy Bypass -File tools\make-release.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

cmd /c "`"$root\build.bat`""
if ($LASTEXITCODE -ne 0) { throw "build.bat failed" }

$dllBytes = [IO.File]::ReadAllBytes("$root\bin\PrecisionVnc.dll")
$v = [Reflection.Assembly]::Load($dllBytes).GetName().Version
$version = "$($v.Major).$($v.Minor).$($v.Build)"

$dist = Join-Path $root 'dist'
$stage = Join-Path $dist "PrecisionVnc-$version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

Copy-Item "$root\bin\PrecisionVnc.dll" $stage
Copy-Item "$root\PrecisionVnc.ps1" $stage
Copy-Item "$root\PrecisionVnc.bat" $stage
Copy-Item "$root\assets\PrecisionVnc.ico" $stage
Copy-Item "$root\LICENSE" (Join-Path $stage 'LICENSE.txt')
Copy-Item "$root\release\Create shortcuts.ps1" $stage
Copy-Item "$root\release\Create shortcuts.bat" $stage
$readme = [IO.File]::ReadAllText("$root\release\README.txt").Replace('{VERSION}', $version)
[IO.File]::WriteAllText("$stage\README.txt", $readme.Replace("`r`n", "`n").Replace("`n", "`r`n"))

$zip = Join-Path $dist "PrecisionVnc-$version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)

"Created $zip"
Get-ChildItem $stage | ForEach-Object { "  $($_.Name)  ($($_.Length) bytes)" }
