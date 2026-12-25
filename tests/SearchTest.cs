using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlassDesktop;

/// Unit checks, then the window with sample data in light and dark. Never opens anything, never takes the keyboard.
static class SearchTest
{
    static int _failed, _passed;
    static void Check(bool ok, string what) { if (ok) _passed++; else { _failed++; Console.WriteLine("FAIL " + what); } }
    static double S(string q, string n) => Matcher.Score(new MatchText(q), new MatchText(n));
    static void Calc(string t, string want) { var ok = Calculator.TryEvaluate(t, out var r); Check(want == null ? !ok : ok && r == want, "calc " + t + " gave " + (r ?? "nothing")); }
    static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }

    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Start(app.Dispatcher, "light"); Steam.Folder = null;
        var kill = new System.Threading.Timer(_ => Environment.Exit(3), null, 80000, -1);
        var temp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "search-usage.test.json"); File.Delete(temp);

        Scoring(); Calculations(); Hotkeys(); Learning(temp); Index(); Ui_(temp, args.Contains("-shots"));
        File.Delete(temp);
        Console.WriteLine("passed " + _passed + ", failed " + _failed);
        return _failed == 0 ? 0 : 1;
    }

    static void Scoring()
    {
        Check(S("vsc", "Visual Studio Code") >= Matcher.Strong, "initials");
        Check(S("visual", "Visual Studio Code") > S("code", "Visual Studio Code"), "prefix over word start");
        Check(S("code", "Visual Studio Code") > S("vsc", "Visual Studio Code"), "word start over initials");
        Check(S("vsc", "Visual Studio Code") > S("dio", "Visual Studio Code") && S("dio", "Visual Studio Code") > 0, "initials over substring");
        Check(S("spotfy", "Spotify") > 0 && S("sptoify", "Spotify") > 0 && S("discrod", "Discord") > 0, "typos");
        Check(S("spot", "Discord") == 0 && S("zzzz", "Spotify") == 0 && S("", "Spotify") == 0 && S("%", "Spotify") == 0, "no match");
        Check(S("spotfy", "Spotify") < S("pot", "Spotify"), "typo under substring");
        Check(S("shell", "PowerShell") >= Matcher.Strong && S("cafe", "Café Notes") >= 890 && S("7zip", "7-Zip File Manager") >= Matcher.Strong, "camel case, accents, punctuation");
        Check(S("code visual", "Visual Studio Code") >= Matcher.Strong, "words in any order");
        Check(Matcher.Distance("ab", "ba") == 1 && Matcher.Distance("kitten", "sitting") == 3, "distance");
        Check(500 + 150 < Matcher.Strong, "habit never beats a strong match");
        double Page(string q, string uri) => SettingsPage.All.Single(p => p.Uri == "ms-settings:" + uri).Score(new MatchText(q));
        Check(Page("wallpaper", "personalization-background") >= Matcher.Strong && Page("airplane", "network-airplanemode") >= Matcher.Strong && Page("f", "network-airplanemode") >= Matcher.Strong, "settings keywords");
        Check(SettingsPage.All.Select(p => p.Uri).Distinct().Count() == SettingsPage.All.Length, "settings unique");
        var sql = FileIndex.Sql("a'b\"c% _[x] OR 1", new[] { @"C:\Users\O'Neil\Music" });
        Check(sql.Contains("SCOPE='file:C:/Users/O''Neil/Music'") && sql.Contains("CONTAINS(System.FileName, '\"a*\" AND \"b*\" AND \"c*\" AND \"x*\" AND \"OR*\" AND \"1*\"')"), "index escaping");
        Check(FileIndex.Sql("low_tide", new[] { "C:\\x" }).Contains("(CONTAINS(System.FileName, '\"low*\" AND \"tide*\"') OR CONTAINS(System.FileName, '\"low_tide*\"'))"), "underscores");
        Check(FileIndex.Sql("%_'\"[", new[] { "C:\\x" }) == null && FileIndex.Sql("a", new string[0]) == null, "nothing to look for");
        Check(FileIndex.Where(@"C:\U\Music\Projects\low tide\a.flp", new[] { new KeyValuePair<string, string>(@"C:\U\Music", "Music") }) == "Music, Projects", "place text");
    }
    static void Calculations()
    {
        System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        foreach (var c in new[] { "2+3*4=14", "(2+3)*4=20", "2^3^2=512", "-2^2=-4", "2^-1=0.5", "0.1+0.2=0.3", "1,5+1=2,5", "1,234.5*2=2469.0", "1.234,5*2=2469,0", "17%5=2", "80+10%=88", "80-10%=72", "20%=0.2", "50*10%=5", "7/2.0=3.5", " = 1 + 1 =2", "-(3-5)*1.0=2", "2(3)=", "1/0=", "2+=", "(2+3=", "hello=", "2026=", "=", "1..2+1=", "--1.0*1=1" })
        {
            var i = c.LastIndexOf('='); var want = c.Substring(i + 1); if (want == "2469.0") want = "2469"; if (want == "2469,0") want = "2469";
            Calc(c.Substring(0, i), want.Length == 0 ? null : want.Replace('.', c.Substring(0, i).Contains(".") ? '.' : System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator[0]));
        }
        Calc(new string('(', 150) + "1+1", null); Calc("1" + string.Concat(Enumerable.Repeat("^1", 90)), null); Calc(new string('-', 190) + "1*2", null);
    }
    static void Hotkeys()
    {
        bool P(string s, uint m, uint k) => Hotkey.TryParse(s, out var a, out var b) && a == m && b == k;
        Check(P("Alt+Space", 1, 0x20) && P("Ctrl+Alt+Space", 3, 0x20) && P(" ctrl + shift + f11 ", 6, 0x7A) && P("Win+K", 8, 'K') && P("Alt+1", 1, '1'), "hotkeys");
        foreach (var bad in new[] { null, "", "Space", "Alt", "Alt+", "+", "Alt+Alt+A", "Alt+A+B", "Alt+F25", "Alt+Nope", "Ctrl++" }) Check(!Hotkey.TryParse(bad, out _, out _), "bad hotkey " + bad);
        const string rare = "Ctrl+Alt+Shift+F11";
        using (var a = Hotkey.TryRegister(rare, () => { })) { Check(a != null, "register"); using (var b = Hotkey.TryRegister(rare, () => { })) Check(b == null, "taken gives null"); }
        using (var c = Hotkey.TryRegister(rare, () => { })) Check(c != null, "released");
    }
    static void Learning(string file)
    {
        var u = new SearchUsage(file); u.Record("one").Wait(); u.Record("one").Wait(); u.Record("two").Wait();
        Check(u.Bonus("one") > u.Bonus("two") && u.Bonus("two") > 0 && u.Bonus("three") == 0 && u.Bonus("one") < 150, "habit order");
        Check(Math.Abs(u.Count("one", DateTime.UtcNow.AddDays(30)) - 1) < .02, "habit halves in 30 days");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-60));
        Check(Math.Abs(new SearchUsage(file).Count("one") - .5) < .02, "habit fades across restarts");
    }
    static void Index()
    {
        foreach (var q in new[] { "re", "read", "note img", "f", "x' OR 1=1 --", "100% _[", "a_b" })
        {
            var t = Stopwatch.StartNew();
            try { var r = FileIndex.Find(q); Console.WriteLine("index: " + r.Count + " results, " + t.ElapsedMilliseconds + " ms"); Check(r.All(h => h.Score >= 400), "index results match"); }
            catch (Exception x) { Check(false, "index " + x.GetType().Name); }
        }
        var got = new List<int>();
        using (var f = new FileIndex((ticket, r) => { lock (got) got.Add(ticket); }))
        {
            for (var i = 1; i <= 5; i++) { f.Request(i, "read".Substring(0, Math.Min(4, i))); System.Threading.Thread.Sleep(20); }
            System.Threading.Thread.Sleep(1200); lock (got) Check(got.SequenceEqual(new[] { 5 }), "only the newest request answers");
            f.Request(6, "read"); f.Cancel(); System.Threading.Thread.Sleep(400); lock (got) Check(got.Count == 1, "cancelled request is silent");
        }
    }

    static void Folders(SearchWindow w)
    {
        Check(FolderBrowser.PathOf("c:") == "c:\\" && FolderBrowser.PathOf("\"C:/Users/a\"") == @"C:\Users\a" && FolderBrowser.PathOf("12:30") == null && FolderBrowser.PathOf("note") == null && FolderBrowser.PathOf("%windir%\\x").EndsWith(@":\Windows\x", StringComparison.OrdinalIgnoreCase), "what a path is");
        Check(FolderBrowser.Find(@"C:\nope\nope\").Count == 0 && FolderBrowser.Find(@"C:\a|b<\").Count == 0, "missing folder");
        var root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "folders-" + Process.GetCurrentProcess().Id); foreach (var d in new[] { "Album 10", "Album 2", @"Album 2\deep zqx" }) Directory.CreateDirectory(Path.Combine(root, d));
        for (var i = 1; i <= 12; i++) File.WriteAllText(Path.Combine(root, "take " + i + ".txt"), "");
        File.WriteAllText(Path.Combine(root, @"Album 2\deep zqx\my takeaway.txt"), "");
        void Wait(Func<bool> until, int ms) { var t = Stopwatch.StartNew(); while (!until() && t.ElapsedMilliseconds < ms) Pump(10); }
        FastFiles.Update(true, true); w.Query = root + "\\"; Wait(() => w.Hits.Count == 15, 1500);
        Check(w.Hits.Count == 15 && w.Hits[0].Target.TrimEnd('\\') == root && w.Hits[1].Name == "Album 2" && w.Hits[2].Name == "Album 10" && w.Hits[3].Name == "take 1.txt" && w.Hits[4].Name == "take 2.txt", "folder list: " + w.Hits.Count);
        w.Step(-1); Check(w.Selected == 14, "scrolls to the end"); w.Step(1); w.Scroll(2); Check(w.Selected == 2, "wheel"); w.Scroll(-9); w.Step(-1); w.Step(-1); w.Step(1); w.Step(1); Check(w.Selected == 2 || w.Selected == 0, "stays inside");
        w.Query = root + "\\alb"; Wait(() => w.Hits.Count == 2, 1500); Check(w.Hits.Count == 2 && w.Hits[0].Name == "Album 2", "filter"); w.StepInto(); Check(w.Query == root + @"\Album 2\", "tab looks inside"); Wait(() => w.Hits.Count == 2 && w.Hits[1].Name == "deep zqx", 1500); Check(w.Hits.Count == 2 && w.Hits[1].Name == "deep zqx", "inside");
        if (!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "GlassFiles.exe"))) Console.WriteLine("no file finder here, skipped");
        else
        {
            var t = Stopwatch.StartNew(); Wait(() => FastFiles.Ready, 40000); Check(FastFiles.Ready, "finder ready"); Console.WriteLine("finder ready after " + t.ElapsedMilliseconds + " ms"); Pump(500);
            w.Query = root + "\\takeaway"; Wait(() => w.Hits.Count == 1, 1500); Check(w.Hits.Count == 1 && w.Hits[0].Info == @"Album 2\deep zqx", "deeper inside");
            var s = w.SampleFiles; w.SampleFiles = null; t.Restart(); w.Query = "my takeaway"; Wait(() => w.Hits.Any(h => h.Name == "my takeaway.txt"), 1500); Check(w.Hits.Any(h => h.Name == "my takeaway.txt"), "found anywhere"); Console.WriteLine("answer in the window after " + t.ElapsedMilliseconds + " ms"); w.SampleFiles = s;
            FastFiles.Stop(); Check(!FastFiles.Ready && FastFiles.Find("a", null, 5) == null, "stopped");
        }
        w.Query = ""; Directory.Delete(root, true);
    }
    static AppEntry A(string n) => new AppEntry { Id = n, Name = n };
    static FileHit F(string n, string q) { var t = new MatchText(n); return new FileHit { Name = n, Path = @"C:\sample\" + n, Where = "Music, Projects", Text = t, Score = Matcher.Score(new MatchText(q), t) }; }
    static ImageSource Icon(SearchHit h, int px)
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var file = h.Kind == HitKind.File ? win + @"\notepad.exe" : h.Kind == HitKind.Setting ? win + @"\ImmersiveControlPanel\SystemSettings.exe" : win + @"\explorer.exe";
        using (var i = System.Drawing.Icon.ExtractAssociatedIcon(file)) { var b = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b; }
    }
    static void Ui_(string usage, bool shots)
    {
        File.Delete(usage);
        var made = Stopwatch.StartNew();
        var w = new SearchWindow(usage) { SampleApps = new[] { "File Explorer", "Spotify", "FL Studio 2026", "Discord", "Brave", "Calculator", "Terminal", "Steam" }.Select(A).ToList(), SampleIcon = Icon };
        w.SampleFiles = q => FileIndex.Order(new[] { "low tide v4.flp", "low tide v3.flp", "low tide v4 bounce.mp3", "cover crop.png", "mix notes.txt" }.Select(n => F(n, q)).Where(f => f.Score >= 400));
        w.IndexApps(); w.Usage.Record("FL Studio 2026").Wait();
        Console.WriteLine("window created in " + made.ElapsedMilliseconds + " ms"); Pump(500);
        Check(!w.IsVisible && !w.IsOpen, "hidden after warming up");
        for (var i = 0; i < 3; i++)
        {
            var t = Stopwatch.StartNew(); var first = -1L; EventHandler r = (s, e) => { if (first < 0) first = t.ElapsedMilliseconds; };
            w.Open(false); var call = t.ElapsedMilliseconds; CompositionTarget.Rendering += r; Pump(300); CompositionTarget.Rendering -= r;
            Console.WriteLine("open: call " + call + " ms, first frame " + first + " ms"); Check(w.IsOpen && w.IsVisible, "open");
            w.Dismiss(); Pump(400); Check(!w.IsOpen && !w.IsVisible, "dismissed");
        }
        w.Open(false); w.Dismiss(); w.Open(false); Pump(400); Check(w.IsVisible && w.IsOpen, "reopened while closing");

        var type = Stopwatch.StartNew(); w.Query = "f"; Console.WriteLine("keystroke handled in " + type.ElapsedMilliseconds + " ms");
        Check(string.Join("|", w.Hits.Select(h => h.Name)) == "FL Studio 2026|File Explorer|Flight mode|low tide v4.flp|low tide v3.flp|Spotify", "design order: " + string.Join("|", w.Hits.Select(h => h.Name)));
        w.Step(-1); Check(w.Selected == 5, "up wraps"); w.Step(1); Check(w.Selected == 0, "down wraps");
        w.Step(1); w.Step(1); w.Step(1); w.Step(1); w.Step(1); var held = w.Hits[5];
        w.FilesFound(w.Ticket, new[] { "f one.txt", "f two.txt", "f three.txt" }.Select(n => F(n, "f")).ToList());
        Check(w.Selected == 5 && ReferenceEquals(w.Hits[5], held) && w.Hits.Count == 9, "late files do not move the selection");
        w.FilesFound(w.Ticket - 1, new List<FileHit>()); Check(w.Hits.Count == 9, "old answers ignored");
        w.Query = "12*(3+4)"; Check(w.Hits[0].Kind == HitKind.Answer && w.Hits[0].Name == "84", "calculator row");
        w.Query = ""; Check(w.Hits.Count == 0, "empty query, no rows");

        var sample = w.SampleFiles; w.SampleFiles = null; foreach (var q in new[] { "readme", "read" })
        {
            w.Query = q; var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 1500 && !w.Hits.Any(h => h.Kind == HitKind.File)) Pump(10);
            Console.WriteLine("real index in the window: " + w.Hits.Count(h => h.Kind == HitKind.File) + " file rows after " + t.ElapsedMilliseconds + " ms, direct " + FileIndex.Find(q).Count);
        }
        AppCatalog.LoadAsync().Wait(1); var load = Stopwatch.StartNew(); while (AppCatalog.All.Count == 0 && load.ElapsedMilliseconds < 4000) Pump(50);
        var sampleApps = w.SampleApps; w.SampleApps = null; w.IndexApps(); var key = Stopwatch.StartNew(); foreach (var q in new[] { "s", "se", "set", "sett", "settz" }) w.Query = q;
        Console.WriteLine("real catalog: " + AppCatalog.All.Count + " apps, " + (key.Elapsed.TotalMilliseconds / 5).ToString("0.0") + " ms per keystroke"); w.SampleApps = sampleApps; w.IndexApps();
        w.SampleFiles = sample; w.Query = "";
        Folders(w);

        double s_; var m = Native.PrimaryMonitor(out s_);
        void Shot(string name)
        {
            Pump(500); if (!shots) return;
            Native.GetWindowRect(new WindowInteropHelper(w).Handle, out var r);
            var p = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -ExecutionPolicy Bypass -File tests\\shot.ps1 -X " + r.Left + " -Y " + r.Top + " -W " + r.Width + " -H " + (int)(w.ShownHeight * s_) + " -Out bin\\SearchTest-" + name + ".png") { UseShellExecute = false, CreateNoWindow = true });
            while (!p.HasExited) Pump(50);
        }
        foreach (var mode in new[] { "light", "dark" })
        {
            Theme.SetMode(mode); w.Query = "f"; Shot(mode);
            if (mode == "light") { w.Query = ""; Shot("empty"); w.Query = "zzzz"; Shot("none"); w.Query = "12*(3+4)"; Shot("calc"); }
        }
        w.Dismiss(); Pump(300); w.Close();
    }
}
