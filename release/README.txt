PrecisionVnc {VERSION}
Remote desktop viewer for Windows - connects to Macs (Screen Sharing) and standard VNC servers.
https://precisiontech.se/

GETTING STARTED
1. If you downloaded the zip: right-click it, choose Properties, tick "Unblock", click OK.
   Do this BEFORE extracting, otherwise Windows may block the scripts inside.
2. Extract the folder somewhere permanent, for example Documents\PrecisionVnc.
3. Double-click PrecisionVnc.bat to start.
   Optional: double-click "Create shortcuts.bat" to add PrecisionVnc to the Start menu and desktop.

CONNECTING
- Mac: turn on System Settings > General > Sharing > Screen Sharing.
  Enter the Mac's IP address, your Mac username and password.
- Other VNC servers (TightVNC, TigerVNC, UltraVNC, x11vnc, RealVNC with VNC password):
  enter the address, leave Username empty, enter the VNC password if there is one.
- Address formats: 192.168.1.10   host:1 (= port 5901)   host::5905

TIPS
- Press F8 inside the remote screen for the menu (full screen, scaling, Ctrl+Alt+Del, disconnect).
- VNC traffic is not encrypted. Use a VPN or SSH tunnel over untrusted networks.

Requires Windows 10 or 11 (uses the built-in Windows PowerShell and .NET Framework 4.8).

LICENSE
Copyright (c) 2026 Jimmy Björklund, Precision Tech. Released under the MIT License (see LICENSE.txt).
The software is provided "AS IS", without warranty of any kind. Use at your own risk.
