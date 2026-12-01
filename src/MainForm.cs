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
            view.MenuKeyPressed += () => popup.Show(Cursor.Position);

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
            scaleItems.Add(scale);
            fullItems.Add(full);
            items.Add(full);
            items.Add(scale);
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
            view.Focus();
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
            view.Focus();
            client.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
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
