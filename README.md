<h1><img src="https://avatars.githubusercontent.com/u/362453885?s=96&v=4" width="50" align="center"> PrecisionVnc</h1>

A small, dependency-free remote desktop viewer for Windows, written in C# / WinForms.
It builds with the C# compiler that ships with Windows; no SDK or Visual Studio is needed.

PrecisionVnc is meant for viewing and controlling two kinds of machines from a Windows PC:

- **Macs** with Screen Sharing turned on (System Settings → General → Sharing → Screen Sharing).
  Sign in with your Mac username and password.
- **Standard VNC servers** on Windows, Linux or Raspberry Pi, such as TightVNC, TigerVNC, UltraVNC,
  x11vnc or RealVNC (with its classic VNC password option).
  Leave Username empty and enter the VNC password, if the server has one.

## Build

```
build.bat
```

Output: `bin\PrecisionVnc.dll` and a `PrecisionVnc` shortcut in this folder.

## Run

Double-click the **PrecisionVnc** shortcut, or from a terminal:

```
PrecisionVnc.bat [server]
```

Smart App Control blocks unsigned, self-built `.exe` files, so the program is built as a DLL.
It is started through Windows PowerShell's signed .NET runtime (`PrecisionVnc.ps1`), which isn't blocked.
You can copy the shortcut to the desktop or pin it to Start.

Server address formats: `host` (port 5900), `host:1` (display 1 = port 5901), `host:5905`, `host::5905`, `[ipv6]:1`.

## Release

```
powershell -ExecutionPolicy Bypass -File tools\make-release.ps1
```

Creates `dist\PrecisionVnc-<version>.zip` containing the launcher (`PrecisionVnc.bat`), the program,
`Create shortcuts.bat` (Start menu + desktop shortcuts with the logo) and a user `README.txt`.
The version comes from `AssemblyVersion` in `src/AboutDialog.cs`.

Recipients must **unblock the zip before extracting** (right-click → Properties → Unblock).
Otherwise Smart App Control blocks the `.bat` and `.ps1` files as "downloaded from the web".
The zip's README.txt explains this as its first step.

## Features

- RFB 3.3 / 3.7 / 3.8, no-auth, classic VNC password, and **macOS Screen Sharing** login
  (Apple Remote Desktop auth: enter your Mac username and password)
- Encodings: ZRLE (zlib compressed, preferred), CopyRect, Hextile, RRE, Raw, plus local cursor shape and desktop resize
- Mouse with vertical and horizontal scrolling; **View → Scroll Speed** (1×/2×/3×/5×, default 3×) sets scroll clicks per wheel notch
- Full keyboard with international layouts, AltGr and dead keys;
  the Windows keys are sent to the remote machine while the viewer has focus
- Clipboard sync both ways (text, Latin-1, as the RFB protocol defines)
- Scale-to-window (keeps aspect ratio) or 1:1 with scrollbars, full screen, view-only mode
- **Faster on slow networks** checkbox: 16-bit colour instead of 24-bit, roughly half the data (off by default; remembered per saved connection)
- **F8** inside the remote view opens the menu: full screen, scaling, Ctrl+Alt+Del, Send F8, disconnect

**Saved connections**: the list on the left of the Connect window. Click an entry to fill in the fields, double-click to connect.
**Save...** stores the current fields under a name; you can also use **Connection → Save Connection...** in the viewer.
Passwords are only saved if you tick *Remember password*. They are then encrypted with Windows DPAPI, so only your Windows account on this PC can read them.
You can also pass a saved name on the command line: `PrecisionVnc.bat "Mac Studio"`.

**Help → About** (also in the F8 menu and on the Connect window) shows the version and links to [precisiontech.se](https://precisiontech.se/).

Settings live in `%APPDATA%\PrecisionVnc`: `connections.xml` (saved connections), `history.txt` (recent addresses) and `settings.txt` (preferences such as scroll speed).

## Limitations

- No encryption: VNC traffic is unencrypted. Use an SSH tunnel or VPN over untrusted networks.
- Security types other than None, VNC password and Apple ARD (for example VeNCrypt/TLS and UltraVNC MS-Logon) are not supported.

## Source layout

| File | Purpose |
|---|---|
| `src/RfbClient.cs` | Protocol: handshake, authentication, decoders, input messages |
| `src/Des.cs` | DES for VNC password authentication |
| `src/VncView.cs` | Rendering, mouse and keyboard translation (Windows VK to X11 keysym) |
| `src/MainForm.cs` | Viewer window, menus, full screen, clipboard, cursor |
| `src/ConnectDialog.cs` | Connect dialog, address parsing, history |
| `src/ConnectionStore.cs` | Saved connections (XML file, DPAPI-encrypted passwords), Save dialog |
| `src/Program.cs` | Entry point, icon/logo loading |
| `src/AboutDialog.cs` | About window, version and company info |
| `assets/` | Precision Tech icon and logo (embedded into the DLL by `build.bat`) |
| `tools/make-icon.ps1` | Regenerates `assets/` from a logo PNG: `powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1 logo.png` |

## License

Copyright (c) 2026 Jimmy Björklund, [Precision Tech](https://precisiontech.se/).

Released under the [MIT License](LICENSE). You may use, modify and distribute it, provided the copyright notice and license text are kept.
The software is provided **as is, without warranty of any kind**; use it at your own risk.
