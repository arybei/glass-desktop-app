// How smooth do the app and the whole screen stay with the glass? LagTest [off]. Windows of its own only; prints numbers.
using Border = GlassDesktop.Border; using System; using System.Collections.Generic; using System.Diagnostics; using System.Linq; using System.Runtime.InteropServices; using System.Threading; using System.Windows; using System.Windows.Controls; using System.Windows.Interop; using System.Windows.Media; using System.Windows.Threading; using GlassDesktop;
class LagTest
{
    [DllImport("dwmapi")] static extern int DwmFlush();
    sealed class Pane : GlassWindow { public int L, T, W, H, Gw; public double R; public Pane() : base(false) { Shadow = Elevation.Panel; } protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); Content = new Border { Background = Brushes.Red, Width = 30, Height = 12 }; Place(L, T, W, H); Size(W); } public void Size(int w) { Gw = w; SetGlass((W - w) / 2, 0, w, H, R); } }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static string P(List<double> a) { if (a.Count == 0) return "-"; a.Sort(); return a[a.Count / 2].ToString("0.0") + " / " + a[(int)(a.Count * .95)].ToString("0.0") + " / " + a[a.Count - 1].ToString("0"); }
    static void Main(string[] args) { var th = new Thread(() => Go(args)); th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join(); }
    static void Go(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Settings.Current.GlassLiquid = !args.Contains("off"); Theme.Start(app.Dispatcher, "dark"); double s; var m = Native.MonitorAt(Environment.GetEnvironmentVariable("MAIN") != null ? 0 : Native.Monitors().Count - 1, out s);
        var grid = new Canvas { Background = new SolidColorBrush(Color.FromRgb(30, 90, 200)) }; var bar = new Border { Background = Brushes.White, Width = 60, Height = 900 }; grid.Children.Add(bar); IntPtr h = IntPtr.Zero;
        var under = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Width = 700, Height = 500, Content = grid }; under.SourceInitialized += (o, e) => { h = new WindowInteropHelper(under).Handle; Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE); Native.SetWindowPos(h, Native.HWND_TOPMOST, m.Left + 80, m.Top + 120, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE); }; under.Show();
        Pane New(int x, int y, int w, int hh, double r) { var p = new Pane { L = m.Left + (w > 2000 ? 0 : 80 + x), T = m.Top + 120 + y, W = Math.Min(w, m.Width), H = Math.Min(hh, m.Height - 160 - y), R = r * s }; p.Show(); return p; }
        void Run(string name, Action<double> step)
        {
            Wait(700); var ui = new List<double>(); var dwm = new List<double>(); var go = true; var w = Stopwatch.StartNew(); double last = 0, lastR = -1; EventHandler tick = (o, e) => { var t = ((RenderingEventArgs)e).RenderingTime.TotalMilliseconds; if (t == lastR) return; lastR = t; var n = w.Elapsed.TotalMilliseconds; ui.Add(n - last); last = n; step(n); };
            var th = new Thread(() => { var c = Stopwatch.StartNew(); double l = 0; while (go) { DwmFlush(); var n = c.Elapsed.TotalMilliseconds; dwm.Add(n - l); l = n; } }) { IsBackground = true }; var cpu = Process.GetCurrentProcess().TotalProcessorTime; th.Start(); CompositionTarget.Rendering += tick; Wait(3500); CompositionTarget.Rendering -= tick; go = false; th.Join(); ui.RemoveAt(0); dwm.RemoveAt(0);
            var sec = w.Elapsed.TotalSeconds; Console.WriteLine(name.PadRight(34) + " app frame " + P(ui) + "   screen frame " + P(dwm) + "   " + "cpu " + ((Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds / sec / 10).ToString("0") + " %");
        }
        Console.WriteLine("ms: middle / 95 % / worst");
        Action<double> move = t => Canvas.SetLeft(bar, t / 5 % 600);
        Run("no glass, things move", move);
        var dock = New(40, 380, 900, 100, 24); Run("dock, nothing moves", t => { }); Run("dock, things move behind", move); Run("dock grows under the pointer", t => dock.Size(900 - (int)(60 + 60 * Math.Sin(t / 120))));
        var top = New(0, 0, 2400, 40, 0); Run("dock and bar, things move", move); var panel = New(200, 20, 620, 1100, 20); Run("dock, bar and panel, things move", move); Run("same, window dragged below", t => Native.SetWindowPos(h, IntPtr.Zero, m.Left + 80 + (int)(100 * Math.Sin(t / 200)), m.Top + 120, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | Native.SWP_NOZORDER));
        Environment.Exit(0);
    }
}
