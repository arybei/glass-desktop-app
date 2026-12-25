using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The middle of the top bar grows for a moment to say something: a new song, a finished download. Black in both themes, never takes the keyboard.
    internal sealed class Island : GlassWindow
    {
        [System.Runtime.InteropServices.DllImport("user32")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        const double Wide = 460, High = 72, SmallW = 120, SmallH = 24; static readonly Brush Black = Theme.B(Color.FromRgb(12, 13, 14)), White = Theme.B(Color.FromRgb(240, 241, 242)), Grey = Theme.B(Color.FromRgb(165, 170, 175));
        readonly Border _pill = new Border { Background = Black, CornerRadius = new CornerRadius(18), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0), ClipToBounds = true, Width = SmallW, Height = SmallH };
        readonly DispatcherTimer _stay = new DispatcherTimer(); Action _click; bool _open, _closed;
        public Island() : base(false)
        {
            Title = "Island"; Width = Wide; Height = High; Content = new Grid { Children = { _pill } };
            _stay.Tick += (s, e) => { if (_pill.IsMouseOver) return; Away(); };
            _pill.MouseLeftButtonUp += (s, e) => { var c = _click; Away(); c?.Invoke(); };
        }
        public void Tell(UIElement picture, string head, string sub, Action click = null, int ms = 3200, bool secret = false)
        {
            if (_closed || !Settings.Current.Island || GameMode.Active || WindowTracker.FullScreenOn(0)) return;
            var a = Ui.Text(head, White, 13, FontWeights.SemiBold); var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { a } }; a.MaxWidth = 300; var two = !string.IsNullOrEmpty(sub); if (two) { var b = Ui.Text(sub, Grey, 12); b.MaxWidth = 300; texts.Children.Add(b); }
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(two ? 10 : 14, 0, two ? 20 : 16, 0) }; var side = two ? 40 : 18;
            var frame = new Border { Width = side, Height = side, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Child = picture }; row.Children.Add(frame); row.Children.Add(texts);
            row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); double w = Math.Max(SmallW, Math.Min(Wide - 20, Math.Ceiling(row.DesiredSize.Width))), h = two ? 60 : 36;
            _pill.Child = row; _click = click; _pill.Cursor = click == null ? null : System.Windows.Input.Cursors.Hand; AutomationProperties.SetName(this, head + (two ? ", " + sub : ""));
            new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle(); SetWindowDisplayAffinity(Hwnd, secret ? 0x11u : 0u);
            double s; var m = Native.PrimaryMonitor(out s); Place(m.Left + (m.Width - Wide * s) / 2, m.Top, Wide * s, High * s); if (!_open) { _open = true; Show(); Place(m.Left + (m.Width - Wide * s) / 2, m.Top, Wide * s, High * s); } SetTopmost(true);
            Grow(w, h, 1, 340, null); if (Ui.Motion) row.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ui.Time(200)) { BeginTime = Ui.Time(110) });
            _stay.Stop(); _stay.Interval = TimeSpan.FromMilliseconds(ms); _stay.Start();
        }
        void Away() { _stay.Stop(); if (!_open) return; _open = false; if (Ui.Motion) _pill.Child?.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Ui.Time(90))); Grow(SmallW, SmallH, 0, 240, () => { if (!_open && !_closed) Hide(); }); }
        void Grow(double w, double h, double o, double ms, Action done)
        {
            if (!Ui.Motion) { foreach (var p in new[] { WidthProperty, HeightProperty, OpacityProperty }) _pill.BeginAnimation(p, null); _pill.Width = w; _pill.Height = h; _pill.Opacity = o; done?.Invoke(); return; }
            DoubleAnimation A(double to) => new DoubleAnimation(to, Ui.Time(ms)) { EasingFunction = Ui.Ease }; var last = A(w); if (done != null) last.Completed += (s, e) => done();
            if (!IsLoaded || _pill.Opacity == 0) _pill.Opacity = 1; _pill.BeginAnimation(OpacityProperty, A(o)); _pill.BeginAnimation(HeightProperty, A(h)); _pill.BeginAnimation(WidthProperty, last);
        }
        internal static UIElement Mark(string path, double size = 20) => new Border { Child = StartIcons.Draw(path, size, White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        internal static UIElement Dot() => new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = Theme.B(Color.FromRgb(224, 66, 62)) };
        internal static UIElement Cover(ImageSource s) => s == null ? Mark("M9 17V5l10-2v12M9 17a2.500 2.500 0 1 1-5 0a2.500 2.500 0 0 1 5 0zM19 15a2.500 2.500 0 1 1-5 0a2.500 2.500 0 0 1 5 0z") : new Border { CornerRadius = new CornerRadius(8), Background = new ImageBrush(s) { Stretch = Stretch.UniformToFill } };
        protected override void OnClosed(EventArgs e) { _closed = true; _stay.Stop(); base.OnClosed(e); }
    }
}
