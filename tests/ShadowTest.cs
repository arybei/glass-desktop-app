// Opens a glass window many times over a white one and compares the shadow on screen with the calculated one. Only captures its own white window.
using Border = GlassDesktop.Border; using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Windows; using System.Windows.Controls; using System.Windows.Media; using System.Windows.Threading; using GlassDesktop;
class Probe : GlassWindow
{
    public Elevation E; public double K = 1;
    public Probe(Elevation e) : base(false) { E = e; Shadow = e; Content = new Border { Background = Brushes.Transparent }; }
    public void At(int x, int y, int w, int h, int r) { new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle(); Place(x, y, w, h); SetGlass(0, 0, w, h, r); }
    public void Fade(double o) => SetGlassOpacity(o);
}
static class ShadowTest
{
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h); [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr d);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr d); [DllImport("gdi32")] static extern bool DeleteDC(IntPtr d); [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o); [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr d, IntPtr o);
    [StructLayout(LayoutKind.Sequential)] struct BMI { public int Size, W, H; public short Planes, Bits; public int C, SI, X, Y, U, I; }
    [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr d, ref BMI b, uint u, out IntPtr bits, IntPtr s, uint o); [DllImport("gdi32")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
    static byte[] Grab(int x, int y, int w, int h)
    {
        var s = GetDC(IntPtr.Zero); var d = CreateCompatibleDC(s); var b = new BMI { Size = 40, W = w, H = -h, Planes = 1, Bits = 32 }; IntPtr bits; var m = CreateDIBSection(d, ref b, 0, out bits, IntPtr.Zero, 0); var o = SelectObject(d, m);
        BitBlt(d, 0, 0, w, h, s, x, y, 0x00CC0020); var r = new byte[w * h * 4]; Marshal.Copy(bits, r, 0, r.Length); SelectObject(d, o); DeleteObject(m); DeleteDC(d); ReleaseDC(IntPtr.Zero, s); return r;
    }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static int Main_()
    {
        double sc; var mon = Native.PrimaryMonitor(out sc); int failed = 0, x0 = mon.Left + 200, y0 = mon.Top + 200;
        var white = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.White, ShowActivated = false, Topmost = true, ShowInTaskbar = false, Left = x0 / sc, Top = y0 / sc, Width = 1100 / sc, Height = 800 / sc }; white.Show(); Wait(400);
        foreach (var c in new[] { new { E = Elevation.Window, W = 760, H = 460, R = 22 }, new { E = Elevation.Panel, W = 420, H = 120, R = 17 }, new { E = Elevation.Dock, W = 640, H = 61, R = 18 } })
        {
            int reach = Shadow.Reach(c.E, sc), W = c.W + 2 * reach, H = c.H + 2 * reach; var t = System.Diagnostics.Stopwatch.StartNew(); var want = Shadow.Draw(c.W, c.H, c.R, reach, c.E, sc); var ms = t.ElapsedMilliseconds; double worst = 0; int bad = 0;
            for (var n = 0; n < 9; n++)
            {
                var p = new Probe(c.E); p.At(x0 + 170, y0 + 170, c.W, c.H, c.R); var o = n % 3 == 2 ? .5 : 1; p.Fade(o); p.Show(); p.At(x0 + 170, y0 + 170, c.W, c.H, c.R); p.Fade(o); Wait(120);
                var got = Grab(x0 + 170 - reach, y0 + 170 - reach, W, H); double max = 0;
                for (var y = 0; y < H; y++) for (var x = 0; x < W; x++)
                {
                    if (x >= reach - 1 && x <= reach + c.W && y >= reach - 1 && y <= reach + c.H) continue;     // the window itself
                    max = Math.Max(max, Math.Abs(got[(y * W + x) * 4 + 1] - 255 * (1 - want[y * W + x] * o)));
                }
                worst = Math.Max(worst, max); if (max > 4) bad++; p.Close(); Wait(30);
            }
            if (bad > 0) failed++; Console.WriteLine((bad == 0 ? "ok    " : "FAIL  ") + c.E + ": 9 openings, " + bad + " wrong, largest difference " + worst.ToString("0.0") + " of 255, drawn in " + ms + " ms");
        }
        white.Close(); return failed;
    }
    [STAThread] static int Main() { var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Theme.Start(app.Dispatcher, "light"); return Main_(); }
}
