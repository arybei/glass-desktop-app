// Usage: ToolsTest logic | ui | second | idle | shot light|dark
// Made-up clipboard, made-up screens, made-up files: never the user's. Settings are saved next to the exe and bin\ holds the real app, so copy
// the exe to an empty folder and run it there; it refuses otherwise. Takes no focus and sends no input.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlassDesktop;

sealed class FakeClipboard : IClipboard
{
    readonly Dictionary<string, uint> _names = new Dictionary<string, uint>(); public Dictionary<uint, byte[]> Data = new Dictionary<uint, byte[]>(); readonly Dispatcher _d = Dispatcher.CurrentDispatcher;
    public int Busy, Opens, Closes, Puts; public bool On, IsOpen, BadUse; public event Action Updated; public bool Ours { get; set; }
    public void Listen(bool on) => On = on;
    public bool Open() { if (Busy > 0) { Busy--; return false; } BadUse |= IsOpen; IsOpen = true; Opens++; return true; }
    public void Close() { BadUse |= !IsOpen; IsOpen = false; Closes++; }
    public uint Format(string n) { lock (_names) { uint f; if (!_names.TryGetValue(n, out f)) _names[n] = f = (uint)(0xC000 + _names.Count); return f; } }
    public bool Has(uint f) => Data.ContainsKey(f);
    public byte[] Get(uint f, long max) { BadUse |= !IsOpen; byte[] b; return Data.TryGetValue(f, out b) && b != null && b.Length <= max ? b : null; }
    public bool Put(IList<KeyValuePair<uint, byte[]>> d) { BadUse |= !IsOpen; Data = d.ToDictionary(x => x.Key, x => x.Value); Ours = true; Puts++; Raise(); return true; }
    void Raise() { if (On && !Ours) Updated?.Invoke(); }
    /// Another program copies something.
    public void Copy(params object[] pairs)
    {
        _d.Invoke(() => { Data = new Dictionary<uint, byte[]>(); for (int i = 0; i < pairs.Length; i += 2) Data[pairs[i] is string s ? Format(s) : Convert.ToUInt32(pairs[i])] = (byte[])pairs[i + 1]; Ours = false; Raise(); });
    }
    public static byte[] U(string s) => Encoding.Unicode.GetBytes(s + "\0");
    public void Text(string s) => Copy(13, U(s));
}
sealed class FakeScreens : IShotSource
{
    public List<ShotScreen> Screens = new List<ShotScreen>(); public List<Int32Rect> Wins = new List<Int32Rect>(); public Native.POINT At; public int Grabs;
    public List<ShotScreen> Grab() { Grabs++; return Screens; } public List<Int32Rect> Windows() => Wins; public Native.POINT Pointer() => At;
}

