using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// What the small popups share: fade, place, theme, keyboard and closing. Create once and keep; opening only shows it.
    public abstract class ToolWindow : GlassWindow
    {
        readonly BarTween _fade; readonly bool _keys; readonly double _radius; bool _closed;
        protected Border Surface { get; private set; }
        public bool IsOpen { get; private set; }
        /// Environment.TickCount of the last closing: the press that closed it must not open it again.
        internal int ClosedAt = Environment.TickCount - 100000;
        /// Tests: never take the keyboard from whoever is using the PC.
        internal static bool Quiet;
        internal IntPtr HwndForTest => Hwnd; internal void LayForTest() => Lay();

        /// keys: takes the keyboard and closes when the user goes elsewhere. Derived constructors end with Rebuild().
        internal ToolWindow(bool keys, Elevation shadow, double radius, string title) : base(keys)
        {
            Shadow = shadow; Title = title; _keys = keys; _radius = radius;
            _fade = new BarTween(0, v => { if (Surface != null) Surface.Opacity = v; SetGlassOpacity(v); });
            if (Stays) { Kept.Add(this); var was = Remembers && !Quiet ? Places.Of(title) : null; if (was != null) { _put = new Point(was.X, was.Y); if (was.W > 0 && Resizes) _size = new Size(Math.Max(Least.Width, was.W), Math.Max(Least.Height, was.H)); } } else if (keys) { ClickAway.Watch(this, () => Vanish(false)); Deactivated += (s, e) => Vanish(false); }
            Theme.Changed += Rebuild; SystemEvents.DisplaySettingsChanged += DisplayChanged;
        }
        /// The content for the current theme.
        protected abstract UIElement Build();
        /// Calls Fit with the current place and size.
        protected abstract void Lay();
        /// True: it stays when the user goes elsewhere, and can be dragged. It then needs a close button. Constant: the constructor asks.
        internal virtual bool Stays => false;
        /// True: the user can pull its edges. Least is the smallest it gets.
        internal virtual bool Resizes => false; internal virtual Size Least => new Size(320, 200);
        /// False: opens in its usual place after a restart.
        internal virtual bool Remembers => Stays;
        bool _drag; Point? _put; Size? _size; double _k = 1;
        void Remember() { if (Remembers && !Quiet && _put != null) Places.Keep(Title, _put.Value.X, _put.Value.Y, _size?.Width ?? 0, _size?.Height ?? 0); }
        void Resize(double w, double h)
        {
            Native.RECT r; if (_put == null && Native.GetWindowRect(Hwnd, out r)) _put = new Point(r.Left, r.Top); var m = MonitorAt(_put.Value.X + 20, _put.Value.Y + 20, out _k).rcWork;
            _size = new Size(Math.Round(Clamp(w, Least.Width, Math.Max(Least.Width, (m.Right - _put.Value.X) / _k))), Math.Round(Clamp(h, Least.Height, Math.Max(Least.Height, (m.Bottom - _put.Value.Y) / _k)))); _drag = true; try { Lay(); } finally { _drag = false; }
        }
        /// For a second press of its shortcut: when it is open behind the user's work it gets the keyboard back instead of closing.
        protected bool Returned() { if (!IsOpen || !Stays || !_keys || IsActive || Quiet) return false; FocusReturn.Remember(); KeepInFront(true); FocusReturn.Take(Hwnd); Activate(); return true; }
        void Drag(System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ButtonState != System.Windows.Input.MouseButtonState.Pressed || e.Handled) return; _drag = true; try { DragMove(); } catch (InvalidOperationException) { } finally { _drag = false; } if (IsOpen && _put != null) { Lay(); Native.RECT r; if (Native.GetWindowRect(Hwnd, out r)) _put = new Point(r.Left, r.Top); Remember(); }
        }
        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); if (Stays) HwndSource.FromHwnd(Hwnd).AddHook(Hook); }
        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            // Dragging moves only this window: take the blur along.
            if (msg == 0x47 && _drag) { Native.RECT r; if (Native.GetWindowRect(h, out r)) { _put = new Point(r.Left, r.Top); PlaceBacking(r.Left, r.Top, r.Width, r.Height); } }
            else if (msg == 0x21) FocusReturn.Remember();      // WM_MOUSEACTIVATE: the user is coming from another window
            return IntPtr.Zero;
        }
        /// Faded out and hidden: let go of what is no longer needed.
        protected virtual void OnHidden() { }

        protected void Rebuild()
        {
            if (_closed) return;
            Foreground = Theme.Current.InkB; Surface = Ui.Surface(_radius, Resizes ? Grips.Around(Build(), () => new Size(Surface.Width, Surface.Height), () => _k, Resize, Remember) : Build());
            Surface.HorizontalAlignment = HorizontalAlignment.Left; Surface.VerticalAlignment = VerticalAlignment.Top; Surface.Opacity = _fade.Value;
            if (Hwnd != IntPtr.Zero && !HasBlur) Surface.Background = Theme.B(Theme.Current.Solid);
            if (Stays) { if (Surface.Background == null) Surface.Background = System.Windows.Media.Brushes.Transparent; Surface.MouseLeftButtonDown += (s, e) => Drag(e); }
            Content = Surface; if (IsOpen) Lay();
        }
        /// x, y in physical pixels; the rest in DIPs.
        protected void Fit(double x, double y, double w, double h, double scale)
        {
            _k = scale; if (_size != null) { w = _size.Value.Width; h = _size.Value.Height; }
            if (_put != null)
            {
                // Where the user dragged it, but never off the screen.
                x = _put.Value.X; y = _put.Value.Y; var m = MonitorAt(x + w * scale / 2, y + 20, out scale).rcWork; _k = scale; if (_size != null && !_drag) { w = Math.Min(w, m.Width / scale); h = Math.Min(h, m.Height / scale); } if (!_drag) { x = Clamp(x, m.Left, m.Right - w * scale); y = Clamp(y, m.Top, m.Bottom - h * scale); }
            }
            Surface.Width = w; Surface.Height = h; double W = Math.Round(w * scale), H = Math.Round(h * scale);
            Place(Math.Round(x), Math.Round(y), W, H); SetGlass(0, 0, W, H, _radius * scale);
        }
        protected void Appear()
        {
            if (_closed) return;
            var take = _keys && !Quiet; if (take && !IsOpen) FocusReturn.Remember();
            IsOpen = true; new WindowInteropHelper(this).EnsureHandle(); if (!HasBlur) Surface.Background = Theme.B(Theme.Current.Solid);
            Lay();
            if (!IsVisible) { ShowActivated = take; Show(); Lay(); }
            _fade.To(1, 140);
            if (take) { if (!FocusReturn.Take(Hwnd)) Log.Write("popup could not take the keyboard"); Activate(); }
        }
        protected void Vanish(bool giveBack, bool atOnce = false)
        {
            if (!IsOpen || Held) return;
            IsOpen = false; ClosedAt = Environment.TickCount; if (giveBack && _keys && !Quiet) FocusReturn.Now();
            _fade.To(0, atOnce ? 0 : Ui.Out, () => { if (_closed) return; Hide(); OnHidden(); });
        }
        /// While true nothing closes the window (a drag out of it is under way).
        protected bool Held;
        /// Closes and gives the keyboard back.
        public void Dismiss() => Vanish(true);

        /// Focusing an element also activates its window, so tests must not.
        protected static void FocusOn(UIElement e) { if (!Quiet) e?.Focus(); }
        protected void Say(string s)
        {
            if (AutomationPeer.ListenerExists(AutomationEvents.Notification) && Surface?.Child != null)
                (UIElementAutomationPeer.CreatePeerForElement(this))?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, s, "tool");
        }
        void DisplayChanged(object s, EventArgs e) => Dispatcher.BeginInvoke(new Action(() => { if (IsOpen) Lay(); }));
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); DisplayChanged(null, null); }
        protected override void OnClosed(EventArgs e)
        {
            _closed = true; IsOpen = false; _fade.Stop(); Theme.Changed -= Rebuild; SystemEvents.DisplaySettingsChanged -= DisplayChanged; base.OnClosed(e);
        }

        /// Monitor under (or nearest to) a physical point.
        internal static Native.MONITORINFO MonitorAt(double x, double y, out double scale)
        {
            var m = Native.MonitorFromPoint(new Native.POINT { X = (int)x, Y = (int)y }, 2); var i = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
            Native.GetMonitorInfo(m, ref i); uint dx, dy; scale = Native.GetDpiForMonitor(m, 0, out dx, out dy) == 0 ? dx / 96.0 : 1; return i;
        }
        internal static double Clamp(double v, double min, double max) => Math.Max(min, Math.Min(max, v));
    }

    internal static class ToolIcons
    {
        public const string Pin = "M9 4h6l-.8 6 3.300 3.500H6.500L9.800 10zM12 13.500V20", Trash = "M5 7h14M10 7V4.500h4V7M7 7l.8 12.500h8.400L17 7M10.500 10.500v5.500M13.500 10.500v5.500",
            Folder = "M3 7.500a2 2 0 0 1 2-2h4l2 2.500h8a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z", Area = "M4 8V5.500A1.500 1.500 0 0 1 5.500 4H8M16 4h2.500A1.500 1.500 0 0 1 20 5.500V8M20 16v2.500a1.500 1.500 0 0 1-1.500 1.500H16M8 20H5.500A1.500 1.500 0 0 1 4 18.500V16M11 4h2M11 20h2M4 11v2M20 11v2",
            Window = "M5.500 5h13A1.500 1.500 0 0 1 20 6.500v11a1.500 1.500 0 0 1-1.500 1.500h-13A1.500 1.500 0 0 1 4 17.500v-11A1.500 1.500 0 0 1 5.500 5zM4 9h16", Text = "M5 6h14M5 11h14M5 16h9";
    }
    /// A small square button with an icon only.
    internal static class ToolButton
    {
        public static PanelButton Make(string icon, string name, Action click, double size = 32)
        {
            var b = new PanelButton(6, name) { Width = size, Height = size, ToolTip = name, HorizontalContentAlignment = HorizontalAlignment.Center, Content = StartIcons.Draw(icon, 18, Theme.Current.SubB) };
            b.Click += (s, e) => { e.Handled = true; click(); }; return b;
        }
    }
}
