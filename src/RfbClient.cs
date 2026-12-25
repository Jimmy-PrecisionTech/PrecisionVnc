// PrecisionVnc - remote desktop viewer for Macs and VNC servers
// Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
// SPDX-License-Identifier: MIT
// Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PrecisionVnc
{
    // RFB (VNC) protocol client. Handshake runs on the caller's thread;
    // after Start() server messages are processed on a background thread.
    class RfbClient : IDisposable
    {
        const int EncRaw = 0, EncCopyRect = 1, EncRRE = 2, EncHextile = 5, EncZRLE = 16;
        const int EncCursor = -239, EncDesktopSize = -223;
        const int Opaque = unchecked((int)0xFF000000);
        const int MaxCutText = 16 * 1024 * 1024;

        static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

        TcpClient tcp;
        NetworkStream net;
        Stream input;
        readonly object sendLock = new object();
        Thread thread;
        volatile bool closing;

        // Framebuffer: pinned int[] (BGRA, little endian) wrapped by a Bitmap without copying.
        public readonly object FbLock = new object();
        int[] fb;
        GCHandle fbHandle;
        Bitmap bitmap;
        int width, height;
        byte[] rowBuf = new byte[0];

        // Bytes per pixel on the wire: 4 = 24-bit colour (default), 2 = 16-bit RGB565 ("fewer colours", less data).
        int bpp = 4;
        static int[] rgb565;

        // Expands a 16-bit RGB565 pixel to opaque 32-bit BGRA, replicating high bits so white stays white.
        static int[] Rgb565Table()
        {
            if (rgb565 != null) return rgb565;
            int[] t = new int[65536];
            for (int v = 0; v < 65536; v++)
            {
                int r = (v >> 11) & 31, g = (v >> 5) & 63, b = v & 31;
                t[v] = ((r << 3) | (r >> 2)) << 16 | ((g << 2) | (g >> 4)) << 8 | ((b << 3) | (b >> 2)) | Opaque;
            }
            rgb565 = t;
            return t;
        }

        public bool LowColor { get { return bpp == 2; } }
        readonly byte[] pixBuf = new byte[4];

        public int Width { get { return width; } }
        public int Height { get { return height; } }
        public Bitmap Bitmap { get { return bitmap; } }
        public string DesktopName { get; private set; }
        public string ServerVersion { get; private set; }

        // Statistics (read from any thread; approximate).
        public long StatBytesReceived { get { return counter == null ? 0 : counter.Count; } }
        public int StatUpdates;
        public double StatUpdateMs;    // total time from update header to fully decoded (includes waiting for data)
        public double StatInflateMs;   // part of that spent in zlib decompression
        CountingStream counter;

        public event Action<Rectangle> FramebufferUpdated;
        public event Action DesktopResized;
        public event Action<string> ServerCutText;
        public event Action Bell;
        public event Action<Bitmap, Point> CursorShapeChanged;
        public event Action<Exception> Disconnected;

        // ---------------------------------------------------------------- timing log (diagnostics)

        // When enabled, writes one line per event (input sent, update requested, update received/decoded,
        // painted) with a millisecond timestamp, so delays can be traced to the network, the server or this PC.
        readonly object logLock = new object();
        StreamWriter timingLog;
        System.Diagnostics.Stopwatch logClock;
        int lastLoggedMask = -1;

        public bool TimingLogEnabled { get { return timingLog != null; } }

        public void StartTimingLog(string path)
        {
            lock (logLock)
            {
                StopTimingLogLocked();
                timingLog = new StreamWriter(path, false, Encoding.UTF8);
                logClock = System.Diagnostics.Stopwatch.StartNew();
                timingLog.WriteLine("# PrecisionVnc timing log " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  screen " + width + "x" + height + (bpp == 2 ? " 16-bit" : " 24-bit"));
                timingLog.WriteLine("# time ms | event");
            }
        }

        public void StopTimingLog() { lock (logLock) StopTimingLogLocked(); }

        void StopTimingLogLocked()
        {
            if (timingLog == null) return;
            try { timingLog.Flush(); timingLog.Dispose(); } catch { }
            timingLog = null;
        }

        public void LogTiming(string text)
        {
            if (timingLog == null) return;
            lock (logLock)
            {
                if (timingLog == null) return;
                try { timingLog.WriteLine(logClock.Elapsed.TotalMilliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).PadLeft(9) + " | " + text); } catch { }
            }
        }

        void LogSent(byte[] b)
        {
            if (timingLog == null || b.Length == 0) return;
            switch (b[0])
            {
                case 3: LogTiming(b[1] == 1 ? "-> request (incremental)" : "-> request (FULL screen)"); break;
                case 4: LogTiming("-> key " + (b[1] == 1 ? "down" : "up")); break; // never log which key: it would record passwords
                case 5:
                    if (b[1] != lastLoggedMask) { lastLoggedMask = b[1]; LogTiming("-> mouse buttons=" + b[1] + " at " + ((b[2] << 8) | b[3]) + "," + ((b[4] << 8) | b[5])); }
                    break;
                case 6: LogTiming("-> clipboard"); break;
            }
        }
        // ---------------------------------------------------------------- handshake

        public void Connect(string host, int port, string username, string password, bool shared)
        {
            Connect(host, port, username, password, shared, false);
        }

        public void Connect(string host, int port, string username, string password, bool shared, bool lowColor)
        {
            bpp = lowColor ? 2 : 4;
            if (lowColor) Rgb565Table();
            tcp = new TcpClient();
            tcp.NoDelay = true;
            tcp.ReceiveBufferSize = 4 * 1024 * 1024; // lets the TCP window grow, which helps on Wi-Fi
            IAsyncResult ar = tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(10000))
            {
                tcp.Close();
                throw new IOException("Timed out connecting to " + host + ":" + port + ".");
            }
            tcp.EndConnect(ar);
            tcp.ReceiveTimeout = 15000;
            net = tcp.GetStream();
            counter = new CountingStream(net);
            input = new BufferedStream(counter, 1 << 16);

            string vs = Encoding.ASCII.GetString(ReadBytes(12));
            if (!vs.StartsWith("RFB ")) throw new IOException("The server is not a VNC server.");
            ServerVersion = vs.Trim();
            int major, minor;
            if (!int.TryParse(vs.Substring(4, 3), out major) || !int.TryParse(vs.Substring(8, 3), out minor))
                throw new IOException("Invalid protocol version: " + ServerVersion);
            int useMinor = (major > 3 || minor >= 8) ? 8 : (minor == 7 ? 7 : 3);
            SendRaw(Encoding.ASCII.GetBytes("RFB 003.00" + useMinor + "\n"));

            int secType;
            if (useMinor == 3)
            {
                secType = ReadS32();
                if (secType == 0) throw new IOException("Server refused the connection: " + ReadString(Latin1));
            }
            else
            {
                int n = ReadU8();
                if (n == 0) throw new IOException("Server refused the connection: " + ReadString(Latin1));
                byte[] types = ReadBytes(n);
                bool hasNone = Array.IndexOf(types, (byte)1) >= 0;
                bool hasVnc = Array.IndexOf(types, (byte)2) >= 0;
                bool hasArd = Array.IndexOf(types, (byte)30) >= 0;
                if (hasNone) secType = 1;
                else if (hasArd && (!string.IsNullOrEmpty(username) || !hasVnc)) secType = 30;
                else if (hasVnc) secType = 2;
                else
                {
                    string[] names = new string[types.Length];
                    for (int i = 0; i < types.Length; i++) names[i] = types[i].ToString();
                    throw new IOException("The server requires a security type this client does not support (offered: "
                        + string.Join(", ", names) + "). Enable classic VNC password authentication on the server.");
                }
                SendRaw(new byte[] { (byte)secType });
            }

            if (secType == 2)
            {
                byte[] challenge = ReadBytes(16);
                if (string.IsNullOrEmpty(password))
                    throw new IOException("The server requires a password.");
                SendRaw(Des.VncAuthResponse(password, challenge));
            }
            else if (secType == 30)
            {
                if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
                    throw new IOException("This server (macOS Screen Sharing) requires a username and password.");
                AppleRemoteDesktopAuth(username, password);
            }
            else if (secType != 1)
            {
                throw new IOException("Unsupported security type " + secType + ".");
            }

            if (secType == 2 || secType == 30 || useMinor == 8)
            {
                int result = ReadS32();
                if (result != 0)
                {
                    string reason = useMinor == 8 ? ReadString(Latin1) : "";
                    throw new IOException("Authentication failed" + (reason.Length > 0 ? ": " + reason : "."));
                }
            }

            SendRaw(new byte[] { (byte)(shared ? 1 : 0) });

            int w = ReadU16(), h = ReadU16();
            ReadBytes(16); // server's native pixel format; we override it below
            DesktopName = ReadString(Encoding.UTF8);
            AllocFramebuffer(w, h);

            SendSetPixelFormat();
            SendSetEncodings();
            SendUpdateRequest(false);
            tcp.ReceiveTimeout = 0;
        }

        // Apple Remote Desktop authentication (security type 30), used by macOS Screen Sharing:
        // Diffie-Hellman key agreement, MD5(shared secret) as AES-128 key, AES-ECB encrypted credentials.
        void AppleRemoteDesktopAuth(string username, string password)
        {
            int generator = ReadU16();
            int keyLen = ReadU16();
            if (keyLen <= 0 || keyLen > 1024) throw new IOException("Invalid key length from server.");
            BigInteger p = FromBigEndian(ReadBytes(keyLen));
            BigInteger serverPub = FromBigEndian(ReadBytes(keyLen));

            var rng = new RNGCryptoServiceProvider();
            byte[] privBytes = new byte[keyLen];
            rng.GetBytes(privBytes);
            BigInteger priv = FromBigEndian(privBytes) % p;
            BigInteger clientPub = BigInteger.ModPow(new BigInteger(generator), priv, p);
            BigInteger secret = BigInteger.ModPow(serverPub, priv, p);

            byte[] aesKey;
            using (var md5 = MD5.Create()) aesKey = md5.ComputeHash(ToBigEndian(secret, keyLen));

            // 64 bytes username + 64 bytes password, each NUL terminated, rest random.
            byte[] creds = new byte[128];
            rng.GetBytes(creds);
            byte[] u = Encoding.UTF8.GetBytes(username), pw = Encoding.UTF8.GetBytes(password);
            if (u.Length > 63 || pw.Length > 63) throw new IOException("Username or password is too long.");
            Array.Copy(u, 0, creds, 0, u.Length); creds[u.Length] = 0;
            Array.Copy(pw, 0, creds, 64, pw.Length); creds[64 + pw.Length] = 0;

            byte[] encrypted;
            using (var aes = new RijndaelManaged())
            {
                aes.KeySize = 128;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.ECB;
                aes.Padding = PaddingMode.None;
                aes.Key = aesKey;
                using (var enc = aes.CreateEncryptor()) encrypted = enc.TransformFinalBlock(creds, 0, creds.Length);
            }

            byte[] msg = new byte[128 + keyLen];
            Array.Copy(encrypted, 0, msg, 0, 128);
            Array.Copy(ToBigEndian(clientPub, keyLen), 0, msg, 128, keyLen);
            SendRaw(msg);
        }

        static BigInteger FromBigEndian(byte[] be)
        {
            byte[] le = new byte[be.Length + 1]; // extra zero byte keeps it positive
            for (int i = 0; i < be.Length; i++) le[i] = be[be.Length - 1 - i];
            return new BigInteger(le);
        }

        static byte[] ToBigEndian(BigInteger v, int len)
        {
            byte[] le = v.ToByteArray();
            byte[] be = new byte[len];
            for (int i = 0; i < len && i < le.Length; i++) be[len - 1 - i] = le[i];
            return be;
        }

        public void Start()
        {
            thread = new Thread(ReceiveLoop);
            thread.IsBackground = true;
            thread.Name = "RFB receive";
            thread.Start();
            lastUpdateTicks = Environment.TickCount;
            watchdog = new System.Threading.Timer(WatchdogTick, null, 1000, 500);
        }

        public void Dispose()
        {
            closing = true;
            if (watchdog != null) watchdog.Dispose();
            try { if (tcp != null) tcp.Close(); } catch { }
            if (thread != null && thread != Thread.CurrentThread) thread.Join(2000);
            lock (FbLock)
            {
                if (bitmap != null) { bitmap.Dispose(); bitmap = null; }
                if (fbHandle.IsAllocated) fbHandle.Free();
            }
        }

        // ---------------------------------------------------------------- receive loop

        void ReceiveLoop()
        {
            try
            {
                while (!closing)
                {
                    int type = ReadU8();
                    switch (type)
                    {
                        case 0: HandleFramebufferUpdate(); break;
                        case 1: // SetColourMapEntries (not used with true colour)
                            ReadU8(); ReadU16();
                            ReadBytes(ReadU16() * 6);
                            break;
                        case 2:
                            if (Bell != null) Bell();
                            break;
                        case 3:
                            ReadBytes(3);
                            int len = ReadS32();
                            if (len < 0 || len > MaxCutText) throw new IOException("Invalid clipboard length.");
                            string text = Latin1.GetString(ReadBytes(len));
                            if (ServerCutText != null) ServerCutText(text);
                            break;
                        default:
                            throw new IOException("Unknown server message type " + type + ".");
                    }
                }
            }
            catch (Exception ex)
            {
                if (!closing && Disconnected != null) Disconnected(ex);
            }
        }

        void HandleFramebufferUpdate()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            ReadU8();
            int count = ReadU16();
            long logBytes0 = StatBytesReceived;
            LogTiming("<- update starts arriving (" + count + " rectangles)");
            // Ask for the next update right away, so the server prepares it while we decode and draw this one
            // (saves a network round trip plus our decode time per update).
            SendUpdateRequest(true);
            Rectangle dirty = Rectangle.Empty;
            bool resized = false;

            for (int i = 0; i < count; i++)
            {
                int x = ReadU16(), y = ReadU16(), w = ReadU16(), h = ReadU16();
                int enc = ReadS32();
                switch (enc)
                {
                    case EncRaw:
                        CheckRect(x, y, w, h);
                        DecodeRaw(x, y, w, h);
                        break;
                    case EncCopyRect:
                        CheckRect(x, y, w, h);
                        int sx = ReadU16(), sy = ReadU16();
                        CheckRect(sx, sy, w, h);
                        CopyRect(sx, sy, x, y, w, h);
                        break;
                    case EncRRE:
                        CheckRect(x, y, w, h);
                        DecodeRRE(x, y, w, h);
                        break;
                    case EncHextile:
                        CheckRect(x, y, w, h);
                        DecodeHextile(x, y, w, h);
                        break;
                    case EncZRLE:
                        CheckRect(x, y, w, h);
                        DecodeZRLE(x, y, w, h);
                        break;
                    case EncDesktopSize:
                        AllocFramebuffer(w, h);
                        resized = true;
                        continue;
                    case EncCursor:
                        DecodeCursor(x, y, w, h);
                        continue;
                    default:
                        throw new IOException("Server sent unsupported encoding " + enc + ".");
                }
                Rectangle r = new Rectangle(x, y, w, h);
                dirty = dirty.IsEmpty ? r : Rectangle.Union(dirty, r);
            }

            if (resized)
            {
                dirty = new Rectangle(0, 0, width, height);
                if (DesktopResized != null) DesktopResized();
            }
            StatUpdates++;
            StatUpdateMs += sw.Elapsed.TotalMilliseconds;
            if (timingLog != null)
                LogTiming("<- update decoded: " + (dirty.IsEmpty ? "no change" : dirty.Width + "x" + dirty.Height + " at " + dirty.X + "," + dirty.Y) +
                    ", " + ((StatBytesReceived - logBytes0) / 1024) + " KB, receive+decode " + sw.Elapsed.TotalMilliseconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms");
            if (!dirty.IsEmpty && FramebufferUpdated != null) FramebufferUpdated(dirty);
            // Always request again after the update too: some servers (macOS Screen Sharing) may ignore the
            // early request above if it arrives while they are still sending, which would freeze the screen.
            // Duplicate requests are harmless; the server merges them.
            Send(UpdateRequestBytes(!resized)); // after a resize: request the whole screen
            lastUpdateTicks = Environment.TickCount;
        }

        // Safety net: if no update has arrived for a while, ask again, so a lost request can't freeze the screen.
        System.Threading.Timer watchdog;
        volatile int lastUpdateTicks;

        void WatchdogTick(object state)
        {
            if (closing) return;
            if (unchecked(Environment.TickCount - lastUpdateTicks) > 1500)
            {
                LogTiming("   (safety net: no update for 1.5 s, asking again)");
                Send(UpdateRequestBytes(true));
                lastUpdateTicks = Environment.TickCount; // at most one extra request per interval
            }
        }

        // Pass-through stream that counts bytes read from the network.
        class CountingStream : Stream
        {
            readonly Stream inner;
            long count;
            public CountingStream(Stream inner) { this.inner = inner; }
            public long Count { get { return System.Threading.Interlocked.Read(ref count); } }
            public override int Read(byte[] buffer, int offset, int n)
            {
                int r = inner.Read(buffer, offset, n);
                if (r > 0) System.Threading.Interlocked.Add(ref count, r);
                return r;
            }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin so) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
            public override void Write(byte[] b, int o, int n) { throw new NotSupportedException(); }
        }

        void CheckRect(int x, int y, int w, int h)
        {
            if (x + w > width || y + h > height)
                throw new IOException("Server sent a rectangle outside the framebuffer.");
        }

        void AllocFramebuffer(int w, int h)
        {
            w = Math.Max(1, w);
            h = Math.Max(1, h);
            lock (FbLock)
            {
                if (bitmap != null) bitmap.Dispose();
                if (fbHandle.IsAllocated) fbHandle.Free();
                int[] buf = new int[w * h];
                for (int i = 0; i < buf.Length; i++) buf[i] = Opaque;
                fbHandle = GCHandle.Alloc(buf, GCHandleType.Pinned);
                bitmap = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, fbHandle.AddrOfPinnedObject());
                fb = buf;
                width = w;
                height = h;
            }
        }

        // ---------------------------------------------------------------- decoders

        void DecodeRaw(int x, int y, int w, int h)
        {
            int n = w * bpp;
            if (rowBuf.Length < n) rowBuf = new byte[n];
            byte[] row = rowBuf;
            int[] lut = rgb565;
            for (int j = 0; j < h; j++)
            {
                ReadExact(row, 0, n);
                int o = (y + j) * width + x;
                if (bpp == 4)
                    for (int i = 0, p = 0; i < w; i++, p += 4)
                        fb[o + i] = row[p] | (row[p + 1] << 8) | (row[p + 2] << 16) | Opaque;
                else
                    for (int i = 0, p = 0; i < w; i++, p += 2)
                        fb[o + i] = lut[row[p] | (row[p + 1] << 8)];
            }
        }

        void CopyRect(int sx, int sy, int dx, int dy, int w, int h)
        {
            if (dy > sy)
                for (int j = h - 1; j >= 0; j--) Array.Copy(fb, (sy + j) * width + sx, fb, (dy + j) * width + dx, w);
            else
                for (int j = 0; j < h; j++) Array.Copy(fb, (sy + j) * width + sx, fb, (dy + j) * width + dx, w);
        }

        void Fill(int x, int y, int w, int h, int color)
        {
            int x2 = Math.Min(x + w, width), y2 = Math.Min(y + h, height);
            for (int j = y; j < y2; j++)
            {
                int o = j * width;
                for (int i = x; i < x2; i++) fb[o + i] = color;
            }
        }

        void DecodeRRE(int x, int y, int w, int h)
        {
            int n = ReadS32();
            Fill(x, y, w, h, ReadPixel());
            for (int k = 0; k < n; k++)
            {
                int c = ReadPixel();
                int sx = ReadU16(), sy = ReadU16(), sw = ReadU16(), sh = ReadU16();
                if (sx + sw > w || sy + sh > h) throw new IOException("Invalid RRE subrectangle.");
                Fill(x + sx, y + sy, sw, sh, c);
            }
        }

        void DecodeHextile(int x, int y, int w, int h)
        {
            int bg = Opaque, fg = Opaque;
            for (int ty = y; ty < y + h; ty += 16)
            {
                int th = Math.Min(16, y + h - ty);
                for (int tx = x; tx < x + w; tx += 16)
                {
                    int tw = Math.Min(16, x + w - tx);
                    int sub = ReadU8();
                    if ((sub & 1) != 0) { DecodeRaw(tx, ty, tw, th); continue; }
                    if ((sub & 2) != 0) bg = ReadPixel();
                    Fill(tx, ty, tw, th, bg);
                    if ((sub & 4) != 0) fg = ReadPixel();
                    if ((sub & 8) != 0)
                    {
                        int n = ReadU8();
                        bool coloured = (sub & 16) != 0;
                        for (int k = 0; k < n; k++)
                        {
                            int c = coloured ? ReadPixel() : fg;
                            int xy = ReadU8(), wh = ReadU8();
                            int sx = xy >> 4, sy = xy & 15, sw = (wh >> 4) + 1, sh = (wh & 15) + 1;
                            Fill(tx + sx, ty + sy, Math.Min(sw, tw - sx), Math.Min(sh, th - sy), c);
                        }
                    }
                }
            }
        }

        // ---------------------------------------------------------------- ZRLE

        // One zlib stream spans the whole connection; the server sync-flushes at the end of each
        // rectangle, so everything a rectangle needs can be inflated from that rectangle's bytes.
        ZlibFeed zfeed;
        DeflateStream zin;
        byte[] zout = new byte[1 << 16];
        int zlen, zpos;
        readonly int[] zpal = new int[128];

        // Streaming: the decompressor pulls compressed bytes straight from the network as they arrive and
        // tiles are decoded as soon as their data is unpacked, so decoding overlaps the download instead of
        // waiting for the whole (possibly multi-megabyte) rectangle first.
        void DecodeZRLE(int x, int y, int w, int h)
        {
            int len = ReadS32();
            if (len < 0 || len > 64 * 1024 * 1024) throw new IOException("Invalid ZRLE data length.");
            if (zin == null)
            {
                zfeed = new ZlibFeed();
                zin = new DeflateStream(zfeed, CompressionMode.Decompress, true);
            }
            zfeed.Begin(input, len);
            zlen = 0;
            zpos = 0;

            for (int ty = y; ty < y + h; ty += 64)
            {
                int th = Math.Min(64, y + h - ty);
                for (int tx = x; tx < x + w; tx += 64)
                    DecodeZrleTile(tx, ty, Math.Min(64, x + w - tx), th);
            }

            // Let the decompressor consume the rest of this rectangle's bytes (the server's sync-flush marker),
            // so the shared zlib stream stays in step for the next rectangle.
            var isw = System.Diagnostics.Stopwatch.StartNew();
            while (zin.Read(zout, 0, zout.Length) > 0) { }
            zfeed.Drain();
            zlen = 0;
            zpos = 0;
            StatInflateMs += isw.Elapsed.TotalMilliseconds;
        }

        // Makes at least `need` decompressed bytes available at zout[zpos..zlen).
        void ZFill(int need)
        {
            var isw = System.Diagnostics.Stopwatch.StartNew();
            int have = zlen - zpos;
            if (have > 0 && zpos > 0) Buffer.BlockCopy(zout, zpos, zout, 0, have);
            zpos = 0;
            zlen = have;
            while (zlen < need)
            {
                int n = zin.Read(zout, zlen, zout.Length - zlen);
                if (n <= 0) throw new IOException("ZRLE data ended unexpectedly.");
                zlen += n;
            }
            StatInflateMs += isw.Elapsed.TotalMilliseconds;
        }

        int ZByte()
        {
            if (zpos >= zlen) ZFill(1);
            return zout[zpos++];
        }

        int ZPixel()
        {
            // ZRLE "CPIXEL": 3 bytes for 24-bit colour, 2 bytes for 16-bit colour.
            if (bpp == 2)
            {
                if (zpos + 2 > zlen) ZFill(2);
                int v = zout[zpos] | (zout[zpos + 1] << 8);
                zpos += 2;
                return rgb565[v];
            }
            if (zpos + 3 > zlen) ZFill(3);
            int c = zout[zpos] | (zout[zpos + 1] << 8) | (zout[zpos + 2] << 16) | Opaque;
            zpos += 3;
            return c;
        }

        int ZRun()
        {
            int run = 1, b;
            do { b = ZByte(); run += b; } while (b == 255);
            return run;
        }

        void DecodeZrleTile(int tx, int ty, int tw, int th)
        {
            int sub = ZByte();
            int total = tw * th;
            if (sub == 0) // raw
            {
                for (int j = 0; j < th; j++)
                {
                    int o = (ty + j) * width + tx;
                    for (int i = 0; i < tw; i++) fb[o + i] = ZPixel();
                }
            }
            else if (sub == 1) // solid
            {
                Fill(tx, ty, tw, th, ZPixel());
            }
            else if (sub <= 16) // packed palette
            {
                for (int i = 0; i < sub; i++) zpal[i] = ZPixel();
                int bits = sub == 2 ? 1 : sub <= 4 ? 2 : 4;
                int mask = (1 << bits) - 1;
                for (int j = 0; j < th; j++)
                {
                    int o = (ty + j) * width + tx;
                    int cur = 0, left = 0;
                    for (int i = 0; i < tw; i++)
                    {
                        if (left == 0) { cur = ZByte(); left = 8; }
                        left -= bits;
                        int idx = (cur >> left) & mask;
                        if (idx >= sub) throw new IOException("Invalid ZRLE palette index.");
                        fb[o + i] = zpal[idx];
                    }
                }
            }
            else if (sub == 128 || sub >= 130) // plain RLE / palette RLE
            {
                int palSize = sub - 128;
                for (int i = 0; i < palSize; i++) zpal[i] = ZPixel();
                int k = 0;
                while (k < total)
                {
                    int c, run;
                    if (palSize == 0)
                    {
                        c = ZPixel();
                        run = ZRun();
                    }
                    else
                    {
                        int b = ZByte();
                        if ((b & 0x7F) >= palSize) throw new IOException("Invalid ZRLE palette index.");
                        c = zpal[b & 0x7F];
                        run = (b & 0x80) != 0 ? ZRun() : 1;
                    }
                    if (k + run > total) throw new IOException("ZRLE run exceeds tile.");
                    // write run pixels in row-major order within the tile
                    int row = k / tw, col = k % tw;
                    k += run;
                    while (run > 0)
                    {
                        int n = Math.Min(run, tw - col);
                        int o = (ty + row) * width + tx + col;
                        for (int i = 0; i < n; i++) fb[o + i] = c;
                        run -= n;
                        col = 0;
                        row++;
                    }
                }
            }
            else
            {
                throw new IOException("Invalid ZRLE subencoding " + sub + ".");
            }
        }

        // Stream the DeflateStream reads from: reads the current rectangle's compressed bytes directly from
        // the network (as they arrive) and reports "no more data" (0) at the end of the rectangle, so
        // inflation pauses until the next one. Skips the 2-byte zlib header at the start of the connection's
        // stream (DeflateStream wants raw deflate).
        class ZlibFeed : Stream
        {
            Stream src;
            int remaining;
            int headerLeft = 2;

            public void Begin(Stream source, int length)
            {
                src = source;
                remaining = length;
                while (headerLeft > 0 && remaining > 0)
                {
                    if (src.ReadByte() < 0) throw new IOException("The server closed the connection.");
                    remaining--;
                    headerLeft--;
                }
            }

            // Skips any bytes of the rectangle the decompressor did not ask for (normally none).
            public void Drain()
            {
                byte[] tmp = new byte[4096];
                while (remaining > 0)
                {
                    int n = src.Read(tmp, 0, Math.Min(tmp.Length, remaining));
                    if (n <= 0) throw new IOException("The server closed the connection.");
                    remaining -= n;
                }
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (remaining <= 0) return 0;
                int n = src.Read(buffer, offset, Math.Min(count, remaining));
                if (n <= 0) throw new IOException("The server closed the connection.");
                remaining -= n;
                return n;
            }

            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        }

        void DecodeCursor(int hotX, int hotY, int w, int h)
        {
            byte[] px = ReadBytes(w * h * bpp);
            int stride = (w + 7) / 8;
            byte[] mask = ReadBytes(stride * h);
            Bitmap cb = new Bitmap(Math.Max(w, 1), Math.Max(h, 1), PixelFormat.Format32bppArgb);
            if (w > 0 && h > 0)
            {
                int[] argb = new int[w * h];
                for (int j = 0; j < h; j++)
                    for (int i = 0; i < w; i++)
                    {
                        bool visible = (mask[j * stride + i / 8] & (0x80 >> (i % 8))) != 0;
                        int p = (j * w + i) * bpp;
                        int col = bpp == 4 ? (px[p] | (px[p + 1] << 8) | (px[p + 2] << 16) | Opaque) : rgb565[px[p] | (px[p + 1] << 8)];
                        argb[j * w + i] = visible ? col : 0;
                    }
                BitmapData data = cb.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                for (int j = 0; j < h; j++)
                    Marshal.Copy(argb, j * w, new IntPtr(data.Scan0.ToInt64() + (long)j * data.Stride), w);
                cb.UnlockBits(data);
            }
            if (CursorShapeChanged != null) CursorShapeChanged(cb, new Point(hotX, hotY));
            else cb.Dispose();
        }

        // ---------------------------------------------------------------- reading

        void ReadExact(byte[] buf, int off, int count)
        {
            while (count > 0)
            {
                int n = input.Read(buf, off, count);
                if (n <= 0) throw new IOException("The server closed the connection.");
                off += n;
                count -= n;
            }
        }

        byte[] ReadBytes(int n)
        {
            byte[] b = new byte[n];
            ReadExact(b, 0, n);
            return b;
        }

        int ReadU8()
        {
            int b = input.ReadByte();
            if (b < 0) throw new IOException("The server closed the connection.");
            return b;
        }

        int ReadU16()
        {
            ReadExact(pixBuf, 0, 2);
            return (pixBuf[0] << 8) | pixBuf[1];
        }

        int ReadS32()
        {
            ReadExact(pixBuf, 0, 4);
            return (pixBuf[0] << 24) | (pixBuf[1] << 16) | (pixBuf[2] << 8) | pixBuf[3];
        }

        int ReadPixel()
        {
            if (bpp == 2)
            {
                ReadExact(pixBuf, 0, 2);
                return rgb565[pixBuf[0] | (pixBuf[1] << 8)];
            }
            ReadExact(pixBuf, 0, 4);
            return pixBuf[0] | (pixBuf[1] << 8) | (pixBuf[2] << 16) | Opaque;
        }

        string ReadString(Encoding enc)
        {
            int len = ReadS32();
            if (len < 0 || len > 65536) throw new IOException("Invalid string length from server.");
            return enc.GetString(ReadBytes(len));
        }

        // ---------------------------------------------------------------- sending

        void SendRaw(byte[] b)
        {
            LogSent(b);
            lock (sendLock) net.Write(b, 0, b.Length);
        }

        void Send(byte[] b)
        {
            try { SendRaw(b); }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        static void PutU16(byte[] b, int o, int v) { b[o] = (byte)(v >> 8); b[o + 1] = (byte)v; }
        static void PutU32(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        void SendSetPixelFormat()
        {
            byte[] b = new byte[20];
            b[0] = 0;
            if (bpp == 2)
            {
                // 16bpp RGB565, little endian, true colour.
                b[4] = 16; b[5] = 16; b[6] = 0; b[7] = 1;
                PutU16(b, 8, 31); PutU16(b, 10, 63); PutU16(b, 12, 31);
                b[14] = 11; b[15] = 5; b[16] = 0;
            }
            else
            {
                // 32bpp, depth 24, little endian, true colour, R<<16 G<<8 B => BGRA bytes, matching GDI+.
                b[4] = 32; b[5] = 24; b[6] = 0; b[7] = 1;
                PutU16(b, 8, 255); PutU16(b, 10, 255); PutU16(b, 12, 255);
                b[14] = 16; b[15] = 8; b[16] = 0;
            }
            SendRaw(b);
        }

        void SendSetEncodings()
        {
            int[] encs = { EncCopyRect, EncZRLE, EncHextile, EncRRE, EncRaw, EncCursor, EncDesktopSize };
            byte[] b = new byte[4 + encs.Length * 4];
            b[0] = 2;
            PutU16(b, 2, encs.Length);
            for (int i = 0; i < encs.Length; i++) PutU32(b, 4 + i * 4, encs[i]);
            SendRaw(b);
        }

        byte[] UpdateRequestBytes(bool incremental)
        {
            byte[] b = new byte[10];
            b[0] = 3;
            b[1] = (byte)(incremental ? 1 : 0);
            PutU16(b, 6, width);
            PutU16(b, 8, height);
            return b;
        }

        void SendUpdateRequest(bool incremental)
        {
            SendRaw(UpdateRequestBytes(incremental));
        }

        public void RequestFullUpdate()
        {
            try { SendUpdateRequest(false); } catch { }
        }

        public void SendPointer(int buttonMask, int x, int y)
        {
            x = Math.Max(0, Math.Min(width - 1, x));
            y = Math.Max(0, Math.Min(height - 1, y));
            byte[] b = new byte[6];
            b[0] = 5;
            b[1] = (byte)buttonMask;
            PutU16(b, 2, x);
            PutU16(b, 4, y);
            Send(b);
        }

        public void SendKey(int keysym, bool down)
        {
            byte[] b = new byte[8];
            b[0] = 4;
            b[1] = (byte)(down ? 1 : 0);
            PutU32(b, 4, keysym);
            Send(b);
        }

        public void SendClientCutText(string text)
        {
            byte[] data = Latin1.GetBytes(text.Replace("\r\n", "\n"));
            byte[] b = new byte[8 + data.Length];
            b[0] = 6;
            PutU32(b, 4, data.Length);
            Array.Copy(data, 0, b, 8, data.Length);
            Send(b);
        }
    }
}
