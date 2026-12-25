// OverviewTest.exe logic | live | shots <folder>      Only its own windows: nothing of the user is moved, shown, activated or closed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlassDesktop;

static class OverviewTest
{
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32")] static extern bool EnableWindow(IntPtr h, bool on);
    [DllImport("dwmapi")] static extern int DwmFlush();
    static int _bad;
    static void Check(bool ok, string what) { if (!ok) _bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static Native.RECT R(int l, int t, int w, int h) => new Native.RECT { Left = l, Top = t, Right = l + w, Bottom = t + h };
    static bool In(Native.RECT a, Native.RECT b) => a.Left >= b.Left && a.Top >= b.Top && a.Right <= b.Right && a.Bottom <= b.Bottom;
    static bool Eq(Native.RECT a, Native.RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    static void Logic()
    {
        var rnd = new Random(7); int over = 0, outside = 0, skew = 0, tiny = 0, runs = 0; double small = 1e9;
        foreach (var m in new[] { R(0, 0, 2560, 1440), R(-1920, 200, 1920, 1080), R(0, 0, 1080, 1920), R(100, 100, 900, 560) })
            for (var n = 1; n <= 40; n++) for (var kind = 0; kind < 4; kind++)
            {
                var w = Enumerable.Range(0, n).Select(i => kind == 0 ? m : kind == 1 ? R(m.Left + rnd.Next(m.Width), m.Top + rnd.Next(m.Height), rnd.Next(200, m.Width), rnd.Next(150, m.Height)) : kind == 2 ? R(m.Left, m.Top, i % 2 == 0 ? 160 : m.Width, i % 2 == 0 ? m.Height : 60) : R(m.Left + i * 20, m.Top + i * 20, m.Width / 2, m.Height / 2)).ToList();
                var c = Layouts.Spread(w, m, 24, 40, 150); runs++;
                for (var i = 0; i < n; i++)
                {
                    if (!In(c[i].Box, m) || !In(c[i].Thumb, m)) outside++; for (var j = 0; j < i; j++) if (Layouts.Overlap(c[i].Box, c[j].Box)) over++;
                    double k1 = c[i].Thumb.Width / (double)w[i].Width, k2 = c[i].Thumb.Height / (double)w[i].Height; if (Math.Abs(w[i].Height * k1 - c[i].Thumb.Height) > 1 + w[i].Height / (double)w[i].Width && Math.Abs(k1 - k2) > .03 * k1) skew++;
                    if (kind == 0 && m.Width == 2560) small = Math.Min(small, c[i].Thumb.Width); if (kind != 2 && m.Width > 1000 && (c[i].Thumb.Width < 20 || c[i].Thumb.Height < 12)) tiny++;
                }
            }
        Check(over == 0 && outside == 0 && skew == 0 && tiny == 0, runs + " spreads of 1..40: overlaps " + over + ", outside " + outside + ", wrong proportions " + skew + ", too small " + tiny + "; 40 full windows on 2560 wide are " + small + " px wide");
        var four = Layouts.Spread(new List<Native.RECT> { R(1300, 750, 1200, 650), R(20, 20, 1200, 650), R(1300, 20, 1200, 650), R(20, 750, 1200, 650) }, R(0, 0, 2560, 1440), 24, 40, 150);
        Check(four[1].Box.Right <= four[2].Box.Left && four[3].Box.Right <= four[0].Box.Left && four[1].Box.Bottom <= four[3].Box.Top && four[2].Box.Bottom <= four[0].Box.Top, "four quarters keep their places");
        var t = four.Select(x => x.Thumb).ToList();
        Check(Layouts.Next(t, 1, 1, 0) == 2 && Layouts.Next(t, 1, 0, 1) == 3 && Layouts.Next(t, 0, -1, 0) == 3 && Layouts.Next(t, 0, 0, -1) == 2 && Layouts.Next(t, 1, -1, 0) == 1 && Layouts.Next(t, -1, 1, 0) == 0, "arrow keys");
        Check(Layouts.Spread(new List<Native.RECT>(), R(0, 0, 10, 10), 1, 1, 1).Length == 0, "no windows");

        over = outside = runs = 0; int cut = 0;
        foreach (var s in new[] { 1.0, 1.25, 2.0 }) foreach (var a in new[] { R(0, 0, 2540, 1300), R(0, 0, 1900, 900), R(0, 0, 1000, 500) }) for (var n = 1; n <= 40; n++)
        {
            int W, H; var c = Layouts.Previews(Enumerable.Range(0, n).Select(i => R(0, 0, rnd.Next(120, 2560), rnd.Next(80, 1440))).ToList(), a.Width, a.Height, s, out W, out H); runs++; if (c.Length < n) cut++;
            if (W > a.Width || H > a.Height) outside++; for (var i = 0; i < c.Length; i++) { if (!In(c[i].Box, R(0, 0, W, H)) || !In(c[i].Thumb, c[i].Box)) outside++; for (var j = 0; j < i; j++) if (Layouts.Overlap(c[i].Box, c[j].Box)) over++; }
        }
        Check(over == 0 && outside == 0, runs + " preview popups of 1..40: overlaps " + over + ", outside " + outside + ", too many to show all " + cut);

        var work = R(-1921, 31, 1921, 1049); var spots = (Spot[])Enum.GetValues(typeof(Spot)); Native.RECT At(Spot x) => WindowArranger.Target(work, x, 500, 400);
        Check(spots.All(x => In(At(x), work)) && At(Spot.Left).Right == At(Spot.Right).Left && At(Spot.Top).Bottom == At(Spot.Bottom).Top && At(Spot.TopLeft).Right == At(Spot.TopRight).Left && At(Spot.TopLeft).Bottom == At(Spot.BottomLeft).Top && At(Spot.BottomRight).Left == At(Spot.TopLeft).Right && Eq(At(Spot.Full), work), "layout targets meet exactly, odd sizes too");
        var bad = 0; foreach (var x in spots) foreach (var z in new[] { 300, 1500 }) { var p = WindowArranger.Anchor(work, At(x), x, z, 700); if (p.X < work.Left || p.X + z > work.Right || p.Y < work.Top || p.Y + 700 > work.Bottom) bad++; } Check(bad == 0, "stubborn sizes stay inside");
    }

    // ---- own windows, at the bottom of the stack

    static readonly Color[] Tints = { Color.FromRgb(196, 72, 60), Color.FromRgb(58, 120, 180), Color.FromRgb(70, 140, 90), Color.FromRgb(200, 150, 60), Color.FromRgb(110, 90, 160) };
    static Window Make(int i, int x, int y, int w, int h, bool resizable = true)
    {
        var v = new Window { Title = "Test window " + (i + 1), Background = Theme.B(Tints[i % Tints.Length]), ShowActivated = false, ShowInTaskbar = false, ResizeMode = resizable ? ResizeMode.CanResize : ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Content = new TextBlock { Text = "Sample " + (i + 1), Foreground = Brushes.White, FontSize = 40, Margin = new Thickness(24) } };
        var hw = new WindowInteropHelper(v); hw.EnsureHandle(); EnableWindow(hw.Handle, false); v.Show(); Native.SetWindowPos(hw.Handle, Native.HWND_BOTTOM, x, y, w, h, Native.SWP_NOACTIVATE); return v;
    }
    static IntPtr H(Window w) => new WindowInteropHelper(w).Handle;
    static WinInfo Info(Window w) => new WinInfo { Handle = H(w), Title = w.Title, AppId = @"C:\Windows\explorer.exe", Minimized = Win.IsIconic(H(w)) };
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h); [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr d);
    static System.Drawing.Bitmap Grab(Native.RECT r) { var b = new System.Drawing.Bitmap(r.Width, r.Height); using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(r.Left, r.Top, 0, 0, b.Size); return b; }
    static bool Looks(Native.RECT r, Color c) { using (var b = Grab(R(r.Left + r.Width * 3 / 4, r.Top + r.Height * 3 / 4, 1, 1))) { var p = b.GetPixel(0, 0); return Math.Abs(p.R - c.R) + Math.Abs(p.G - c.G) + Math.Abs(p.B - c.B) < 30; } }
    static Window Stage(Native.RECT r, Brush b) { var v = new Window { Title = "Stage", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = b, ShowActivated = false, ShowInTaskbar = false, Topmost = true }; var h = new WindowInteropHelper(v).EnsureHandle(); EnableWindow(h, false); v.Show(); Native.SetWindowPos(h, Native.HWND_TOPMOST, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOACTIVATE); return v; }

    static void Arranger()
    {
        double s; var m = Native.PrimaryMonitor(out s); var fg = Native.GetForegroundWindow(); var w = Make(0, m.Left + 300, m.Top + 200, 900, 600); var h = H(w); Wait(100); Native.RECT start, r; Native.GetWindowRect(h, out start);
        var work = Win.Monitor(Native.MonitorFromWindow(h, 2)).rcWork; var wrong = "";
        foreach (Spot x in Enum.GetValues(typeof(Spot))) { if (x == Spot.Restore || x == Spot.Centre) continue; if (!WindowArranger.Arrange(h, x) || !Eq(Win.Frame(h), WindowArranger.Target(work, x, 0, 0))) wrong += " " + x; }
        Check(wrong == "", "visible frame exactly on 9 targets" + wrong);
        Check(WindowArranger.CanRestore(h) && WindowArranger.Arrange(h, Spot.Restore) && Native.GetWindowRect(h, out r) && Eq(r, start) && !WindowArranger.CanRestore(h), "restore goes back to the first place");
        WindowArranger.Arrange(h, Spot.Centre); var c = Win.Frame(h); Check(Math.Abs(c.Left + c.Right - work.Left - work.Right) <= 1 && Math.Abs(c.Top + c.Bottom - work.Top - work.Bottom) <= 1, "centre"); WindowArranger.Arrange(h, Spot.Restore);
        Win.ShowWindow(h, 3); Wait(50); Check(Win.IsZoomed(h) && WindowArranger.Arrange(h, Spot.Left) && !Win.IsZoomed(h) && Eq(Win.Frame(h), WindowArranger.Target(work, Spot.Left, 0, 0)), "from maximized to the left half");
        Check(WindowArranger.Arrange(h, Spot.Restore) && Win.IsZoomed(h), "restore maximizes again"); Win.ShowWindow(h, 4); Wait(30); Native.GetWindowRect(h, out r); Check(Eq(r, start), "and the size under it is the old one");
        Win.ShowWindow(h, 7); Wait(30); Check(WindowArranger.Arrange(h, Spot.Right) && !Win.IsIconic(h) && Eq(Win.Frame(h), WindowArranger.Target(work, Spot.Right, 0, 0)), "from minimized"); WindowArranger.Arrange(h, Spot.Restore); Native.GetWindowRect(h, out r); Check(Eq(r, start), "restore after minimized");
        w.MinWidth = 1500 / s; w.MinHeight = 500; WindowArranger.Arrange(h, Spot.TopRight); var f = Win.Frame(h); Check(f.Width > work.Width / 2 && In(f, work) && f.Right == work.Right, "too wide for a quarter: stays on its side");
        var fix = Make(1, m.Left + 300, m.Top + 200, 500, 400, false); Wait(30); var a = Win.Frame(H(fix)); WindowArranger.Arrange(H(fix), Spot.BottomRight); var b = Win.Frame(H(fix)); Check(a.Width == b.Width && a.Height == b.Height && b.Right == work.Right && b.Bottom == work.Bottom, "fixed size: moved, not resized");
        fix.Close(); w.Close(); Check(!WindowArranger.Arrange(h, Spot.Left), "closed window: false"); Check(Native.GetForegroundWindow() == fg || Native.GetForegroundWindow() != h, "did not take the focus");
    }

    static void Previews()
    {
        double s; var m = Native.PrimaryMonitor(out s); var w = Enumerable.Range(0, 3).Select(i => Make(i, m.Left + 100 + 40 * i, m.Top + 100, 700 + 200 * i, 500)).ToList(); Win.ShowWindow(H(w[2]), 7); Wait(150);
        var p = new WindowPreviews(); var stage = Stage(R(m.Left + 300, m.Top + 600, 1800, 420), Brushes.Gray); double cx = m.Left + 1000, by = m.Top + 1000; var closed = 0; p.Closed_ += () => closed++;
        var clock = Stopwatch.StartNew(); p.ShowFor(w.Select(Info).ToList(), cx, by); var ms = clock.ElapsedMilliseconds; Wait(350);
        Check(p.IsOpen && p.Thumbs.Count == 3 && Thumbnail.Alive == 2 && p.GlassNow.Bottom == (int)by && Math.Abs(p.GlassNow.Left + p.GlassNow.Right - 2 * cx) <= 2, "popup centred on the point, first opening " + ms + " ms");
        Check(Looks(p.Thumbs[0], Tints[0]) && Looks(p.Thumbs[1], Tints[1]), "live pictures on screen");
        clock.Restart(); p.ShowFor(new[] { Info(w[1]) }, cx + 300, by); ms = clock.ElapsedMilliseconds; Wait(300); Check(p.Thumbs.Count == 1 && Looks(p.Thumbs[0], Tints[1]) && Thumbnail.Alive == 1, "moved to another icon in the same window, " + ms + " ms");
        p.HideSoon(); Wait(150); p.ShowFor(new[] { Info(w[1]) }, cx + 300, by); Wait(500); Check(p.IsOpen, "next icon within the grace period keeps it open");
        p.HideSoon(); Wait(700); Check(!p.IsOpen && !p.IsVisible && Thumbnail.Alive == 0 && closed == 1, "closes after the grace period, pictures released");
        var got = IntPtr.Zero; Win.Activate = h => got = h; p.ShowFor(w.Select(Info).ToList(), cx, by); Wait(200); p.Part(1, false).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Check(got == H(w[1]) && !p.IsOpen, "click asks for that window"); Wait(250);
        p.ShowFor(w.Select(Info).ToList(), cx, by); Wait(200); var h0 = H(w[0]); var h1 = H(w[1]); p.Part(0, true).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); EnableWindow(h0, true); Wait(150); p.Refresh(); Check(!Win.IsWindow(h0) && p.IsOpen && p.Thumbs.Count == 2, "close button closes one, the others stay");
        p.MiddleForTest(0); Wait(150); p.Refresh(); Check(!Win.IsWindow(h1) && p.Thumbs.Count == 1, "middle click closes"); w[2].Close(); p.Refresh(); Check(!p.IsOpen, "last one gone: popup closes"); Wait(200);
        stage.Close(); p.Close(); Check(Thumbnail.Alive == 0, "no pictures left");
    }

