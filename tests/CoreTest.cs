// Read-only console test of AppCatalog and WindowTracker. Prints app names and counts, never window titles.
// "CoreTest --child" shows a small window that never takes focus, for the live tracker test.
using System; using System.Collections.Generic; using System.Diagnostics; using System.Linq; using System.Runtime.InteropServices; using System.Threading; using System.Threading.Tasks;
using System.Windows; using System.Windows.Controls; using System.Windows.Interop; using System.Windows.Media; using System.Windows.Media.Imaging; using System.Windows.Threading; using GlassDesktop;
static class CoreTest
{
    [DllImport("user32")] static extern int GetGuiResources(IntPtr p, int f);
    [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
    [DllImport("user32")] static extern IntPtr GetDesktopWindow();
    static int fails;
    static void Check(string what, bool ok) { if (!ok) fails++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static int Until(Func<bool> c, int max) { var w = Stopwatch.StartNew(); while (!c() && w.ElapsedMilliseconds < max) Pump(5); return c() ? (int)w.ElapsedMilliseconds : -1; }
    static string Res() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); var p = Process.GetCurrentProcess(); return "gdi " + GetGuiResources(GetCurrentProcess(), 0) + " user " + GetGuiResources(GetCurrentProcess(), 1) + " handles " + p.HandleCount + " private " + p.PrivateMemorySize64 / 1048576 + " MB"; }

