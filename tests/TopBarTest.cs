// TopBarTest.exe [idle]   Never registers the app bar: the setting is off in memory and the reservation logic runs against a fake shell.
using System; using System.Collections.Generic; using System.Diagnostics; using System.Globalization; using System.IO; using System.Linq; using System.Threading; using System.Threading.Tasks;
using System.Windows; using System.Windows.Automation; using System.Windows.Automation.Peers; using System.Windows.Automation.Provider; using System.Windows.Controls; using System.Windows.Media; using System.Windows.Threading; using GlassDesktop;
static class TopBarTest
{
    static int _fail;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); if (!ok) _fail++; }

    [STAThread] static int Main(string[] a)
    {
        Trace.Listeners.Add(new ConsoleTraceListener());
        Settings.Current.TopBarReservesSpace = false;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (s, e) => { Console.WriteLine("FAIL  exception " + e.Exception); _fail++; e.Handled = true; app.Shutdown(); };
        new Thread(() => { Thread.Sleep(25000); Console.WriteLine("FAIL  watchdog"); Environment.Exit(3); }) { IsBackground = true }.Start();
        Theme.Start(app.Dispatcher, "light");
        app.Startup += async (s, e) => { try { if (a.Contains("idle")) await Idle(); else { Logic(); Shell(); Sheet(); await Live(); } } catch (Exception x) { Console.WriteLine("FAIL  " + x); _fail++; } app.Shutdown(); };
        app.Run(); Console.WriteLine(_fail == 0 ? "ALL OK" : _fail + " FAILED"); return _fail;
    }

    static void Logic()
    {
        Func<string, string, string> d = (name, title) => { string x, y; TopBarWindow.Describe(new WinInfo { AppName = name, Title = title }, out x, out y); return x + "|" + y; };
        Check("strip suffix", d("Brave", "Lake - Brave") == "Brave|Lake");
        Check("strip em dash", d("Mozilla Firefox", "Lake \u2014 Mozilla Firefox") == "Mozilla Firefox|Lake");
        Check("strip zero width", d("Microsoft Edge", "Lake - Microsoft\u200B Edge") == "Microsoft Edge|Lake");
        Check("same title hidden", d("Discord", "Discord") == "Discord|");
        Check("no false strip", d("Notes", "My Notes") == "Notes|My Notes");
        Check("bare suffix", d("Brave", " - Brave") == "Brave|");
        Check("no app name", d(null, "Lake") == "Lake|" && d(null, null) == "Desktop|");
        string p, q; TopBarWindow.Describe(null, out p, out q); Check("desktop", p == "Desktop" && q == "");
        var day = new DateTime(2026, 12, 24);
        Check("en-GB date", day.ToString(TopBarWindow.DatePattern(new CultureInfo("en-GB", false).DateTimeFormat), new CultureInfo("en-GB", false)) == "Thu 24 Dec");
        Check("en-US date", day.ToString(TopBarWindow.DatePattern(new CultureInfo("en-US", false).DateTimeFormat), new CultureInfo("en-US", false)) == "Thu Dec 24");
        Check("minute", Math.Abs(TopBarWindow.ToNextMinute(day.AddSeconds(59.5)).TotalMilliseconds - 505) < 1 && Math.Abs(TopBarWindow.ToNextMinute(day).TotalMilliseconds - 60005) < 1);
        Func<int, bool, bool, string> v = (n, m, dev) => TopBarWindow.VolumeIcon(new VolumeWatcher.State { Percent = n, Muted = m, Device = dev });
        Check("volume icons", v(38, false, true) == "vol2" && v(20, false, true) == "vol1" && v(0, false, true) == "vol0" && v(80, true, true) == "vol0" && v(80, false, false) == "vol0");
    }

    static void Shell()
    {
        var log = new List<uint>(); var handle = new IntPtr(0x1234); var mon = new Native.RECT { Right = 2560, Bottom = 1440 }; int push = 0; var last = new Native.RECT(); Native.RECT placed = new Native.RECT();
        SpaceReservation r = null; Task echo = null; Action during = null; bool known = false, refuse = false;
        SpaceReservation.ShellCall fake = (uint m, ref SpaceReservation.APPBARDATA d) =>
        {
            lock (log) log.Add(m);
            if (d.cbSize != 48 || d.hWnd != handle) Check("struct", false);
            if (m == SpaceReservation.ABM_QUERYPOS) { d.rc.Top += push; }
            if (m == SpaceReservation.ABM_SETPOS) { last = d.rc; echo = r.Request(mon, 40); }     // ABN_POSCHANGED arriving in the middle of SETPOS
            var x = during; during = null; x?.Invoke();
            // Like the real shell: a window that is already registered is refused.
            if (m == SpaceReservation.ABM_NEW) { if (known || refuse) return UIntPtr.Zero; known = true; }
            if (m == SpaceReservation.ABM_REMOVE) known = false;
            return new UIntPtr(1);
        };
        Func<uint, int> count = m => { lock (log) return log.Count(x => x == m); };
        r = new SpaceReservation(handle, 0xC123, g => placed = g, fake);
        r.Request(mon, 40).Wait(); echo.Wait();
        Check("strip is 2560x40 physical", last.Left == 0 && last.Top == 0 && last.Right == 2560 && last.Bottom == 40 && placed.Bottom == 40);
        Check("one NEW, one SETPOS despite echo", count(0) == 1 && count(3) == 1);
        r.Request(mon, 40).Wait(); Check("same wish, no SETPOS", count(3) == 1);
        push = 30; r.Request(mon, 40).Wait(); echo.Wait(); Check("pushed below another bar", count(3) == 2 && last.Top == 30 && last.Bottom == 70 && placed.Top == 30); push = 0;
        mon.Right = 1920; mon.Bottom = 1080; r.Request(mon, 32).Wait(); echo.Wait(); Check("resolution change", last.Right == 1920);
        r.Forget(); r.Request(mon, 40).Wait(); echo.Wait(); Check("scale change (shell still knows us) registers again", count(0) == 2 && count(1) == 1 && placed.Bottom == 40);
        known = false; r.Forget(); r.Request(mon, 40).Wait(); echo.Wait(); Check("explorer restart registers again", count(0) == 3);
        Parallel.Invoke(r.Release, r.Release, r.Release); r.Release(); Check("released once", count(1) == 3 && !known);
        r.Request(mon, 40).Wait(); Check("nothing after release", count(0) == 3 && log.Last() == 1);
        log.Clear(); refuse = true; placed = new Native.RECT(); r = new SpaceReservation(handle, 0xC123, g => placed = g, fake); r.Request(mon, 40).Wait(); Check("refused: bar is still placed", placed.Bottom == 40);
        refuse = false; Thread.Sleep(5600); echo.Wait(); Check("refused: tries again by itself", known && count(3) == 1); r.Release();
        // Release while ABM_NEW is still inside the shell.
        log.Clear(); Task rel = null; r = new SpaceReservation(handle, 0xC123, g => { }, fake); during = () => { rel = Task.Run(() => r.Release()); Thread.Sleep(200); };
        r.Request(mon, 40).Wait(); rel.Wait(); Check("release during NEW cleans up", count(1) == 1 && count(3) == 0 && log.Last() == 1);
        // The shell hangs longer than Release is willing to wait: REMOVE is still sent, no later SETPOS.
        log.Clear(); r = new SpaceReservation(handle, 0xC123, g => { }, fake); during = () => { rel = Task.Run(() => r.Release()); Thread.Sleep(2000); };
        r.Request(mon, 40).Wait(); rel.Wait(); Check("release with stuck shell", count(1) >= 1 && count(3) == 0 && log.Last() == 1);
    }

    static readonly WinInfo Sample = new WinInfo { AppName = "File Explorer", Title = "low tide - File Explorer" };
    /// All icons at 16 DIP, drawn off screen at 5x.
    static void Sheet()
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.White };
        foreach (var n in new[] { "search", "wifi", "wired", "offline", "vol2", "vol1", "vol0", "battery", "check" }) { var i = BarIcons.Make(n, 16, Brushes.Black, n == "battery" ? .6 : -1); i.Margin = new Thickness(4); s.Children.Add(i); }
        s.Measure(new Size(400, 24)); s.Arrange(new Rect(0, 0, s.DesiredSize.Width, 24)); s.UpdateLayout();
        var b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(s.DesiredSize.Width * 5), 120, 480, 480, PixelFormats.Pbgra32); b.Render(s);
        var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b));
        using (var f = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "topbar-icons.png"))) e.Save(f);
    }
    static TopBarWindow Bar(WinInfo w) => new TopBarWindow { ForegroundSource = () => w, FullScreenSource = () => _full, MenuActivates = false };
    static bool _full;

    static async Task Live()
    {
        WinInfo fg = Sample; var w = new TopBarWindow { ForegroundSource = () => fg, FullScreenSource = () => _full, MenuActivates = false };
        int search = 0, quit = 0; string theme = null; double sx = 0, sy = 0; var before = Native.GetForegroundWindow();
        w.SearchClicked += () => search++; w.StatusClicked += (x, y) => { sx = x; sy = y; }; w.QuitRequested += () => quit++; w.ThemeRequested += k => theme = k;
        w.Show(); await Task.Delay(700);
        double sc; var m = Native.PrimaryMonitor(out sc); var b = w.Bounds_;
        Console.WriteLine("      bar " + b.Left + "," + b.Top + " " + b.Width + "x" + b.Height + " scale " + sc + " blur " + w.HasBlur + " wpf " + w.ActualWidth + "x" + w.ActualHeight);
        Check("full width, 28 DIP", b.Left == m.Left && b.Top == m.Top && b.Width == m.Width && b.Height == (int)Math.Round(28 * sc) && Math.Abs(w.ActualHeight - 28) < 1 && Math.Abs(w.ActualWidth - m.Width / sc) < 1);
        Check("did not take focus", Native.GetForegroundWindow() == before);
        Console.WriteLine("      network " + w.Network.Kind + ", volume " + (w.Volume.Current == null ? "none" : "device " + w.Volume.Current.Device));
        Check("network read", w.Network.Known); Check("volume read", w.Volume.Current != null);
        w.Volume.EchoForTest(); await Task.Delay(300); Console.WriteLine("      volume notifications after an echo: " + w.Volume.Notifications);
        w.Volume.SimulateForTest(true, .1f); await Task.Delay(50); Check("volume callback through COM", w.Volume.Current.Device == false || w.Volume.Current.Muted && w.Volume.Current.Percent == 10);
        w.Volume.Refresh(0); await Task.Delay(300); Check("rebind restores the real state", w.Volume.Current != null);
        await Shot(b, "light");
        Theme.SetMode("dark"); w.SetStatusOpen(true); await Task.Delay(300); await Shot(b, "dark");
        w.ShowMenu(b.Left + 420 * sc); await Task.Delay(400);
        Native.RECT r; Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(w.Menu_).Handle, out r); await Shot(r, "menu");
        Press(w.Menu_, "Light"); Check("theme asked, menu closed", theme == "light" && w.Menu_ == null);
        bool? flag = null; w.MenuToggles = () => new[] { new MenuToggle { Text = "Sample switch", On = true, Set = v => flag = v } }; w.ShowMenu(b.Right); await Task.Delay(200); Press(w.Menu_, "Sample switch"); Check("menu switch flips", flag == false);
        w.ShowMenu(b.Right); await Task.Delay(200); Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(w.Menu_).Handle, out r); Check("menu kept on screen", r.Right <= m.Right && r.Top >= b.Bottom);
        Press(w.Menu_, "Quit Glass Desktop"); Check("quit asked", quit == 1);
        Press(w, "Search"); Press(w, "Quick panel"); Check("clicks", search == 1 && sx == b.Right && sy == b.Bottom);
        fg = null; w.Refresh(); await Task.Delay(50); Check("desktop shown", Texts(w).Contains("Desktop") && !Texts(w).Contains("low tide"));
        _full = true; w.Refresh(); await Task.Delay(400); Check("hidden for full screen", !w.IsVisible);
        _full = false; w.Refresh(); await Task.Delay(400); Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(w).Handle, out r); Check("back after full screen", w.IsVisible && r.Top == b.Top && r.Height == b.Height);
        w.ReleaseSpace(); w.ReleaseSpace(); w.Close(); await Task.Delay(200); Check("closed", true);
    }
    static async Task Idle()
    {
        var w = Bar(Sample); w.Show(); await Task.Delay(3000); var p = Process.GetCurrentProcess(); var c = p.TotalProcessorTime; var t = Stopwatch.StartNew();
        await Task.Delay(10000); p.Refresh(); Console.WriteLine("idle CPU ms in " + t.ElapsedMilliseconds + " ms: " + (p.TotalProcessorTime - c).TotalMilliseconds + ", private MB " + p.PrivateMemorySize64 / 1048576); w.Close();
    }
    static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T t) yield return t; foreach (var x in All<T>(c)) yield return x; } }
    static List<string> Texts(DependencyObject o) => All<TextBlock>(o).Where(x => x.Visibility == Visibility.Visible).Select(x => x.Text).ToList();
    static void Press(DependencyObject o, string name) { var b = All<Button>(o).First(x => AutomationProperties.GetName(x).StartsWith(name)); typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(b, null); }
    static Task Shot(Native.RECT r, string name) => Task.Run(() =>
    {
        var bin = AppDomain.CurrentDomain.BaseDirectory;
        using (var p = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(bin, "..", "tests", "shot.ps1") + "\" -X " + r.Left + " -Y " + r.Top + " -W " + r.Width + " -H " + r.Height + " -Out \"" + Path.Combine(bin, "topbar-" + name + ".png") + "\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(6000);
    });
}
