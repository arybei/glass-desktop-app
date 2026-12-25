// The live glass over a striped window of this test: does it show what is behind and not itself, follow, let go, and fall back? Reads only pixels of its own windows.
using Border = GlassDesktop.Border; using System; using System.Diagnostics; using System.Linq; using System.Windows; using System.Windows.Controls; using System.Windows.Interop; using System.Windows.Media; using System.Windows.Threading; using GlassDesktop;
class LiquidTest
{
    sealed class Pane : GlassWindow
    {
        public double S; public int L, T, W, H; public bool Dock; protected override bool IconsOnly => Dock; public Pane() : base(false) { Shadow = Elevation.Panel; }
        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); Content = new Border { Background = Brushes.Red, Width = 40, Height = 20, HorizontalAlignment = HorizontalAlignment.Left }; Put(0); }
        public void Put(int dx) { Place(L + dx, T, W, H); SetGlass(0, 0, W, H, 22 * S); }
    }
    static int _bad; static void Check(string what, bool ok) { Console.WriteLine((ok ? "passed: " : "FAIL: ") + what); if (!ok) _bad++; }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static System.Drawing.Color[] Row(int x, int y, int n) { using (var b = new System.Drawing.Bitmap(n, 1)) { using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(x, y, 0, 0, b.Size); return Enumerable.Range(0, n).Select(i => b.GetPixel(i, 0)).ToArray(); } }
    /// Only ever the inside of the striped window.
    static void Snap(string n, int x, int y, int w, int h) { var d = Environment.GetEnvironmentVariable("SNAP"); if (d == null) return; using (var b = new System.Drawing.Bitmap(w, h)) { using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(x, y, 0, 0, b.Size); b.Save(System.IO.Path.Combine(d, n + (x < 2560 ? "1" : "2") + ".png")); } }
    static string S(System.Drawing.Color c) => c.R + "," + c.G + "," + c.B;
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Settings.Current.GlassLiquid = true; Settings.Current.GlassFrost = 0;
        Check("bends inwards at the rim, less further in, not in the middle", Liquid.Shift(.05, 42, 16) > Liquid.Shift(.5, 42, 16) && Liquid.Shift(.5, 42, 16) > 1 && Liquid.Shift(1, 42, 16) < .5 && Liquid.Shift(.1, 0, 16) == 0);
        foreach (var dark in new[] { true, false }) { var m = Liquid.Tone(new Liquid.Look { Dark = dark, Clear = .4, Vivid = .5 }, false); Func<double, double> lin = v => Math.Pow((v + .055) / 1.055, 2.4); double worst = 99; for (var i = 0; i <= 20; i++) { double g = 0, y = i / 20.0; for (var c = 0; c < 3; c++) g += m[c * 4 + 1] * y; g = lin(g + m[17]); var ink = lin((dark ? 238 : 28) / 255.0); worst = Math.Min(worst, (Math.Max(g, ink) + .05) / (Math.Min(g, ink) + .05)); } Check((dark ? "dark" : "light") + " text stays readable over anything: " + worst.ToString("0.0") + ":1", worst >= 5.5); }
        Theme.Start(app.Dispatcher, "dark"); var all = Native.Monitors();
        for (var n = Environment.GetEnvironmentVariable("MAIN") != null ? 0 : all.Count - 1; n < all.Count; n++)
        {
            double s; var m = Native.MonitorAt(n, out s); var name = n == 0 ? "main screen: " : "screen " + (n + 1) + ": ";
            var grid = new Canvas { Background = new SolidColorBrush(Color.FromRgb(30, 90, 200)) }; var bar = new Border { Background = Brushes.White, Width = 60, Height = 400 }; Canvas.SetLeft(bar, 200); grid.Children.Add(bar); IntPtr uh = IntPtr.Zero; int ux = m.Left + 80, uy = m.Top + 160;
            var under = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Topmost = true, Width = 700, Height = 260, Content = grid, WindowStartupLocation = WindowStartupLocation.Manual };
            under.SourceInitialized += (o, e) => { uh = new WindowInteropHelper(under).Handle; Native.SetWindowLong(uh, Native.GWL_EXSTYLE, Native.GetWindowLong(uh, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE); Native.SetWindowPos(uh, Native.HWND_TOPMOST, ux, uy, (int)(700 * s), (int)(260 * s), Native.SWP_NOACTIVATE); }; under.Show(); Wait(150); Native.SetWindowPos(uh, IntPtr.Zero, ux, uy, (int)(700 * s), (int)(260 * s), Native.SWP_NOACTIVATE | Native.SWP_NOZORDER);
            var p = new Pane { S = s, L = ux + (int)(40 * s), T = uy + (int)(60 * s), W = (int)(600 * s), H = (int)(90 * s), Dock = true }; p.Show(); Wait(700); Check(name + "lit", p.Clear); int yy = p.T + (int)(30 * s);
            Func<int, int> edge = _ => { var r = Row(p.L + (int)(60 * s), yy, (int)(480 * s)); var i = Array.FindIndex(r, c => c.R > 90); return i < 0 ? -1 : i + p.L + (int)(60 * s); };
            var here = Row(p.L + (int)(80 * s), yy, 1)[0]; var white = Row(p.L + (int)(190 * s), yy, 1)[0]; Console.WriteLine("  note blue " + S(here) + " white " + S(white)); Check(name + "shows what is behind, toned down", white.R > here.R + 30 && here.B > here.R && white.R < 230);
            var e0 = edge(0); Check(name + "in the right place, off by " + (e0 - (ux + (int)(200 * s))), Math.Abs(e0 - ux - 200 * s) <= 1);
            Canvas.SetLeft(bar, 260); Wait(250); var e1 = edge(0); Check(name + "follows a repaint", Math.Abs(e1 - ux - 260 * s) <= 1);
            Snap("before", ux + 40, uy + 4, (int)(640 * s), (int)(230 * s)); Native.SetWindowPos(uh, IntPtr.Zero, ux + 30, uy, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | Native.SWP_NOZORDER); Wait(200); var e2 = edge(0); Func<int, string> edges = y => { var q = Row(ux, y, (int)(700 * s) + 60); return string.Join(" ", Enumerable.Range(1, q.Length - 1).Where(i => Math.Abs(q[i].R - q[i - 1].R) > 60).Select(i => i + (q[i].R > q[i - 1].R ? "up" : "down"))); }; Console.WriteLine("  note edges through the glass " + edges(yy) + "; beside it " + edges(uy + (int)(20 * s)) + "; expected " + (30 + 260 * s)); Snap("after", ux + 40, uy + 4, (int)(660 * s), (int)(230 * s)); Check(name + "follows a moved window, off by " + (e2 - e1 - 30), Math.Abs(e2 - e1 - 30) <= 1);
            p.Put(25); Wait(200); yy = p.T + (int)(30 * s); var r3 = Row(p.L + 25 + (int)(60 * s), yy, (int)(480 * s)); var e3 = Array.FindIndex(r3, c => c.R > 90) + p.L + 25 + (int)(60 * s); Check(name + "stays put when the glass moves, off by " + (e3 - e2), Math.Abs(e3 - e2) <= 1); p.Put(0);
            Native.SetWindowPos(uh, IntPtr.Zero, ux + 30, uy, (int)(700 * s) + 90, (int)(260 * s) + 40, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER); Wait(250); yy = p.T + (int)(30 * s); var e4 = edge(0); Check(name + "follows a resized window, off by " + (e4 - e2), Math.Abs(e4 - e2) <= 1);
            var rim = Row(p.L + (int)(150 * s), p.T, 1)[0]; Check(name + "light on the edge " + S(rim), rim.G > here.G + 15);
            Liquid.Quiet = x => true; Native.SetWindowPos(uh, IntPtr.Zero, ux, uy, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | Native.SWP_NOZORDER); Wait(300); Check(name + "rests for a game", !p.Clear); Liquid.Quiet = x => false; Liquid.Ask(); Wait(1300); Check(name + "comes back", p.Clear);
            Settings.Current.GlassLiquid = false; Theme.Restyle(); Wait(200); Check(name + "off is the frosted glass", !p.Clear); Settings.Current.GlassLiquid = true; Theme.Restyle(); Wait(400); Check(name + "and on again", p.Clear && Row(p.L + (int)(240 * s), yy, 1)[0].R > 0);
            p.Hide(); Wait(150); Check(name + "lets go when hidden", !p.Clear); p.Close(); under.Close(); Wait(100);
        }
        Console.WriteLine(_bad + " failed"); return _bad;
    }
}
