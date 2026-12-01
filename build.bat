@echo off
rem PrecisionVnc - remote desktop viewer for Macs and VNC servers
rem Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
rem SPDX-License-Identifier: MIT
rem Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.
rem Builds PrecisionVnc with the C# compiler included in Windows (.NET Framework 4.x).
rem The program is built as a DLL and started through PowerShell (see PrecisionVnc.ps1),
rem because Smart App Control blocks unsigned, self-built .exe files.
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo Could not find csc.exe from .NET Framework 4.x
  exit /b 1
)
if not exist bin mkdir bin
if exist bin\PrecisionVnc.exe del bin\PrecisionVnc.exe
"%CSC%" /nologo /target:library /optimize+ /out:bin\PrecisionVnc.dll ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Numerics.dll /r:System.Security.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Xml.Linq.dll ^
  /resource:assets\PrecisionVnc.ico,PrecisionVnc.ico /resource:assets\logo.png,logo.png src\*.cs
if errorlevel 1 exit /b 1

rem Create a double-clickable shortcut (no console window).
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$s = (New-Object -ComObject WScript.Shell).CreateShortcut('%~dp0PrecisionVnc.lnk');" ^
  "$s.TargetPath = \"$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe\";" ^
  "$s.Arguments = '-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File \"%~dp0PrecisionVnc.ps1\"';" ^
  "$s.WorkingDirectory = '%~dp0'; $s.WindowStyle = 7;" ^
  "$s.IconLocation = '%~dp0assets\PrecisionVnc.ico,0'; $s.Description = 'PrecisionVnc viewer'; $s.Save()"

echo Built bin\PrecisionVnc.dll
echo Start PrecisionVnc with the "PrecisionVnc" shortcut or PrecisionVnc.bat
