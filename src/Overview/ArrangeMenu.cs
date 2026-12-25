using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// Small pictures of screen layouts; a click puts the target window there. Never takes the keyboard, so the target keeps it.
    /// Create once and keep.
    public sealed class ArrangeMenu : GlassWindow
    {
        const double CellW = 48, CellH = 38, Pad = 8, Radius = 14;
        static readonly (Spot Spot, string Name)[] Items =
        {
            (Spot.Left, "Left half"), (Spot.Right, "Right half"), (Spot.Top, "Top half"), (Spot.Bottom, "Bottom half"),
            (Spot.TopLeft, "Top left quarter"), (Spot.TopRight, "Top right quarter"), (Spot.BottomLeft, "Bottom left quarter"), (Spot.BottomRight, "Bottom right quarter"),
            (Spot.Full, "Fill the screen"), (Spot.Centre, "Centre"), (Spot.Restore, "Previous size and place"),
        };
        readonly UniformGrid _grid = new UniformGrid { Columns = 4 }; readonly Tween _shown = new Tween(); IntPtr _target; bool _hooked, _closed; double _x, _y;
        public bool IsOpen { get; private set; }
        /// The popup was dismissed, by whatever.
        public event Action Closed_;

        public ArrangeMenu() : base(false)
        {
            Shadow = Elevation.Panel; Title = "Arrange window"; AutomationProperties.SetName(this, "Arrange window"); Opacity = 0;
            Theme.Changed += Recolour; SystemEvents.DisplaySettingsChanged += DisplayChanged; ClickAway.Watch(this, Dismiss);
        }

        /// The popup hangs below the point (physical pixels), centred on it; above it when there is no room below.
        public void ShowFor(IntPtr target, double xPx, double yPx)
        {
            if (_closed) return; if (!Win.IsWindow(target)) { Dismiss(); return; }
            _target = target; _x = xPx; _y = yPx; Build(); Put(); IsOpen = true;
            if (!IsVisible) { _shown.Set(0); Draw(); Show(); }
            _shown.To(1, 120); Draw(); Wake();
        }
        public void Dismiss() { if (!IsOpen) return; IsOpen = false; _shown.To(0, 120); Wake(); Closed_?.Invoke(); }

        void Put()
        {
            new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            var mon = Native.MonitorFromPoint(new Native.POINT { X = (int)_x, Y = (int)_y }, 2); var a = Win.Monitor(mon).rcWork; var s = Win.Scale(mon);
            double w = Math.Ceiling((4 * CellW + 2 * Pad + 2) * s), h = Math.Ceiling((3 * CellH + 2 * Pad + 2) * s), e = 8 * s;
            double x = Math.Max(a.Left + e, Math.Min(a.Right - e - w, _x - w / 2)), y = _y + h + e <= a.Bottom ? _y : _y - h;
            Place(x, Math.Max(a.Top + e, Math.Min(a.Bottom - e - h, y)), w, h); SetGlass(0, 0, w, h, Radius * s);
        }
        void Build()
        {
            var t = Theme.Current; _grid.Children.Clear();
            foreach (var i in Items) _grid.Children.Add(Make(i.Spot, i.Name));
            if (_grid.Parent is Border old) old.Child = null;
            var surface = Ui.Surface(Radius, _grid); surface.Padding = new Thickness(Pad); if (!HasBlur && Hwnd != IntPtr.Zero) surface.Background = Theme.B(t.Solid); Content = surface;
        }
        Button Make(Spot spot, string name)
        {
            var t = Theme.Current; var enabled = spot != Spot.Restore || WindowArranger.CanRestore(_target); var back = new Border { CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Child = Picture(spot, t.SubB) };
            var b = new Button { Content = back, Focusable = false, Template = WindowPreviews.Bare, IsEnabled = enabled, Opacity = enabled ? 1 : .35 }; AutomationProperties.SetName(b, name);
            b.ToolTip = new ToolTip { Content = Ui.Text(name, t.InkB, 12.5), Background = Theme.B(t.Solid), BorderBrush = t.EdgeB, Padding = new Thickness(8, 3, 8, 4), HasDropShadow = false }; ToolTipService.SetInitialShowDelay(b, 500);
            b.MouseEnter += (s, e) => { back.Background = t.HoverB; back.Child = Picture(spot, t.AccentB); }; b.MouseLeave += (s, e) => { back.Background = Brushes.Transparent; back.Child = Picture(spot, t.SubB); };
            b.Click += (s, e) => { Dismiss(); WindowArranger.Arrange(_target, spot); };
            return b;
        }
        /// A 30 x 21 screen with the part that the window will fill.
        static FrameworkElement Picture(Spot spot, Brush ink)
        {
            var c = new Canvas { Width = 30, Height = 21, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            if (spot == Spot.Restore)
            {
                c.Children.Add(new Path { Data = Geometry.Parse("M9 4.500 5 8.500l4 4 M5.500 8.500h12.500a4.750 4.750 0 0 1 0 9.500h-7"), Stroke = ink, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
                return c;
            }
            c.Children.Add(new Rectangle { Width = 30, Height = 21, RadiusX = 4, RadiusY = 4, Stroke = ink, StrokeThickness = 1.25 });
            var r = WindowArranger.Target(new Native.RECT { Left = 0, Top = 0, Right = 24, Bottom = 15 }, spot, 12, 8);
            // A hair of space between the two halves, so "half" reads as half and not as full.
            double x = 3 + r.Left, y = 3 + r.Top, w = r.Width, h = r.Height; if (w == 12 && spot != Spot.Centre) { w = 11.25; if (r.Left > 0) x += .75; } if (h < 15 && spot != Spot.Centre) { h = 6.75; if (r.Top > 0) y = 3 + 8.25; }
            var fill = new Rectangle { Width = w, Height = h, RadiusX = 1.75, RadiusY = 1.75, Fill = ink }; Canvas.SetLeft(fill, x); Canvas.SetTop(fill, y); c.Children.Add(fill); return c;
        }

        void Recolour() { if (IsOpen) Build(); }
        void DisplayChanged(object s, EventArgs e) => Dispatcher.BeginInvoke(new Action(Dismiss));
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Dispatcher.BeginInvoke(new Action(() => { if (IsOpen) Put(); })); }
        void Wake() { if (_hooked || _closed) return; _hooked = true; CompositionTarget.Rendering += Frame; }
        void Unhook() { if (_hooked) { _hooked = false; CompositionTarget.Rendering -= Frame; } }
        void Draw() { Opacity = _shown.Value; SetGlassOpacity(_shown.Value); }
        void Frame(object s, EventArgs e) { _shown.Step(((RenderingEventArgs)e).RenderingTime); Draw(); if (_shown.Active) return; Unhook(); if (!IsOpen) Hide(); }
        protected override void OnClosed(EventArgs e) { _closed = true; IsOpen = false; Unhook(); Theme.Changed -= Recolour; SystemEvents.DisplaySettingsChanged -= DisplayChanged; base.OnClosed(e); }

        internal Button Part(int i) => (Button)_grid.Children[i];
        internal IntPtr HandleForTest => Hwnd;
    }
}
