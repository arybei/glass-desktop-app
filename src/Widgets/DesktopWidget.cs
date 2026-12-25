using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace GlassDesktop
{
    /// Where a widget stands, in DIP from the top left of the screen's free area. Without a screen it takes its place in the column.
    public sealed class WidgetSpot { public string Kind { get; set; } = ""; public double X { get; set; } public double Y { get; set; } public string Screen { get; set; } = ""; }

    /// A piece of glass on the desktop, behind every window. Never takes the keyboard; dragging moves it.
    public abstract class DesktopWidget : GlassWindow
    {
        internal const double Wide = 248, Gap = 12, Radius = 18; internal static readonly string[] Kinds = { "clock", "weather", "calendar", "song", "coins", "stats", "note" };
        public static string NameOf(string kind) => kind == "stats" ? "PC stats" : kind == "note" ? "Latest note" : char.ToUpperInvariant(kind[0]) + kind.Substring(1);
        public static List<WidgetSpot> Chosen => (Settings.Current.Widgets ?? new List<WidgetSpot>()).Where(w => w != null && Array.IndexOf(Kinds, w.Kind) >= 0).GroupBy(w => w.Kind).Select(g => g.First()).ToList();
        internal static DesktopWidget Make(string kind)
        {
            switch (kind) { case "clock": return new ClockWidget(); case "weather": return new WeatherWidget(); case "calendar": return new CalendarWidget(); case "song": return new SongWidget(); case "coins": return new CoinsWidget(); case "stats": return new StatsWidget(); case "note": return new NoteWidget(); default: return null; }
        }

        [StructLayout(LayoutKind.Sequential)] struct WINDOWPOS { public IntPtr Hwnd, After; public int X, Y, W, H; public uint Flags; }
        internal readonly string Kind; public event Action SettingsRequested; public event Action<string> OpenRequested; Border _surface; Native.POINT _from; Native.RECT _at; bool _down, _moved, _started, _closed; static readonly List<DesktopWidget> All = new List<DesktopWidget>();
        internal Native.RECT PlaceForTest => _at; internal FrameworkElement SurfaceForTest => _surface; internal IntPtr HwndForTest => Hwnd;

        protected DesktopWidget(string kind) : base(false)
        {
            Kind = kind; Shadow = Elevation.Panel; Topmost = false; Title = NameOf(kind) + " widget"; AutomationProperties.SetName(this, Title); Width = Wide; Height = 100; All.Add(this);
            Theme.Changed += Rebuild;
            MouseLeftButtonDown += (s, e) => { Native.GetCursorPos(out _from); _down = true; _moved = false; CaptureMouse(); }; MouseMove += (s, e) => Drag(); MouseLeftButtonUp += (s, e) => { if (!_down) return; var moved = _moved; ReleaseMouseCapture(); if (!moved) Open_(); };
            LostMouseCapture += (s, e) => { if (_down && _moved) Keep(); _down = false; };
            MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true; Native.POINT p; Native.GetCursorPos(out p); var l = new List<MenuEntry> { new MenuEntry { Text = "Remove from desktop", Run = () => { Settings.Current.Widgets = Chosen.Where(w => w.Kind != Kind).ToList(); Settings.Apply(); } }, new MenuEntry { Text = "Widget settings", Leaves = true, Run = () => SettingsRequested?.Invoke() } }; var more = More(e.OriginalSource as DependencyObject); if (more != null) l.InsertRange(0, new[] { more, new MenuEntry() }); new DockMenu(l, p.X, p.Y).Show();
            };
        }
        /// In its place before anyone sees it.
        public void Begin() { new WindowInteropHelper(this).EnsureHandle(); if (!_started) { _started = true; Start(); } Rebuild(); PutBack(); Show(); PutBack(); }
        protected abstract UIElement Build(Theme t);
        protected abstract void Fill();
        protected virtual void Start() { }
        protected virtual void Stop() { }
        /// A click that did not move it.
        protected virtual void Open_() { }
        /// An entry for the thing right under the pointer.
        internal virtual MenuEntry More(DependencyObject at) => null;
        protected void Ask() => OpenRequested?.Invoke(Kind);
        protected void Post(Action a) { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() => { if (!_closed) a(); })); }

        protected void Rebuild()
        {
            if (_closed) return; var t = Theme.Current; Foreground = t.InkB; _surface = Ui.Surface(Radius, Build(t)); _surface.Width = Wide; _surface.HorizontalAlignment = HorizontalAlignment.Left; _surface.VerticalAlignment = VerticalAlignment.Top; if (Hwnd != IntPtr.Zero && !HasBlur) _surface.Background = Theme.B(t.Solid); Content = _surface; Update();
        }
        /// New content may need another height; then those below it in the column move too.
        protected void Update() { if (_closed || _surface == null) return; Fill(); var h = High; if (h == _high) return; _high = h; if (Hwnd != IntPtr.Zero) foreach (var w in All.ToList()) w.PutBack(); }
        double _high; internal double High { get { if (_surface == null) return 0; _surface.Measure(new Size(Wide, double.PositiveInfinity)); return Math.Ceiling(_surface.DesiredSize.Height); } }

        static IEnumerable<KeyValuePair<string, IntPtr>> Screens() { foreach (var m in Native.Monitors()) yield return new KeyValuePair<string, IntPtr>(Device(m), m); }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct INFOEX { public int Size; public Native.RECT Monitor, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr m, ref INFOEX i);
        static string Device(IntPtr m) { var i = new INFOEX { Size = Marshal.SizeOf(typeof(INFOEX)) }; return GetMonitorInfoW(m, ref i) ? i.Device : ""; }

        /// Where the settings say, kept inside the screen. Without a saved place: a column at the right of the main screen, and further ones beside it.
        internal static Native.RECT Where(WidgetSpot spot, double high, IEnumerable<KeyValuePair<string, double>> column, Native.RECT work, double scale)
        {
            double w = Math.Round(Wide * scale), h = Math.Round(high * scale), x, y;
            if (string.IsNullOrEmpty(spot.Screen))
            {
                double free = work.Height / scale - 2 * Gap, at = 0; var col = 0; foreach (var c in column) { if (at > 0 && at + c.Value > free) { at = 0; col++; } if (c.Key == spot.Kind) break; at += c.Value + Gap; }
                x = work.Right - (Gap + Wide + col * (Wide + Gap)) * scale; y = work.Top + (Gap + at) * scale;
            }
            else { x = work.Left + spot.X * scale; y = work.Top + spot.Y * scale; }
            x = Math.Round(Math.Max(work.Left, Math.Min(work.Right - w, x))); y = Math.Round(Math.Max(work.Top, Math.Min(work.Bottom - h, y))); return new Native.RECT { Left = (int)x, Top = (int)y, Right = (int)(x + w), Bottom = (int)(y + h) };
        }
        /// To its place again, after the screens, its height or the settings changed.
        public void PutBack()
        {
            if (_closed || Hwnd == IntPtr.Zero || _down) return; var spot = Chosen.FirstOrDefault(w => w.Kind == Kind); if (spot == null) return;
            var m = Screens().FirstOrDefault(s => s.Key == spot.Screen).Value; if (m == IntPtr.Zero) { m = Native.Monitors()[0]; if (spot.Screen.Length > 0) spot = new WidgetSpot { Kind = Kind }; }
            uint a, b; var scale = Native.GetDpiForMonitor(m, 0, out a, out b) == 0 ? a / 96.0 : 1; var column = Chosen.Where(w => string.IsNullOrEmpty(w.Screen) || w.Kind == Kind && spot.Screen.Length == 0).Select(w => new KeyValuePair<string, double>(w.Kind, All.FirstOrDefault(x => x.Kind == w.Kind)?._high ?? 100)).ToList();
            var i = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(m, ref i); Put(Where(spot, _high, column, i.rcWork, scale), scale);
        }
        void Put(Native.RECT r, double scale) { _at = r; Place(r.Left, r.Top, r.Width, r.Height); SetGlass(0, 0, r.Width, r.Height, Radius * scale); Sink(); }
        /// Behind every window, in front of the wallpaper.
        void Sink() { const uint f = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x200; Native.SetWindowPos(Hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, f); Native.SetWindowPos(Backing, Hwnd, 0, 0, 0, 0, f); }
        internal void Follow() { Update(); PutBack(); }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e); SetTopmost(false); HwndSource.FromHwnd(Hwnd).AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool done) =>
            {
                // A click must not lift it above the windows.
                if (msg == 0x21) { done = true; return new IntPtr(3); }
                if (msg == 0x46) { var p = Marshal.PtrToStructure<WINDOWPOS>(l); if ((p.Flags & 4) == 0 && p.After != Native.HWND_BOTTOM) { p.After = Native.HWND_BOTTOM; Marshal.StructureToPtr(p, l, false); } } return IntPtr.Zero;
            });
        }
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); if (!_down) Dispatcher.BeginInvoke(new Action(PutBack)); }

        void Drag()
        {
            if (!_down) return; Native.POINT p; Native.GetCursorPos(out p); int dx = p.X - _from.X, dy = p.Y - _from.Y; if (!_moved && Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return; _moved = true;
            Place(_at.Left + dx, _at.Top + dy, _at.Width, _at.Height);
        }
        void Keep() { Native.POINT p; Native.GetCursorPos(out p); Land(_at.Left + p.X - _from.X, _at.Top + p.Y - _from.Y, p); }
        /// Lands on a grid of 12, so widgets are easy to line up.
        internal void Land(double x, double y, Native.POINT p)
        {
            var m = Native.MonitorFromPoint(p, 2); uint a, b; var scale = Native.GetDpiForMonitor(m, 0, out a, out b) == 0 ? a / 96.0 : 1; var i = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(m, ref i);
            double Grid(double v, double free) => Math.Max(0, Math.Min(Math.Max(0, free), Math.Round(v / Gap) * Gap)); _down = false;
            // Whoever leaves the column must not pull the others up: from now on each keeps the place it has.
            var list = Chosen.Select(w => { if (w.Kind != Kind) { var o = All.FirstOrDefault(q => q.Kind == w.Kind); return !string.IsNullOrEmpty(w.Screen) || o == null || o._at.Width == 0 ? w : o.Fixed(); } return new WidgetSpot { Kind = Kind, Screen = Device(m), X = Grid((x - i.rcWork.Left) / scale, i.rcWork.Width / scale - Wide), Y = Grid((y - i.rcWork.Top) / scale, i.rcWork.Height / scale - _high) }; }).ToList();
            Settings.Current.Widgets = list; Settings.Apply(); PutBack();
        }
        WidgetSpot Fixed()
        {
            var m = Native.MonitorFromPoint(new Native.POINT { X = _at.Left + _at.Width / 2, Y = _at.Top + _at.Height / 2 }, 2); uint a, b; var scale = Native.GetDpiForMonitor(m, 0, out a, out b) == 0 ? a / 96.0 : 1; var i = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(m, ref i);
            return new WidgetSpot { Kind = Kind, Screen = Device(m), X = (_at.Left - i.rcWork.Left) / scale, Y = (_at.Top - i.rcWork.Top) / scale };
        }
        protected override void OnClosed(EventArgs e) { _closed = true; All.Remove(this); Theme.Changed -= Rebuild; if (_started) Stop(); base.OnClosed(e); foreach (var w in All.ToList()) w.PutBack(); }
    }
}
