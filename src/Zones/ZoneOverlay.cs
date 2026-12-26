using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace GlassDesktop
{
    /// Shows the columns of one screen while a window is dragged. Clicks go through it.
    internal sealed class ZoneOverlay : Window
    {
        sealed class Sheet : FrameworkElement
        {
            public Native.RECT[] Zones = new Native.RECT[0]; public Native.RECT Area; public int First, Last; public double Scale = 1;
            protected override void OnRender(DrawingContext d)
            {
                var t = Theme.Current; const double gap = 4; Rect At(Native.RECT r) => new Rect((r.Left - Area.Left) / Scale + gap, (r.Top - Area.Top) / Scale + gap, Math.Max(1, r.Width / Scale - 2 * gap), Math.Max(1, r.Height / Scale - 2 * gap));
                var back = t.Solid; back.A = 110; var line = new Pen(t.OffB, 1); for (var i = 0; i < Zones.Length; i++) if (i < First || i > Last) d.DrawSquircle(Theme.B(back), line, At(Zones[i]), 10);
                if (Zones.Length == 0) return; var c = t.Accent; c.A = 90; d.DrawSquircle(Theme.B(c), new Pen(t.AccentB, 2), At(ZoneMath.Join(Zones[First], Zones[Last])), 10);
            }
        }
        readonly Sheet _sheet = new Sheet(); IntPtr _hwnd;
        public ZoneOverlay()
        {
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true; IsHitTestVisible = false; Title = "Zones"; Content = _sheet;
        }
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e); _hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, (Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x20) & ~Native.WS_EX_APPWINDOW);
        }
        public void ShowOn(Native.RECT area, double scale, Native.RECT[] zones, int first, int last)
        {
            var moved = !IsVisible || area.Left != _sheet.Area.Left || area.Top != _sheet.Area.Top || area.Width != _sheet.Area.Width || area.Height != _sheet.Area.Height;
            if (_going) { _going = false; BeginAnimation(OpacityProperty, new DoubleAnimation(1, Ui.Time(80))); }
            if (!moved && first == _sheet.First && last == _sheet.Last) return;
            _sheet.Zones = zones; _sheet.Area = area; _sheet.Scale = scale; _sheet.First = first; _sheet.Last = last; _sheet.InvalidateVisual(); if (!moved) return;
            new WindowInteropHelper(this).EnsureHandle(); Put(area); if (!IsVisible) { if (Ui.Motion) BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ui.Time(100))); Show(); } Put(area);
        }
        void Put(Native.RECT a) { for (var i = 0; i < 2; i++) Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, a.Left, a.Top, a.Width, a.Height, Native.SWP_NOACTIVATE); }     // twice: the first may change the scale
        bool _going;
        public void Away()
        {
            if (!IsVisible || _going) return; if (!Ui.Motion) { BeginAnimation(OpacityProperty, null); Hide(); return; }
            _going = true; var a = new DoubleAnimation(0, Ui.Time(Ui.Out)) { EasingFunction = Ui.Ease }; a.Completed += (s, e) => { if (!_going) return; _going = false; BeginAnimation(OpacityProperty, null); Hide(); }; BeginAnimation(OpacityProperty, a);
        }
    }
}
