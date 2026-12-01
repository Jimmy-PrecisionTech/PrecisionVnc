// PrecisionVnc - remote desktop viewer for Macs and VNC servers
// Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
// SPDX-License-Identifier: MIT
// Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("PrecisionVnc")]
[assembly: AssemblyProduct("PrecisionVnc")]
[assembly: AssemblyDescription("Remote desktop viewer for Macs and VNC servers")]
[assembly: AssemblyCompany("Precision Tech")]
[assembly: AssemblyCopyright("Copyright © 2026 Jimmy Björklund, Precision Tech. MIT License.")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace PrecisionVnc
{
    class AboutDialog : Form
    {
        public const string Website = "https://precisiontech.se/";

        public static string Version
        {
            get { Version v = typeof(AboutDialog).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }

        public AboutDialog()
        {
            Text = "About PrecisionVnc";
            Icon = AppIcon.Get();
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            Font = SystemFonts.MessageBoxFont;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(16);

            var layout = new TableLayoutPanel();
            layout.ColumnCount = 2;
            layout.AutoSize = true;
            layout.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var pic = new PictureBox();
            pic.Image = AppIcon.Logo();
            pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.Size = new Size(128, 128);
            pic.Margin = new Padding(0, 0, 16, 0);
            layout.Controls.Add(pic, 0, 0);
            layout.SetRowSpan(pic, 5);

            var title = new Label();
            title.Text = "PrecisionVnc";
            title.Font = new Font(Font.FontFamily, Font.Size * 1.6f, FontStyle.Bold);
            title.AutoSize = true;
            layout.Controls.Add(title, 1, 0);

            var version = new Label();
            version.Text = "Version " + Version;
            version.AutoSize = true;
            version.ForeColor = SystemColors.GrayText;
            layout.Controls.Add(version, 1, 1);

            var desc = new Label();
            desc.Text = "Remote desktop viewer for Macs (Screen Sharing)\nand standard VNC servers.\n\n© 2026 Jimmy Björklund, Precision Tech\nMIT License. Provided as is, without warranty;\nuse at your own risk.";
            desc.AutoSize = true;
            desc.Margin = new Padding(3, 10, 3, 6);
            layout.Controls.Add(desc, 1, 2);

            var link = new LinkLabel();
            link.Text = "precisiontech.se";
            link.AutoSize = true;
            link.LinkClicked += (s, e) => OpenWebsite();
            layout.Controls.Add(link, 1, 3);

            var ok = new Button();
            ok.Text = "OK";
            ok.AutoSize = true;
            ok.Anchor = AnchorStyles.Right;
            ok.DialogResult = DialogResult.OK;
            ok.Margin = new Padding(3, 16, 0, 0);
            layout.Controls.Add(ok, 1, 4);

            Controls.Add(layout);
            AcceptButton = ok;
            CancelButton = ok;
        }

        public static void OpenWebsite()
        {
            try { Process.Start(new ProcessStartInfo(Website) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show("Could not open " + Website + "\n\n" + ex.Message, "PrecisionVnc"); }
        }

        public static void ShowAbout(IWin32Window owner)
        {
            using (var dlg = new AboutDialog()) dlg.ShowDialog(owner);
        }
    }
}
