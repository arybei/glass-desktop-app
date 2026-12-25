// Do the windows swell and settle, come to rest exactly, and stay smooth? Its own windows only, on the last screen. FlowTest
using Border = GlassDesktop.Border; using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Threading; using System.Windows; using System.Windows.Controls; using System.Windows.Interop; using System.Windows.Media; using System.Windows.Media.Animation; using System.Windows.Threading; using GlassDesktop;
class FlowTest
{
    static int _bad; static void Check(string n, bool ok) { Console.WriteLine((ok ? "passed: " : "FAIL: ") + n); if (!ok) _bad++; }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    sealed class Panel_ : GlassWindow
    {
        public readonly BarTween Fade_; double _x, _y, _w, _h, _k; public Border Face; public double Top;
        public Panel_(double x, double y, double w, double h, double k) : base(false)
        {
            Shadow = Elevation.Panel; _x = x; _y = y; _w = w; _h = h; _k = k; var l = new StackPanel { Margin = new Thickness(16) }; for (var i = 0; i < h / 40 - 1; i++) l.Children.Add(new DockPanel { Height = 40, Children = { Ui.Text("Row number " + i, Theme.Current.InkB, 14), new SwitchMark { HorizontalAlignment = HorizontalAlignment.Right } } });
            Content = Face = Ui.Surface(18, l); Fade_ = new BarTween(0, v => { Face.Opacity = v; SetGlassOpacity(v); }); new WindowInteropHelper(this).EnsureHandle(); SetGlassOpacity(0); Put(); Show(); Put();
        }
        void Put() { Place(_x, _y, _w * _k, _h * _k); SetGlass(0, 0, _w * _k, _h * _k, 18 * _k); }
        public UIElement Root => (UIElement)VisualTreeHelper.GetChild(this, 0);
    }
    [STAThread] static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Settings.Current.GlassLiquid = true; Theme.Start(app.Dispatcher, "dark"); double s; var m = Native.MonitorAt(Native.Monitors().Count - 1, out s); int L = m.Left + 60, T = m.Top + 60, W = 760, H = 720;
        var stripes = new DrawingBrush(new GeometryDrawing(Brushes.Orange, null, new RectangleGeometry(new Rect(0, 0, 10, 20)))) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 40, 40), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 20, 20), ViewboxUnits = BrushMappingMode.Absolute };
        var under = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Topmost = true, Background = Brushes.SteelBlue, Content = new Border { Background = stripes } }; var uh = IntPtr.Zero; under.SourceInitialized += (o, e) => { uh = new WindowInteropHelper(under).Handle; }; under.Show(); Native.SetWindowPos(uh, IntPtr.Zero, L, T, W, H, 0x14); Wait(300); Native.SetWindowPos(uh, IntPtr.Zero, L, T, W, H, 0x14); Wait(200);
        foreach (var z in new[] { new { n = "menu", w = 240, h = 200 }, new { n = "panel", w = 340, h = 520 }, new { n = "big", w = 660, h = 640 } })
        {
            var p = new Panel_(L + 40, T + 40, z.w * s, z.h * s, 1); Wait(300); var frames = new List<double>(); double last = 0; TimeSpan seen = TimeSpan.Zero; var c = Stopwatch.StartNew(); EventHandler tick = (o, e) => { var r = ((RenderingEventArgs)e).RenderingTime; if (r == seen) return; seen = r; var n = c.Elapsed.TotalMilliseconds; if (last > 0) frames.Add(n - last); last = n; };
            for (var round = 0; round < 3; round++)
            {
                CompositionTarget.Rendering += tick; p.Fade_.To(1, 160); Wait(60); if (round == 0) Check(z.n + " moves", p.FlowForTest.Moving && p.Root.RenderTransform is ScaleTransform); double high = 0; for (var i = 0; i < 8; i++) { Wait(30); high = Math.Max(high, p.FlowForTest.Y); } Wait(700); CompositionTarget.Rendering -= tick; last = 0;
                if (round == 0) { Check(z.n + " rests exactly", !p.FlowForTest.Moving && p.FlowForTest.X == 1 && p.Root.Clip == null && (p.Root.RenderTransform == null || p.Root.RenderTransform.Value.IsIdentity)); Console.WriteLine("note: " + z.n + " goes as far as " + high.ToString("0.000")); }
                p.Fade_.To(0, 120); Wait(50); if (round == 0) Check(z.n + " draws back", p.FlowForTest.Leaving); if (round == 1) { p.Fade_.To(1, 160); Wait(700); Check(z.n + " turns round halfway", !p.FlowForTest.Moving && p.FlowForTest.Y == 1); p.Fade_.To(0, 120); } Wait(300);
            }
            frames.Sort(); Console.WriteLine("note: " + z.n + ", ms a frame, middle / 95 % / worst: " + frames[frames.Count / 2].ToString("0.0") + " / " + frames[(int)(frames.Count * .95)].ToString("0.0") + " / " + frames.Last().ToString("0.0"));
            if (z.n == "panel")
            {
                Native.RECT ur; Native.GetWindowRect(uh, out ur); if (ur.Left > L || ur.Top > T || ur.Right < L + 420 || ur.Bottom < T + 600) { Console.WriteLine("note: under " + ur.Left + "," + ur.Top + "," + ur.Right + "," + ur.Bottom + " wanted " + L + "," + T); Check("covered for pictures", false); }
                else { var go = true; var th = new Thread(() => { var k = 0; while (go && k < 12) { using (var b = new System.Drawing.Bitmap(420, 600)) { using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(L, T, 0, 0, b.Size); b.Save("live-" + (k++).ToString("00") + ".png"); } Thread.Sleep(22); } }); th.Start(); p.Fade_.To(1, 160); Wait(900); go = false; th.Join(); }
            }
            p.Close(); Wait(100);
        }
        Check("the ease ends at 1", SoftEase.At(1) == 1 && Math.Abs(SoftEase.At(.999) - 1) < .01); Settings.Current.AnimationSpeed = "off"; var q = new Panel_(L + 40, T + 40, 300, 300, 1); q.Fade_.To(1, 160); Check("no animations: at once", !q.FlowForTest.Moving && q.Face.Opacity == 1); q.Close(); under.Close(); Console.WriteLine(_bad + " failed"); Environment.Exit(_bad);
    }
}
