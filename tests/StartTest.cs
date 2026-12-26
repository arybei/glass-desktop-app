// Usage: StartTest | StartTest shot light|dark | StartTest idle
// Everything that would start an app, save settings or touch the power goes to a fake host that only takes notes. Never takes the keyboard.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GlassDesktop;

static class StartTest
{
    class Host : StartHost
    {
        public List<AppEntry> Sample; public List<string> Pinned = new List<string>(), Did = new List<string>(); public int Applied; public Action Changed;
        public override IReadOnlyList<AppEntry> Apps => Sample ?? base.Apps;
        public override AppEntry Find(string id) => Sample == null ? base.Find(id) : Sample.FirstOrDefault(a => StartLists.Same(a.Id, id));
        public override ImageSource Icon(string id, int px) => Sample == null ? base.Icon(id, px) : null;
        public override List<string> TaskbarPins() => Sample == null ? base.TaskbarPins() : Pinned.ToList();
        public override void Listen(Action c) { Changed = c; base.Listen(c); }
        public override void Launch(string id) => Did.Add("launch " + id);
        public override void LaunchAsAdmin(string id) => Did.Add("admin " + id);
        public override void Open(string t) => Did.Add("open " + t);
        public override void ApplySettings() => Applied++;
        public override void Power(PowerChoice w) => Did.Add("power " + w);
    }
    static int _failed, _passed;
    static void Check(bool ok, string what) { if (ok) _passed++; else { _failed++; Console.WriteLine("FAIL " + what); } }
    static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
    static bool Key_(StartWindow w, Key k, ModifierKeys m = ModifierKeys.None) => w.Press(k, m);
    static string Name(object o) => o is DependencyObject d ? AutomationProperties.GetName(d) : "nothing";
    static AppEntry A(string n) => new AppEntry { Id = n, Name = n };