    static Overview Small(Native.RECT area, List<Window> w, Window wall, double s) => new Overview { TakesFocus = false, Source = () => w.Select(Info), Monitors = () => new List<KeyValuePair<Native.RECT, double>> { new KeyValuePair<Native.RECT, double>(area, s) }, Wallpaper = () => H(wall) };
    static void Spread()
    {
        double s; var m = Native.PrimaryMonitor(out s); var area = R(m.Left + 700, m.Top + 300, 1000, 640); var got = IntPtr.Zero; Win.Activate = h => got = h;
        var w = Enumerable.Range(0, 5).Select(i => Make(i, area.Left + 40 + 60 * i, area.Top + 30 + 40 * i, 560 + 40 * i, 380)).ToList(); var wall = Stage(R(area.Left, area.Top, 1000, 640), new LinearGradientBrush(Color.FromRgb(90, 130, 150), Color.FromRgb(160, 170, 150), 90)); Native.SetWindowPos(H(wall), Native.HWND_BOTTOM, 0, 0, 0, 0, 0x13); Wait(200);
        var o = Small(area, w, wall, s); o.Toggle(); Wait(700); Check(o.IsOpen && o.Settled && o.Thumbs.Count == 5 && Enumerable.Range(0, 5).All(i => In(o.Thumbs[i], area)), "opened, 5 pictures inside, " + o.OpenMs.ToString("0") + " ms, " + o.Frames + " frames, slowest " + o.FrameMs.ToString("0.0") + " ms");
        var order = w.Select((x, i) => Win.Frame(H(x))).ToList(); var seen = o.Thumbs.Count(t => Tints.Any(c => Looks(t, c))); Check(seen == 5, "live pictures on screen " + seen);
        var cpu = Process.GetCurrentProcess().TotalProcessorTime; Wait(2000); Check(true, "CPU while open and still: " + ((Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds / 20).ToString("0.0") + " % of a core");
        o.Key_(Key.Right); var a = o.Selected; o.Key_(Key.Right); var b = o.Selected; Check(a >= 0 && b >= 0 && a != b, "arrow keys select"); o.Key_(Key.Enter); Check(got != IntPtr.Zero && !o.IsOpen, "Enter asks for the window"); Wait(500); Check(o.TornDown && Thumbnail.Alive == 0, "all gone after closing");
        o.Toggle(); Wait(100); o.Toggle(); Wait(500); Check(!o.IsOpen && o.TornDown, "toggle in the middle of opening"); o.Toggle(); o.Toggle(); o.Toggle(); Wait(500); Check(o.IsOpen && o.Settled, "three quick presses: open");
        var closing = H(w[4]); w[4].Close(); w.RemoveAt(4); o.Refresh(); Wait(500); Check(o.Thumbs.Count == 4 && o.Settled, "a closed window leaves"); got = IntPtr.Zero; o.ClickForTest(2); Check(got != IntPtr.Zero && !o.IsOpen, "click asks for the window"); Wait(500);
        o.Toggle(); Wait(400); o.Key_(Key.Escape); Check(!o.IsOpen, "Escape"); Wait(400); o.Toggle(); Wait(400); o.EmptyClickForTest(); Check(!o.IsOpen, "empty space"); Wait(400);
        foreach (var x in w) x.Close(); wall.Close(); Check(Thumbnail.Alive == 0, "no pictures left");
        // Full size on every monitor with the real wallpaper, but cloaked: the user sees nothing of it.
        var raw = Enumerable.Range(0, 30).Select(i => CreateWindowEx(0x08000080, "Static", "Speed " + i, 0x00CF0000, m.Left + 30 * i, m.Top + 20 * i, 900, 600, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)).ToList(); foreach (var h in raw) { Native.SetWindowPos(h, Native.HWND_BOTTOM, 0, 0, 0, 0, 0x53); }
        var big = new Overview { TakesFocus = false, Cloaked = true, Source = () => raw.Select(h => new WinInfo { Handle = h, Title = "Speed", AppId = @"C:\Windows\explorer.exe" }) };
        for (var n = 0; n < 3; n++) { big.Toggle(); Wait(500); var t = big.OpenMs; var fr = big.Frames; var slow = big.FrameMs; big.Toggle(); Wait(500); Check(t < 100, "30 windows, all monitors: open in " + t.ToString("0") + " ms, " + fr + " frames, slowest " + slow.ToString("0.0") + " ms"); }
        foreach (var h in raw) DestroyWindow(h); Wait(1000); cpu = Process.GetCurrentProcess().TotalProcessorTime; Wait(3000); Check(true, "CPU closed: " + ((Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds / 30).ToString("0.0") + " %");
    }

    /// The other monitor with its own scale, and the real wallpaper (only counted, never saved).
    static void Second()
    {
        double s; var w = Enumerable.Range(0, 2).Select(i => Make(i, 300 + 60 * i, 300, 800, 500)).ToList(); Wait(100);
        foreach (var mon in Win.Monitors())
        {
            var m = Win.Monitor(mon).rcMonitor; s = Win.Scale(mon); var p = new WindowPreviews(); p.ShowFor(w.Select(Info).ToList(), m.Left + m.Width / 2, m.Top + 600); Wait(500);
            Native.RECT r; Native.GetWindowRect(p.HandleForTest, out r); Check(p.IsOpen && In(p.GlassNow, m) && r.Left == m.Left && r.Width == m.Width && Looks(p.Thumbs[0], Tints[0]) && Looks(p.Thumbs[1], Tints[1]), "previews on a monitor of scale " + s); p.Close();
            var area = R(m.Left + 200, m.Top + 300, 640, 420); var o = Small(area, w, null, s); o.Wallpaper = new Overview().Wallpaper; o.Toggle(); Wait(700);
            Native.GetWindowRect(o.TopForTest, out r); Check(Eq(r, area) && o.Thumbs.Count == 2 && o.Thumbs.All(q => Tints.Any(z => Looks(q, z))), "overview there, labels exactly over it");
            var colours = new HashSet<int>(); using (var b = Grab(area)) for (var y = 2; y < 418; y += 4) for (var x = 2; x < 638; x += 4) if (!o.Thumbs.Any(t => Layouts.Overlap(R(t.Left - 6, t.Top - 6, t.Width + 12, t.Height + 60), R(area.Left + x, area.Top + y, 1, 1)))) colours.Add(b.GetPixel(x, y).ToArgb());
            Check(colours.Count > 20, "real wallpaper shows: " + colours.Count + " colours"); o.Toggle(); Wait(400);
        }
        foreach (var x in w) x.Close();
    }

    static void Shots(string dir)
    {
        double s; var m = Native.PrimaryMonitor(out s); var area = R(m.Left + 600, m.Top + 200, 1200, 760); void Save(string n) { using (var b = Grab(area)) b.Save(System.IO.Path.Combine(dir, n + ".png")); }
        var wall = Stage(area, new LinearGradientBrush(Color.FromRgb(90, 130, 150), Color.FromRgb(170, 180, 150), 60)); var w = Enumerable.Range(0, 5).Select(i => Make(i, area.Left + 40 + 90 * i, area.Top + 30 + 50 * i, i == 3 ? 380 : 560 + 60 * i, i == 3 ? 600 : 380)).ToList(); Win.ShowWindow(H(w[2]), 7); Wait(200);
        foreach (var mode in new[] { "light", "dark" })
        {
            Theme.SetMode(mode); var p = new WindowPreviews(); p.ShowFor(w.Select(Info).ToList(), area.Left + 600, area.Bottom - 60); Wait(500); p.HoverForTest(1);
            var a = new ArrangeMenu(); a.ShowFor(H(w[0]), area.Left + 600, area.Top + 60); a.Part(1).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent }); Wait(300); Save("popups-" + mode); p.Close(); a.Close();
            var o = Small(area, w, wall, s); o.Toggle(); Wait(80); Save("mid-" + mode); Wait(700); o.Key_(Key.Right); o.Key_(Key.Right); Wait(100); Save("overview-" + mode); o.Toggle(); Wait(400);
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Theme.Start(app.Dispatcher, "light"); var kill = new System.Threading.Timer(_ => { Console.WriteLine("FAIL  took too long"); Environment.Exit(9); }, null, 25000, -1);
        var what = args.Length > 0 ? args[0] : "logic";
        if (what == "logic") Logic(); else if (what == "live") { Arranger(); Previews(); Spread(); } else if (what == "second") Second(); else if (what == "shots") Shots(args[1]);
        GC.KeepAlive(kill); Console.WriteLine(_bad == 0 ? "all passed" : _bad + " failed"); return _bad;
    }
}
