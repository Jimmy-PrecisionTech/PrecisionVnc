# PrecisionVnc - remote desktop viewer for Macs and VNC servers
# Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
# SPDX-License-Identifier: MIT
# Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

# Starts PrecisionVnc inside Windows PowerShell's (signed) .NET runtime, which
# Smart App Control allows, instead of running an unsigned .exe.
# Optional argument: server address, e.g.  .\PrecisionVnc.ps1 192.168.1.10:1
param([string]$Server)
# Release layout: DLL next to this script. Source checkout: DLL in bin\ after build.bat.
$dll = Join-Path $PSScriptRoot 'PrecisionVnc.dll'
if (-not (Test-Path $dll)) { $dll = Join-Path $PSScriptRoot 'bin\PrecisionVnc.dll' }
if (-not (Test-Path $dll)) {
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show("PrecisionVnc.dll not found. In a source checkout, run build.bat first.", "PrecisionVnc") | Out-Null
    exit 1
}
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll))
$main = $asm.GetType('PrecisionVnc.Program').GetMethod('Main', [Reflection.BindingFlags]'Static,NonPublic,Public')
[string[]]$argv = @()
if ($Server) { $argv = @($Server) }
$invokeArgs = New-Object 'object[]' 1
$invokeArgs[0] = $argv
$main.Invoke($null, $invokeArgs) | Out-Null
