using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    public enum ShotKind { Area, Window, Screen }
    internal sealed class ShotScreen { public Int32Rect Bounds; public BitmapSource Picture; }
    /// Where pictures come from. All rectangles in physical pixels of the whole desktop.
    internal interface IShotSource
    {
        List<ShotScreen> Grab();
        /// Front to back.
        List<Int32Rect> Windows();
        Native.POINT Pointer();
    }

    /// Takes pictures of an area, a window or a monitor: clipboard, PNG file, small preview. UI thread. Costs nothing between shots.
    public sealed partial class ScreenshotTool : IDisposable
    {
        readonly IShotSource _source; readonly ClipboardWorker _clip; readonly Dispatcher _ui = Dispatcher.CurrentDispatcher; ShotSession _session; ShotCard _card; bool _busy, _disposed;
        internal Func<string> Folder = PicturesFolder; internal Action<string> Recycle = ShotFiles.Recycle, Reveal = ShotFiles.Reveal, OpenFile = AppCatalog.Open;
        public ScreenshotTool() : this(new ScreenSource(), ClipboardWorker.Shared) { }
        internal ScreenshotTool(IShotSource source, ClipboardWorker clip) { _source = source; _clip = clip; }
        public bool IsActive => _busy || _session != null;
        internal ShotSession Session => _session; internal ShotCard Card => _card;

        /// Close your own menus first; what is on the screen now is in the picture. Does nothing while a shot is being taken.
        public void Start(ShotKind kind) => Choose(kind, null);
        /// `then` gets the rectangle instead of a picture being taken; null when the user gave up.
        internal void Choose(ShotKind kind, Action<Int32Rect> then) => Pick(kind, then == null ? Finish : (Action<List<ShotScreen>, Int32Rect>)((s, r) => then(r)));
        void Pick(ShotKind kind, Action<List<ShotScreen>, Int32Rect> then)
        {
            if (IsActive || _disposed) return; _busy = true; _card?.Away();
            Task.Run(() =>
            {
                ScreenSource.Settle(); var at = _source.Pointer(); var windows = kind == ShotKind.Window ? _source.Windows() : new List<Int32Rect>(); return Tuple.Create(_source.Grab(), windows, at);
            }).ContinueWith(t => _ui.BeginInvoke(new Action(() =>
            {
                _busy = false; if (_disposed) return;
                if (t.IsFaulted || t.Result.Item1.Count == 0) { Log.Write("screenshot failed: " + t.Exception?.GetBaseException().GetType().Name); return; }
                var screens = t.Result.Item1; var p = t.Result.Item3;
                if (kind == ShotKind.Screen) { then(screens, (screens.FirstOrDefault(s => Contains(s.Bounds, p)) ?? screens[0]).Bounds); return; }
                _session = new ShotSession(kind, screens, t.Result.Item2, p, r => { _session = null; if (r != null) then(screens, r.Value); }); _session.Open();
            })));
        }
        internal static bool Contains(Int32Rect r, Native.POINT p) => p.X >= r.X && p.Y >= r.Y && p.X < r.X + r.Width && p.Y < r.Y + r.Height;
        internal static Int32Rect Meet(Int32Rect a, Int32Rect b)
        {
            int x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y), r = Math.Min(a.X + a.Width, b.X + b.Width), d = Math.Min(a.Y + a.Height, b.Y + b.Height); return r <= x || d <= y ? Int32Rect.Empty : new Int32Rect(x, y, r - x, d - y);
        }
        /// Cuts a rectangle out, also across monitors, pixel for pixel. Parts outside every monitor stay black.
        internal static BitmapSource Crop(IList<ShotScreen> screens, Int32Rect r)
        {
            var line = r.Width * 4; var px = new byte[line * r.Height];
            foreach (var s in screens)
            {
                var m = Meet(s.Bounds, r); if (m.IsEmpty) continue;
                s.Picture.CopyPixels(new Int32Rect(m.X - s.Bounds.X, m.Y - s.Bounds.Y, m.Width, m.Height), px, line, (m.Y - r.Y) * line + (m.X - r.X) * 4);
            }
            var b = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgr32, null, px, line); b.Freeze(); return b;
        }
        void Finish(List<ShotScreen> screens, Int32Rect r)
        {
            _busy = true; var now = DateTime.Now; double s; Native.PrimaryMonitor(out s); int w = (int)(ShotCard.PicW * s), h = (int)(ShotCard.PicH * s);
            Task.Run(() =>
            {
                var data = ClipData.OfPng(ClipPictures.Png(Crop(screens, r))); string file = null;
                try { file = ShotFiles.Save(Folder(), now, data.Png); } catch (Exception x) { Log.Write("screenshot not saved: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
                var small = ClipPictures.Small(data.Png, data.W, data.H, w, h);
                _clip.Write(data, ok => _ui.BeginInvoke(new Action(() =>
                {
                    _busy = false; if (_disposed) return;
                    if (_card == null) _card = new ShotCard(this); _card.Show(small, file, ok);
                })));
            }).ContinueWith(t => { Log.Write("screenshot failed: " + t.Exception.GetBaseException().GetType().Name); _ui.BeginInvoke(new Action(() => _busy = false)); }, TaskContinuationOptions.OnlyOnFaulted);
        }
        /// The small card for a finished recording; null when it failed.
        internal async void ShowRecording(string file)
        {
            System.Windows.Media.ImageSource i = null; double s; Native.PrimaryMonitor(out s);
            if (file != null) for (var n = 0; n < 4 && i == null; n++) { try { i = await Task.Run(() => AppCatalog.OnIconThread(() => FolderPopup.Thumbnail(file, (int)(ShotCard.PicW * s)))); } catch (Exception x) { Log.Write("recording picture: " + x.GetType().Name); } if (i == null) await Task.Delay(300); }
            if (_disposed) return; if (_card == null) _card = new ShotCard(this); _card.ShowRecording(i as BitmapSource, file);
        }
        static string PicturesFolder()
        {
            var f = Shell.KnownFolder(new Guid("b7bede81-df94-4682-a7d8-57a52620b86f")); if (f != null) return f;
            return Path.Combine(Shell.KnownFolder(new Guid("33e28130-4e1e-4676-835a-98395c3bc3bb")) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        }
        public void Dispose() { _disposed = true; _session?.Cancel(); _card?.Close(); _card = null; }
    }

    internal static class ShotFiles
    {
        /// "Screenshot 2026-12-24 233105.png", like Windows; a taken name gets a number.
        public static string Save(string folder, DateTime at, byte[] png)
        {
            Directory.CreateDirectory(folder); var name = "Screenshot " + at.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            for (var n = 1; ; n++)
            {
                var f = Path.Combine(folder, name + (n == 1 ? "" : " (" + n + ")") + ".png"); FileStream s;
                try { s = new FileStream(f, FileMode.CreateNew, FileAccess.Write); } catch (IOException) when (File.Exists(f) && n < 1000) { continue; }
                try { using (s) s.Write(png, 0, png.Length); return f; } catch { try { File.Delete(f); } catch (Exception) { } throw; }
            }
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct FileOp { public IntPtr Hwnd; public uint Func; public string From, To; public ushort Flags; public bool Aborted; public IntPtr Map; public string Title; }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref FileOp o);
        public static void Recycle(string file) => Shell.RunSta(() =>
        {
            // delete; undo, no confirmation, silent, no error windows, but warn if it cannot go to the bin
            var o = new FileOp { Func = 3, From = file + "\0", Flags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000 }; var r = SHFileOperation(ref o); if (r != 0) Log.Write("recycle failed: " + r);
        });
        public static void Reveal(string file) => Shell.RunSta(() => { Shell.AllowSetForegroundWindow(-1); using (System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + file + "\"")) { } });
    }

    /// Choosing the rectangle. One overlay per monitor; all coordinates in physical pixels, so different scales do not matter here.
    internal sealed class ShotSession
    {
        const int Smallest = 4;
        public readonly ShotKind Kind; readonly List<ShotScreen> _screens; readonly List<Int32Rect> _windows; readonly List<ShotOverlay> _overlays = new List<ShotOverlay>(); readonly Action<Int32Rect?> _done;
        Native.POINT _from; bool _down, _over;
        public Int32Rect Selection { get; private set; } = Int32Rect.Empty; public Native.POINT Pointer { get; private set; }
        public bool Dragged { get; private set; }
        public IReadOnlyList<ShotOverlay> Overlays => _overlays;
        public ShotSession(ShotKind kind, List<ShotScreen> screens, List<Int32Rect> windows, Native.POINT pointer, Action<Int32Rect?> done)
        {
            Kind = kind; _screens = screens; _done = done; Pointer = pointer;
            _windows = windows.Select(w => screens.Select(s => ScreenshotTool.Meet(s.Bounds, w)).Where(m => !m.IsEmpty).Aggregate(Int32Rect.Empty, Join)).Where(w => !w.IsEmpty).ToList();
            if (kind == ShotKind.Window) Selection = UnderPointer();
        }
        static Int32Rect Join(Int32Rect a, Int32Rect b)
        {
            if (a.IsEmpty) return b; int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y); return new Int32Rect(x, y, Math.Max(a.X + a.Width, b.X + b.Width) - x, Math.Max(a.Y + a.Height, b.Y + b.Height) - y);
        }
        Int32Rect UnderPointer() => _windows.Where(w => ScreenshotTool.Contains(w, Pointer)).DefaultIfEmpty(Int32Rect.Empty).First();
        public void Open()
        {
            if (!ToolWindow.Quiet) FocusReturn.Remember();
            foreach (var s in _screens) { var o = new ShotOverlay(this, s); _overlays.Add(o); o.Open(); }
            SystemEvents.DisplaySettingsChanged += DisplayChanged;
            if (ToolWindow.Quiet) return;
            var first = _overlays.FirstOrDefault(o => ScreenshotTool.Contains(o.Screen.Bounds, Pointer)) ?? _overlays[0]; FocusReturn.Take(first.Handle); first.Activate(); first.Focus();
        }
        void DisplayChanged(object s, EventArgs e) => _overlays[0].Dispatcher.BeginInvoke(new Action(Cancel));
        /// The user went to another window: the frozen picture must not stay in the way.
        public void LostFocus() { if (!_over && !_overlays.Any(o => o.Handle == Native.GetForegroundWindow())) Cancel(); }
        public void Down(Native.POINT p) { Pointer = p; _from = p; _down = true; if (Kind == ShotKind.Window) Selection = UnderPointer(); Paint(); }
        public void Move(Native.POINT p)
        {
            Pointer = p; var was = Selection;
            if (Kind == ShotKind.Window) { if (!_down) Selection = UnderPointer(); }
            else if (_down)
            {
                // Both ends belong to the picture, so the last pixel of a monitor can be reached.
                Selection = new Int32Rect(Math.Min(_from.X, p.X), Math.Min(_from.Y, p.Y), Math.Abs(p.X - _from.X) + 1, Math.Abs(p.Y - _from.Y) + 1); Dragged = true;
            }
            if (!was.Equals(Selection)) Paint();
        }
        public void Up(Native.POINT p)
        {
            if (!_down) return; Move(p); _down = false; var r = Selection;
            if (Kind == ShotKind.Window ? !r.IsEmpty && ScreenshotTool.Contains(r, p) : r.Width >= Smallest && r.Height >= Smallest) { End(r); return; }
            Selection = Kind == ShotKind.Window ? UnderPointer() : Int32Rect.Empty; Dragged = false; Paint();        // a click without a drag: go on
        }
        public void Cancel() => End(null);
        void Paint() { foreach (var o in _overlays) o.Repaint(); }
        void End(Int32Rect? r)
        {
            if (_over) return; _over = true; SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            if (!ToolWindow.Quiet) FocusReturn.Now(); foreach (var o in _overlays) o.Close(); _done(r);
        }
    }

    /// The frozen picture of one monitor with everything outside the selection dimmed.
    internal sealed class ShotOverlay : Window
    {
        public readonly ShotScreen Screen; readonly ShotSession _s; readonly Veil _veil; bool _closing; public IntPtr Handle { get; private set; }
        public ShotOverlay(ShotSession s, ShotScreen screen)
        {
            _s = s; Screen = screen; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; WindowStartupLocation = WindowStartupLocation.Manual; ShowActivated = false; UseLayoutRounding = true;
            Background = Brushes.Black; Cursor = s.Kind == ShotKind.Area ? Cursors.Cross : Cursors.Arrow; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            Title = s.Kind == ShotKind.Area ? "Screenshot: drag over an area, Escape cancels" : "Screenshot: click a window, Escape cancels";
            var i = new Image { Source = screen.Picture, Stretch = Stretch.Fill }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.NearestNeighbor);
            _veil = new Veil(this); Content = new Grid { Children = { i, _veil } };
            MouseLeftButtonDown += (o, e) => { CaptureMouse(); _s.Down(At(e)); }; MouseMove += (o, e) => _s.Move(At(e)); MouseLeftButtonUp += (o, e) => { ReleaseMouseCapture(); _s.Up(At(e)); };
            MouseRightButtonUp += (o, e) => _s.Cancel(); PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) { e.Handled = true; _s.Cancel(); } };
            Deactivated += (o, e) => Dispatcher.BeginInvoke(new Action(() => { if (!_closing) _s.LostFocus(); }));
        }
        /// Pixels per DIP of this window, whatever its monitor.
        internal double Scale => ActualWidth > 0 ? Screen.Bounds.Width / ActualWidth : 1;
        Native.POINT At(MouseEventArgs e) { var p = e.GetPosition(this); var k = Scale; return new Native.POINT { X = Screen.Bounds.X + (int)Math.Floor(p.X * k), Y = Screen.Bounds.Y + (int)Math.Floor(p.Y * k) }; }
        public void Repaint() => _veil.InvalidateVisual();
        public void Open()
        {
            Handle = new WindowInteropHelper(this).EnsureHandle(); var ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW; if (ToolWindow.Quiet) ex |= Native.WS_EX_NOACTIVATE;
            Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex & ~Native.WS_EX_APPWINDOW);
            Cloak(1); PlaceHere(); Show(); PlaceHere(); ContentRendered += (s, e) => Cloak(0);       // no black flash before the first frame
            if (Ui.Motion) _veil.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ui.Time(120)) { EasingFunction = Ui.Ease });
        }
        void Cloak(int on) => Native.DwmSetWindowAttribute(Handle, 13, ref on, 4);
        /// Twice: the first move may change the scale of the window and with it its size.
        void PlaceHere() { var b = Screen.Bounds; for (var i = 0; i < 2; i++) Native.SetWindowPos(Handle, Native.HWND_TOPMOST, b.X, b.Y, b.Width, b.Height, Native.SWP_NOACTIVATE); }
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Dispatcher.BeginInvoke(new Action(() => { if (!_closing) { PlaceHere(); Repaint(); } })); }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; base.OnClosing(e); }
        protected override void OnClosed(EventArgs e) { base.OnClosed(e); _s.Cancel(); }

        sealed class Veil : FrameworkElement
        {
            static readonly Brush Dim = Theme.B(Color.FromArgb(110, 0, 0, 0)), Plate = Theme.B(Color.FromArgb(225, 28, 30, 32)); readonly ShotOverlay _o; public Veil(ShotOverlay o) { _o = o; }
            protected override void OnRender(DrawingContext d)
            {
                double w = ActualWidth, h = ActualHeight, k = _o.Scale; var b = _o.Screen.Bounds; var all = _o._s.Selection; var m = ScreenshotTool.Meet(b, all);
                d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
                if (m.IsEmpty) d.DrawRectangle(Dim, null, new Rect(0, 0, w, h));
                else
                {
                    double x = (m.X - b.X) / k, y = (m.Y - b.Y) / k, r = x + m.Width / k, e = y + m.Height / k;
                    d.DrawRectangle(Dim, null, new Rect(0, 0, w, y)); d.DrawRectangle(Dim, null, new Rect(0, e, w, Math.Max(0, h - e))); d.DrawRectangle(Dim, null, new Rect(0, y, x, e - y)); d.DrawRectangle(Dim, null, new Rect(r, y, Math.Max(0, w - r), e - y));
                    // The line lies outside the selection, so it never covers what will be in the picture.
                    var t = (_o._s.Kind == ShotKind.Window ? 3 : 1) / k * Math.Max(1, Math.Round(k)); d.DrawRectangle(null, new Pen(_o._s.Kind == ShotKind.Window ? Theme.Current.AccentB : Brushes.White, t), new Rect(x - t / 2, y - t / 2, r - x + t, e - y + t));
                    if (ScreenshotTool.Contains(b, _o._s.Pointer))
                    {
                        var label = Words(all.Width + " \u00d7 " + all.Height); double lw = label.Width + 16, lh = 24, lx = ToolWindow.Clamp(r - lw, 4, Math.Max(4, w - lw - 4)), ly = e + 8; if (ly + lh > h - 4) ly = y - lh - 8 >= 4 ? y - lh - 8 : e - lh - 8;
                        d.DrawRoundedRectangle(Plate, null, new Rect(lx, ly, lw, lh), 6, 6); d.DrawText(label, new Point(lx + 8, ly + (lh - label.Height) / 2));
                    }
                }
                if (_o._s.Kind == ShotKind.Area && !_o._s.Dragged && ScreenshotTool.Contains(b, _o._s.Pointer))
                {
                    var hint = Words("Drag over an area. Escape cancels."); double hw = hint.Width + 28; if (hw > w) return;
                    d.DrawRoundedRectangle(Plate, null, new Rect((w - hw) / 2, h - 96, hw, 34), 10, 10); d.DrawText(hint, new Point((w - hint.Width) / 2, h - 96 + (34 - hint.Height) / 2));
                }
            }
            FormattedText Words(string s) => new FormattedText(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(_o.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 13, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
    }

    /// The real screen.
    internal sealed class ScreenSource : IShotSource
    {
        [StructLayout(LayoutKind.Sequential)] struct BMIH { public int Size, W, H; public ushort Planes, Bpp; public int Comp, ImgSize, X, Y, Used, Important; }
        delegate bool MonitorProc(IntPtr m, IntPtr dc, ref Native.RECT r, IntPtr p); delegate bool WindowProc(IntPtr h, IntPtr p);
        [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc f, IntPtr p);
        [DllImport("user32")] static extern bool EnumWindows(WindowProc f, IntPtr p);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Native.RECT r, int n);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);
        [DllImport("dwmapi")] static extern int DwmFlush();
        [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BMIH i, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32")] static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, uint op);

        /// Waits until windows that were just hidden are gone from the screen.
        public static void Settle() { DwmFlush(); DwmFlush(); }
        public Native.POINT Pointer() { Native.POINT p; Native.GetCursorPos(out p); return p; }
        public List<ShotScreen> Grab()
        {
            var all = new List<Int32Rect>(); EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr d, ref Native.RECT r, IntPtr p) => { all.Add(new Int32Rect(r.Left, r.Top, r.Width, r.Height)); return true; }, IntPtr.Zero);
            var list = new List<ShotScreen>(); var screen = GetDC(IntPtr.Zero); var dc = CreateCompatibleDC(screen);
            try
            {
                foreach (var b in all)
                {
                    var i = new BMIH { Size = 40, W = b.Width, H = -b.Height, Planes = 1, Bpp = 32 }; IntPtr bits; var bmp = CreateDIBSection(dc, ref i, 0, out bits, IntPtr.Zero, 0); if (bmp == IntPtr.Zero) continue;
                    var old = SelectObject(dc, bmp);
                    try
                    {
                        if (!BitBlt(dc, 0, 0, b.Width, b.Height, screen, b.X, b.Y, 0x00CC0020)) continue;
                        var s = BitmapSource.Create(b.Width, b.Height, 96, 96, PixelFormats.Bgr32, null, bits, b.Width * b.Height * 4, b.Width * 4); s.Freeze(); list.Add(new ShotScreen { Bounds = b, Picture = s });
                    }
                    finally { SelectObject(dc, old); DeleteObject(bmp); }
                }
            }
            finally { DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); }
            return list;
        }
        public List<Int32Rect> Windows()
        {
            var list = new List<Int32Rect>(); var me = System.Diagnostics.Process.GetCurrentProcess().Id; var cls = new StringBuilder(64);
            EnumWindows((h, p) =>
            {
                int v, pid; Native.RECT r; if (!IsWindowVisible(h) || IsIconic(h) || (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & 0x20) != 0) return true;       // clicks go through it: an invisible helper
                if (DwmGetWindowAttribute(h, 14, out v, 4) == 0 && v != 0) return true; GetWindowThreadProcessId(h, out pid); if (pid == me) return true;
                cls.Length = 0; GetClassName(h, cls, 64); var c = cls.ToString(); if (c == "Progman" || c == "WorkerW" || GetWindowTextLength(h) == 0 && !c.StartsWith("Shell_", StringComparison.Ordinal)) return true;
                if (DwmGetWindowAttribute(h, 9, out r, 16) == 0 && r.Width > 8 && r.Height > 8) list.Add(new Int32Rect(r.Left, r.Top, r.Width, r.Height)); return true;
            }, IntPtr.Zero);
            return list;
        }
    }
}
