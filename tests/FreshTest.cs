// The features of round eight. Test windows are cloaked, panels are drawn into pictures and never shown. Run a copy in an empty folder.
using Border = GlassDesktop.Border; using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Runtime.InteropServices; using System.Threading; using System.Windows; using System.Windows.Controls; using System.Windows.Documents; using System.Windows.Media; using System.Windows.Media.Imaging; using System.Windows.Threading; using GlassDesktop;
static partial class FreshTest
{
    static int _failed; static string Dir = AppDomain.CurrentDomain.BaseDirectory;
    static void Check(string what, bool ok) { if (!ok) _failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static void Until(Func<bool> ok, int ms) { var t = System.Diagnostics.Stopwatch.StartNew(); while (!ok() && t.ElapsedMilliseconds < ms) Wait(20); }
    static IntPtr Hidden(int x, int y, int w, int h, int min = 0)
    {
        var win = new Window { ShowActivated = false, ShowInTaskbar = false, Title = "x", Left = 0, Top = 0, Width = 400, Height = 300, MinWidth = min }; var i = new System.Windows.Interop.WindowInteropHelper(win); i.EnsureHandle(); int on = 1; Native.DwmSetWindowAttribute(i.Handle, 13, ref on, 4); win.Show();
        Native.SetWindowPos(i.Handle, IntPtr.Zero, x, y, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); return i.Handle;
    }
    static void Picture(FrameworkElement e, string name, double pad = 24)
    {
        var host = new Border { Child = e, Padding = new Thickness(pad), Background = Theme.B(Theme.Current.Solid) }; TextElement.SetForeground(host, Theme.Current.InkB); TextElement.SetFontFamily(host, new FontFamily("Segoe UI Variable Text, Segoe UI")); TextElement.SetFontSize(host, Ui.Pt(14));
        host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout(); Wait(30); host.UpdateLayout();
        var b = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth * 1.25), (int)Math.Ceiling(host.ActualHeight * 1.25), 120, 120, PixelFormats.Pbgra32); b.Render(host); var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(Path.Combine(Dir, name + ".png"))) p.Save(f); host.Child = null;
    }
    [STAThread] static int Main(string[] a)
    { ClickAway.DeafForTest = true;
        if (a.Length > 1 && a[0] == "child") { Child(int.Parse(a[1]), int.Parse(a[2])); return 0; }
        if (File.Exists(Path.Combine(Dir, "settings.json"))) { Console.WriteLine("refused: run a copy in an empty folder"); return 2; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; new Thread(() => { Thread.Sleep(75000); Console.WriteLine("timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher)); ToolWindow.Quiet = true; Theme.Start(app.Dispatcher, a.Length > 1 ? a[1] : "dark");
        foreach (var m in typeof(FreshTest).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Where(m => m.Name.StartsWith("T_") && (a.Length == 0 || a[0] == "all" || m.Name == "T_" + a[0])))
            try { m.Invoke(null, null); } catch (Exception x) { _failed++; Console.WriteLine("FAIL " + m.Name + " " + (x.InnerException ?? x).ToString().Replace("\r\n", " ")); }
        Console.WriteLine(_failed + " failed"); return _failed;
    }

    static void T_Workspaces()
    {
        var S = Settings.Current; var sc = WindowZones.Screens(); var list = new List<WinInfo>(); Workspaces.Open_ = () => list; Workspaces.Front = h => { };
        IntPtr one = Hidden(sc[0].Work.Left + 100, sc[0].Work.Top + 50, 700, 500), two = Hidden(sc[sc.Count - 1].Work.Left + 60, sc[sc.Count - 1].Work.Top + 90, 800, 600);
        list.Add(new WinInfo { Handle = one, AppId = "Edge", AppName = "Edge", Title = "J7 tracker feed" }); list.Add(new WinInfo { Handle = two, AppId = "Edge", AppName = "Edge", Title = "Weather in town" });
        var w = Workspaces.SaveOpen(); Check("saved with a name", w != null && w.Name == "Workspace 1" && w.Windows.Count == 2 && S.Workspaces.Count == 1); Check("no title is kept", !new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(w).ToLower().Contains("tracker"));
        Native.RECT a = Win.Frame(one), b = Win.Frame(two); Native.SetWindowPos(one, IntPtr.Zero, sc[0].Work.Left + 900, 300, 500, 400, 0x14); Native.SetWindowPos(two, IntPtr.Zero, sc[0].Work.Left + 300, 200, 500, 400, 0x14); list.Reverse();
        Workspaces.Open(w); Until(() => !Workspaces.Busy, 4000); bool Same(Native.RECT x, Native.RECT y) => Math.Abs(x.Left - y.Left) < 3 && Math.Abs(x.Top - y.Top) < 3 && Math.Abs(x.Right - y.Right) < 3 && Math.Abs(x.Bottom - y.Bottom) < 3;
        Check("two windows of one app go back to their own places", Same(Win.Frame(one), a) && Same(Win.Frame(two), b)); Check("finished", !Workspaces.Busy);
        list.RemoveAll(x => x.Handle == two); var started = 0; Workspaces.Start = x => { started++; var h = Hidden(sc[0].Work.Left + 10, 200, 300, 300); list.Add(new WinInfo { Handle = h, AppId = "Edge", AppName = "Edge", Title = "New tab" }); two = h; };
        Workspaces.Open(w); Until(() => !Workspaces.Busy, 5000); Check("a missing one is started and placed", started == 1 && Same(Win.Frame(two), b));
        Check("web addresses", WorkspaceMath.Web("j7tracker.io") == "https://j7tracker.io/" && WorkspaceMath.Web("file:///c:/x.exe") == null && WorkspaceMath.Web("javascript:alert(1)") == null && WorkspaceMath.Web("notepad") == null);
        var m = WorkspaceMath.Match(new[] { new WorkspaceWindow { App = "e", Page = "https://a.b", Marks = WorkspaceMath.Marks("alpha beta") } }, new[] { new KeyValuePair<string, List<int>>("E", WorkspaceMath.Marks("gamma delta")) }); Check("a page of its own is not taken from another", m[0] == -1);
    }
}
static partial class FreshTest
{
    static void SettingsPic(string page, string name)
    {
        var w = new SettingsWindow { ShowActivated = false }; typeof(SettingsWindow).GetMethod("Sync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(w, null);
        var i = w.NavForTest.Items.Cast<ListBoxItem>().ToList().FindIndex(x => System.Windows.Automation.AutomationProperties.GetName(x) == page); w.PageForTest = i; var c = (FrameworkElement)w.Content; w.Content = null; var h = new Border { Child = c, Resources = w.Resources, Width = 836, Height = 676 }; Picture(h, name, 0);
    }
    static void T_SpacePage()
    {
        var edge = new WorkspaceWindow { App = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", Name = "Microsoft Edge", Page = "https://j7tracker.io/", L = 0, R = .25, B = 1 };
        Settings.Current.Workspaces = new List<Workspace> { new Workspace { Name = "Trading", Windows = { edge, new WorkspaceWindow { App = "d", Name = "Discord", Screen = 1, L = 0, R = 1, B = 1 }, new WorkspaceWindow { App = "s", Name = "Spotify", L = .25, R = 1, B = 1 } } } }; SettingsPic("Workspaces", "spaces");
    }
}
static partial class FreshTest
{
    static void T_Keys()
    {
        var log = ""; var held = new HashSet<int>(); KeyTaps.Held = v => held.Contains(v); var files = true; KeyTaps.OnFiles = () => files; KeyTaps.Unmenu = () => log += "u"; var d = Dispatcher.CurrentDispatcher; bool K(int v, bool up = false, bool alt = false) { var r = KeyTaps.Take(v, up, alt, d); Wait(1); return r; }
        Check("off: nothing is taken", !K(0x20) && !K(9, false, true)); KeyTaps.Look = () => log += "L"; KeyTaps.LookClose = () => log += "C"; KeyTaps.SwitchStep = n => log += n > 0 ? ">" : "<"; KeyTaps.SwitchEnd = ok => log += ok ? "!" : "x"; KeyTaps.SwitchMove = (x, y) => log += "m";
        Check("space on a file", K(0x20) && K(0x20) && K(0x20, true) && log == "L"); files = false; Check("space elsewhere", !K(0x20) && !K(0x20, true)); files = true; K(0x41); Check("space inside a typed name", !K(0x20) && log == "L"); log = "";
        KeyTaps.LookOpen = true; Check("escape closes", K(0x1B) && K(0x1B, true) && log == "C"); KeyTaps.LookOpen = false; Check("escape otherwise", !K(0x1B) && !K(0x1B, true)); log = "";
        Check("alt tab", K(9, false, true) && K(9, true, true) && K(9, false, true) && K(9, true, true) && !K(0xA4, true) && log == "u>>!"); log = ""; Check("tab alone", !K(9) && !K(9, true)); held.Add(0x11); Check("ctrl alt tab is left alone", !K(9, false, true)); held.Clear();
        held.Add(0x10); Check("shift, arrows, escape", K(9, false, true) && K(0x27, false, true) && K(0x1B, false, true) && K(0x1B, true, true) && !K(0xA4, true) && log == "u<mx"); KeyTaps.Look = null; KeyTaps.SwitchStep = null; KeyTaps.Forget();
        held.Clear(); log = ""; KeyTaps.Desk = () => log += "D"; Check("d alone", !K(0x44) && !K(0x44, true)); held.Add(0x5B); Check("win d once while held", K(0x44) && K(0x44) && K(0x44, true) && log == "uD"); held.Add(0x11); Check("ctrl win d is left alone", !K(0x44) && !K(0x44, true)); held.Clear(); KeyTaps.Desk = null;
    }
    static void T_Look()
    {
        var dir = Path.Combine(Dir, "files"); Directory.CreateDirectory(dir); string P(string n) => Path.Combine(dir, n); File.WriteAllText(P("notes.md"), "# Release notes\n\nWorkspaces open a set of apps.\n\tIndented line with ü and €\n" + string.Join("\n", Enumerable.Range(1, 30).Select(i => "Line " + i)));
        var v = new DrawingVisual(); using (var c = v.RenderOpen()) { c.DrawRectangle(new SolidColorBrush(Color.FromRgb(70, 110, 120)), null, new Rect(0, 0, 900, 500)); c.DrawEllipse(Brushes.Beige, null, new Point(650, 180), 80, 80); } var bmp = new RenderTargetBitmap(900, 500, 96, 96, PixelFormats.Pbgra32); bmp.Render(v); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp)); using (var f = File.Create(P("hill.png"))) enc.Save(f);
        File.WriteAllBytes(P("data.xyz"), new byte[] { 1, 0, 2, 0, 0, 9 }); File.WriteAllBytes(P("latin.txt"), new byte[] { 0x47, 0x72, 0xFC, 0xDF, 0x65 }); File.WriteAllText(P("broken.jpg"), "no picture");
        Check("text", LookFile.Read(P("notes.md"), 2000).Kind == LookKind.Text); var i2 = LookFile.Read(P("hill.png"), 2000); Check("picture", i2.Kind == LookKind.Picture && i2.W == 900 && i2.Info.StartsWith("900")); Check("small decode", LookFile.Read(P("hill.png"), 300).Picture.PixelWidth == 300);
        Check("binary", LookFile.Read(P("data.xyz"), 9).Kind == LookKind.Card); Check("old encoding", LookFile.Read(P("latin.txt"), 9).Text == "Grüße"); Check("broken picture", LookFile.Read(P("broken.jpg"), 9).Kind == LookKind.Card); Check("folder", LookFile.Read(dir, 9).Info == "5 items"); Check("gone", LookFile.Read(P("no"), 9).Info != null);
        var q = new QuickLook(); foreach (var n in new[] { "notes.md", "hill.png", "data.xyz" }) { q.Look(P(n)); Until(() => q.Now != null && q.Now.Name == n, 3000); Wait(400); q.LayForTest(); var s = (FrameworkElement)q.Content; q.Content = null; s.Opacity = 1; Picture(s, "look-" + n.Substring(0, 4)); }
        q.Close();
        using (var sel = new ExplorerSelection()) { var t = sel.Now(FindWindow("Progman", null)); Until(() => t.IsCompleted, 4000); Check("desktop answers (" + (t.IsCompleted ? t.Result == null ? "nothing chosen" : "a file" : "late") + ")", t.IsCompleted && !t.IsFaulted); }
    }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
}
static partial class FreshTest
{
    static void T_Switch()
    {
        var r = new[] { new Native.RECT { Right = 2560, Bottom = 1400 }, new Native.RECT { Right = 640, Bottom = 1400 }, new Native.RECT { Right = 1900, Bottom = 1000 }, new Native.RECT { Right = 800, Bottom = 600 }, new Native.RECT { Right = 1900, Bottom = 1000 }, new Native.RECT { Right = 900, Bottom = 500 } };
        int w, h; foreach (var n in new[] { 1, 6, 30 }) { var many = Enumerable.Range(0, n).Select(i => r[i % 6]).ToList(); var c = AppSwitcher.Arrange_(many, 2200, 1200, 1.25, out w, out h); Check(n + " windows fit", w <= 2200 && h <= 1200 && c.Length == n && c.All(x => x.Thumb.Left >= x.Box.Left && x.Thumb.Bottom <= x.Box.Bottom && x.Box.Right <= w)); }
        var list = new List<WinInfo>(); var titles = new[] { "Project plan, Notepad", "Music", "J7 tracker and a rather long title that has to be cut", "Downloads", "Inbox" }; for (var i = 0; i < 5; i++) list.Add(new WinInfo { Handle = Hidden(100 + 40 * i, 100, 700 + 120 * i, 500), AppId = @"C:\Windows\notepad.exe", AppName = "Notepad", Title = titles[i] });
        IntPtr gone = IntPtr.Zero; var s = new AppSwitcher { Source = () => list, Go = x => gone = x, ShowForTest = false }; s.Step(1); s.End(true); Check("quick tap", gone == list[0].Handle && !s.IsOpen);
        gone = IntPtr.Zero; s.Step(1); s.Step(1); s.Step(1); Wait(400); s.Step(-1); Check("chosen", s.At == 1); { double z; var pm = Native.PrimaryMonitor(out z); var pl = (Native.RECT)typeof(AppSwitcher).GetField("_place", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(s); Check("on the main screen", pl.Width > 100 && pl.Left >= pm.Left && pl.Right <= pm.Right && pl.Top >= pm.Top && pl.Bottom <= pm.Bottom); } s.Step(-1); s.Step(-1); Check("goes round", s.At == 4); s.Step(1); s.Step(1); s.Move_(1, 0); Check("arrow", s.At == 2); Wait(300);
        var e = s.SurfaceForTest; ((Canvas)s.Content).Children.Clear(); Picture(e, "switch"); s.End(false); Check("escape goes nowhere", gone == IntPtr.Zero); s.Close();
    }
}
static partial class FreshTest
{
    static void T_Notices()
    {
        var l = new List<Notice> { new Notice { Id = 1, App = "Discord", AppId = @"C:\Windows\notepad.exe", Title = "Maya", Body = "Are you coming tonight? We start at eight and somebody still has to bring the drinks, so let me know", When = DateTimeOffset.Now.AddMinutes(-4) }, new Notice { Id = 2, App = "Windows Security", AppId = @"C:\Windows\notepad.exe", Title = "Scan finished", Body = "No threats were found", When = DateTimeOffset.Now.AddHours(-30) } };
        var removed = new List<uint>(); var quiet = false; NoticeService.Read = () => System.Threading.Tasks.Task.FromResult(l.ToList()); NoticeService.Remove = i => { lock (removed) removed.Add(i); l.RemoveAll(n => n.Id == i); }; NoticeService.GetQuiet = () => quiet; NoticeService.SetQuiet = v => { quiet = v; return true; };
        var p = new CalendarPanel(); typeof(CalendarPanel).GetMethod("Redo", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var c = (FrameworkElement)typeof(CalendarPanel).GetMethod("Build", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(p, new object[] { Theme.Current }); typeof(CalendarPanel).GetField("_dirty", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        typeof(CalendarPanel).GetField("_today", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(p, DateTime.Today); typeof(CalendarPanel).GetMethod("GoTo", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(p, new object[] { DateTime.Today, false }); var n2 = p.NoticesForTest; n2.Start(); Until(() => n2.Now.Count == 2, 2000); Wait(300);
        Check("two shown", n2.Rows.Children.Count == 2); var s = Ui.Surface(14, c); s.Width = 360; Picture(s, "notices"); s.Child = null;
        var sw = n2.Children.OfType<Button>().First(); sw.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Check("do not disturb", quiet); var clear = ((DockPanel)n2.Children[0]).Children.OfType<Button>().First(); clear.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Until(() => removed.Count == 2, 1000); Check("clear all", removed.Count == 2 && n2.Rows.Children.Count == 0); n2.Stop(); p.Close();
    }
    static void T_Notes()
    {
        var f = Path.Combine(Dir, "n.json"); var w = new NotesWindow(new NotesStore(f)); w.New(); w.Box.Text = "Shopping\nmilk, bread"; w.New(); w.Box.Text = "Ideas for the site\nBigger type on the start page, and less of it.\n\nAsk Tom about the logo."; w.Flush();
        var r = new NotesStore(f); Check("saved, newest first", r.All.Count == 2 && r.All[0].Name == "Ideas for the site"); w.Delete(); Check("deleted", new NotesStore(f).All.Count == 1); w.Undo(); Check("undone", new NotesStore(f).All.Count == 2);
        w.LayForTest(); var e = (FrameworkElement)w.Content; w.Content = null; e.Opacity = 1; Picture(e, "notes"); File.WriteAllText(f, "{broken"); Check("falls back to the copy", new NotesStore(f).All.Count > 0); File.WriteAllText(f + ".bak", "x"); var b = new NotesStore(f); Check("unreadable is kept aside", b.All.Count == 0 && Directory.GetFiles(Dir, "n.json.unreadable*").Length == 1); w.Close();
    }
}
static partial class FreshTest
{
    // Records only a window of the test itself, behind everything and with two pixels on the screen: Windows does not draw one that is entirely outside.
    static void T_Record()
    {
        // A layered window is handed to Windows as a whole, also the part outside the screen.
        double sc0; var pm = Native.PrimaryMonitor(out sc0); var bar = new Border { Width = 200, Background = Brushes.Crimson, HorizontalAlignment = HorizontalAlignment.Left }; var win = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, ShowActivated = false, ShowInTaskbar = false, Width = 512, Height = 288, Left = 0, Top = 0, Opacity = 1, Background = Brushes.Teal, Content = bar }; var h = new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle(); Native.SetWindowPos(h, Native.HWND_BOTTOM, pm.Left - 638, pm.Bottom - 2, 640, 360, Native.SWP_NOACTIVATE); win.Show(); Native.SetWindowPos(h, Native.HWND_BOTTOM, pm.Left - 638, pm.Bottom - 2, 640, 360, Native.SWP_NOACTIVATE);
        var move = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) }; var n = 0; move.Tick += (s, e) => bar.Margin = new Thickness(80 + n++ * 3 % 160, 0, 0, 0); move.Start(); Wait(300);
        foreach (var sound in new[] { false, true })
        {
            var f = Path.Combine(Dir, "rec" + sound + ".mp4"); var r = new Recorder(h, IntPtr.Zero, sound ? new Int32Rect(100, 50, 301, 201) : Int32Rect.Empty, f, sound); Wait(3000); r.Stop(); Until(() => r.Done.IsCompleted, 8000); Console.WriteLine("note came " + r.Came); Check("recorded, sound " + sound + ", " + r.Frames + " pictures", r.Done.IsCompleted && r.Done.Result && r.Frames > 70 && r.Frames < 100);
            var file = Windows.Storage.StorageFile.GetFileFromPathAsync(f); var t = System.WindowsRuntimeSystemExtensions.AsTask(file); Until(() => t.IsCompleted, 3000); var clip = System.WindowsRuntimeSystemExtensions.AsTask(Windows.Media.Editing.MediaClip.CreateFromFileAsync(t.Result)); Until(() => clip.IsCompleted, 5000); var c = clip.Result; var v = c.GetVideoEncodingProperties(); Console.WriteLine("note " + v.Width + "x" + v.Height + " " + c.OriginalDuration.TotalSeconds.ToString("0.00") + " s, " + c.EmbeddedAudioTracks.Count + " sound tracks, " + new FileInfo(f).Length / 1024 + " KB");
            Check("size and length", v.Width == r.W && v.Height == r.H && Math.Abs(c.OriginalDuration.TotalSeconds - 3) < .6 && c.EmbeddedAudioTracks.Count == (sound ? 1 : 0));
            var comp = new Windows.Media.Editing.MediaComposition(); comp.Clips.Add(c); var pic = System.WindowsRuntimeSystemExtensions.AsTask(comp.GetThumbnailAsync(TimeSpan.FromSeconds(1.5), 320, 0, Windows.Media.Editing.VideoFramePrecision.NearestFrame)); Until(() => pic.IsCompleted, 5000); using (var st = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(pic.Result)) using (var o = File.Create(Path.Combine(Dir, "rec" + sound + ".png"))) st.CopyTo(o);
            var shot = new FormatConvertedBitmap(BitmapFrame.Create(new Uri(Path.Combine(Dir, "rec" + sound + ".png")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0); var px = new byte[shot.PixelWidth * shot.PixelHeight * 4]; shot.CopyPixels(px, shot.PixelWidth * 4, 0); int red = 0, teal = 0; for (var i = 0; i < px.Length; i += 4) { if (px[i + 2] > 170 && px[i + 1] < 70) red++; if (px[i + 2] < 60 && px[i + 1] > 90 && px[i] > 90) teal++; } Check("the picture has the right colours", red > px.Length / 4 * .1 && teal > px.Length / 4 * .2);
        }
        move.Stop(); win.Close(); var l = new Loopback(true); var one = Enumerable.Repeat((byte)7, 3840).ToArray(); l.Put(one, 3840); l.Put(one, 7680); Check("sound joins up", l.Read(0, 7680).All(b => b == 7)); l.Put(one, 400000); Check("silence between", l.Read(7680, 3840).All(b => b == 0) && l.Read(400000 - 3840, 3840).All(b => b == 7));
    }
}
static partial class FreshTest
{
    static void T_RecordMenu()
    {
        var rec = new RecordTool(); var shots = new ScreenshotTool(); var m = new ScreenshotMenu(shots, rec); Check("seven rows", m.Rows.Count == 7); m.LayForTest(); var e = (FrameworkElement)m.Content; m.Content = null; e.Opacity = 1; Picture(e, "recmenu"); m.Close();
        var p = new RecordPill(rec); p.LayForTest(); e = (FrameworkElement)p.Content; p.Content = null; e.Opacity = 1; Picture(e, "recpill"); p.Close(); Check("clock", RecordPill.Clock(TimeSpan.FromSeconds(3725)) == "1:02:05" && RecordPill.Clock(TimeSpan.FromSeconds(65)) == "1:05"); shots.Dispose(); rec.Dispose();
    }
}
static partial class FreshTest
{
    static void T_Coins()
    {
        Check("prices as text", CoinService.Price(49157) == "$" + 49157.ToString("N0") && CoinService.Price(61.105).StartsWith("$61") && CoinService.Price(0.000001974).EndsWith("0\u20851974") && CoinService.Price(0.00009999999).Contains("\u2083") && CoinService.Percent(-3.3).StartsWith("\u22123")); Console.WriteLine("note " + (int)CoinService.Price(0.000001974)[4]);
        var to = new Dictionary<string, CoinPrice>(); var c = new Coin { Id = "Abc", Chain = "solana" }; CoinService.ParseDex("[{\"baseToken\":{\"address\":\"Abc\"},\"priceUsd\":\"9\",\"liquidity\":{\"usd\":5}},{\"baseToken\":{\"address\":\"Abc\"},\"priceUsd\":\"0.5\",\"priceChange\":{\"h24\":-2},\"liquidity\":{\"usd\":900}},{\"baseToken\":{\"address\":\"abc\"},\"priceUsd\":\"7\",\"liquidity\":{\"usd\":99999}}]", new List<Coin> { c }, to); Check("the deepest pool counts, addresses exactly", to["solana|Abc"].Usd == .5 && to["solana|Abc"].Change == -2);
        var f = CoinService.Find("solana"); Until(() => f.IsCompleted, 12000); Check("found by name (net)", f.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && f.Result.Any(x => x.Id == "solana")); var g = CoinService.Find("So11111111111111111111111111111111111111112"); Until(() => g.IsCompleted, 12000); Check("found by address (net)", g.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && g.Result.Count == 1 && g.Result[0].Chain == "solana");
        Settings.Current.Coins = new List<Coin> { new Coin { Id = "bitcoin", Symbol = "BTC", Name = "Bitcoin" }, f.Result.First(x => x.Id == "solana"), new Coin { Id = "DezXAZ8z7PnrnRJjz3wXBoRgixCa6xjnB7YaB1pPB263", Chain = "solana", Symbol = "Bonk", Name = "Bonk" } }; var s = CoinService.Shared; s.Start(); Until(() => Settings.Current.Coins.All(x => s.Of(x) != null), 15000); Check("all three have a price (net)", Settings.Current.Coins.All(x => s.Of(x) != null)); var i = new CoinItem(); Picture(i, "coins"); s.Stop(); i.Dispose(); Check("nothing runs when nobody looks", !s.RunningForTest); SettingsPic("Coins", "coinpage");
    }
    static void T_Gpu()
    {
        var g = new GpuReader(); g.Use(); Wait(1200); var u = g.Use(); var h = GpuReader.Heat(); Console.WriteLine("note graphics card " + u + " %, " + h + " degrees"); Check("use", u >= 0 && u <= 100); Check("temperature", h == 0 || h > 15 && h < 110); var w = System.Diagnostics.Stopwatch.StartNew(); for (var i = 0; i < 10; i++) { g.Use(); GpuReader.Heat(); } Console.WriteLine("note one reading takes " + (w.ElapsedMilliseconds / 10.0) + " ms"); g.Dispose();
        var s = new StatsItem(new StatsSampler()); typeof(StatsItem).GetField("_last", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(s, new StatsSample { Cpu = 12, Memory = 48, Gpu = u, Heat = 54, Down = 20000, Up = 3000 }); typeof(StatsItem).GetMethod("Build", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(s, null); typeof(StatsItem).GetMethod("Update", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(s, null); Picture(s, "stats"); s.Dispose();
        Check("a new item keeps the clock last", Settings.OrderOf(new List<string> { "song", "stats", "weather", "search", "tray", "status", "clock" }).Last() == "clock" && Settings.OrderOf(null).SequenceEqual(Settings.BarOrder) && string.Join(",", Settings.OrderOf(new List<string> { "clock", "stats" })).Contains("stats,coins"));
    }
    static void T_Groups()
    {
        var p = new List<string> { "a", "b", "c" }; var g = new List<DockGroup>(); var pin = DockGroups.Join(p, g, "a", "b"); Check("two become a group", p.Count == 2 && p[0] == pin && p[1] == "c" && g[0].Apps.SequenceEqual(new[] { "b", "a" })); DockGroups.Join(p, g, "c", pin); Check("a third joins", p.Count == 1 && g[0].Apps.Count == 3); Check("no group in a group", DockGroups.Join(p, g, pin, pin) == null);
        DockGroups.Leave(p, g, pin, "a"); Check("one leaves", p.SequenceEqual(new[] { pin, "a" }) && g[0].Apps.Count == 2); DockGroups.Leave(p, g, pin, "b"); Check("a group of one dissolves", g.Count == 0 && p.SequenceEqual(new[] { "c", "b", "a" }));
        var e = @"C:\Windows\explorer.exe"; var apps = new List<string> { e, @"C:\Windows\notepad.exe", @"C:\Windows\regedit.exe" }; Settings.Current.DockGroups = new List<DockGroup> { new DockGroup { Id = "x", Name = "Tools", Apps = apps } }; var w = new GroupPopup(); typeof(GroupPopup).GetField("_pin", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(w, "group:x"); typeof(ToolWindow).GetMethod("Rebuild", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(w, null); w.LayForTest(); Wait(700); var c = (FrameworkElement)w.Content; w.Content = null; c.Opacity = 1; Picture(c, "group"); w.Close();
        var img = new Image { Width = 96, Height = 96, Source = DockGroups.Picture(apps.Select(a => AppCatalog.GetFileIcon(a, 48)).ToList(), Theme.Current.IsDark) }; Picture(img, "groupicon");
    }
}
static partial class FreshTest
{
    static void T_Pdf()
    {
        var f = Path.Combine(Dir, "one.pdf"); var body = "BT /F1 24 Tf 40 100 Td (Quick look) Tj ET"; var o = new[] { "<</Type/Catalog/Pages 2 0 R>>", "<</Type/Pages/Kids[3 0 R]/Count 1>>", "<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>", "<</Length " + body.Length + ">>stream\n" + body + "\nendstream", "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>" };
        var s = "%PDF-1.4\n"; var at = new List<int>(); for (var i = 0; i < 5; i++) { at.Add(s.Length); s += (i + 1) + " 0 obj" + o[i] + "endobj\n"; } var x = s.Length; s += "xref\n0 6\n0000000000 65535 f \n" + string.Concat(at.Select(a => a.ToString("0000000000") + " 00000 n \n")) + "trailer<</Size 6/Root 1 0 R>>\nstartxref\n" + x + "\n%%EOF"; File.WriteAllText(f, s, System.Text.Encoding.ASCII);
        var q = new QuickLook(); q.Look(f); var pages = typeof(QuickLook).GetField("_pdf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); Until(() => (pages.GetValue(q) as StackPanel)?.Children.Count > 0, 6000); var p = pages.GetValue(q) as StackPanel; Check("a PDF page is drawn", p != null && p.Children.Count == 1 && p.Children[0] is Border); q.Close();
    }
}
static partial class FreshTest
{
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint c);
    static void T_Desk()
    {
        // Our own windows, far below the screens. The focus is never touched.
        double z; var m = Native.PrimaryMonitor(out z); IntPtr W(int i) => Hidden(m.Left + 100 * i, m.Bottom + 4000 + 40 * i, 500 + 50 * i, 400); IntPtr a = W(1), b = W(2), c = W(3), kept = W(4); var list = new List<IntPtr> { a, b, c, kept }; var front = IntPtr.Zero; int desk = 0;
        ShowDesktop.Source = () => list; ShowDesktop.Front = h => front = h; ShowDesktop.InFront = h => true; ShowDesktop.Busy = () => false; ShowDesktop.Desktop = () => desk++; Win.ShowWindow(kept, 7); bool Min(params IntPtr[] l) => l.All(Win.IsIconic); bool Open(params IntPtr[] l) => l.All(h => !Win.IsIconic(h)); Native.RECT R(IntPtr h) { Native.RECT r; Native.GetWindowRect(h, out r); return r; } string S(Native.RECT r) => r.Left + "," + r.Top + "," + r.Width + "," + r.Height;
        foreach (var h in new[] { c, b, a }) Native.SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE); Wait(100); string pa = S(R(a)), pb = S(R(b)), pc = S(R(c)); bool Order() { var st = Win.Stack(); return st[a] < st[b] && st[b] < st[c]; }
        ShowDesktop.Toggle(); Wait(900); Check("all away", Min(a, b, c, kept) && desk == 1); ShowDesktop.Toggle(); Wait(900); Check("all back, the minimized one stays", Open(a, b, c) && Min(kept)); Check("same places", S(R(a)) == pa && S(R(b)) == pb && S(R(c)) == pc); Check("same order, the front one in front", Order() && front == a);
        ShowDesktop.Toggle(); Wait(900); var d = W(5); list.Insert(0, d); Wait(100); ShowDesktop.Toggle(); Wait(900); Check("something opened in between goes away too", Min(a, b, c, d)); ShowDesktop.Toggle(); Wait(900); Check("and everything comes back", Open(a, b, c, d) && Min(kept) && front == d && Order());
        ShowDesktop.Toggle(); Wait(30); ShowDesktop.Toggle(); Wait(900); Check("two quick presses", Open(a, b, c, d) && Min(kept) && S(R(a)) == pa); ShowDesktop.Toggle(); Wait(30); ShowDesktop.Toggle(); Wait(30); ShowDesktop.Toggle(); Wait(900); Check("three quick presses", Min(a, b, c, d)); ShowDesktop.Toggle(); Wait(900); Check("back after that", Open(a, b, c, d) && S(R(a)) == pa && S(R(c)) == pc);
        ShowDesktop.Toggle(); Wait(900); Native.SetWindowPos(b, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE); System.Windows.Interop.HwndSource.FromHwnd(c).RootVisual.GetType(); ((Window)System.Windows.Interop.HwndSource.FromHwnd(c).RootVisual).Close(); ShowDesktop.Toggle(); Wait(900); Check("a closed one is no trouble", Open(a, b, d));
        ShowDesktop.Forget(); foreach (var h in new[] { a, b, d }) Win.ShowWindow(h, 7); Wait(300); ShowDesktop.Toggle(); Wait(900); Check("nothing remembered: all minimized ones", Open(a, b, d, kept));
        ((Window)System.Windows.Interop.HwndSource.FromHwnd(a).RootVisual).StateChanged += (s, e) => { var w = (Window)s; if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; }; ShowDesktop.Toggle(); Wait(900); Check("one that refuses stays", Open(a) && Min(b, d)); ShowDesktop.Toggle(); Wait(900); Check("and does not stop the others from coming back", Open(a, b, d, kept));
    }
}
static partial class FreshTest
{
    /// A program of its own with one window far below the screens that never takes the focus; `slow` ms late whenever it comes back.
    static void Child(int n, int slow)
    {
        double z; var m = Native.PrimaryMonitor(out z); var h = Hidden(m.Left + 60 * n, m.Bottom + 4000 + 30 * n, 600, 400); Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | 0x08000000); if (n == 9) Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        System.Windows.Interop.HwndSource.FromHwnd(h).AddHook((IntPtr w, int msg, IntPtr a, IntPtr b, ref bool done) => { if (msg == 0x0018 || msg == 0x0112 || msg == 0x0013) System.Threading.Thread.Sleep(slow); return IntPtr.Zero; }); Console.WriteLine(h.ToInt64()); Console.Out.Flush(); Wait(40000);
    }
    static void T_DeskOrder()
    {
        var kids = new List<System.Diagnostics.Process>(); var l = new List<IntPtr>(); try
        {
            foreach (var k in new[] { new[] { 1, 0 }, new[] { 2, 350 }, new[] { 3, 0 }, new[] { 4, 700 }, new[] { 5, 120 }, new[] { 9, 0 } }) { var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "child " + k[0] + " " + k[1]) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }); kids.Add(p); }
            foreach (var p in kids) l.Add(new IntPtr(long.Parse(p.StandardOutput.ReadLine()))); IntPtr top = l[5]; var rnd = new Random(5); ShowDesktop.Source = () => l; ShowDesktop.Desktop = () => { }; ShowDesktop.Front = h => { }; ShowDesktop.InFront = h => true; ShowDesktop.Busy = () => false;
            for (var round = 0; round < 4; round++)
            {
                var want = l.Take(5).OrderBy(x => rnd.Next()).ToList(); foreach (var h in Enumerable.Reverse(want)) { }
                for (var i = 1; i < 5; i++) Native.SetWindowPos(want[i], want[i - 1], 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE); Wait(300);
                List<IntPtr> Now() { var st = Win.Stack(); return l.Take(5).OrderBy(x => st[x]).ToList(); } Check("start " + round, Now().SequenceEqual(want)); Console.WriteLine("note programs " + string.Join(" ", want.Select(x => l.IndexOf(x))) + ", foreground is a child: " + l.Contains(Native.GetForegroundWindow()));
                ShowDesktop.Toggle(); Until(() => l.All(Win.IsIconic), 3000); Wait(700); ShowDesktop.Toggle(); var w = System.Diagnostics.Stopwatch.StartNew(); Until(() => l.All(x => !Win.IsIconic(x)) && Now().SequenceEqual(want), 3000); var ms = w.ElapsedMilliseconds; Wait(1500); Check("order " + round + ": " + string.Join(" ", Now().Select(x => want.IndexOf(x))) + " after " + ms + " ms", l.All(x => !Win.IsIconic(x)) && Now().SequenceEqual(want)); Console.WriteLine("note " + ms + " ms, foreground child " + l.IndexOf(Native.GetForegroundWindow()));
                Check("only the one on top stays on top", (Native.GetWindowLong(top, Native.GWL_EXSTYLE) & 8) != 0 && l.Take(5).All(x => (Native.GetWindowLong(x, Native.GWL_EXSTYLE) & 8) == 0));
            }
        }
        finally { foreach (var p in kids) try { p.Kill(); } catch { } }
    }
}

static partial class FreshTest
{
    class Songs : ISongService
    {
        public event Action Changed; public SongState S = new SongState { Active = true, Playing = true, CanPlayPause = true, CanNext = true, CanPrevious = true, CanSeek = true, Title = "Test song", Artist = "Test artist", Source = "Spotify.exe", Length = TimeSpan.FromSeconds(200) };
        public List<double> Seeks = new List<double>(); public SongState Current => S; public void Start(bool t) => Push(); public void Stop(bool t) { } public void PlayPause() { } public void Next() { } public void Previous() { }
        public void Seek(TimeSpan to) { Seeks.Add(to.TotalSeconds); At(to.TotalSeconds); Push(); } public void At(double s) => S.Clock = new SongClock().Report(TimeSpan.FromSeconds(s), DateTime.UtcNow, S.Playing, 1, DateTime.UtcNow); public void Push() => Changed?.Invoke();
    }
    class Far : IRemoteService
    {
        public event Action<RemoteState> Changed; public RemoteState S = new RemoteState { SpotifyRuns = true, SpotifyReady = true, SpotifyLevel = 40 }; public List<int> Set = new List<int>(); public int Users;
        public void SetSpotify(int p) { Set.Add(p); } public void SetDiscordMuted(bool on) { } public void SetDiscordDeafened(bool on) { } public void Start() { Users++; Changed?.Invoke(S); } public void Stop() => Users--; public void Refresh() { } public void Dispose() { }
    }
    static void Snap(FrameworkElement e, string name)
    {
        e.UpdateLayout(); var v = new DrawingVisual(); var r = new Rect(0, 0, e.ActualWidth, e.ActualHeight); using (var d = v.RenderOpen()) { d.DrawRectangle(Theme.B(Theme.Current.Solid), null, r); d.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None }, null, r); }
        var b = new RenderTargetBitmap((int)(r.Width * 1.25), (int)(r.Height * 1.25), 120, 120, PixelFormats.Pbgra32); b.Render(v); var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(Path.Combine(Dir, name + ".png"))) p.Save(f);
    }
    static void T_Lyrics()
    {
        var l = LyricsService.Parse("[ar:x]\n[00:10.50] one\n[00:20.00][00:40.00] again\n[00:30.25]\n"); Check("times are read", l.Count == 4 && l[0].At == 10.5 && l[3].At == 40 && l[3].Text == "again" && l[2].Text == ""); Check("line of the moment", LyricsService.Now(l, 5) == -1 && LyricsService.Now(l, 10.5) == 0 && LyricsService.Now(l, 25) == 1 && LyricsService.Now(l, 999) == 3);
        Check("titles cleaned", LyricsService.Clean("Name (feat. X) - 2011 Remaster") == "Name" && LyricsService.Clean("Up - Down") == "Up - Down" && LyricsService.First("A, B") == "A" && LyricsService.First("A - Topic") == "A" && LyricsService.First("") == "");
        var net = LyricsService.Find("Yesterday", "The Beatles", 125); Until(() => net.IsCompleted, 20000); Check("found (net)", net.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && net.Result != null && net.Result.Timed && net.Result.Lines.Count > 5);
        var no = LyricsService.Find("zzqqxx vvkk", "nobody at all zz", 100); Until(() => no.IsCompleted, 20000); Check("nobody has it (net)", no.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && no.Result == null);
        var words = new Lyrics { Timed = true, Lines = Enumerable.Range(0, 30).Select(i => new LyricLine { At = 5 + 5 * i, Text = "Line number " + (i + 1) + (i % 4 == 0 ? " which is a good deal longer than the others are" : "") }).ToList() }; var asked = 0; SongPanel.FindWords = (t, a, d) => { asked++; return System.Threading.Tasks.Task.FromResult(words); };
        double z; var m = Native.PrimaryMonitor(out z); var f = new Songs(); f.At(62); var far = new Far(); var p = new SongPanel(f, far) { ShowActivated = false }; var fg0 = Native.GetForegroundWindow(); p.OpenChanged += o => { if (!o) Console.WriteLine("note closed by: " + ClickAway.LastForTest + " / " + (Native.GetForegroundWindow() != fg0)); }; p.Toggle(m.Right, m.Bottom + 3000); Wait(900);
        Check("the line being sung", p.WordsForTest.IsVisible && p.WordsForTest.NowForTest == 11 && asked == 1); Check("Spotify's volume", p.VolumeForTest.IsVisible && p.VolumeForTest.Slider.Value == 40); p.VolumeForTest.Slider.Press(System.Windows.Input.Key.PageUp); Check("goes to Spotify", far.Set.SequenceEqual(new[] { 50 }));
        ((Border)typeof(BarPanel).GetField("_surface", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(p)).MaxHeight = 560; Wait(300); Snap((FrameworkElement)p.Content, "song"); f.At(80); Wait(700); Check("follows", p.WordsForTest.NowForTest == 15); f.S.Source = "msedge"; f.Push(); Wait(100); Check("no Spotify slider for other players", !p.VolumeForTest.IsVisible);
        f.S.Title = "Other"; words = new Lyrics { Instrumental = true }; f.Push(); Wait(600); Console.WriteLine("note asked " + asked + ", says " + p.WordsForTest.NoteForTest); Check("instrumental", p.WordsForTest.NoteForTest == "Instrumental" && asked == 2); f.S.Title = "Third"; words = null; f.Push(); Wait(600); Check("none", p.WordsForTest.NoteForTest == "LRCLIB.net doesn't have this song's lyrics yet");
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(p.WordsButtonForTest).GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke(); Wait(150); Check("can be hidden", !p.WordsForTest.IsVisible && !Settings.Current.SongLyrics); p.LostFocusTo(); Check("closed: nothing runs", far.Users == 0); p.Close();
    }
    static void T_Links()
    {
        double z; var m = Native.PrimaryMonitor(out z); int Y = m.Bottom + 4000; IntPtr W(int x, int w) => Hidden(m.Left + x, Y, w, 600); IntPtr a = W(0, 400), b = W(400, 900), game = W(0, 1300), other = W(400, 900), small = W(100, 120); Native.SetWindowPos(small, IntPtr.Zero, m.Left + 100, Y, 120, 200, 0x14);
        var all = new List<IntPtr> { a, b, game, other, small }; var front = b; Settings.Current.ZonesOn = true; WindowLinks.Source = () => all; WindowLinks.Front = () => front; var h = Native.MonitorFromWindow(a, 2); Native.RECT ra = Win.Frame(a), rb = Win.Frame(b);
        WindowLinks.Screens = () => new List<WindowZones.Screen> { new WindowZones.Screen { Handle = h, Zones = new[] { ra, rb } } };
        void Up(IntPtr x) => Native.SetWindowPos(x, IntPtr.Zero, 0, 0, 0, 0, 0x13); int At(IntPtr x) => Win.Stack()[x]; void Go(IntPtr x) { Up(x); Wait(50); front = x; WindowLinks.Look(); Wait(300); }
        Up(other); Up(a); Up(b); Go(b); Go(game); Check("the game covers both", At(game) < At(a) && At(game) < At(b)); Go(b); Check("zones: the neighbour comes along", At(b) < At(a) && At(a) < At(game)); Check("the other one in the same zone stays", At(other) > At(game));
        Go(game); Go(a); Check("from the other side", At(a) < At(b) && At(b) < At(game)); Up(small); Go(b); Check("a small window on top is left there", At(small) < At(a));
        Settings.Current.ZonesTogether = false; Go(game); Go(b); Check("can be turned off", At(a) > At(game));
        WindowLinks.Set(new[] { a, b }); Check("linked", WindowLinks.LinkedWith(a).Count == 2 && Settings.Current.LinkedWindows.Count == 1); Go(game); Go(b); Check("by hand: comes along", At(a) < At(game));
        Win.ShowWindow(a, 7); Wait(100); front = a; WindowLinks.Look(); Wait(50); Go(b); Check("minimized by the user: stays", Win.IsIconic(a)); Go(game); Go(b); Wait(300); Check("comes back with the next change", !Win.IsIconic(a) && At(a) < At(game));
        WindowLinks.Start(); WindowLinks.Stop(); Check("read back from the settings", WindowLinks.LinkedWith(b).Count == 2); WindowLinks.Set(new[] { a, other }); Check("one link per window", WindowLinks.LinkedWith(b).Count == 0 && WindowLinks.LinkedWith(a).Count == 2); WindowLinks.Undo(a); Check("undone", WindowLinks.LinkedWith(other).Count == 0 && Settings.Current.LinkedWindows.Count == 0);
        var q = new LinkMenu { Source = () => new List<WinInfo> { Info(a, "J7 tracker"), Info(b, "Inbox and three more pages"), Info(game, "Some game") } }; q.Open(a); Check("one alone cannot be linked", !q.Done.IsEnabled && q.Rows.Count == 3); void Hit(Button x) => ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(x).GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke(); Hit(q.Rows[1]); Wait(60); Check("two can", q.Done.IsEnabled); q.LayForTest(); var qc = (FrameworkElement)q.Content; q.Content = null; if (qc is Border qb) { qb.Opacity = 1; } Picture(qc, "links", 0); Hit(q.Done); Wait(60); Check("linked from the window", WindowLinks.LinkedWith(a).Contains(b)); q.Close();
    }
    static WinInfo Info(IntPtr h, string t) { var w = (WinInfo)Activator.CreateInstance(typeof(WinInfo), true); foreach (var p in new Dictionary<string, object> { { "Handle", h }, { "Title", t }, { "AppId", @"C:\Windows\explorer.exe" }, { "AppName", "App" } }) { var x = typeof(WinInfo).GetProperty(p.Key); if (x != null) x.SetValue(w, p.Value); else typeof(WinInfo).GetField(p.Key).SetValue(w, p.Value); } return w; }
    static void T_Find()
    {
        Settings.Current.Coins = new List<Coin> { new Coin { Id = "bitcoin", Symbol = "BTC", Name = "Bitcoin" } }; var w = new SettingsWindow { ShowActivated = false }; string First(string s) { w.SeekForTest.Text = s; var b = w.HitsForTest.FirstOrDefault(); return b == null ? "" : System.Windows.Automation.AutomationProperties.GetName(b); }
        Check("bitcoin", First("bitcoin") == "Bitcoin"); Check("solana", First("sol") == "Solana"); Check("lyrics", First("lyrics") == "Lyrics in the song panel"); Check("a page by another word", First("crypto") == "Coins"); Check("two words", First("dark theme") == "Theme" || First("dark theme") == "Look"); Check("alt tab", First("alt tab").Contains("Alt+Tab")); Check("snap", First("snap") == "Snap with Shift"); Check("nothing", First("qqzz") == "" && w.HitsForTest.Count == 0); Console.WriteLine("note autostart: " + First("autostart"));
        w.SeekForTest.Text = "solana"; var hit = w.HitsForTest[0]; ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(hit).GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke(); Wait(60); Check("goes to the page", w.PageForTest == 4 && w.SeekForTest.Text == ""); Check("every page has its name", SettingsWindow.PageNames.All(n => { w.GoTo(n); return System.Windows.Automation.AutomationProperties.GetName((ListBoxItem)w.NavForTest.SelectedItem) == n; }));
        w.ControlForTest<SettingSwitch>("Solana").IsChecked = true; Wait(100); Check("a coin by its switch", CoinService.Chosen.Count == 2 && w.OverviewForTest("Coins") == "BTC, SOL, on the left"); foreach (var n in new[] { "Ethereum", "XRP", "BNB", "Dogecoin" }) w.ControlForTest<SettingSwitch>(n).IsChecked = true; Wait(100); w.ControlForTest<SettingSwitch>("Pump.fun").IsChecked = true; Wait(150); Check("not more than fit", CoinService.Chosen.Count == 6 && w.ControlForTest<SettingSwitch>("Pump.fun").IsChecked == false);
        w.ControlForTest<SettingSwitch>("Clock widget").IsChecked = true; Wait(100); Check("a widget by its switch", DesktopWidget.Chosen.Single().Kind == "clock" && w.OverviewForTest("Widgets") == "Clock"); w.GoTo("Overview"); w.SeekForTest.Text = "clock"; var c = (FrameworkElement)w.Content; w.Content = null; var host = new Border { Child = c, Resources = w.Resources, Width = 836, Height = 676 }; Picture(host, "found", 0);
        foreach (var n in new[] { "Overview", "Coins", "Widgets", "Zones", "Top bar" }) SettingsPic(n, "p-" + n.Replace(" ", ""));
    }
    static void T_Widgets()
    {
        var work = new Native.RECT { Left = 0, Top = 40, Right = 1920, Bottom = 1080 }; var col = new List<KeyValuePair<string, double>> { new KeyValuePair<string, double>("clock", 100), new KeyValuePair<string, double>("song", 700), new KeyValuePair<string, double>("note", 300) };
        var one = DesktopWidget.Where(new WidgetSpot { Kind = "clock" }, 100, col, work, 1); var two = DesktopWidget.Where(new WidgetSpot { Kind = "song" }, 700, col, work, 1); var three = DesktopWidget.Where(new WidgetSpot { Kind = "note" }, 300, col, work, 1); Check("a column on the right", one.Right == 1908 && one.Top == 52 && two.Top == 164 && two.Left == one.Left); Check("then the next one", three.Top == 52 && three.Right == one.Left - 12); var far = DesktopWidget.Where(new WidgetSpot { Kind = "clock", Screen = "x", X = 9000, Y = -50 }, 100, col, work, 1.25); Check("always on the screen", far.Right == 1920 && far.Top == 40);
        Settings.Current.Coins = new List<Coin> { new Coin { Id = "bitcoin", Symbol = "BTC", Name = "Bitcoin" }, new Coin { Id = "solana", Symbol = "SOL", Name = "Solana" } }; CoinService.Shared.Start(); Until(() => Settings.Current.Coins.All(x => CoinService.Shared.Of(x) != null), 12000); var day = new DateTime(2026, 5, 14, 17, 8, 0);
        var weather = new WeatherService((a, b) => System.Threading.Tasks.Task.FromResult(new WeatherData()), () => DateTime.UtcNow); Settings.Current.WeatherPlace = "Test town"; typeof(WeatherService).GetProperty("Current", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(weather, new WeatherData { At = DateTime.UtcNow, Temp = 18, Code = 2, Day = true, Days = { new DayCast { Low = 9, High = 21 } } });
        var all = new DesktopWidget[] { new ClockWidget { Now = () => day }, new WeatherWidget(weather), new CalendarWidget { Now = () => day }, new SongWidget(new Songs()), new CoinsWidget(), new StatsWidget(new StatsSampler()) { Last = new StatsSample { Cpu = 23, Memory = 61, Gpu = 8, Heat = 47 } }, new NoteWidget(new List<QuickNote> { new QuickNote { Text = "Buy milk\nCall the dentist about Thursday", When = day } }) };
        Check("one of each kind", all.Select(x => x.Kind).SequenceEqual(DesktopWidget.Kinds)); foreach (var w in all) { typeof(DesktopWidget).GetMethod("Rebuild", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(w, null); var s = (FrameworkElement)w.Content; w.Content = null; Picture(s, "w-" + w.Kind, 0); w.Close(); } CoinService.Shared.Stop();
        // One for real, for a moment, on the desktop behind every window.
        Settings.Current.Widgets = new List<WidgetSpot> { new WidgetSpot { Kind = "clock" } }; var fg = Native.GetForegroundWindow(); var c = new ClockWidget(); c.Begin(); Wait(300); var z = Win.Stack(); var under = z.Where(k => k.Value > z[c.HwndForTest] && Win.IsWindowVisible(k.Key)).Count(); Console.WriteLine("note visible windows below it: " + under); Check("behind everything, focus untouched", under <= 6 && Native.GetForegroundWindow() == fg); Native.SetWindowPos(c.HwndForTest, IntPtr.Zero, 0, 0, 0, 0, 0x13); Wait(50); var z2 = Win.Stack(); Check("stays there", Math.Abs(z2.Count - z2[c.HwndForTest] - (z.Count - z[c.HwndForTest])) <= 2);
        var at = c.PlaceForTest; c.Land(at.Left - 305, at.Top + 101, new Native.POINT { X = at.Left - 200, Y = at.Top + 120 }); Check("dragged and saved", Settings.Current.Widgets[0].Screen.Length > 0 && Settings.Current.Widgets[0].X % 12 == 0 && c.PlaceForTest.Left < at.Left - 250); c.Close();
    }
}
