// DockTest.exe logic | shots | perf | real      Sample apps only: nothing is launched, activated, closed or saved.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassDesktop;

class FakeHost : DockHost
{
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, out IntPtr icon, out uint id, uint n, uint flags);
    [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
    static readonly string W = Environment.GetFolderPath(Environment.SpecialFolder.Windows), P = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), P86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    public readonly Dictionary<string, AppEntry> Apps = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, KeyValuePair<string, int>> Art = new Dictionary<string, KeyValuePair<string, int>>();
    public List<WinInfo> Wins = new List<WinInfo>(); public WinInfo Front; public bool Full; public List<string> Saved; public readonly List<string> Calls = new List<string>();
    Action _changed;
    public FakeHost()
    {
        Add("explorer", "File Explorer", W + @"\explorer.exe"); Add("edge", "Microsoft Edge", P86 + @"\Microsoft\Edge\Application\msedge.exe");
        Add("brave", "Brave", P + @"\BraveSoftware\Brave-Browser\Application\brave.exe"); Add("regedit", "Registry Editor", W + @"\regedit.exe");
        Add("magnify", "Magnifier", W + @"\System32\magnify.exe"); Add("osk", "On-Screen Keyboard", W + @"\System32\osk.exe");
        Add("paint", "Character Map", W + @"\System32\charmap.exe"); Add("noicon", "Unknown app", @"C:\none.exe");
        Add("folder", "Folder", W + @"\System32\imageres.dll", 3); Add("pc", "This PC", W + @"\System32\imageres.dll", 104);
    }
    void Add(string id, string name, string file, int index = 0) { Apps[id] = new AppEntry { Id = id, Name = name, ExePath = id == "folder" || id == "pc" ? null : file }; Art[id] = new KeyValuePair<string, int>(file, index); }
    public WinInfo Win(string app, int h, string title = "Sample") => new WinInfo { AppId = app, Handle = new IntPtr(h), Title = title, AppName = app };
    public void Raise() => _changed?.Invoke();
    public override IReadOnlyList<WinInfo> Windows => Wins; public override WinInfo Foreground => Front; public List<string> Dirs = new List<string>(); public override List<string> Folders() => Dirs.ToList(); public override void SaveFolders(List<string> f) => Dirs = f; public override void Open(string p) { } public override bool ShowsBadges => true;
    public double Big = 1, Plus = 24; public bool Bin = true; public override double Size => Big; public override double Growth => Plus; public override bool ShowsBin => Bin;
    public bool Cov, Own; public override bool ReplacesTaskbar => Own; public override bool ShowsStart => Own; public override void OpenStart(bool t) => Calls.Add("start " + t); public Native.RECT Zone; public override bool Covered => Cov; public override void SetZone(Native.RECT r) => Zone = r; public override bool FullScreen => Full; public override bool CatalogReady => true;
    public override AppEntry Find(string id) => id != null && Apps.TryGetValue(id, out var a) ? a : null;
    public override IReadOnlyList<string> LoadPins() => null; public override IReadOnlyList<string> TaskbarPins() => new[] { "explorer", "brave", "edge", "folder", "regedit", "magnify", "pc", "gone" };
    public override void Activate(IntPtr h) { Calls.Add("activate " + h); var w = Wins.First(x => x.Handle == h); Wins.Remove(w); Wins.Insert(0, w); Front = w; Raise(); }
    public override void Minimize(IntPtr h) => Calls.Add("minimize " + h); public override void Close(IntPtr h) => Calls.Add("close " + h);
    public override void Launch(string id) => Calls.Add("launch " + id); public override void OpenBin() => Calls.Add("bin");
    public override void Listen(Action c) => _changed += c; public override void Unlisten(Action c) => _changed -= c; public override void SavePins(List<string> ids) => Saved = ids;
    public override ImageSource Icon(string id, int px)
    {
        if (!Art.TryGetValue(id.Split('#')[0], out var a) || PrivateExtractIcons(a.Key, a.Value, px, px, out var h, out _, 1, 0) == 0 || h == IntPtr.Zero) return null;
        try { var b = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b; } finally { DestroyIcon(h); }
    }
}
static class DockTest
{
    static int _bad; static void Check(string what, bool ok) { if (!ok) _bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static DockItem It(DockWindow d, string k) => d.Items.FirstOrDefault(i => i.Key == k);
    static string Row(DockWindow d) => string.Join(" ", d.Items.Where(i => !i.Leaving).Select(i => i.Key));
    [STAThread] static void Main(string[] a)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Theme.Start(app.Dispatcher, "light");
        var stop = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(40) }; stop.Tick += (s, e) => { Console.WriteLine("time limit"); app.Shutdown(); }; stop.Start();
        app.Startup += async (s, e) => { try { var m = a.Length > 0 ? a[0] : "logic"; if (m == "shots") await Shots(); else if (m == "perf") await Perf(); else if (m == "real") await Real(); else await Logic(); } catch (Exception x) { _bad++; Console.WriteLine(x); } Console.WriteLine(_bad == 0 ? "PASS" : _bad + " FAILED"); app.Shutdown(); };
        app.Run();
    }
    static async Task Logic()
    {
        var h = new FakeHost(); var d = new DockWindow(h); d.Show(); await Task.Delay(1500);
        Check("first run takes the taskbar pins and saves them", h.Saved?.Count == 8 && Row(d) == "explorer brave edge folder regedit magnify pc | bin");
        Check("render loop stops when nothing moves", d.Idle);
        var rest = d.Bar; double y = rest.Bottom - 30; Check("rest bar is 68 high", Math.Abs(rest.Height - 68) < .01);
        Check("rest bar is centred", Math.Abs(rest.X + rest.Width / 2 - d.ActualWidth / 2) < 1);
        if (Ui.Motion)
        {
            var i = It(d, "folder"); var cx = i.X + i.W / 2; d.PointerAt(cx, y); await Task.Delay(400);
            Check("icon under the pointer is 68 wide and still under it: " + i.W.ToString("0.0"), Math.Abs(i.W - 68) < .1 && Math.Abs(i.X + i.W / 2 - cx) < .1);
            Check("bar widened", d.Bar.Width > rest.Width + 50); Check("idle while the pointer rests", d.Idle);
            bool same = true, first = true; var wide = d.Items.Select(q => q.X).ToArray();
            foreach (var x in new[] { cx + 90, cx - 200, cx }) { d.PointerAt(x, y); await Task.Delay(60); }
            same = d.Items.Select(q => q.X).Zip(wide, (p, q) => Math.Abs(p - q) < .001).All(q => q); Check("layout depends only on the pointer position", same);
            for (double x = rest.X + 14; x < rest.Right - 80; x += 3) { d.PointerAt(x, y); await Task.Delay(1); var big = d.Items.OrderByDescending(q => q.W).First(); if (x < big.X - 7 || x > big.X + big.W + 7) first = false; }
            Check("largest icon is always the one under the pointer", first);
            d.Leave(); await Task.Delay(400); Check("back to rest", Math.Abs(d.Bar.Width - rest.Width) < .01 && d.Idle);
        }
        d.Click(It(d, "brave"), false); Check("not running: launch", h.Calls.Last() == "launch brave");
        h.Wins = new List<WinInfo> { h.Win("brave", 1), h.Win("osk", 2), h.Win("brave", 3), h.Win("brave", 4) }; h.Raise(); await Task.Delay(700);
        Check("running app joins before the separator", Row(d) == "explorer brave edge folder regedit magnify pc osk | bin" && It(d, "osk").Presence.Value == 1);
        h.Front = h.Wins[1]; d.Click(It(d, "brave"), false); Check("running: activate the most recent window", h.Calls.Last() == "activate 1");
        var seen = new List<string>(); for (int n = 0; n < 3; n++) { d.Click(It(d, "brave"), false); seen.Add(h.Calls.Last()); }
        Check("several windows: cycles through all: " + string.Join(", ", seen), seen.Distinct().Count() == 3 && seen.Last() == "activate 1");
        h.Front = h.Wins.First(w => w.AppId == "osk"); d.Click(It(d, "osk"), false); Check("in front: minimize", h.Calls.Last() == "minimize 2");
        d.Click(It(d, "osk"), true); Check("shift or middle click: new instance", h.Calls.Last() == "launch osk");
        var m = d.MenuFor(It(d, "brave")); Check("menu lists windows", string.Join("/", m.Select(x => x.Text ?? "-")) == "Sample/Sample/Sample/-/New window/Remove from dock/-/Close all windows");
        m.Last().Run(); Check("close all closes each", h.Calls.Skip(h.Calls.Count - 3).OrderBy(x => x).SequenceEqual(new[] { "close 1", "close 3", "close 4" }));
        d.SetPinned(It(d, "osk"), true); Check("keep in dock", h.Saved.Last() == "osk" && It(d, "osk").Pinned);
        d.SetPinned(It(d, "osk"), false); Check("remove keeps a running app visible", !h.Saved.Contains("osk") && It(d, "osk") != null && !It(d, "osk").Pinned);
        h.Wins.RemoveAll(w => w.AppId == "osk"); h.Raise(); await Task.Delay(500); Check("closed app leaves", It(d, "osk") == null);
        var e0 = It(d, "explorer"); var to = It(d, "folder"); double tx = to.X + to.W * .92; d.PointerAt(e0.X + 22, y); d.Press(e0); d.PointerAt(e0.X + 40, y); d.PointerAt(tx, y); await Task.Delay(50); d.EndDrag(true); await Task.Delay(300);
        Check("drag reorders and saves: " + string.Join(" ", h.Saved), string.Join(" ", h.Saved) == "brave edge folder explorer regedit magnify pc gone");
        // A title change in the middle of a drag must not undo it.
        var e1 = It(d, "explorer"); var last = It(d, "pc"); double lx = last.X + last.W * .92; d.PointerAt(e1.X + 22, y); d.Press(e1); d.PointerAt(e1.X + 40, y); d.PointerAt(lx, y); h.Raise(); d.EndDrag(true); await Task.Delay(300);
        Check("refresh during a drag keeps the new order: " + string.Join(" ", h.Saved), string.Join(" ", h.Saved) == "brave edge folder regedit magnify pc explorer gone");
        // Letting go in the middle of another icon makes a group of the two.
        var g1 = It(d, "magnify"); var g2 = It(d, "regedit"); double gx = g2.X + g2.W / 2; d.PointerAt(g1.X + 22, y); d.Press(g1); d.PointerAt(g1.X + 10, y); d.PointerAt(gx, y); await Task.Delay(50); Check("the icon below is marked", g2.Target); d.EndDrag(true); await Task.Delay(400);
        var grp = d.Items.FirstOrDefault(x => x.Kind == DockKind.Group && !x.Leaving); Check("dropped into a group: " + h.Saved.Count, grp != null && It(d, "magnify") == null && Settings.Current.DockGroups.Single().Apps.SequenceEqual(new[] { "regedit", "magnify" }) && h.Saved.Contains(grp.Key));
        string opened = null; d.GroupRequested = (k, a, b) => opened = k; if (grp != null) { d.Click(grp, false); Check("a click opens the group", opened == grp.Key); d.MenuFor(grp).First(x => x.Text == "Ungroup").Run(); await Task.Delay(400); } Check("ungroup puts both back", string.Join(" ", h.Saved) == "brave edge folder regedit magnify pc explorer gone" && Settings.Current.DockGroups.Count == 0);
        int calls = h.Calls.Count; d.Click(It(d, "regedit"), false); d.Click(It(d, "regedit"), false); Check("second click while starting is ignored", h.Calls.Count == calls + 1);
        Check("tells where it rests", h.Zone.Width > 300 && h.Zone.Bottom > h.Zone.Top);
        d.Leave(); h.Cov = true; h.Raise(); await Task.Delay(500); Check("window in its place: slides away, stays on top", d.IsAway && d.Idle);
        d.PointerAt(20, d.ActualHeight - 1); await Task.Delay(400); Check("edge beside the dock leaves it away", d.IsAway);
        d.PointerAt(d.ActualWidth / 2, d.ActualHeight - 1); await Task.Delay(450); Check("bottom edge brings it back", !d.IsAway);
        d.Leave(); await Task.Delay(1000); Check("leaves again after the pointer", d.IsAway);
        d.PointerAt(d.ActualWidth / 2, d.ActualHeight - 1); d.Leave(); await Task.Delay(400); Check("brushing the edge does nothing", d.IsAway);
        int f0 = d.Frames; for (int n = 0; n < 5; n++) { h.Wins = h.Wins.Select(w => h.Win(w.AppId, (int)w.Handle, "title " + n)).ToList(); h.Raise(); await Task.Delay(30); } Check("title changes draw nothing: " + (d.Frames - f0), d.Frames == f0);
        h.Own = true; h.Raise(); await Task.Delay(400); Check("replacing the taskbar adds Start first", d.Items[0].Key == "start" && d.Items[0].Presence.Value == 1);
        d.PointerAt(20, d.ActualHeight - 1); await Task.Delay(450); Check("then the whole edge brings it back", !d.IsAway); await Task.Delay(700); Check("and it leaves again", d.IsAway);
        d.Click(d.Items[0], false); Check("Start opens Start", h.Calls.Last() == "start False");
        h.Own = false; h.Raise(); await Task.Delay(500); Check("Start leaves with it", It(d, "start") == null); h.Own = true; h.Raise(); await Task.Delay(500); Check("and returns", d.Items[0].Key == "start" && d.Items[0].Presence.Value == 1); h.Own = false; h.Raise(); await Task.Delay(400);
        h.Cov = false; h.Raise(); await Task.Delay(400); h.Big = .7; h.Plus = 0; d.Update(); await Task.Delay(400); Check("smaller size", Math.Abs(d.Bar.Height - 68 * .7) < .01);
        var fx = It(d, "folder"); var fw = fx.W; d.PointerAt(fx.X + 10, d.Bar.Bottom - 15); await Task.Delay(300); Check("no magnification", Math.Abs(fx.W - fw) < .01); d.Leave();
        h.Dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows)); d.Update(); await Task.Delay(500); Check("folder before the bin", d.Items[d.Items.Count - 2].Kind == DockKind.Folder && d.Items[d.Items.Count - 2].Presence.Value == 1); string asked = null; d.FolderRequested = (f, x, y) => asked = f; d.Click(d.Items[d.Items.Count - 2], false); Check("folder click", asked == h.Dirs[0]); d.MenuFor(d.Items[d.Items.Count - 2])[1].Run(); d.Update(); await Task.Delay(400); Check("folder removed", d.Items.All(q => q.Kind != DockKind.Folder));
        Check("unread number", DockHost.Unread(new[] { new WinInfo { Title = "(12) Chat", ExePath = "c:\\a\\Discord.exe" }, new WinInfo { Title = "(40) Video", ExePath = "c:\\a\\msedge.exe" }, new WinInfo { Title = "(x) no" } }) == 12);
        h.Bin = false; d.Update(); await Task.Delay(400); Check("bin can be left out", It(d, "bin") == null && !d.Items.Any(q => q.Kind == DockKind.Separator)); h.Bin = true; h.Big = 1; h.Plus = 24; d.Update(); await Task.Delay(500); Check("bin returns", d.Items.Last().Kind == DockKind.Bin && d.Items.Last().Presence.Value == 1);
        h.Cov = false; h.Raise(); await Task.Delay(500); Check("window gone: back", !d.IsAway);
        h.Full = true; h.Raise(); await Task.Delay(500); var hw = new WindowInteropHelper(d).Handle;
        Check("full screen: away and not topmost", d.IsAway && (Native.GetWindowLong(hw, Native.GWL_EXSTYLE) & 8) == 0 && d.Idle);
        h.Full = false; h.Raise(); await Task.Delay(500); Check("comes back topmost", !d.IsAway && (Native.GetWindowLong(hw, Native.GWL_EXSTYLE) & 8) != 0);
        for (int n = 0; n < 60; n++) { h.Apps["regedit#" + n] = new AppEntry { Id = "regedit#" + n, Name = "App " + n }; h.Wins.Add(h.Win("regedit#" + n, 100 + n)); }
        h.Raise(); await Task.Delay(1200); d.PointerAt(d.ActualWidth / 2, d.Bar.Bottom - 10); await Task.Delay(400);
        Check("70 apps fit on the monitor: " + d.Bar.Width.ToString("0") + " of " + d.ActualWidth.ToString("0"), d.Items.Count > 65 && d.Bar.X >= 0 && d.Bar.Right <= d.ActualWidth);
        d.Close();
    }
    static async Task Shot(string name, int x, int y, int w, int h)
    {
        var root = Path.GetDirectoryName(Path.GetDirectoryName(typeof(DockTest).Assembly.Location));
        var p = Process.Start(new ProcessStartInfo("powershell", $"-NoProfile -ExecutionPolicy Bypass -File \"{root}\\tests\\shot.ps1\" -X {x} -Y {y} -W {w} -H {h} -Out \"{root}\\bin\\{name}.png\"") { UseShellExecute = false, CreateNoWindow = true });
        while (!p.HasExited) await Task.Delay(30);
    }
    static async Task Bar(DockWindow d, string name)
    {
        double s; var m = Native.PrimaryMonitor(out s); var b = d.Bar; double top = 52;
        await Shot(name, (int)(m.Left + b.X * s), (int)(m.Bottom - (d.ActualHeight - b.Y + top) * s), (int)(b.Width * s), (int)((b.Height + top) * s));
    }
    static async Task Shots()
    {
        var h = new FakeHost(); h.Wins = new List<WinInfo> { h.Win("explorer", 1, "Sample one"), h.Win("explorer", 2, "Sample two"), h.Win("edge", 3), h.Win("noicon", 4) };
        var d = new DockWindow(h); d.Show(); await Task.Delay(1400);
        foreach (var t in new[] { "light", "dark" })
        {
            Theme.SetMode(t); await Task.Delay(100); await Bar(d, "dock-" + t + "-rest");
            var i = It(d, "folder"); d.PointerAt(i.X + i.W / 2, d.Bar.Bottom - 30); await Task.Delay(350); await Bar(d, "dock-" + t + "-mag");
            d.Leave(); await Task.Delay(300); var menu = d.ShowMenu(It(d, "explorer"), false); await Task.Delay(350); var r = menu.Bounds; await Shot("dock-" + t + "-menu", r.X, r.Y, r.Width, r.Height); menu.Dismiss(false);
        }
        // While moving fast: the blur and the drawn edge must not come apart.
        Theme.SetMode("light"); await Task.Delay(200); var b = d.Bar; var w = Stopwatch.StartNew(); EventHandler move = (o, e) => d.PointerAt(b.X + b.Width / 2 + Math.Sin(w.ElapsedMilliseconds / 70.0) * b.Width * .45, b.Bottom - 30);
        CompositionTarget.Rendering += move; for (int n = 0; n < 2; n++) await Bar(d, "dock-moving-" + n); CompositionTarget.Rendering -= move;
        d.Close();
    }
    static async Task Perf()
    {
        var h = new FakeHost(); h.Wins = new List<WinInfo> { h.Win("explorer", 1), h.Win("osk", 2) }; var d = new DockWindow(h); d.Show(); await Task.Delay(2500);
        var p = Process.GetCurrentProcess(); TimeSpan c = p.TotalProcessorTime; var w = Stopwatch.StartNew(); int f = d.Frames;
        await Task.Delay(4000); p.Refresh(); Console.WriteLine($"idle: {(p.TotalProcessorTime - c).TotalMilliseconds / w.ElapsedMilliseconds * 100:0.00}% of one core, {d.Frames - f} frames");
        var b = d.Bar; var ms = new List<double>(); int last = d.Frames; EventHandler move = (s, e) => { if (d.Frames != last) { last = d.Frames; ms.Add(d.LastFrameMs); } d.PointerAt(b.X + b.Width / 2 + Math.Sin(w.ElapsedMilliseconds / 400.0) * b.Width * .45, b.Bottom - 30); };
        d.PointerAt(b.X + b.Width / 2, b.Bottom - 30); await Task.Delay(300); p.Refresh(); c = p.TotalProcessorTime; w.Restart(); CompositionTarget.Rendering += move; await Task.Delay(4000); CompositionTarget.Rendering -= move; p.Refresh();
        ms.Sort(); Console.WriteLine($"sweeping: {(p.TotalProcessorTime - c).TotalMilliseconds / w.ElapsedMilliseconds * 100:0.0}% of one core, {ms.Count / (w.ElapsedMilliseconds / 1000.0):0} frames/s, layout {ms.Average():0.000} ms average, {ms[(int)(ms.Count * .99)]:0.000} ms p99, render tier {RenderCapability.Tier >> 16}");
        d.Leave(); await Task.Delay(400); Check("idle again", d.Idle); d.Close();
    }
    /// Real catalogue and windows, looking only: no clicks and no saving.
    class ReadOnlyHost : DockHost { public override bool Covered => false; public override IReadOnlyList<string> LoadPins() => TaskbarPins().ToList(); public override void SavePins(List<string> i) { } public override void Launch(string i) { } public override void Activate(IntPtr h) { } public override void Minimize(IntPtr h) { } public override void Close(IntPtr h) { } public override void OpenBin() { } }
    static async Task Real()
    {
        WindowTracker.Start(Application.Current.Dispatcher); var w = Stopwatch.StartNew(); var load = AppCatalog.LoadAsync(); var d = new DockWindow(new ReadOnlyHost()); d.Show(); await load; Console.WriteLine($"catalogue {AppCatalog.All.Count} apps in {w.ElapsedMilliseconds} ms, pins {AppCatalog.TaskbarPins().Count}, windows {WindowTracker.Windows.Count}");
        await Task.Delay(2500); Check("real apps shown: " + d.Items.Count, d.Items.Count > 3); Check("every window has a place", d.Items.Sum(i => i.Windows.Count) == WindowTracker.Windows.Count); Check("all icons ready", d.Items.All(i => i.Ready));
        await Bar(d, "dock-real-rest"); var x = d.Items[d.Items.Count / 2]; d.PointerAt(x.X + x.W / 2, d.Bar.Bottom - 30); await Task.Delay(400); await Bar(d, "dock-real-mag"); d.Close(); WindowTracker.Stop();
    }
}
