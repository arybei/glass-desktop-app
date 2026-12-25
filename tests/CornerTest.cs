// The corners as the screen shows them: CornerTest <png>. A sheet of our own on the last screen, a glass menu above it. Only that sheet is pictured, and only after checking that nothing of others lies over it.
using Border = GlassDesktop.Border; using System; using System.Collections.Generic; using System.Diagnostics; using System.Linq; using System.Runtime.InteropServices; using System.Windows; using System.Windows.Interop; using System.Windows.Media; using System.Windows.Threading; using GlassDesktop;
static class CornerTest
{
    static int _bad; static void Is(bool ok, string n) { if (!ok) _bad++; Console.WriteLine((ok ? "passed: " : "FAIL: ") + n); }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Native.POINT p); [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [STAThread] static void Main(string[] a)
    {
        // shape alone
        foreach (var o in new[] { new double[] { 300, 200, 14 }, new double[] { 300, 44, 20 }, new double[] { 120, 40, 20 }, new double[] { 40, 40, 20 }, new double[] { 300, 32, 6 } })
        {
            var l = Squircle.Loop(o[0], o[1], o[2]); var g = Squircle.Shape(new Rect(0, 0, o[0], o[1]), o[2]); var b = g.Bounds; Is(l.All(p => p.X >= -.01 && p.Y >= -.01 && p.X <= o[0] + .01 && p.Y <= o[1] + .01) && Math.Abs(b.Width - o[0]) < .01 && Math.Abs(b.Height - o[1]) < .01, "fits " + string.Join("x", o));
            var area = Math.Abs(l.Select((p, i) => { var q = l[(i + 1) % l.Length]; return (double)p.X * q.Y - (double)q.X * p.Y; }).Sum() / 2); Is(Math.Abs(area - g.GetArea(.0005, ToleranceType.Absolute)) < 2.5, "the glass and what is on it have the same shape: " + area.ToString("0.0") + " and " + g.GetArea(.0005, ToleranceType.Absolute).ToString("0.0"));
            if (o[1] / 2 <= o[2]) Is(Math.Abs(g.GetArea(.0005, ToleranceType.Absolute) - new RectangleGeometry(new Rect(0, 0, o[0], o[1]), o[2], o[2]).GetArea(.0005, ToleranceType.Absolute)) < 1, "a pill stays a pill");
        }
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Settings.Current.GlassLiquid = true; Theme.SetMode("dark"); Theme.Restyle(); double s; var m = Native.MonitorAt(Native.Monitors().Count - 1, out s);
        int L = m.Left + 500, T = m.Top + 200, W = 560, H = 420; var back = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Background = new LinearGradientBrush(Color.FromRgb(70, 120, 150), Color.FromRgb(200, 170, 140), 45) }; var bh = new WindowInteropHelper(back).EnsureHandle(); for (var i = 0; i < 2; i++) Native.SetWindowPos(bh, IntPtr.Zero, L, T, W, H, 0x14); back.Show(); Native.SetWindowPos(bh, IntPtr.Zero, L, T, W, H, 0x14); Wait(300);
        var menu = new DockMenu(new List<MenuEntry> { new MenuEntry { Text = "Open" }, new MenuEntry { Text = "Start with Windows", Ticked = true }, new MenuEntry(), new MenuEntry { Text = "Quit" } }, L + W / 2, T + 120, false) { Below = true }; menu.Show(); Wait(1200); menu.Point_(0); Wait(100);
        var me = Process.GetCurrentProcess().Id; Func<int, int, bool> ours = (x, y) => { int pid; GetWindowThreadProcessId(WindowFromPoint(new Native.POINT { X = x, Y = y }), out pid); return pid == me; }; var free = true; for (var x = L; x < L + W; x += 14) for (var y = T; y < T + H; y += 14) free &= ours(x, y); if (!free) { Console.WriteLine("something of others lies over the sheet, no picture"); Environment.Exit(1); }
        Is(menu.Clear, "the liquid glass is on");
        using (var b = new System.Drawing.Bitmap(W, H)) { using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(L, T, 0, 0, new System.Drawing.Size(W, H)); int cx = menu.Bounds.X - L, cy = menu.Bounds.Y - T, k = 6, n = 44; using (var big = new System.Drawing.Bitmap(W + 2 * (n * k + 10), Math.Max(H, 2 * (n * k + 10)))) { using (var g = System.Drawing.Graphics.FromImage(big)) { g.DrawImageUnscaled(b, 0, 0); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor; g.DrawImage(b, new System.Drawing.Rectangle(W + 10, 0, n * k, n * k), cx - 6, cy - 6, n, n, System.Drawing.GraphicsUnit.Pixel); g.DrawImage(b, new System.Drawing.Rectangle(W + 20 + n * k, 0, n * k, n * k), cx + menu.Bounds.Width - n + 6, cy + menu.Bounds.Height - n + 6, n, n, System.Drawing.GraphicsUnit.Pixel); } big.Save(a[0]); } }
        menu.Dismiss(false); back.Close(); Console.WriteLine(_bad + " failed"); Environment.Exit(_bad);
    }
}