static class ToolsTest
{
    [System.Runtime.InteropServices.DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    static int _failed; static string _dir;
    static void Check(string what, bool ok) { if (!ok) _failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static bool Until(Func<bool> c, int ms = 2500) { var w = Stopwatch.StartNew(); while (!c()) { if (w.ElapsedMilliseconds > ms) return false; Wait(10); } return true; }
    static Native.POINT P(int x, int y) => new Native.POINT { X = x, Y = y };
    static void Click(Button b) => ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(b).GetPattern(PatternInterface.Invoke)).Invoke();
    static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T t) yield return t; foreach (var x in All<T>(c)) yield return x; } }
    /// Each pixel tells where it is: blue = x, green = y, red = mark.
    static BitmapSource Pic(int w, int h, byte mark, bool alpha = false)
    {
        var b = new byte[w * h * 4]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int i = (y * w + x) * 4; b[i] = (byte)x; b[i + 1] = (byte)y; b[i + 2] = mark; b[i + 3] = alpha && x < w / 2 ? (byte)0 : (byte)255; }
        var s = BitmapSource.Create(w, h, 96, 96, alpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, b, w * 4); s.Freeze(); return s;
    }
    static byte[] At(BitmapSource s, int x, int y) { var b = new byte[4]; new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), b, 4, 0); return b; }

    [STAThread] static int Main(string[] a)
    {
        var dir = AppDomain.CurrentDomain.BaseDirectory;
        if (File.Exists(Path.Combine(dir, "GlassDesktop.exe")) || File.Exists(Path.Combine(dir, "settings.json"))) { Console.WriteLine("refused: run a copy in an empty folder"); return 2; }
        new Thread(() => { Thread.Sleep(15000); Console.WriteLine("timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; ToolWindow.Quiet = true; _dir = Path.Combine(Path.GetTempPath(), "ToolsTest-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_dir);
        app.DispatcherUnhandledException += (s, e) => { e.Handled = true; Check("no exception: " + e.Exception, false); };
        Theme.Start(app.Dispatcher, a.Length > 1 ? a[1] : "dark");
        try { var m = a.Length > 0 ? a[0] : "logic"; if (m == "shot") Pictures(a[1], a[2]); else if (m == "ui") Windows(); else if (m == "second") Second(); else if (m == "idle") Idle(); else { Clip(); Files(); Shots(); } }
        catch (Exception x) { Check("no exception: " + x, false); }
        finally { Settings.Flush(); foreach (var f in Directory.GetFiles(dir, "settings.json*")) File.Delete(f); try { Directory.Delete(_dir, true); } catch (IOException) { Console.WriteLine("note  temp folder still in use"); } }
        Console.WriteLine(_failed == 0 ? "all passed" : _failed + " failed"); return _failed;
    }

    static ClipboardHistory History(out FakeClipboard c, out ClipboardWorker w, long cap = 100L << 20)
    {
        FakeClipboard made = null; w = new ClipboardWorker(() => made = new FakeClipboard()); var h = new ClipboardHistory(w, cap); var ready = false; w.Listen(null); ready = Until(() => made != null); c = made;
        Settings.Current.ClipboardHistory = false; Settings.Apply(); Settings.Current.ClipboardHistory = true; Settings.Apply(); var x = made; Until(() => x.On); return h;
    }
    static void Clip()
    {
        FakeClipboard c; ClipboardWorker w; var h = History(out c, out w);
        c.Text("one"); c.Text("two"); Wait(80); c.Text("one"); Check("text; a duplicate moves up", Until(() => h.Count == 2 && h.Entries[0].Text == "one"));
        int n = h.Count; c.Copy(13, FakeClipboard.U("secret"), "ExcludeClipboardContentFromMonitorProcessing", new byte[1]); Wait(80); c.Copy(13, FakeClipboard.U("secret"), "Clipboard Viewer Ignore", new byte[1]); Wait(80);
        c.Copy(13, FakeClipboard.U("secret"), "CanIncludeInClipboardHistory", new byte[4]); Wait(80); c.Copy(13, FakeClipboard.U("secret"), "CanIncludeInClipboardHistory", null); Wait(80); Check("private copies are skipped", h.Count == n);
        c.Copy(13, FakeClipboard.U("fine"), "CanIncludeInClipboardHistory", new byte[] { 1, 0, 0, 0 }); Check("allowed copy is taken", Until(() => h.Entries[0].Text == "fine"));
        c.Copy(13, FakeClipboard.U("  \r\n ")); c.Copy(); Wait(100); Check("nothing useful is no entry", h.Entries[0].Text == "fine");

        c.Busy = 5; c.Text("busy"); Check("waits for a busy clipboard", Until(() => h.Entries[0].Text == "busy"));
        c.Busy = 20; c.Text("very busy"); var sw = Stopwatch.StartNew(); Wait(20); Check("the UI does not wait", sw.ElapsedMilliseconds < 120); Check("tries again later", Until(() => h.Entries[0].Text == "very busy"));

        var pic = Pic(300, 200, 77); var dib = ClipPictures.ToDib(pic); c.Copy(8, dib); Check("picture from a DIB", Until(() => h.Entries[0].Kind == ClipKind.Image) && h.Entries[0].W == 300 && h.Entries[0].H == 200 && h.Entries[0].Thumb.PixelHeight <= 96);
        var back = ClipPictures.Decode(h.Entries[0].Png); Check("pixels are right", At(back, 10, 20).SequenceEqual(new byte[] { 10, 20, 77, 255 }) && At(back, 299, 199).SequenceEqual(new byte[] { 43, 199, 77, 255 }));
        n = h.Count; c.Copy(8, dib); Wait(150); Check("same picture is one entry", h.Count == n);
        c.Copy(8, new byte[] { 1, 2, 3 }, "PNG", new byte[] { 9, 9 }); c.Text("after rubbish"); Check("survives damaged pictures", Until(() => h.Entries[0].Text == "after rubbish"));
        var white = ClipPictures.ToDib(Pic(4, 4, 0, true)); Check("see-through becomes white in a DIB", white[40] == 255 && white[42] == 255 && white[40 + 3 * 4] == 3);
        var v5 = new byte[124 + 16]; v5[0] = 124; v5[4] = 2; v5[8] = 2; v5[12] = 1; v5[14] = 32; v5[16] = 3; v5[42] = 255; v5[45] = 255; v5[48] = 255; for (int i = 124; i < 140; i++) v5[i] = 200; Check("DIB with a long header", ClipPictures.FromDib(v5).PixelWidth == 2);

        // One of our own back
        var img = h.Entries.First(x => x.Kind == ClipKind.Image); bool? done = null; n = h.Count; h.PutBack(img, ok => done = ok); Until(() => done != null); Wait(80);
        Check("put back as PNG and DIB, to the top, no new entry", done == true && c.Has(8) && c.Has(c.Format("PNG")) && h.Count == n && h.Entries[0] == img);
        done = null; c.Busy = 50; h.PutBack(img, ok => done = ok); Until(() => done != null); Check("says when the clipboard stays busy", done == false); c.Busy = 0;
        var files = ClipData.OfFiles(new[] { @"X:\a b.txt", @"X:\folder\" }); done = null; w.Write(files, ok => done = ok); Until(() => done != null); var raw = c.Data[15]; c.Copy(15, raw); Check("file list there and back", Until(() => h.Entries[0].Kind == ClipKind.Files) && h.Entries[0].Files.SequenceEqual(files.Files) && h.Entries[0].Preview == "a b.txt, folder");

        // Limits
        h.Clear(); c.Text("keep"); Until(() => h.Count == 1); var keep = h.Entries[0]; h.Pin(keep, true); for (int i = 0; i < 70; i++) h.Add(ClipData.OfText("n" + i)); Check("50 at most, the pin stays", h.Count == 50 && h.Entries.Contains(keep) && h.Entries[0].Text == "n69");
        h.Clear(); Check("clear keeps pins", h.Count == 1); Check("open and close always match", !c.BadUse && c.Opens == c.Closes);
        c.Text("late"); Settings.Current.ClipboardHistory = false; Settings.Apply(); Wait(150); Check("off: nothing kept, not listening, nothing arrives late", h.Count == 0 && !h.IsOn && !c.On); c.Text("x"); Wait(60); Check("off: still nothing", h.Count == 0);
        h.Dispose(); w.Dispose();
        var small = History(out c, out w, 20000); for (int i = 0; i < 6; i++) small.Add(ClipData.OfText(i + new string('x', 3000))); Check("memory cap", small.Entries.Sum(x => x.Bytes) <= 20000 && small.Count == 2 && small.Entries[0].Text[0] == '5'); small.Add(ClipData.OfText(new string('y', 20000))); Check("one that is too large is not kept", small.Entries.All(x => x.Text[0] != 'y')); small.Dispose(); w.Dispose();
    }

    static void Files()
    {
        var d = Path.Combine(_dir, "many"); Directory.CreateDirectory(d); var t0 = new DateTime(2030, 1, 1); for (int i = 0; i < 3000; i++) File.WriteAllBytes(Path.Combine(d, i + ".txt"), new byte[0]);
        for (int i = 0; i < 30; i++) File.SetLastWriteTimeUtc(Path.Combine(d, i * 7 + ".txt"), t0.AddMinutes(i)); File.SetAttributes(Path.Combine(d, "203.txt"), FileAttributes.Hidden); Directory.CreateDirectory(Path.Combine(d, "sub")); Directory.SetLastWriteTimeUtc(Path.Combine(d, "sub"), t0.AddYears(1));
        var w = Stopwatch.StartNew(); var r = FolderPopup.ReadFolder(d, () => false); w.Stop(); Console.WriteLine("      3000 files in " + w.ElapsedMilliseconds + " ms");
        Check("newest 24, newest first, hidden left out", r.Items.Count == 24 && r.Items[0].IsFolder && r.Items[1].Name == "196.txt" && r.Items[23].Name == 7 * 6 + ".txt" && r.More == 3000 - 24);
        Check("missing folder says so", FolderPopup.ReadFolder(Path.Combine(_dir, "none"), () => false).Problem != null && FolderPopup.ReadFolder(null, () => false).Problem != null);
        var drag = FolderPopup.DragData(r.Items[1].Path); Check("drag carries the file", ((string[])drag.GetData(DataFormats.FileDrop)).Single() == r.Items[1].Path);
        var p = Path.Combine(_dir, "p.png"); File.WriteAllBytes(p, ClipPictures.Png(Pic(200, 100, 200, true))); var th = Task.Run(() => AppCatalog.OnIconThread(() => FolderPopup.Thumbnail(p, 80) as BitmapSource)).Result; Check("thumbnail from the shell, with transparency", th != null && th.PixelWidth == 80 && At(th, 5, 20)[3] == 0 && At(th, 70, 20)[3] == 255);
    }

    static void Shots()
    {
        var at = new DateTime(2026, 12, 24, 23, 31, 5); var d = Path.Combine(_dir, "shots"); var one = ShotFiles.Save(d, at, new byte[] { 1 }); var two = ShotFiles.Save(d, at, new byte[] { 2 });
        Check("names, nothing overwritten", Path.GetFileName(one) == "Screenshot 2026-12-24 233105.png" && Path.GetFileName(two) == "Screenshot 2026-12-24 233105 (2).png" && File.ReadAllBytes(one)[0] == 1);
        // Two monitors, the left one lower and at negative coordinates
        var s = new List<ShotScreen> { new ShotScreen { Bounds = new Int32Rect(0, 0, 250, 140), Picture = Pic(250, 140, 1) }, new ShotScreen { Bounds = new Int32Rect(-190, 20, 190, 100), Picture = Pic(190, 100, 2) } };
        var c = ScreenshotTool.Crop(s, new Int32Rect(-10, 10, 30, 30)); Check("crop across monitors", c.PixelWidth == 30 && At(c, 0, 10).SequenceEqual(new byte[] { 180, 0, 2, 255 }) && At(c, 10, 0).SequenceEqual(new byte[] { 0, 10, 1, 255 }) && At(c, 0, 0)[2] == 0);
        Int32Rect? got = null; var ends = 0; Func<ShotKind, List<Int32Rect>, ShotSession> make = (k, w) => { got = null; return new ShotSession(k, s, w, P(5, 5), r => { got = r; ends++; }); };
        var none = new List<Int32Rect>(); var a = make(ShotKind.Area, none); a.Down(P(100, 90)); a.Move(P(50, 60)); a.Up(P(20, 40)); Check("drag backwards", got.Equals(new Int32Rect(20, 40, 81, 51)));
        a = make(ShotKind.Area, none); a.Down(P(10, 10)); a.Up(P(11, 11)); Check("a click is not a picture", got == null && a.Selection.IsEmpty); a.Down(P(0, 0)); a.Up(P(249, 139)); Check("the last pixel can be reached", got.Equals(new Int32Rect(0, 0, 250, 140)));
        a = make(ShotKind.Area, none); a.Down(P(1, 1)); a.Cancel(); var e = ends; a.Cancel(); Check("cancel, once", got == null && ends == e);
        var wins = new List<Int32Rect> { new Int32Rect(40, 40, 50, 50), new Int32Rect(-20, 0, 400, 400), new Int32Rect(900, 900, 5, 5) }; a = make(ShotKind.Window, wins); a.Move(P(50, 50)); Check("front window first", a.Selection.Equals(new Int32Rect(40, 40, 50, 50)));
        a.Down(P(50, 50)); a.Up(P(200, 100)); Check("letting go elsewhere takes nothing", got == null); a.Move(P(5, 5)); a.Down(P(5, 5)); a.Up(P(5, 5)); Check("window cut to the monitors", got.Equals(new Int32Rect(-20, 0, 270, 140)));
    }

    static void Windows()
    {
        var took = false; var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) }; watch.Tick += (s, e) => { int pid; GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid); took |= pid == Process.GetCurrentProcess().Id; }; watch.Start();
        Settings.Current.OwnVolumePopup = true; double sc; var m = Native.PrimaryMonitor(out sc); Native.RECT r;
        var v = new VolumePopup(); v.Show(40, false); Wait(60); v.Show(60, false); v.Show(80, true); Wait(250); Native.GetWindowRect(v.HwndForTest, out r);
        Check("volume: shown, centred, level follows", v.IsVisible && Math.Abs(v.ShownLevel - 80) < .1 && v.ShownText == "80" && Math.Abs((r.Left + r.Right) / 2 - (m.Left + m.Right) / 2) <= 1 && r.Top > m.Top + 28 * sc); Check("volume: clicks go through", (Native.GetWindowLong(v.HwndForTest, Native.GWL_EXSTYLE) & 0x08000020) == 0x08000020);
        Wait(900); v.Show(81, false); Wait(900); Check("volume: a new call keeps it", v.IsOpen); Check("volume: goes away", Until(() => !v.IsVisible, 1500)); Settings.Current.OwnVolumePopup = false; v.Show(1, false); Check("volume: switch", !v.IsOpen); v.Close();

        FakeClipboard c; ClipboardWorker w; var h = History(out c, out w); var win = new ClipboardWindow(h); int pastes = 0; win.PasteRequested += () => pastes++;
        foreach (var t in new[] { "alpha", "beta", "gamma" }) h.Add(ClipData.OfText(t)); win.Toggle(); Wait(200); Check("clipboard: open without focus in this test", win.IsOpen && win.IsVisible && win.HasBlur && Native.GetForegroundWindow() != win.HwndForTest && win.Shown.Count == 3);
        win.Step(1); Check("clipboard: arrow", win.Selected == 1); win.Query = "ALP"; Check("clipboard: filter", win.Shown.Count == 1 && win.Selected == 0); win.Query = ""; win.Step(1); win.RemoveSelected(); Check("clipboard: remove keeps a selection", h.Count == 2 && win.Shown.Count == 2 && win.Selected == 1);
        Theme.SetMode("light"); Wait(50); Check("clipboard: theme change keeps the list", win.Shown.Count == 2 && win.IsOpen); Theme.SetMode("dark");
        win.Use(1); Check("clipboard: use puts back, closes, asks to paste", Until(() => pastes == 1) && !win.IsOpen && c.Puts == 1 && h.Entries[0].Text == "alpha"); Until(() => !win.IsVisible); Check("clipboard: lets go of its rows", win.Shown.Count == 0);
        win.Toggle(); Wait(60); ClickAway.Dismiss(); Check("clipboard: click elsewhere closes", !win.IsOpen); win.Toggle(); Settings.Current.ClipboardHistory = false; Settings.Apply(); Check("clipboard: off closes", !win.IsOpen); win.Toggle(); Check("clipboard: off stays closed", !win.IsOpen); win.Close(); h.Dispose();

        // Small made-up monitors, so that nothing covers the user's screen
        var src = new FakeScreens(); src.At = P(m.Left + 100, m.Top + 100); src.Screens.Add(new ShotScreen { Bounds = new Int32Rect(m.Left + 40, m.Top + 60, 260, 160), Picture = Pic(260, 160, 9) }); src.Screens.Add(new ShotScreen { Bounds = new Int32Rect(m.Left + 300, m.Top + 60, 180, 120), Picture = Pic(180, 120, 8) });
        ShotCard.StayMs = 400; var tool = new ScreenshotTool(src, w); var folder = Path.Combine(_dir, "pics"); tool.Folder = () => folder; string gone = null, shown = null; tool.Recycle = f => gone = f; tool.Reveal = f => shown = f; tool.Start(ShotKind.Area); Check("shot: starts once", tool.IsActive); tool.Start(ShotKind.Screen); Until(() => tool.Session != null); Wait(150);
        Check("shot: one overlay per monitor, exact", tool.Session.Overlays.Count == 2 && tool.Session.Overlays.All(o => { Native.RECT q; Native.GetWindowRect(o.Handle, out q); return q.Left == o.Screen.Bounds.X && q.Top == o.Screen.Bounds.Y && q.Width == o.Screen.Bounds.Width && q.Height == o.Screen.Bounds.Height; }) && src.Grabs == 1);
        tool.Session.Down(P(m.Left + 280, m.Top + 80)); tool.Session.Up(P(m.Left + 319, m.Top + 99)); Until(() => tool.Card != null && tool.Card.IsVisible); var file = tool.Card.File; var saved = ClipPictures.Decode(File.ReadAllBytes(file));
        Check("shot: file and clipboard", saved.PixelWidth == 40 && saved.PixelHeight == 20 && At(saved, 0, 0)[2] == 9 && At(saved, 20, 0)[2] == 8 && c.Has(8) && tool.Card.Words == "Saved and copied"); Native.GetWindowRect(tool.Card.HwndForTest, out r); Check("shot: preview in the bottom right", r.Right <= m.Right && r.Right > m.Right - 40 && r.Bottom <= m.Bottom);
        Check("shot: preview goes away", Until(() => !tool.Card.IsVisible, 1500)); tool.Start(ShotKind.Screen); Until(() => tool.Card.IsVisible); tool.Card.DeleteIt(); Check("shot: whole screen, delete button", gone != null && gone != file && ClipPictures.Decode(File.ReadAllBytes(gone)).PixelWidth == 260);
        tool.Folder = () => { throw new UnauthorizedAccessException(); }; tool.Start(ShotKind.Screen); Until(() => tool.Card.IsVisible); Check("shot: says when it could not save", tool.Card.Words == "Copied, not saved"); tool.Folder = () => folder;
        var menu = new ScreenshotMenu(tool); menu.ShowAt(m.Right - 20, m.Top + 40); Wait(150); Native.GetWindowRect(menu.HwndForTest, out r); Check("menu: placed inside", menu.IsVisible && Math.Abs(r.Right - (m.Right - 20)) <= 1 && r.Top == m.Top + 40); Click(menu.Rows[1]); Check("menu: starts the shot after hiding", Until(() => tool.Session != null) && !menu.IsVisible && tool.Session.Kind == ShotKind.Window); tool.Session.Cancel(); Check("shot: cancel", !tool.IsActive); menu.Close(); tool.Dispose(); w.Dispose();

        var d = Path.Combine(_dir, "f"); Directory.CreateDirectory(d); for (int i = 0; i < 30; i++) File.WriteAllText(Path.Combine(d, "File " + i + ".txt"), ""); string opened = null; var pop = new FolderPopup { OpenPath = p => opened = p };
        double cx = m.Left + m.Width / 2, by = m.Bottom - 100 * sc; pop.ShowFor(d, cx, by); Until(() => pop.Now != null && pop.IsOpen); Wait(200); Native.GetWindowRect(pop.HwndForTest, out r); Check("folder: 24 cells above the point", pop.Cells.Count == 24 && Math.Abs(r.Bottom - by) <= 1 && Math.Abs((r.Left + r.Right) / 2 - cx) <= 1);
        Check("folder: icons arrive", Until(() => pop.Now.Items.All(i => i.Icon != null), 4000)); var want = pop.Now.Items[3].Path; Click(pop.Cells[3]); Check("folder: click opens that file and closes", Until(() => opened != null) && opened == want && !pop.IsOpen); Until(() => !pop.IsVisible);
        pop.ShowFor(d, cx, by); Until(() => pop.IsOpen); pop.ShowFor(d, cx, by); Check("folder: same again closes", !pop.IsOpen); Until(() => !pop.IsVisible); pop.ShowFor(Path.Combine(_dir, "gone"), cx, by); Until(() => pop.IsOpen); Check("folder: missing one says so", pop.Now?.Problem != null && pop.Cells.Count == 0); pop.Close();
        watch.Stop(); Check("never took the keyboard", !took); Check("mouse hook is gone", !ClickAway.ArmedForTest);
    }

    /// The monitor with the other scale, if there is one. Still only small windows.
    static void Second()
    {
        double a, b; var m = Native.PrimaryMonitor(out a); var o = new[] { P(m.Left - 200, m.Top + 300), P(m.Right + 200, m.Top + 300), P(m.Left + 300, m.Top - 200), P(m.Left + 300, m.Bottom + 200) }.Select(p => ToolWindow.MonitorAt(p.X, p.Y, out b).rcMonitor).FirstOrDefault(r => r.Left != m.Left || r.Top != m.Top); if (o.Width == 0) { Console.WriteLine("skip  one monitor only"); return; }
        ToolWindow.MonitorAt(o.Left + 5, o.Top + 5, out b); Console.WriteLine("      scales " + a + " and " + b); FakeClipboard c = null; var w = new ClipboardWorker(() => c = new FakeClipboard()); var src = new FakeScreens { At = P(o.Left + 60, o.Top + 60) }; src.Screens.Add(new ShotScreen { Bounds = new Int32Rect(m.Left + 40, m.Top + 60, 260, 160), Picture = Pic(260, 160, 9) }); src.Screens.Add(new ShotScreen { Bounds = new Int32Rect(o.Left + 50, o.Top + 50, 240, 150), Picture = Pic(240, 150, 8) });
        var tool = new ScreenshotTool(src, w) { Folder = () => _dir }; tool.Start(ShotKind.Area); Until(() => tool.Session != null); Wait(300);
        foreach (var v in tool.Session.Overlays) { Native.RECT q; Native.GetWindowRect(v.Handle, out q); Check("overlay exact, scale " + v.Scale, q.Left == v.Screen.Bounds.X && q.Top == v.Screen.Bounds.Y && q.Width == v.Screen.Bounds.Width && q.Height == v.Screen.Bounds.Height && Math.Abs(v.Scale - (v == tool.Session.Overlays[0] ? a : b)) < .02); }
        tool.Session.Cancel(); tool.Dispose(); var pop = new FolderPopup(); pop.ShowFor(_dir, o.Left + o.Width / 2, o.Bottom - 100); Until(() => pop.IsOpen); Wait(300); Native.RECT r; Native.GetWindowRect(pop.HwndForTest, out r); Check("folder popup on the other monitor", Math.Abs(r.Width - 322 * b) <= 1 && Math.Abs(r.Bottom - (o.Bottom - 100)) <= 1 && r.Left >= o.Left && r.Right <= o.Right); pop.Close();
    }
    static void Idle()
    {
        FakeClipboard c; ClipboardWorker w; var h = History(out c, out w); var all = new ToolWindow[] { new ClipboardWindow(h), new VolumePopup(), new FolderPopup(), new ScreenshotMenu(new ScreenshotTool(new FakeScreens(), w)) }; ((VolumePopup)all[1]).Show(5, false); Wait(3000);
        var p = Process.GetCurrentProcess(); var t = p.TotalProcessorTime; Wait(8000); p.Refresh(); Console.WriteLine("      CPU in 8 s: " + (p.TotalProcessorTime - t).TotalMilliseconds + " ms");
    }

    /// Prints rectangles of our windows for shot.ps1, one after another.
    static void Pictures(string mode, string what)
    {
        double sc; var m = Native.PrimaryMonitor(out sc); ToolWindow win; FakeClipboard c; ClipboardWorker w; var h = History(out c, out w); ShotCard.StayMs = 60000;
        if (what == "clip") { h.Add(ClipData.OfFiles(new[] { @"X:\Plan.pdf", @"X:\Notes.txt" })); h.Add(ClipData.OfText("https://example.com/a/long/address/that/does/not/fit/in/one/line/of/this/window/at/all")); h.Add(ClipData.OfPng(ClipPictures.Png(Pic(256, 160, 120)))); h.Add(ClipData.OfText("Meeting moved to three")); h.Pin(h.Entries[2], true); var x = new ClipboardWindow(h); x.Toggle(); x.Step(1); win = x; }
        else if (what == "folder") { var d = Path.Combine(_dir, "f"); Directory.CreateDirectory(d); Directory.CreateDirectory(d + "\\Invoices"); for (int i = 0; i < 26; i++) File.WriteAllText(Path.Combine(d, new[] { "Report ", "A long file name for number ", "Table " }[i % 3] + i + new[] { ".txt", ".html", ".zip" }[i % 3]), ""); for (int i = 0; i < 3; i++) File.WriteAllBytes(Path.Combine(d, "Photo " + i + ".png"), ClipPictures.Png(Pic(240, 160 + i * 60, (byte)(i * 100)))); var x = new FolderPopup(); x.ShowFor(d, m.Left + m.Width / 2, m.Bottom - 100 * sc); Until(() => x.Now != null && x.Now.Items.All(i => i.Icon != null), 4000); Wait(600); win = x; }
        else if (what == "menu") { var x = new ScreenshotMenu(new ScreenshotTool(new FakeScreens(), w)); x.ShowAt(m.Right - 20, m.Top + 40); win = x; }
        else if (what == "volume") { Settings.Current.OwnVolumePopup = true; var x = new VolumePopup(); x.Show(20, false); Wait(100); x.Show(62, false); var again = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; again.Tick += (s, e) => x.Show(62, false); again.Start(); win = x; }
        else
        {
            var src = new FakeScreens { At = P(m.Left + 100, m.Top + 100) }; src.Screens.Add(new ShotScreen { Bounds = new Int32Rect(m.Left + 40, m.Top + 60, 640, 400), Picture = Pic(640, 400, 90) }); src.Wins.Add(new Int32Rect(m.Left + 140, m.Top + 120, 300, 200));
            var tool = new ScreenshotTool(src, w) { Folder = () => _dir }; tool.Start(what == "window" ? ShotKind.Window : what == "card" ? ShotKind.Screen : ShotKind.Area);
            if (what == "card") { Until(() => tool.Card != null && tool.Card.IsVisible); win = tool.Card; }
            else { Until(() => tool.Session != null); if (what == "area") { tool.Session.Down(P(m.Left + 200, m.Top + 160)); tool.Session.Move(P(m.Left + 500, m.Top + 340)); } else tool.Session.Move(P(m.Left + 200, m.Top + 200)); Wait(400); Console.WriteLine("RECT " + (m.Left + 40) + " " + (m.Top + 60) + " 640 400"); Wait(5000); tool.Session.Cancel(); return; }
        }
        Wait(400); Native.RECT r; Native.GetWindowRect(win.HwndForTest, out r); Console.WriteLine("RECT " + r.Left + " " + r.Top + " " + r.Width + " " + r.Height); Wait(5000); win.Close();
    }
}
