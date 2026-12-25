// PrecisionVnc - remote desktop viewer for Macs and VNC servers
// Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
// SPDX-License-Identifier: MIT
// Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PrecisionVnc
{
    // Displays the remote framebuffer and forwards mouse/keyboard input.
    class VncView : Control
    {
        const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_CHAR = 0x102, WM_DEADCHAR = 0x103;
        const int WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_SYSCHAR = 0x106, WM_SYSDEADCHAR = 0x107;
        const int VK_CONTROL = 0x11, VK_MENU = 0x12, VK_F8 = 0x77, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
        const uint PM_NOREMOVE = 0, PM_REMOVE = 1;

        readonly RfbClient client;
        bool scaled;
        int buttons;
        readonly Dictionary<int, int> pressed = new Dictionary<int, int>();
        IntPtr hook = IntPtr.Zero;
        LowLevelKeyboardProc hookProc;

        public bool ViewOnly { get; set; }
        public event Action MenuKeyPressed;
        public event Action FullScreenKeyPressed;

        public VncView(RfbClient client)
        {
            this.client = client;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            TabStop = true;
            BackColor = Color.Black;
        }

        public bool Scaled
        {
            get { return scaled; }
            set { scaled = value; Invalidate(); }
        }

        // Where the framebuffer is drawn inside this control.
        public Rectangle DestRect
        {
            get
            {
                int fw = client.Width, fh = client.Height;
                if (!scaled) return new Rectangle(0, 0, fw, fh);
                Size cs = ClientSize;
                if (cs.Width <= 0 || cs.Height <= 0) return new Rectangle(0, 0, 1, 1);
                double s = Math.Min((double)cs.Width / fw, (double)cs.Height / fh);
                int w = Math.Max(1, (int)Math.Round(fw * s)), h = Math.Max(1, (int)Math.Round(fh * s));
                return new Rectangle((cs.Width - w) / 2, (cs.Height - h) / 2, w, h);
            }
        }

        public void InvalidateFb(Rectangle r)
        {
            if (client.TimingLogEnabled) client.LogTiming("   window notified of update " + r.Width + "x" + r.Height);
            if (!scaled) { Invalidate(r); return; }
            Rectangle d = DestRect;
            double sx = (double)d.Width / client.Width, sy = (double)d.Height / client.Height;
            Rectangle v = Rectangle.FromLTRB(
                d.X + (int)Math.Floor(r.Left * sx) - 2, d.Y + (int)Math.Floor(r.Top * sy) - 2,
                d.X + (int)Math.Ceiling(r.Right * sx) + 2, d.Y + (int)Math.Ceiling(r.Bottom * sy) + 2);
            Invalidate(v);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!client.TimingLogEnabled) { PaintFramebuffer(e); return; }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            PaintFramebuffer(e);
            client.LogTiming("   painted " + e.ClipRectangle.Width + "x" + e.ClipRectangle.Height + " in " + sw.Elapsed.TotalMilliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms");
        }

        void PaintFramebuffer(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle d = DestRect;
            using (Region outside = new Region(e.ClipRectangle))
            {
                outside.Exclude(d);
                g.FillRegion(Brushes.Black, outside);
            }
            lock (client.FbLock)
            {
                Bitmap b = client.Bitmap;
                if (b == null) return;
                g.CompositingMode = CompositingMode.SourceCopy;
                if (d.Width == b.Width && d.Height == b.Height)
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    Rectangle clip = Rectangle.Intersect(e.ClipRectangle, d);
                    if (clip.Width <= 0 || clip.Height <= 0) return;
                    g.DrawImage(b, clip, new Rectangle(clip.X - d.X, clip.Y - d.Y, clip.Width, clip.Height), GraphicsUnit.Pixel);
                }
                else
                {
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    using (var attrs = new System.Drawing.Imaging.ImageAttributes())
                    {
                        attrs.SetWrapMode(WrapMode.TileFlipXY); // avoids dark edges when scaling
                        g.DrawImage(b, d, 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, attrs);
                    }
                }
            }
        }

        // ---------------------------------------------------------------- mouse

        Point ToFb(Point p)
        {
            Rectangle d = DestRect;
            int x = (int)((long)(p.X - d.X) * client.Width / d.Width);
            int y = (int)((long)(p.Y - d.Y) * client.Height / d.Height);
            return new Point(x, y);
        }

        static int ButtonBit(MouseButtons b)
        {
            switch (b)
            {
                case MouseButtons.Left: return 1;
                case MouseButtons.Middle: return 2;
                case MouseButtons.Right: return 4;
                case MouseButtons.XButton1: return 128; // "back"
                case MouseButtons.XButton2: return 0;
                default: return 0;
            }
        }

        void SendMouse(Point p)
        {
            if (ViewOnly) return;
            Point f = ToFb(p);
            client.SendPointer(buttons, f.X, f.Y);
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); SendMouse(e.Location); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Focused) Focus();
            buttons |= ButtonBit(e.Button);
            SendMouse(e.Location);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            buttons &= ~ButtonBit(e.Button);
            SendMouse(e.Location);
        }

        // Scroll clicks sent per wheel notch. VNC has no scroll message, only "scroll button" clicks,
        // and the remote side turns each click into a small step, so 1 click/notch feels slow.
        public int ScrollSpeed = 3;
        int wheelRemainder, hwheelRemainder;

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var he = e as HandledMouseEventArgs;
            if (he != null) he.Handled = true; // don't also scroll the local scrollbars
            base.OnMouseWheel(e);
            // Wheel up = button 4 (mask 8), down = button 5 (mask 16).
            SendScroll(e.Location, e.Delta, ref wheelRemainder, 8, 16);
        }

        // Accumulates wheel deltas (120 = one notch; smooth-scrolling wheels and touchpads send smaller steps)
        // and sends whole scroll-button clicks.
        void SendScroll(Point location, int delta, ref int remainder, int positiveBit, int negativeBit)
        {
            if (ViewOnly || delta == 0) return;
            if (Math.Sign(delta) != Math.Sign(remainder)) remainder = 0; // direction changed
            remainder += delta * Math.Max(1, ScrollSpeed);
            int clicks = remainder / 120;
            remainder -= clicks * 120;
            if (clicks == 0) return;
            int bit = clicks > 0 ? positiveBit : negativeBit;
            int n = Math.Min(Math.Abs(clicks), 50);
            Point f = ToFb(location);
            for (int i = 0; i < n; i++)
            {
                client.SendPointer(buttons | bit, f.X, f.Y);
                client.SendPointer(buttons, f.X, f.Y);
            }
        }

        // ---------------------------------------------------------------- keyboard

        // Let every key message reach WndProc untouched (no menu shortcuts, no Alt menu activation).
        public override bool PreProcessMessage(ref Message msg)
        {
            if (msg.Msg >= WM_KEYDOWN && msg.Msg <= WM_SYSDEADCHAR) return false;
            return base.PreProcessMessage(ref msg);
        }

        protected override bool IsInputKey(Keys keyData) { return true; }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_KEYDOWN:
                case WM_SYSKEYDOWN:
                    HandleKey(m, true);
                    return;
                case WM_KEYUP:
                case WM_SYSKEYUP:
                    HandleKey(m, false);
                    return;
                case WM_CHAR:
                case WM_SYSCHAR:
                case WM_DEADCHAR:
                case WM_SYSDEADCHAR:
                    return;
                case 0x020E: // WM_MOUSEHWHEEL: tilt wheel / touchpad sideways scroll
                {
                    int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                    Point p = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
                    // Right = button 7 (mask 64), left = button 6 (mask 32).
                    SendScroll(p, delta, ref hwheelRemainder, 64, 32);
                    m.Result = new IntPtr(1);
                    return;
                }
            }
            base.WndProc(ref m);
        }

        void HandleKey(Message m, bool down)
        {
            int vk = (int)(m.WParam.ToInt64() & 0xFF);
            long lp = m.LParam.ToInt64();
            bool ext = (lp & (1 << 24)) != 0;
            int scan = (int)((lp >> 16) & 0xFF);

            if (vk == VK_F8)
            {
                if (down && MenuKeyPressed != null) MenuKeyPressed();
                return;
            }
            // Ctrl+Alt+Enter toggles full screen locally (the Enter key is not sent to the remote computer).
            if (vk == 0x0D && down && (GetKeyState(VK_CONTROL) & 0x8000) != 0 && (GetKeyState(VK_MENU) & 0x8000) != 0)
            {
                if (FullScreenKeyPressed != null) FullScreenKeyPressed();
                return;
            }
            if (ViewOnly) return;

            int id = vk | (ext ? 0x100 : 0);
            int keysym;
            if (!down)
            {
                if (pressed.TryGetValue(id, out keysym))
                {
                    pressed.Remove(id);
                    client.SendKey(keysym, false);
                }
                return;
            }

            // AltGr is reported as a fake Left-Ctrl immediately followed by Right-Alt. Drop the fake Ctrl.
            if (vk == VK_CONTROL && !ext && IsAltGrFakeCtrl()) return;

            keysym = KeyMap.SpecialKeysym(vk, ext, scan);
            if (keysym == 0) keysym = CharacterKeysym(vk);
            if (keysym == 0) return;

            pressed[id] = keysym;
            client.SendKey(keysym, true);
        }

        bool IsAltGrFakeCtrl()
        {
            MSG next;
            if (!PeekMessage(out next, Handle, WM_KEYDOWN, WM_KEYDOWN, PM_NOREMOVE)) return false;
            bool nextExt = (next.lParam.ToInt64() & (1 << 24)) != 0;
            return (int)next.wParam.ToInt64() == VK_MENU && nextExt && next.time == GetMessageTime();
        }

        // Use the character Windows produced (handles layouts, Shift, AltGr and dead keys).
        int CharacterKeysym(int vk)
        {
            MSG msg;
            IntPtr h = Handle;
            if (PeekMessage(out msg, h, WM_DEADCHAR, WM_DEADCHAR, PM_REMOVE) ||
                PeekMessage(out msg, h, WM_SYSDEADCHAR, WM_SYSDEADCHAR, PM_REMOVE))
                return 0; // dead key: the composed character arrives with the next key
            if (PeekMessage(out msg, h, WM_CHAR, WM_CHAR, PM_REMOVE) ||
                PeekMessage(out msg, h, WM_SYSCHAR, WM_SYSCHAR, PM_REMOVE))
            {
                int ch = (int)(msg.wParam.ToInt64() & 0xFFFF);
                if (ch >= 0x20 && ch != 0x7F) return KeyMap.FromChar(ch);
            }
            // Ctrl+letter etc. produce control characters or nothing: fall back to the key's base character.
            int baseCh = (int)(MapVirtualKey((uint)vk, 2) & 0x7FFF);
            if (baseCh == 0) return 0;
            return KeyMap.FromChar(char.ToLowerInvariant((char)baseCh));
        }

        public void ReleaseAllKeys()
        {
            foreach (int ks in pressed.Values) client.SendKey(ks, false);
            pressed.Clear();
        }

        public void SendKeyCombo(params int[] keysyms)
        {
            if (ViewOnly) return;
            foreach (int k in keysyms) client.SendKey(k, true);
            for (int i = keysyms.Length - 1; i >= 0; i--) client.SendKey(keysyms[i], false);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            ReleaseAllKeys();
            if (buttons != 0)
            {
                buttons = 0;
                if (!ViewOnly) client.SendPointer(0, 0, 0);
            }
        }

        // Low-level hook so the Windows keys go to the remote machine instead of opening the local Start menu.
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (hook == IntPtr.Zero)
            {
                hookProc = HookCallback;
                hook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, hookProc, GetModuleHandle(null), 0);
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
            base.OnHandleDestroyed(e);
        }

        IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            Form form = FindForm();
            if (nCode >= 0 && !ViewOnly && Focused && form != null && GetForegroundWindow() == form.Handle)
            {
                int vk = Marshal.ReadInt32(lParam);
                if (vk == VK_LWIN || vk == VK_RWIN)
                {
                    int msg = wParam.ToInt32();
                    bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                    client.SendKey(vk == VK_LWIN ? 0xFFEB : 0xFFEC, down);
                    return new IntPtr(1);
                }
            }
            return CallNextHookEx(hook, nCode, wParam, lParam);
        }

        // ---------------------------------------------------------------- interop

        [StructLayout(LayoutKind.Sequential)]
        struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public int time;
            public int ptX, ptY;
        }

        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG msg, IntPtr hWnd, uint min, uint max, uint remove);
        [DllImport("user32.dll")] static extern int GetMessageTime();
        [DllImport("user32.dll")] static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    }

    static class KeyMap
    {
        public const int XK_Control_L = 0xFFE3, XK_Alt_L = 0xFFE9, XK_Delete = 0xFFFF, XK_Shift_L = 0xFFE1;
        public const int XK_Escape = 0xFF1B, XK_F8 = 0xFFC5, XK_Super_L = 0xFFEB;

        public static int FromChar(int c)
        {
            if ((c >= 0x20 && c <= 0x7E) || (c >= 0xA0 && c <= 0xFF)) return c;
            return 0x01000000 | c;
        }

        public static int SpecialKeysym(int vk, bool ext, int scan)
        {
            if (vk >= 0x70 && vk <= 0x87) return 0xFFBE + (vk - 0x70);   // F1..F24
            if (vk >= 0x60 && vk <= 0x69) return 0xFFB0 + (vk - 0x60);   // keypad 0..9
            switch (vk)
            {
                case 0x08: return 0xFF08;                      // Backspace
                case 0x09: return 0xFF09;                      // Tab
                case 0x0C: return 0xFF9D;                      // Clear (keypad 5)
                case 0x0D: return ext ? 0xFF8D : 0xFF0D;       // keypad Enter / Return
                case 0x10: return scan == 0x36 ? 0xFFE2 : 0xFFE1; // Shift R/L
                case 0x11: return ext ? 0xFFE4 : 0xFFE3;       // Control R/L
                case 0x12: return ext ? 0xFFEA : 0xFFE9;       // Alt R/L
                case 0x13: return 0xFF13;                      // Pause
                case 0x14: return 0xFFE5;                      // Caps Lock
                case 0x1B: return 0xFF1B;                      // Escape
                case 0x20: return 0x0020;                      // Space
                case 0x21: return 0xFF55;                      // Page Up
                case 0x22: return 0xFF56;                      // Page Down
                case 0x23: return 0xFF57;                      // End
                case 0x24: return 0xFF50;                      // Home
                case 0x25: return 0xFF51;                      // Left
                case 0x26: return 0xFF52;                      // Up
                case 0x27: return 0xFF53;                      // Right
                case 0x28: return 0xFF54;                      // Down
                case 0x2C: return 0xFF61;                      // Print Screen
                case 0x2D: return 0xFF63;                      // Insert
                case 0x2E: return 0xFFFF;                      // Delete
                case 0x5B: return 0xFFEB;                      // Left Windows
                case 0x5C: return 0xFFEC;                      // Right Windows
                case 0x5D: return 0xFF67;                      // Menu
                case 0x6A: return 0xFFAA;                      // keypad *
                case 0x6B: return 0xFFAB;                      // keypad +
                case 0x6C: return 0xFFAC;                      // keypad separator
                case 0x6D: return 0xFFAD;                      // keypad -
                case 0x6E: return 0xFFAE;                      // keypad decimal
                case 0x6F: return 0xFFAF;                      // keypad /
                case 0x90: return 0xFF7F;                      // Num Lock
                case 0x91: return 0xFF14;                      // Scroll Lock
                case 0xA0: return 0xFFE1;
                case 0xA1: return 0xFFE2;
                case 0xA2: return 0xFFE3;
                case 0xA3: return 0xFFE4;
                case 0xA4: return 0xFFE9;
                case 0xA5: return 0xFFEA;
            }
            return 0;
        }
    }
}