    [STAThread] static int Main(string[] a)
    {
        if (a.Contains("--child")) { Child(); return 0; }
        var kill = new Timer(_ => { Console.WriteLine("FAIL  timeout"); Environment.Exit(9); }, null, 60000, -1);
        var sw = Stopwatch.StartNew(); int changed = 0; AppCatalog.Changed += () => changed++;
        var load = AppCatalog.LoadAsync(); while (!load.IsCompleted) Pump(5); Pump(30);
        Console.WriteLine("load " + sw.ElapsedMilliseconds + " ms, shown " + AppCatalog.All.Count + ", with exe " + AppCatalog.All.Count(e => e.ExePath != null) + ", Changed " + changed);
        Check("catalog has apps", AppCatalog.All.Count > 20); Check("Changed once", changed == 1);
        if (a.Contains("--list")) foreach (var e in AppCatalog.All) Console.WriteLine("  " + e.Name);
        sw.Restart(); load = AppCatalog.LoadAsync(); while (!load.IsCompleted) Pump(5); Pump(30); Console.WriteLine("reload " + sw.ElapsedMilliseconds + " ms"); Check("unchanged reload stays quiet", changed == 1);

        sw.Restart(); var pins = AppCatalog.TaskbarPins(); Console.WriteLine("pins " + sw.ElapsedMilliseconds + " ms: " + string.Join(", ", pins.Select(p => AppCatalog.Find(p) == null ? "?" + p : AppCatalog.Find(p).Name)));
        Check("all pins in catalog", pins.Count > 0 && pins.All(p => AppCatalog.Find(p) != null));

        // exe path fallback, for apps that may not be running
        var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); var ra = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        foreach (var t in new[] { new[] { "Brave", @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe" }, new[] { "File Explorer", @"C:\Windows\explorer.exe" }, new[] { "Discord", la + @"\Discord\app-1.0.9999\Discord.exe" },
            new[] { "Spotify", ra + @"\Spotify\Spotify.exe" }, new[] { "FL Studio 2026", @"C:\Program Files\Image-Line\FL Studio 2026\FL64.exe" }, new[] { "Antigravity IDE", la + @"\Programs\Antigravity IDE\Antigravity IDE.exe" } })
        { var e = AppCatalog.FindByExe(t[1]); Check("exe -> " + t[0] + (e == null ? "" : " (" + e.Name + ")"), e != null && e.Name == t[0]); }

        // icons
        sw.Restart(); var miss = AppCatalog.All.Where(e => e.Icon(64) == null).Select(e => e.Name).ToList(); var ms = sw.ElapsedMilliseconds;
        Console.WriteLine("icons@64 cold " + ms + " ms for " + AppCatalog.All.Count + ", missing: " + string.Join(", ", miss));
        sw.Restart(); for (int i = 0; i < 100000; i++) AppCatalog.GetIcon(pins[0], 64); Console.WriteLine("cached icon " + (sw.Elapsed.TotalMilliseconds * 10).ToString("0") + " ns"); 
        var ic = AppCatalog.GetIcon(pins[0], 64); Check("frozen, 64 px", ic != null && ic.IsFrozen && ((BitmapSource)ic).PixelWidth == 64);
        var bg = Task.Run(() => AppCatalog.GetIcon(pins[1], 80)); while (!bg.IsCompleted) Pump(5); Check("icon from a pool thread", bg.Result != null && bg.Result.IsFrozen);
        Check("file, folder, shell: icons", new[] { @"C:\Windows", @"C:\Windows\win.ini", @"C:\Windows\notepad.exe", "shell:Downloads", "shell:RecycleBinFolder" }.All(p => AppCatalog.GetFileIcon(p, 48) != null));
        Check("bad input", AppCatalog.GetFileIcon(@"C:\no\such.zzz", 32) == null && AppCatalog.GetIcon("no.such.app", 32) == null && AppCatalog.GetIcon(null, 32) == null && AppCatalog.Find(null) == null);
        if (a.Contains("--sheet")) Sheet(pins, a.Last());

        // leaks: uncached loads through the same path
        var pool = AppCatalog.All.Take(60).ToList(); for (int i = 0; i < 300; i++) Raw(pool[i % 60], 32);
        var before = Res(); int g0 = GetGuiResources(GetCurrentProcess(), 0), h0 = Process.GetCurrentProcess().HandleCount;
        sw.Restart(); for (int i = 0; i < 3000; i++) Raw(pool[i % 60], 32 + i % 3 * 16); ms = sw.ElapsedMilliseconds;
        var after = Res(); Console.WriteLine("3000 uncached icons " + ms + " ms\n  before " + before + "\n  after  " + after);
        Check("no GDI leak", GetGuiResources(GetCurrentProcess(), 0) - g0 < 20); Check("no handle leak", Process.GetCurrentProcess().HandleCount - h0 < 60);

        Rules();

        // tracker
        int n = 0; WindowTracker.Changed += () => n++; sw.Restart(); WindowTracker.Start(Dispatcher.CurrentDispatcher); var started = sw.Elapsed.TotalMilliseconds;
        int first = Until(() => n > 0, 5000); Console.WriteLine("tracker Start " + started.ToString("0.0") + " ms, first snapshot " + first + " ms, windows " + WindowTracker.Windows.Count);
        foreach (var g in WindowTracker.Windows.GroupBy(w => w.AppId)) Console.WriteLine("  " + (AppCatalog.Find(g.Key) != null ? "match " : "none  ") + g.First().AppName + " x" + g.Count() + (g.First().ExePath == null ? " (no exe)" : ""));
        Console.WriteLine("matched " + WindowTracker.Windows.Count(w => AppCatalog.Find(w.AppId) != null) + " of " + WindowTracker.Windows.Count + ", foreground " + (WindowTracker.Foreground == null ? "none" : WindowTracker.Foreground.AppName) + ", full screen " + WindowTracker.FullScreen);
        Check("window names and ids set", WindowTracker.Windows.All(w => !string.IsNullOrEmpty(w.AppId) && !string.IsNullOrEmpty(w.AppName)));

        var known = new HashSet<IntPtr>(WindowTracker.Windows.Select(w => w.Handle));
        var c = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--child") { UseShellExecute = false });
        Func<WinInfo> mine = () => WindowTracker.Windows.FirstOrDefault(w => w.Title.StartsWith("GlassCoreChild"));
        int t1 = Until(() => mine() != null, 6000); Check("new window seen (" + t1 + " ms incl. process start)", t1 >= 0);
        if (t1 >= 0)
        {
            var h = mine().Handle; Check("own exe path as id", string.Equals(mine().AppId, mine().ExePath) && AppCatalog.GetIcon(mine().AppId, 32) != null);
            Check("only the button window listed", WindowTracker.Windows.Count(w => w.Title.StartsWith("GlassCoreChild")) == 1);
            int t2 = Until(() => mine().Title == "GlassCoreChild 2", 4000); Check("title change seen", t2 >= 0);
            sw.Restart(); WindowTracker.Minimize(h); Check("minimize seen (" + Until(() => mine().Minimized, 2000) + " ms)", mine().Minimized);
            int nb = n; Pump(1000); Console.WriteLine("Changed while idle 1 s: " + (n - nb));
            WindowTracker.Close(h); int t3 = Until(() => mine() == null, 3000); Check("close seen (" + t3 + " ms)", t3 >= 0);
        }
        if (!c.WaitForExit(3000)) { c.Kill(); Check("child closed by WM_CLOSE", false); }
        var cpu = Process.GetCurrentProcess().TotalProcessorTime; int n1 = n; Pump(3000); Console.WriteLine("3 s of tracking: cpu " + (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds + " ms, Changed " + (n - n1));
        WindowTracker.Stop(); Pump(200); n1 = n; Pump(300); Check("quiet after Stop", n == n1);
        Console.WriteLine(fails == 0 ? "ALL OK" : fails + " FAILED"); return fails;
    }
    static void Raw(AppEntry e, int px) { var it = Shell.FromPidl(e.Pidl); if (it == null) return; Shell.Image(it, px); Marshal.ReleaseComObject(it); }

    static void Rules()
    {
        Func<int, int, int, int, Native.RECT> R = (l, t, r, b) => new Native.RECT { Left = l, Top = t, Right = r, Bottom = b }; var m = R(0, 0, 2560, 1440);
        const int cap = 0xC00000, thick = 0x40000, popup = unchecked((int)0x80000000);
        Check("full: borderless", WindowTracker.IsFullScreen(m, m, popup, false));
        Check("full: captionless maximized popup", WindowTracker.IsFullScreen(m, m, popup, true));
        Check("not full: maximized over auto-hidden taskbar", !WindowTracker.IsFullScreen(R(-8, -8, 2568, 1448), m, cap | thick, true));
        Check("not full: work area only", !WindowTracker.IsFullScreen(R(0, 0, 2560, 1392), m, popup, false));
        Check("not full: other monitor", !WindowTracker.IsFullScreen(R(2560, 0, 4480, 1080), m, popup, false));
        Check("button rules", WindowTracker.HasButton(0, false) && !WindowTracker.HasButton(0, true) && WindowTracker.HasButton(Native.WS_EX_APPWINDOW, true) && !WindowTracker.HasButton(Native.WS_EX_TOOLWINDOW, false) && !WindowTracker.HasButton(Native.WS_EX_NOACTIVATE, false));
    }

    static void Child()
    {
        var w = new Window { Title = "GlassCoreChild", Width = 260, Height = 120, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40, Content = new TextBlock { Text = "Core test, closes by itself", Margin = new Thickness(16) } };
        var app = new Application(); int k = 0; var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        t.Tick += (s, e) => { k++; if (k == 1) w.Title = "GlassCoreChild 2"; if (k == 15) app.Shutdown(); }; t.Start();
        w.Loaded += (s, e) => new Window { Title = "GlassCoreChild tool", Owner = w, ShowActivated = false, ShowInTaskbar = false, Width = 160, Height = 80, Left = 60, Top = 170, WindowStyle = WindowStyle.ToolWindow }.Show();
        app.Run(w);
    }

    // Contact sheet of icons, drawn off screen.
    static void Sheet(IReadOnlyList<string> pins, string file)
    {
        var ids = pins.Concat(AppCatalog.All.Select(e => e.Id)).Distinct().ToList(); const int cols = 20, cell = 72; var v = new DrawingVisual(); int rows = (ids.Count + cols - 1) / cols;
        using (var d = v.RenderOpen()) { d.DrawRectangle(Brushes.LightSteelBlue, null, new Rect(0, 0, cols * cell, rows * cell)); for (int i = 0; i < ids.Count; i++) { var s = AppCatalog.GetIcon(ids[i], 64); if (s != null) d.DrawImage(s, new Rect(i % cols * cell + 4, i / cols * cell + 4, 64, 64)); } }
        var b = new RenderTargetBitmap(cols * cell, rows * cell, 96, 96, PixelFormats.Pbgra32); b.Render(v); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b)); using (var f = System.IO.File.Create(file)) enc.Save(f);
    }
}
