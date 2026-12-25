// PrecisionVnc - remote desktop viewer for Macs and VNC servers
// Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
// SPDX-License-Identifier: MIT
// Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PrecisionVnc
{
    // A scrolling panel that does not jump when the (large) view gets focus.
    class ScrollPanel : Panel
    {
        protected override Point ScrollToControl(Control activeControl) { return DisplayRectangle.Location; }
    }

    class MainForm : Form
    {
        readonly RfbClient client;
        readonly ConnectOptions opts;
        readonly VncView view;
        readonly ScrollPanel panel;
        readonly MenuStrip menu;
        readonly ContextMenuStrip popup;
        readonly List<ToolStripMenuItem> scaleItems = new List<ToolStripMenuItem>();
        readonly List<ToolStripMenuItem> fullItems = new List<ToolStripMenuItem>();
        string lastClipboard;
        bool fullScreen;
        FormWindowState savedState;
        Rectangle savedBounds;
        IntPtr cursorHandle = IntPtr.Zero;
        Cursor remoteCursor;

        public string DisconnectReason { get; private set; }
        public bool ReturnToConnectDialog { get; private set; }

        public MainForm(RfbClient client, ConnectOptions opts)
        {
            this.client = client;
            this.opts = opts;
            Text = (string.IsNullOrEmpty(client.DesktopName) ? "VNC" : client.DesktopName) + " - " + opts.HostText +
                (opts.LowColor ? " (16-bit colour)" : "");
            BackColor = Color.Black;
            KeyPreview = false;
            Icon = AppIcon.Get();

            view = new VncView(client);
            view.ViewOnly = opts.ViewOnly;
            view.ScrollSpeed = Math.Max(1, Math.Min(10, AppSettings.GetInt("scrollSpeed", 3)));
            view.MenuKeyPressed += () => popup.Show(Cursor.Position);
            view.FullScreenKeyPressed += () => SetFullScreen(!fullScreen);
            view.MouseMove += (s, e) => { if (fullScreen && !fsBar.Visible && PointToClient(Cursor.Position).Y <= 1) ShowBar(0); };

            panel = new ScrollPanel();
            panel.Dock = DockStyle.Fill;
            panel.AutoScroll = true;
            panel.BackColor = Color.Black;
            panel.Controls.Add(view);

            menu = new MenuStrip();
            var conn = new ToolStripMenuItem("&Connection");
            AddActionItems(conn.DropDownItems, false);
            var viewMenu = new ToolStripMenuItem("&View");
            AddViewItems(viewMenu.DropDownItems);
            var hint = new ToolStripMenuItem("Press F8 in the remote view for this menu");
            hint.Enabled = false;
            viewMenu.DropDownItems.Add(new ToolStripSeparator());
            viewMenu.DropDownItems.Add(hint);
            var help = new ToolStripMenuItem("&Help");
            help.DropDownItems.Add(Item("Visit &precisiontech.se", AboutDialog.OpenWebsite));
            help.DropDownItems.Add(Item("&About PrecisionVnc", () => AboutDialog.ShowAbout(this)));
            menu.Items.Add(conn);
            menu.Items.Add(viewMenu);
            menu.Items.Add(help);

            popup = new ContextMenuStrip();
            AddViewItems(popup.Items);
            popup.Items.Add(new ToolStripSeparator());
            AddActionItems(popup.Items, true);
            popup.Items.Add(Item("&About PrecisionVnc", () => AboutDialog.ShowAbout(this)));

            Controls.Add(panel);
            Controls.Add(menu);
            MainMenuStrip = menu;

            client.FramebufferUpdated += r => Post(() => view.InvalidateFb(r));
            client.DesktopResized += () => Post(UpdateLayoutForSize);
            client.Bell += () => Post(() => SystemSounds.Beep.Play());
            client.ServerCutText += t => Post(() => SetLocalClipboard(t));
            client.CursorShapeChanged += (bmp, hot) => Post(() => SetRemoteCursor(bmp, hot));
            client.Disconnected += ex => Post(() => { DisconnectReason = ex.Message; Close(); });

            SetScaled(opts.Scale);
            SizeToRemote();
        }

        // ---------------------------------------------------------------- menus

        ToolStripMenuItem Item(string text, Action action)
        {
            var it = new ToolStripMenuItem(text);
            it.Click += (s, e) => action();
            return it;
        }

        void AddViewItems(ToolStripItemCollection items)
        {
            var scale = Item("&Scale to Window", () => SetScaled(!view.Scaled));
            var full = Item("&Full Screen", () => SetFullScreen(!fullScreen));
            full.ShortcutKeyDisplayString = "Ctrl+Alt+Enter";
            scaleItems.Add(scale);
            fullItems.Add(full);
            items.Add(full);
            items.Add(scale);

            var speed = new ToolStripMenuItem("Scroll S&peed");
            foreach (int n in new[] { 1, 2, 3, 5 })
            {
                int clicks = n;
                var it = Item(n + "×" + (n == 3 ? " (default)" : ""), () => SetScrollSpeed(clicks));
                it.Tag = clicks;
                it.Checked = view.ScrollSpeed == clicks;
                speed.DropDownItems.Add(it);
                scrollItems.Add(it);
            }
            items.Add(speed);

            var log = Item("&Log Timing to File", ToggleTimingLog);
            log.ToolTipText = "Records input, update and paint timings to %APPDATA%\\PrecisionVnc\\timing.log";
            logItems.Add(log);
            items.Add(log);
        }

        readonly List<ToolStripMenuItem> logItems = new List<ToolStripMenuItem>();

        static string TimingLogPath { get { return System.IO.Path.Combine(ConnectionStore.SettingsDir, "timing.log"); } }

        void ToggleTimingLog()
        {
            try
            {
                if (client.TimingLogEnabled) client.StopTimingLog();
                else
                {
                    System.IO.Directory.CreateDirectory(ConnectionStore.SettingsDir);
                    client.StartTimingLog(TimingLogPath);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not write the timing log.\n\n" + ex.Message, "PrecisionVnc");
            }
            foreach (var it in logItems) it.Checked = client.TimingLogEnabled;
            view.Focus();
        }

        readonly List<ToolStripMenuItem> scrollItems = new List<ToolStripMenuItem>();

        void SetScrollSpeed(int clicks)
        {
            view.ScrollSpeed = clicks;
            AppSettings.Set("scrollSpeed", clicks.ToString());
            foreach (var it in scrollItems) it.Checked = (int)it.Tag == clicks;
        }

        void AddActionItems(ToolStripItemCollection items, bool includeF8)
        {
            items.Add(Item("Send Ctrl+Alt+&Del", () => view.SendKeyCombo(KeyMap.XK_Control_L, KeyMap.XK_Alt_L, KeyMap.XK_Delete)));
            items.Add(Item("Send Ctrl+&Esc", () => view.SendKeyCombo(KeyMap.XK_Control_L, KeyMap.XK_Escape)));
            items.Add(Item("Send &Windows Key", () => view.SendKeyCombo(KeyMap.XK_Super_L)));
            if (includeF8) items.Add(Item("Send F&8", () => view.SendKeyCombo(KeyMap.XK_F8)));
            items.Add(Item("Send &Clipboard Text", SendClipboard));
            items.Add(Item("&Refresh Screen", client.RequestFullUpdate));
            items.Add(new ToolStripSeparator());
            items.Add(Item("Sa&ve Connection...", SaveConnection));
            items.Add(Item("Dis&connect", () => { ReturnToConnectDialog = true; Close(); }));
        }

        void SaveConnection()
        {
            var c = new SavedConnection();
            c.Name = opts.HostText;
            c.HostText = opts.HostText;
            c.Username = opts.Username ?? "";
            c.Password = string.IsNullOrEmpty(opts.Password) ? null : opts.Password;
            c.ViewOnly = opts.ViewOnly;
            c.Shared = opts.Shared;
            c.Scale = view.Scaled;
            c.LowColor = opts.LowColor;
            ConnectionStore.PromptAndSave(this, c);
            view.Focus();
        }

        // ---------------------------------------------------------------- layout

        void SetScaled(bool on)
        {
            view.Scaled = on;
            foreach (var it in scaleItems) it.Checked = on;
            UpdateLayoutForSize();
        }

        void UpdateLayoutForSize()
        {
            if (view.Scaled)
            {
                panel.AutoScrollMinSize = Size.Empty;
                view.Dock = DockStyle.Fill;
            }
            else
            {
                view.Dock = DockStyle.None;
                view.Location = new Point(panel.AutoScrollPosition.X, panel.AutoScrollPosition.Y);
                view.Size = new Size(client.Width, client.Height);
            }
            view.Invalidate();
        }

        void SizeToRemote()
        {
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Size chrome = SizeFromClientSize(Size.Empty);
            int w = client.Width + chrome.Width, h = client.Height + chrome.Height + menu.PreferredSize.Height;
            if (w <= wa.Width && h <= wa.Height)
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = new Rectangle(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h);
            }
            else
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = wa;
                WindowState = FormWindowState.Maximized;
            }
        }

        void SetFullScreen(bool on)
        {
            if (on == fullScreen) return;
            fullScreen = on;
            SuspendLayout();
            if (on)
            {
                savedState = WindowState;
                if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
                savedBounds = Bounds;
                menu.Visible = false;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = Screen.FromControl(this).Bounds;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                menu.Visible = true;
                Bounds = savedBounds;
                WindowState = savedState;
            }
            ResumeLayout();
            foreach (var it in fullItems) it.Checked = on;
            if (on) ShowBar(4000); // show the bar briefly so the way out is visible
            else HideBar();
            view.Focus();
        }

        // ---------------------------------------------------------------- full-screen bar

        // Drop-down bar at the top centre in full screen: appears for a few seconds on entering
        // full screen and whenever the mouse touches the top edge of the screen.
        Panel fsBar;
        Label fsBarTitle;
        Timer fsBarTimer;
        DateTime fsBarHoldUntil;

        void CreateBar()
        {
            fsBar = new Panel();
            fsBar.Visible = false;
            fsBar.AutoSize = true;
            fsBar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            fsBar.BackColor = Color.FromArgb(32, 36, 44);
            fsBar.Padding = new Padding(10, 4, 6, 6);

            var flow = new FlowLayoutPanel();
            flow.AutoSize = true;
            flow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            flow.WrapContents = false;
            flow.BackColor = fsBar.BackColor;
            flow.Margin = Padding.Empty;

            fsBarTitle = new Label();
            fsBarTitle.AutoSize = true;
            fsBarTitle.ForeColor = Color.White;
            fsBarTitle.Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold);
            fsBarTitle.Margin = new Padding(0, 8, 16, 0);
            flow.Controls.Add(fsBarTitle);

            flow.Controls.Add(BarButton("Exit full screen  (Ctrl+Alt+Enter)", () => SetFullScreen(false)));
            Button menuButton = null;
            menuButton = BarButton("Menu  (F8)", () => popup.Show(menuButton, new Point(0, menuButton.Height)));
            flow.Controls.Add(menuButton);
            flow.Controls.Add(BarButton("Disconnect", () => { ReturnToConnectDialog = true; Close(); }));

            fsBar.Controls.Add(flow);
            Controls.Add(fsBar);
            popup.Closed += (s, e) => { if (fullScreen) view.Focus(); };

            fsBarTimer = new Timer();
            fsBarTimer.Interval = 250;
            fsBarTimer.Tick += (s, e) =>
            {
                if (!fullScreen) { HideBar(); return; }
                if (DateTime.Now < fsBarHoldUntil || popup.Visible) return;
                Rectangle keep = fsBar.Bounds;
                keep.Inflate(40, 40);
                if (!keep.Contains(PointToClient(Cursor.Position))) HideBar();
            };
        }

        Button BarButton(string text, Action action)
        {
            var b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(90, 96, 110);
            b.ForeColor = Color.White;
            b.BackColor = Color.FromArgb(52, 58, 70);
            b.TabStop = false;
            b.Margin = new Padding(4, 2, 4, 0);
            b.Click += (s, e) => { action(); if (fullScreen && !popup.Visible) view.Focus(); };
            return b;
        }

        void ShowBar(int holdMs)
        {
            if (fsBar == null) CreateBar();
            fsBarTitle.Text = Text;
            fsBar.PerformLayout();
            fsBar.Location = new Point(Math.Max(0, (ClientSize.Width - fsBar.PreferredSize.Width) / 2), 0);
            fsBar.Visible = true;
            fsBar.BringToFront();
            fsBarHoldUntil = DateTime.Now.AddMilliseconds(holdMs);
            fsBarTimer.Start();
        }

        void HideBar()
        {
            if (fsBar == null || !fsBar.Visible) return;
            fsBar.Visible = false;
            fsBarTimer.Stop();
            view.Invalidate();
        }

        // ---------------------------------------------------------------- clipboard / cursor

        void SetLocalClipboard(string text)
        {
            lastClipboard = text;
            try { Clipboard.SetText(text.Replace("\r\n", "\n").Replace("\n", "\r\n")); } catch { }
        }

        void SendClipboard()
        {
            try
            {
                if (!Clipboard.ContainsText()) return;
                string t = Clipboard.GetText();
                lastClipboard = t;
                client.SendClientCutText(t);
            }
            catch { }
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            view.Focus();
            if (opts.ViewOnly) return;
            try
            {
                if (Clipboard.ContainsText())
                {
                    string t = Clipboard.GetText();
                    if (t != lastClipboard && (lastClipboard == null || t.Replace("\r\n", "\n") != lastClipboard.Replace("\r\n", "\n")))
                    {
                        lastClipboard = t;
                        client.SendClientCutText(t);
                    }
                }
            }
            catch { }
        }

        void SetRemoteCursor(Bitmap bmp, Point hot)
        {
            IntPtr h = CursorFactory.Create(bmp, hot);
            bmp.Dispose();
            if (h == IntPtr.Zero) return;
            Cursor c = new Cursor(h);
            view.Cursor = c;
            if (remoteCursor != null) remoteCursor.Dispose();
            if (cursorHandle != IntPtr.Zero) CursorFactory.Destroy(cursorHandle);
            remoteCursor = c;
            cursorHandle = h;
        }

        // ---------------------------------------------------------------- lifetime

        void Post(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // settings.txt "timingLog=1" starts the timing log automatically for every connection.
            if (AppSettings.GetInt("timingLog", 0) == 1 && !client.TimingLogEnabled) ToggleTimingLog();
            view.Focus();
            client.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            client.StopTimingLog();
            client.Dispose();
            view.Cursor = Cursors.Default;
            if (remoteCursor != null) remoteCursor.Dispose();
            if (cursorHandle != IntPtr.Zero) CursorFactory.Destroy(cursorHandle);
            base.OnFormClosed(e);
        }
    }

    static class CursorFactory
    {
        [StructLayout(LayoutKind.Sequential)]
        struct ICONINFO
        {
            public bool fIcon;
            public int xHotspot, yHotspot;
            public IntPtr hbmMask, hbmColor;
        }

        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO info);
        [DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref ICONINFO info);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr h);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        public static IntPtr Create(Bitmap bmp, Point hot)
        {
            IntPtr icon = bmp.GetHicon();
            ICONINFO info;
            if (!GetIconInfo(icon, out info)) { DestroyIcon(icon); return IntPtr.Zero; }
            info.fIcon = false;
            info.xHotspot = Math.Min(hot.X, bmp.Width - 1);
            info.yHotspot = Math.Min(hot.Y, bmp.Height - 1);
            IntPtr cur = CreateIconIndirect(ref info);
            DeleteObject(info.hbmMask);
            DeleteObject(info.hbmColor);
            DestroyIcon(icon);
            return cur;
        }

        public static void Destroy(IntPtr h) { DestroyCursor(h); }
    }
}
