using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The bare Windows clipboard, so tests can use a made-up one. Everything is called on the clipboard thread.
    internal interface IClipboard
    {
        event Action Updated;
        void Listen(bool on);
        bool Open(); void Close();
        /// The last change was made by us.
        bool Ours { get; }
        uint Format(string name);
        bool Has(uint format);
        /// Null when missing, unreadable or larger than max bytes.
        byte[] Get(uint format, long max);
        /// Replaces everything. Between Open and Close.
        bool Put(IList<KeyValuePair<uint, byte[]>> data);
    }

    internal enum ClipKind { Text, Image, Files }
    /// One copied thing. Pictures are kept as PNG, which is much smaller than the raw pixels.
    internal sealed class ClipData
    {
        public ClipKind Kind; public string Text; public byte[] Png; public int W, H; public BitmapSource Thumb; public string[] Files;
        public string Key, Preview, Info; public long Bytes; public bool Pinned;

        public static ClipData OfText(string s)
        {
            var head = s.Length > 400 ? s.Substring(0, 400) : s; var one = string.Join(" ", head.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            return new ClipData { Kind = ClipKind.Text, Text = s, Key = "t" + s, Preview = one, Info = s.Length == 1 ? "1 character" : s.Length.ToString("N0") + " characters", Bytes = s.Length * 2L + 800 };
        }
        public static ClipData OfFiles(string[] f)
        {
            string Name(string p) { var n = p.TrimEnd('\\'); n = n.Substring(n.LastIndexOf('\\') + 1); return n.Length == 0 ? p : n; }
            return new ClipData { Kind = ClipKind.Files, Files = f, Key = "f" + string.Join("|", f), Preview = string.Join(", ", f.Take(20).Select(Name)), Info = f.Length == 1 ? "1 file" : f.Length.ToString("N0") + " files", Bytes = f.Sum(x => x.Length * 4L) + 800 };
        }
        /// Null when it is no picture or absurdly large.
        public static ClipData OfPng(byte[] png)
        {
            var size = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None); int w = size.PixelWidth, h = size.PixelHeight;
            if (w < 1 || h < 1 || (long)w * h > 120000000) return null;
            var t = ClipPictures.Small(png, w, h, 160, 96); string hash; using (var sha = SHA256.Create()) hash = Convert.ToBase64String(sha.ComputeHash(png));
            return new ClipData { Kind = ClipKind.Image, Png = png, W = w, H = h, Thumb = t, Key = "i" + hash, Preview = "Image", Info = w + " \u00d7 " + h, Bytes = png.LongLength + t.PixelWidth * t.PixelHeight * 4L + 800 };
        }
    }

    internal static class ClipPictures
    {
        public static byte[] Png(BitmapSource s) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(s)); using (var m = new MemoryStream()) { e.Save(m); return m.ToArray(); } }
        /// Fits the picture into the box; never enlarges.
        public static BitmapSource Small(byte[] png, int w, int h, int boxW, int boxH)
        {
            var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (w > boxW || h > boxH) { if ((double)w / h > (double)boxW / boxH) i.DecodePixelWidth = boxW; else i.DecodePixelHeight = boxH; }
            i.StreamSource = new MemoryStream(png); i.EndInit(); i.StreamSource = null; i.Freeze(); return i;
        }
        /// A packed DIB is a BMP file without its file header.
        public static BitmapSource FromDib(byte[] d)
        {
            int head = BitConverter.ToInt32(d, 0), bpp = BitConverter.ToInt16(d, 14), comp = BitConverter.ToInt32(d, 16), used = BitConverter.ToInt32(d, 32);
            var colours = used != 0 ? used : bpp <= 8 ? 1 << bpp : 0; var at = 14L + head + colours * 4L + (head == 40 ? comp == 3 ? 12 : comp == 6 ? 16 : 0 : 0);
            if (head < 40 || at >= d.Length + 14L) throw new InvalidDataException();
            var f = new byte[d.Length + 14]; f[0] = 0x42; f[1] = 0x4D; BitConverter.GetBytes(f.Length).CopyTo(f, 2); BitConverter.GetBytes((int)at).CopyTo(f, 10); d.CopyTo(f, 14);
            var b = BitmapDecoder.Create(new MemoryStream(f), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            if ((long)b.PixelWidth * b.PixelHeight > 120000000) throw new InvalidDataException();
            return new FormatConvertedBitmap(b, PixelFormats.Bgr24, null, 0);        // the fourth byte of a DIB is not reliably alpha
        }
        /// 32 bit, bottom row first, see-through parts on white: what every program understands.
        public static byte[] ToDib(BitmapSource s)
        {
            var p = new FormatConvertedBitmap(s, PixelFormats.Pbgra32, null, 0); int w = p.PixelWidth, h = p.PixelHeight, line = w * 4; var px = new byte[line * h]; p.CopyPixels(px, line, 0);
            var d = new byte[40 + px.Length]; BitConverter.GetBytes(40).CopyTo(d, 0); BitConverter.GetBytes(w).CopyTo(d, 4); BitConverter.GetBytes(h).CopyTo(d, 8); d[12] = 1; d[14] = 32; BitConverter.GetBytes(px.Length).CopyTo(d, 20);
            for (int y = 0; y < h; y++) for (int i = y * line, o = 40 + (h - 1 - y) * line, e = i + line; i < e; i += 4, o += 4)
            {
                var rest = 255 - px[i + 3]; d[o] = (byte)(px[i] + rest); d[o + 1] = (byte)(px[i + 1] + rest); d[o + 2] = (byte)(px[i + 2] + rest); d[o + 3] = 255;
            }
            return d;
        }
        public static BitmapSource Decode(byte[] png) => BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
    }

    /// Reads and writes the clipboard on a thread of its own: a slow or busy program never holds up our windows. The thread sleeps between changes.
    internal sealed class ClipboardWorker : IDisposable
    {
        public const long MaxItem = 60L << 20, MaxRaw = 500L << 20;
        const uint Unicode = 13, Dib = 8, Drop = 15;
        public static readonly ClipboardWorker Shared = new ClipboardWorker(() => new WindowsClipboard());
        readonly Func<IClipboard> _make; readonly Lazy<Dispatcher> _thread; IClipboard _c; Action<ClipData> _copied; bool _pending; int _retries; DispatcherTimer _later;
        public ClipboardWorker(Func<IClipboard> make)
        {
            _make = make;
            _thread = new Lazy<Dispatcher>(() =>
            {
                Dispatcher d = null; using (var ready = new ManualResetEventSlim())
                {
                    var t = new Thread(() =>
                    {
                        d = Dispatcher.CurrentDispatcher; try { _c = _make(); _c.Updated += Updated; } catch (Exception x) { Log.Write("clipboard unavailable: " + x.GetType().Name); }
                        ready.Set(); Dispatcher.Run();
                    }) { IsBackground = true, Name = "Clipboard" };
                    t.SetApartmentState(ApartmentState.STA); t.Start(); ready.Wait(); return d;
                }
            });
        }
        /// Null = stop. The callback runs on the clipboard thread.
        public void Listen(Action<ClipData> copied)
        {
            if (copied == null && !_thread.IsValueCreated) return;
            _thread.Value.BeginInvoke(new Action(() => { _copied = copied; _later?.Stop(); _retries = 0; Guard(() => _c?.Listen(copied != null)); }));
        }
        void Guard(Action a) { try { a(); } catch (Exception x) { Log.Write("clipboard: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); } }
        void Updated() { _retries = 0; Queue(); }
        void Queue()
        {
            if (_pending || _copied == null) return; _pending = true;       // programs often set several formats one after another
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                _pending = false; var to = _copied; if (to == null) return;
                Guard(() =>
                {
                    ClipData d; if (Read(_c, out d)) { if (d != null) to(d); return; }
                    if (++_retries > 3) return;     // still busy: try again a little later, without holding anything
                    if (_later == null) { _later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }; _later.Tick += (s, e) => { _later.Stop(); Queue(); }; }
                    _later.Stop(); _later.Start();
                });
            }));
        }
        static bool Open(IClipboard c) { for (int i = 0; i < 12; i++) { if (c.Open()) return true; Thread.Sleep(20); } return false; }

        /// False = busy. True with null = nothing we keep. Pictures are decoded only after the clipboard is free again.
        internal static bool Read(IClipboard c, out ClipData d)
        {
            d = null; if (c.Ours) return true;
            if (!Open(c)) return false;
            byte[] png = null, dib = null; string text = null; string[] files = null;
            try
            {
                if (c.Ours || Private(c)) return true;
                if (c.Has(Drop)) files = Files(c.Get(Drop, MaxItem));
                if (files == null && c.Has(Unicode)) text = TextOf(c.Get(Unicode, MaxItem));
                if (files == null && text == null)
                {
                    var f = c.Format("PNG"); if (c.Has(f)) png = c.Get(f, MaxItem);
                    if (png == null && c.Has(Dib)) dib = c.Get(Dib, MaxRaw);
                }
            }
            finally { c.Close(); }
            if (files != null) d = ClipData.OfFiles(files); else if (text != null) d = ClipData.OfText(text);
            else if (png != null || dib != null) d = ClipData.OfPng(png ?? ClipPictures.Png(ClipPictures.FromDib(dib)));
            if (d != null && d.Bytes > MaxItem) d = null;
            return true;
        }
        /// Password managers mark their copies with these.
        static bool Private(IClipboard c)
        {
            if (c.Has(c.Format("ExcludeClipboardContentFromMonitorProcessing")) || c.Has(c.Format("Clipboard Viewer Ignore"))) return true;
            var f = c.Format("CanIncludeInClipboardHistory"); if (!c.Has(f)) return false;
            var v = c.Get(f, 1 << 20); return v == null || v.Take(4).All(b => b == 0);
        }
        static string TextOf(byte[] b)
        {
            if (b == null) return null; var s = Encoding.Unicode.GetString(b, 0, b.Length & ~1); var end = s.IndexOf('\0'); if (end >= 0) s = s.Substring(0, end);
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        static string[] Files(byte[] b)
        {
            if (b == null || b.Length < 22) return null; int at = BitConverter.ToInt32(b, 0); if (at < 20 || at >= b.Length) return null;
            var s = (BitConverter.ToInt32(b, 16) != 0 ? Encoding.Unicode : Encoding.Default).GetString(b, at, b.Length - at); var end = s.IndexOf("\0\0", StringComparison.Ordinal); if (end >= 0) s = s.Substring(0, end);
            var f = s.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries); return f.Length == 0 ? null : f;
        }

        /// done(success) runs on the clipboard thread.
        public void Write(ClipData d, Action<bool> done)
        {
            _thread.Value.BeginInvoke(new Action(() =>
            {
                var ok = false; Guard(() => { if (_c == null) return; var data = Pack(_c, d); if (!Open(_c)) return; try { ok = _c.Put(data); } finally { _c.Close(); } }); done(ok);
            }));
        }
        static List<KeyValuePair<uint, byte[]>> Pack(IClipboard c, ClipData d)
        {
            var r = new List<KeyValuePair<uint, byte[]>>(); void Add(uint f, byte[] b) => r.Add(new KeyValuePair<uint, byte[]>(f, b));
            if (d.Kind == ClipKind.Text) Add(Unicode, Encoding.Unicode.GetBytes(d.Text + "\0"));
            else if (d.Kind == ClipKind.Image) { Add(c.Format("PNG"), d.Png); Add(Dib, ClipPictures.ToDib(ClipPictures.Decode(d.Png))); }
            else
            {
                var head = new byte[20]; head[0] = 20; head[16] = 1; Add(Drop, head.Concat(Encoding.Unicode.GetBytes(string.Join("\0", d.Files) + "\0\0")).ToArray());
                Add(c.Format("Preferred DropEffect"), BitConverter.GetBytes(1));        // always a copy, also when it was cut before
            }
            return r;
        }
        public void Dispose() { if (_thread.IsValueCreated) { var d = _thread.Value; d.BeginInvoke(new Action(() => { _copied = null; Guard(() => _c?.Listen(false)); (_c as IDisposable)?.Dispose(); d.InvokeShutdown(); })); } }
    }

    internal sealed class WindowsClipboard : IClipboard, IDisposable
    {
        [DllImport("user32", SetLastError = true)] static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32")] static extern bool RemoveClipboardFormatListener(IntPtr h);
        [DllImport("user32")] static extern bool OpenClipboard(IntPtr h);
        [DllImport("user32")] static extern bool CloseClipboard();
        [DllImport("user32")] static extern bool EmptyClipboard();
        [DllImport("user32")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32")] static extern IntPtr GetClipboardData(uint f);
        [DllImport("user32")] static extern IntPtr SetClipboardData(uint f, IntPtr h);
        [DllImport("user32")] static extern bool IsClipboardFormatAvailable(uint f);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string n);
        [DllImport("kernel32")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr n);
        [DllImport("kernel32")] static extern IntPtr GlobalFree(IntPtr h);
        [DllImport("kernel32")] static extern IntPtr GlobalLock(IntPtr h);
        [DllImport("kernel32")] static extern bool GlobalUnlock(IntPtr h);
        [DllImport("kernel32")] static extern UIntPtr GlobalSize(IntPtr h);
        readonly HwndSource _w; bool _on; readonly Dictionary<string, uint> _formats = new Dictionary<string, uint>();
        public event Action Updated;
        public WindowsClipboard()
        {
            _w = new HwndSource(new HwndSourceParameters("GlassClipboard") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
            _w.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) => { if (msg == 0x31D) { handled = true; if (_on && !Ours) Updated?.Invoke(); } return IntPtr.Zero; });
        }
        public void Listen(bool on)
        {
            if (on == _on) return; _on = on;
            if (!on) RemoveClipboardFormatListener(_w.Handle); else if (!AddClipboardFormatListener(_w.Handle)) { _on = false; Log.Write("clipboard: no notifications " + Marshal.GetLastWin32Error()); }
        }
        public bool Open() => OpenClipboard(_w.Handle);
        public void Close() => CloseClipboard();
        public bool Ours => GetClipboardOwner() == _w.Handle;
        public uint Format(string name) { uint f; if (!_formats.TryGetValue(name, out f)) _formats[name] = f = RegisterClipboardFormat(name); return f; }
        public bool Has(uint f) => IsClipboardFormatAvailable(f);
        public byte[] Get(uint f, long max)
        {
            var h = GetClipboardData(f); if (h == IntPtr.Zero) return null; var n = (long)GlobalSize(h); if (n <= 0 || n > max) return null;
            var p = GlobalLock(h); if (p == IntPtr.Zero) return null;
            try { var b = new byte[n]; Marshal.Copy(p, b, 0, b.Length); return b; } finally { GlobalUnlock(h); }
        }
        public bool Put(IList<KeyValuePair<uint, byte[]>> data)
        {
            if (!EmptyClipboard()) return false; var any = false;
            foreach (var d in data)
            {
                var h = GlobalAlloc(2, (UIntPtr)(uint)d.Value.Length); if (h == IntPtr.Zero) continue; var p = GlobalLock(h); if (p == IntPtr.Zero) { GlobalFree(h); continue; }
                Marshal.Copy(d.Value, 0, p, d.Value.Length); GlobalUnlock(h);
                if (SetClipboardData(d.Key, h) != IntPtr.Zero) any = true; else GlobalFree(h);
            }
            return any;
        }
        public void Dispose() => _w.Dispose();
    }
}
