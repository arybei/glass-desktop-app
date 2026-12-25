using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Says something for a moment, under the middle of the top bar: a new song, a finished download. Glass like the messages, as wide as its text, never takes the keyboard.
    internal sealed class Island : DropWindow
    {
        [System.Runtime.InteropServices.DllImport("user32")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        const double Most = 420, Side = 20, Gap = 8, Below = 26, One = 40, Two = 52; internal static int MonitorForTest = -1;
        readonly DispatcherTimer _stay = new DispatcherTimer(); Action _click; bool _open, _closed;
        public Island() : base(new Drop(Most, Two, Side, Side, Gap, Below, true))
        {
            Title = "Island"; _stay.Tick += (s, e) => { if (IsMouseOver) return; Away(); }; Theme.Changed += Away;
            _inside.Background = Brushes.Transparent; _inside.MouseLeftButtonUp += (s, e) => { var c = _click; Away(); c?.Invoke(); };
        }
        public void Tell(UIElement picture, string head, string sub, Action click = null, int ms = 3200, bool secret = false)
        {
            if (_closed || !Settings.Current.Island || MonitorForTest < 0 && (GameMode.Active || WindowTracker.FullScreenOn(0))) return;
            var t = Theme.Current; var two = !string.IsNullOrEmpty(sub); var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Ui.Text(head, t.InkB, 13.5, FontWeights.SemiBold) } }; if (two) { var b = Ui.Text(sub, t.SubB, 12.5); b.Margin = new Thickness(0, 1, 0, 0); texts.Children.Add(b); }
            // A cover fills its circle; a mark sits in a quiet one.
            var size = two ? 36.0 : 24; var face = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = two && !(picture is Border c && c.Background != null) ? t.HoverB : null, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, two ? 11 : 6, 0), Child = picture }; DockPanel.SetDock(face, Dock.Left);
            var row = new DockPanel { Margin = new Thickness(two ? 8 : 10, 0, two ? 22 : 18, 0), Children = { face, texts } }; row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); double w = Math.Max(two ? 150 : 96, Math.Min(Most, Math.Ceiling(row.DesiredSize.Width))), h = two ? Two : One;
            _inside.Child = row; Face = face; Words = texts; _click = click; _inside.Cursor = click == null ? null : System.Windows.Input.Cursors.Hand; AutomationProperties.SetName(this, head + (two ? ", " + sub : ""));
            new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle(); SetWindowDisplayAffinity(Hwnd, secret ? 0x11u : 0u); SetWindowDisplayAffinity(Backing, secret ? 0x11u : 0u); _drop.Size(w, h, h / 2);
            if (_open && !_drop.Leaving) { Put(); Shake(); } else { _open = true; Come(Put); } _stay.Stop(); _stay.Interval = TimeSpan.FromMilliseconds(ms); _stay.Start();
        }
        void Put() { var m = MonitorForTest < 0 ? Native.PrimaryMonitor(out _s) : Native.MonitorAt(MonitorForTest, out _s); double k; var top = Math.Max(ToolWindow.MonitorAt(m.Left + 1, m.Top + 1, out k).rcWork.Top, m.Top + TopBarWindow.BarHeight * _s); Place(m.Left + (m.Width - _drop.Width * _s) / 2, top, _drop.Width * _s, _drop.Height * _s); }
        internal void Away() { _stay.Stop(); if (!_open || _drop.Leaving) return; if (!Ui.Motion) { Gone(); return; } _drop.Leave(); Run(true); }
        protected override void Gone() { _open = false; Run(false); if (!_closed) Hide(); _inside.Child = null; Face = Words = null; }
        internal static UIElement Mark(string path, double size = 20) => new Border { Child = StartIcons.Draw(path, size, Theme.Current.InkB), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        internal static UIElement Dot() => new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = Theme.B(Color.FromRgb(224, 66, 62)) };
        internal static UIElement Cover(ImageSource s) => s == null ? Mark("M9 17V5l10-2v12M9 17a2.500 2.500 0 1 1-5 0a2.500 2.500 0 0 1 5 0zM19 15a2.500 2.500 0 1 1-5 0a2.500 2.500 0 0 1 5 0z") : new Border { CornerRadius = new CornerRadius(18), Background = new ImageBrush(s) { Stretch = Stretch.UniformToFill } };
        protected override void OnClosed(EventArgs e) { _closed = true; _open = false; _stay.Stop(); Theme.Changed -= Away; base.OnClosed(e); }
    }
}