    [STAThread]
    static int Main(string[] a)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var kill = new System.Threading.Timer(_ => { Console.WriteLine("timeout"); Environment.Exit(3); }, null, 20000, -1);
        Check(typeof(Host).GetMethod("Power").DeclaringType == typeof(Host), "power goes to the fake"); if (_failed > 0) return 9;
        Theme.Start(app.Dispatcher, a.Length > 1 ? a[1] : "light");
        ClickAway.DeafForTest = true; Native.PanelForTest = Native.Monitors().Count - 1; if (a.Length > 0 && a[0] == "shot") Shots(a[1]); else if (a.Length > 0 && a[0] == "idle") Idle(); else { Lists(); Behaviour(); Real(); }
        Console.WriteLine("passed " + _passed + ", failed " + _failed); GC.KeepAlive(kill);
        return _failed == 0 ? 0 : 1;
    }

    static void Lists()
    {
        Check(StartLists.LetterOf("éclair") == "E" && StartLists.LetterOf("7-Zip") == "#" && StartLists.LetterOf("(Beta) x") == "B" && StartLists.LetterOf("") == "#" && StartLists.LetterOf(null) == "#", "letters");
        var l = StartLists.Lines(new[] { "beta", "Alpha", "7-Zip", "Ångström", " ", "Bravo", "alps" }.Select(A));
        Check(string.Join("|", l.Select(x => x.Letter ?? x.App.Name)) == "#|7-Zip|A|Alpha|alps|Ångström|B|beta|Bravo", "groups: " + string.Join("|", l.Select(x => x.Letter ?? x.App.Name)));
        Check(string.Join("", StartLists.Move(new[] { "a", "b", "c", "d" }, "D", "b")) == "aDbc" && string.Join("", StartLists.Move(new[] { "a", "b", "c" }, "a", null)) == "bca", "move");
        Check(StartLists.With(new[] { "a", "b" }, "A", false).Single() == "b" && StartLists.With(new[] { "a" }, "A", true).Count == 1, "pin once, ignoring case");
        Check(StartWindow.Fit(2048, 1152) == new Size(600, 500) && StartWindow.Fit(1366, 640) == new Size(600, 500) && StartWindow.Fit(500, 900).Width == 476, "size on small monitors");
    }

    static void Behaviour()
    {
        Settings.Current.StartPins = null; Settings.Current.DockApps = null;
        var names = Enumerable.Range(0, 240).Select(i => (char)('A' + i % 26) + "pp " + i.ToString("000")).ToList();
        var h = new Host { Sample = names.Select(A).ToList(), Pinned = names.Take(9).Concat(new[] { "gone" }).ToList() };
        var w = new StartWindow(h); var asked = new List<string>(); var settings = 0; w.SearchRequested += t => { asked.Add(t); Check(!w.IsOpen, "closed before search is asked for"); }; w.SettingsRequested += () => settings++;
        Pump(700); Check(!w.IsVisible && !w.IsOpen, "hidden after warming up");
        Check(w.TilesForTest.Count == 9 && w.TilesForTest[0].Id == names[0], "taskbar pins on first run"); Check(Settings.Current.StartPins == null && h.Applied == 0, "nothing saved on first run");
        w.Open(false); Pump(300); Check(w.IsOpen && w.IsVisible && w.IsHitTestVisible, "open"); Check(Name(w.FocusForTest) == "Search apps, files and settings", "focus starts on search");

        // place
        Native.GetWindowRect(new WindowInteropHelper(w).Handle, out var r); var m = Native.MonitorAt(Native.PanelForTest, out var s);
        Check(Math.Abs((r.Left + r.Right) / 2.0 - (m.Left + m.Right) / 2.0) <= 1.5 && Math.Abs(m.Bottom - r.Bottom - (92 - 28) * s) <= 1.5 && Math.Abs(r.Width - (600 + 56) * s) <= 1.5, "place on the monitor");

        // arrows on the grid (6 columns, 9 tiles)
        int c = w.Columns; Check(c == 6, "columns " + c); int At() => w.TilesForTest.ToList().IndexOf(w.FocusForTest as PinTile);
        Key_(w, Key.Down); Check(At() == 0, "down to the first pin"); Key_(w, Key.Right); Check(At() == 1, "right"); Key_(w, Key.Down); Check(At() == 7, "down a row"); Key_(w, Key.Up); Check(At() == 1, "up a row");
        Key_(w, Key.End); Check(At() == 8, "end"); Key_(w, Key.Home); for (var i = 0; i < 5; i++) Key_(w, Key.Right); Key_(w, Key.Down); Check(At() == 8, "short last row");
        Key_(w, Key.Down); Check(w.FocusForTest == w.FootForTest[0], "down to the bottom row"); Key_(w, Key.Right); Key_(w, Key.Right); Key_(w, Key.Right); Key_(w, Key.Right); Check(Name(w.FocusForTest) == "Power", "power last"); Key_(w, Key.Up); Check(At() == 8, "back up");
        Key_(w, Key.Home); Key_(w, Key.Up); Check(w.FocusForTest == w.SwitchForTest, "switch button"); Key_(w, Key.Up); Check(w.FocusForTest == w.SearchForTest, "search field");

        // menu, pinning, order
        Key_(w, Key.Down); Key_(w, Key.Apps); Check(w.MenuForTest.IsOpen && string.Join("|", w.MenuForTest.Buttons.Select(Name)) == "Open|Run as administrator|Unpin from Start|Unpin from dock", "app menu");
        Key_(w, Key.Up); Check(Name(w.FocusForTest) == "Unpin from dock", "menu wraps"); Key_(w, Key.Escape); Check(!w.MenuForTest.IsOpen && w.IsOpen && At() == 0, "escape closes only the menu");
        w.AppMenu(names[0], new Point(590, 490), w.TilesForTest[0]); w.UpdateLayout(); var card = (FrameworkElement)w.MenuForTest.Children[w.MenuForTest.Children.Count - 1]; Check(Math.Abs(Canvas.GetLeft(card) + card.ActualWidth - 590) <= 3 && Math.Abs(Canvas.GetTop(card) + card.ActualHeight - 490) <= 3, "menu stays inside");
        Click(w.MenuForTest.Buttons[2]); Check(w.TilesForTest.Count == 8 && Settings.Current.StartPins.Count == 9 && !w.IsPinned(names[0]) && h.Applied == 1 && w.IsOpen, "unpin, uninstalled app kept"); Check(At() == 0, "focus moves to the next pin");
        w.Pin("Spp 200", true); Check(!w.IsPinned("nope") && Settings.Current.StartPins.Count == 10, "pin"); w.Pin(names[0], true); Check(w.TilesForTest.Last().Id == names[0], "new pins go last");
        w.AppMenu("Spp 200", new Point(), w.TilesForTest[0]); Check(Name(w.MenuForTest.Buttons[3]) == "Pin to dock", "dock state"); Click(w.MenuForTest.Buttons[3]); Check(Settings.Current.DockApps.Count == 11 && w.InDock("Spp 200"), "dock list starts from the taskbar pins"); w.AppMenu("Spp 200", new Point(), w.TilesForTest[0]); Click(w.MenuForTest.Buttons[3]); Check(!w.InDock("Spp 200") && w.InDock(names[1]), "unpin from dock");
        var ids = w.TilesForTest.Select(t => t.Id).ToList(); var tile = w.TilesForTest[0]; var applied = h.Applied;
        w.StartDrag(tile, new Point(40, 40)); w.DragTo(new Point(40 + 2 * tile.Width, 42)); Check(h.Applied == applied, "nothing saved while dragging"); w.EndDrag(true); Pump(200);
        Check(w.TilesForTest[2] == tile && w.TilesForTest[0].Id == ids[1] && Settings.Current.StartPins.IndexOf(tile.Id) == 2 && h.Applied == applied + 1 && Math.Abs(Canvas.GetLeft(tile) - 2 * tile.Width) < .5, "drag");
        w.StartDrag(tile, new Point(40, 40)); w.DragTo(new Point(400, 40)); Key_(w, Key.Escape); Check(w.IsOpen && w.TilesForTest[2] == tile && h.Applied == applied + 1, "escape cancels the drag");
        w.StartDrag(tile, new Point(230, 40)); w.DragTo(new Point(9000, 9000)); w.EndDrag(true); Check(w.TilesForTest.Last() == tile && Settings.Current.StartPins.Last() == tile.Id, "drag past the end");
        FocusManager.SetFocusedElement(w, w.TilesForTest[0]); var first = w.TilesForTest[0]; Key_(w, Key.Right, ModifierKeys.Control); Check(w.TilesForTest[1] == first, "ctrl+arrow moves"); Key_(w, Key.Left, ModifierKeys.Control); Check(w.TilesForTest[0] == first, "and back");
        Settings.Current.StartPins = new List<string>(); h.Changed(); Check(w.TilesForTest.Count == 0, "all unpinned"); Key_(w, Key.Up); w.Dismiss(); Pump(200); w.Open(false); Key_(w, Key.Down); Check(w.FocusForTest == w.SwitchForTest, "empty page keeps the focus somewhere");
        Settings.Current.StartPins = names.Take(30).ToList(); h.Changed();

        // all apps
        Click(w.SwitchForTest); Pump(200); Check(w.AllForTest && w.LinesForTest.Count == 266, "all apps"); var made = Rows(w).Count; Check(made > 5 && made < 60, "only rows near the view exist: " + made);
        AppRow Cur() => w.FocusForTest as AppRow; Key_(w, Key.Down); Check(Cur()?.Line == w.LinesForTest[1], "first app"); for (var i = 0; i < 40; i++) Key_(w, Key.Down); Check(Cur()?.Line?.App != null && w.LinesForTest.ToList().IndexOf(Cur().Line) == 45, "down skips letters: " + w.LinesForTest.ToList().IndexOf(Cur()?.Line));
        Key_(w, Key.End); Check(Cur()?.Line == w.LinesForTest.Last(), "end of the list"); Key_(w, Key.Down); Check(w.FocusForTest == w.FootForTest[0], "below the list"); Key_(w, Key.Up); Check(Cur()?.Line == w.LinesForTest.Last(), "back into the list");
        Key_(w, Key.PageUp); Check(Cur()?.Line?.App != null, "page up"); Key_(w, Key.Home); Check(Cur()?.Line == w.LinesForTest[1] && w.ListForTest.Scroll.VerticalOffset == 0, "home"); Key_(w, Key.Up); Check(w.FocusForTest == w.SwitchForTest, "above the list");
        var t0 = Stopwatch.StartNew(); double worst = 0; for (var y = 0.0; y < w.ListForTest.Scroll.ScrollableHeight; y += 97) { var one = Stopwatch.StartNew(); w.ListForTest.Scroll.ScrollToVerticalOffset(y); w.UpdateLayout(); worst = Math.Max(worst, one.Elapsed.TotalMilliseconds); }
        Console.WriteLine("scrolling: worst step " + worst.ToString("0.0") + " ms, rows " + Rows(w).Count); Check(w.ListForTest.Scroll.ExtentHeight == 266 * AppRow.High, "exact height");
        var letters = Rows(w).Where(x => x.Line?.Letter != null).ToList(); Check(letters.All(x => !x.Focusable) && Rows(w).Where(x => x.Line?.App != null).All(x => x.Focusable && Name(x) == x.Line.App.Name), "reused rows are right");
        Click(w.SwitchForTest); Check(!w.AllForTest, "back to pinned");
        w.ShowPage(true); Pump(50); var row = Rows(w).First(x => x.Line?.App != null); var id = row.Line.App.Id; Click(row); Check(h.Did.Last() == "launch " + id && !w.IsOpen, "choosing an app closes"); Pump(200); Check(!w.IsVisible, "hidden after closing");
        w.Open(false); Check(!w.AllForTest, "opens on pinned again"); w.AppMenu("x", new Point(), w.TilesForTest[0]); Click(w.MenuForTest.Buttons[1]); Check(h.Did.Last() == "admin x" && !w.IsOpen, "administrator");

        // folders, settings, power
        w.Open(false); Click(w.FootForTest[0]); Click(P("Documents")); Check(h.Did.Last() == "open shell:Personal" && !w.IsOpen, "documents"); w.Open(false); Click(w.FootForTest[0]); Click(P("Downloads")); Check(h.Did.Last() == "open shell:Downloads", "downloads"); w.Open(false); Click(w.FootForTest[1]); Check(settings == 1 && !w.IsOpen, "settings");
        int Powers() => h.Did.Count(x => x.StartsWith("power")); Button P(string n) => w.MenuForTest.Buttons.Single(b => Name(b) == n);
        { var before = Powers(); w.Open(false); Click(w.FootForTest[2]); Check(Powers() == before + 1 && h.Did.Last() == "power Lock" && !w.IsOpen, "lock button"); }
        foreach (var n in new[] { "Lock", "Sleep" }) { var before = Powers(); w.Open(false); Click(w.FootForTest[3]); Click(P(n)); Check(Powers() == before + 1 && h.Did.Last() == "power " + n && !w.IsOpen, n); }
        foreach (var n in new[] { "Sign out", "Restart", "Shut down" })
        {
            var before = Powers(); w.Open(false); Click(w.FootForTest[3]); var b = P(n); Click(b); Check(Powers() == before && w.MenuForTest.IsOpen && Name(b) == n + " now?", n + " asks first");
            Click(b); Check(Powers() == before, n + " ignores a double-click"); Pump(450);
            Key_(w, Key.Down); Check(Name(b) == n, n + " forgets when leaving"); Click(b); Pump(450); Click(b); Check(Powers() == before + 1 && h.Did.Last() == "power " + new Dictionary<string, string> { { "Sign out", "SignOut" }, { "Restart", "Restart" }, { "Shut down", "ShutDown" } }[n] && !w.IsOpen, n + " after confirming");
        }

        // typing
        w.Open(false); Click(w.SearchForTest); Check(asked.Last() == "" && !w.IsOpen, "clicking the field"); w.Open(false); w.TypeForTest("\r"); w.TypeForTest("\u0001"); Check(w.IsOpen, "control characters are not text"); w.TypeForTest("é"); Check(asked.Last() == "é" && asked.Count == 2 && !w.IsOpen, "typing"); w.TypeForTest("x"); Check(asked.Count == 2, "asked once");
        w.Open(false); Key_(w, Key.Escape); Check(!w.IsOpen, "escape"); w.Open(false); w.Dismiss(); w.Open(false); Pump(300); Check(w.IsVisible && w.IsOpen, "reopened while closing");

        // names, theme
        Check(All<Button>(w).Where(b => b.Focusable && b.IsVisible).All(b => !string.IsNullOrEmpty(Name(b))), "accessible names"); Check(UIElementAutomationPeer.CreatePeerForElement(w.TilesForTest[0]).GetPattern(PatternInterface.Invoke) is IInvokeProvider, "invoke");
        Theme.SetMode("dark"); Pump(100); Check(w.IsOpen && w.TilesForTest.Count == 30, "theme while open"); w.Dismiss(); Theme.SetMode("light"); Pump(500); w.Open(false); Pump(100); Check(w.TilesForTest.Count == 30, "theme while closed");
        w.Close(); Check(!w.IsOpen, "closed for good"); Settings.Current.StartPins = null; Settings.Current.DockApps = null;
    }
    static List<AppRow> Rows(StartWindow w) => All<AppRow>(w.ListForTest);
    static List<T> All<T>(DependencyObject d) where T : class { var l = new List<T>(); for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var c = VisualTreeHelper.GetChild(d, i); if (c is T t) l.Add(t); l.AddRange(All<T>(c)); } return l; }

    static StartWindow Loaded(Host h)
    {
        Settings.Current.StartPins = null; var w = new StartWindow(h); AppCatalog.LoadAsync(); var t = Stopwatch.StartNew(); while ((AppCatalog.All.Count == 0 || w.TilesForTest.Count == 0) && t.ElapsedMilliseconds < 6000) Pump(50); Pump(700); return w;
    }
    static void Real()
    {
        var w = Loaded(new Host()); Console.WriteLine("real: " + AppCatalog.All.Count + " apps, " + w.TilesForTest.Count + " pins"); Check(w.TilesForTest.Count > 0, "real pins"); Check(!string.IsNullOrEmpty(new StartHost().UserName()), "user name");
        for (var i = 0; i < 4; i++)
        {
            var t = Stopwatch.StartNew(); var first = -1L; EventHandler r = (s, e) => { if (first < 0) first = t.ElapsedMilliseconds; };
            w.Open(false); var call = t.ElapsedMilliseconds; CompositionTarget.Rendering += r; Pump(300); CompositionTarget.Rendering -= r; Console.WriteLine("open: call " + call + " ms, first frame " + first + " ms");
            t.Restart(); w.ShowPage(true); w.UpdateLayout(); Console.WriteLine("  all apps: " + t.ElapsedMilliseconds + " ms"); w.Dismiss(); Pump(250);
        }
        w.Close();
    }
    static void Idle()
    {
        var w = Loaded(new Host()); w.Open(false); Pump(3000); var p = Process.GetCurrentProcess();
        TimeSpan a = p.TotalProcessorTime; Pump(4000); p.Refresh(); Console.WriteLine("open, idle: " + (p.TotalProcessorTime - a).TotalMilliseconds + " ms of CPU in 4 s");
        w.Dismiss(); Pump(1000); p.Refresh(); a = p.TotalProcessorTime; Pump(4000); p.Refresh(); Console.WriteLine("hidden, idle: " + (p.TotalProcessorTime - a).TotalMilliseconds + " ms of CPU in 4 s"); w.Close();
    }
    static void Shots(string mode)
    {
        var w = Loaded(new Host()); w.Open(false); Pump(600);
        void Shot(string name)
        {
            Pump(500); Native.GetWindowRect(new WindowInteropHelper(w).Handle, out var r);
            var p = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -ExecutionPolicy Bypass -File tests\\shot.ps1 -X " + r.Left + " -Y " + r.Top + " -W " + r.Width + " -H " + r.Height + " -Out bin\\StartTest-" + mode + "-" + name + ".png") { UseShellExecute = false, CreateNoWindow = true });
            while (!p.HasExited) Pump(50);
        }
        Shot("pinned"); Click(w.FootForTest[3]); Click(w.MenuForTest.Buttons[3]); Shot("power"); w.MenuForTest.Close(false); w.ShowPage(true); Shot("all"); w.Close();
    }
}
