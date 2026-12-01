// PrecisionVnc - remote desktop viewer for Macs and VNC servers
// Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
// SPDX-License-Identifier: MIT
// Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PrecisionVnc
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            try { Application.SetCompatibleTextRenderingDefault(false); } catch (InvalidOperationException) { }

            string host = args.Length > 0 ? args[0] : null;
            ConnectOptions previous = null;
            while (true)
            {
                RfbClient client;
                ConnectOptions opts;
                using (var dlg = new ConnectDialog(host, previous))
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    client = dlg.Client;
                    opts = dlg.Options;
                }

                string reason;
                bool again;
                using (var form = new MainForm(client, opts))
                {
                    Application.Run(form);
                    reason = form.DisconnectReason;
                    again = form.ReturnToConnectDialog;
                }

                if (reason != null)
                    MessageBox.Show("The connection to " + opts.HostText + " was closed.\n\n" + reason,
                        "PrecisionVnc", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else if (!again)
                    return;

                host = opts.HostText;
                previous = opts;
            }
        }
    }

    static class AppIcon
    {
        static Icon icon;
        static Image logo;

        // Precision Tech logo, embedded into the DLL by build.bat (assets\PrecisionVnc.ico, assets\logo.png).
        public static Icon Get()
        {
            if (icon != null) return icon;
            using (Stream s = typeof(AppIcon).Assembly.GetManifestResourceStream("PrecisionVnc.ico"))
                icon = s != null ? new Icon(s) : SystemIcons.Application;
            return icon;
        }

        public static Image Logo()
        {
            if (logo != null) return logo;
            using (Stream s = typeof(AppIcon).Assembly.GetManifestResourceStream("logo.png"))
                if (s != null) logo = new Bitmap(Image.FromStream(s));
            return logo;
        }
    }
}