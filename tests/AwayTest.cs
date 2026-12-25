// The real settings window over two windows of this test on the last screen: does its glass stay the same when it loses the focus and when windows behind it change places? SNAP=folder saves pictures of the area these windows cover.
using Border = GlassDesktop.Border; using System; using System.Linq; using System.Windows; using System.Windows.Controls; using System.Windows.Interop; using System.Windows.Media; using System.Windows.Threading; using System.Runtime.InteropServices; using GlassDesktop;
class AwayTest
{
    [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p); [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
    static readonly System.Collections.Generic.List<IntPtr> _mine = new System.Collections.Generic.List<IntPtr>(); static int _bad, _n; static void Check(string what, bool ok) { Console.WriteLine((ok ? "passed: " : "FAIL: ") + what); if (!ok) _bad++; }
    static Native.RECT _m; static double _s; const uint Stay = Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE;
    static IntPtr Under(Color a, Color b)
    {
        var g = new Canvas { Background = new SolidColorBrush(a) }; for (var i = 0; i < 20; i++) { var r = new Border { Background = new SolidColorBrush(b), Width = 50, Height = 2000 }; Canvas.SetLeft(r, i * 100); g.Children.Add(r); }
        var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Topmost = true, Content = g, Width = 500, Height = 400 }; IntPtr h = IntPtr.Zero;
        w.SourceInitialized += (o, e) => { h = new WindowInteropHelper(w).Handle; Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE); Native.SetWindowPos(h, Native.HWND_TOPMOST, _m.Left, _m.Top + 40, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE); }; w.Show(); Wait(120); Native.SetWindowPos(h, IntPtr.Zero, _m.Left, _m.Top + 40, _m.Width, _m.Height - 120, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER); return h;
    }
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Native.POINT p); [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    /// False when a window of somebody else is in the area: then nothing is looked at.
    static bool Alone(Native.RECT r) { var me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id; for (var x = r.Left + 4; x < r.Right; x += 40) for (var y = r.Top + 4; y < r.Bottom; y += 40) { uint p; GetWindowThreadProcessId(WindowFromPoint(new Native.POINT { X = x, Y = y }), out p); if (p != me) return false; } return true; }
    static SettingsWindow Win; static readonly System.Collections.Generic.Dictionary<IntPtr, string> Names = new System.Collections.Generic.Dictionary<IntPtr, string>(); [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint c);
    static double[] Look(string name, Native.RECT r)
    {
        for (var i = 0; i < 10 && !Alone(r); i++) { foreach (var h in _mine) Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0, Stay); Wait(300); } if (!Alone(r)) { Console.WriteLine("STOPPED: another window is in the way, " + name); Environment.Exit(3); }
        using (var b = new System.Drawing.Bitmap(r.Width, r.Height)) { using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(r.Left, r.Top, 0, 0, b.Size); var d = Environment.GetEnvironmentVariable("SNAP"); if (d != null) b.Save(System.IO.Path.Combine(d, "away" + _n++ + "-" + name + ".png"));
            var z = new System.Collections.Generic.List<string>(); for (var q = GetWindow(_mine[_mine.Count - 1], 0); q != IntPtr.Zero; q = GetWindow(q, 2)) if (Names.ContainsKey(q)) z.Add(Names[q]); Console.WriteLine("  note " + name + ": order " + string.Join(" ", z) + "; glass shows " + string.Join(" ", Win.Behind.Select(q => Names.ContainsKey(q) ? Names[q] : "other")));
            double sum = 0, red = 0, blue = 0; int n = 0; for (var x = 60; x < b.Width - 60; x += 7) for (var y = 60; y < b.Height - 60; y += 7) { var v = b.GetPixel(x, y); sum += v.GetBrightness(); if (v.R > v.B + 30) red++; if (v.B > v.R + 30) blue++; n++; } Console.WriteLine("  note " + name + ": brightness " + (sum / n).ToString("0.000") + ", red " + (red / n).ToString("0.00") + ", blue " + (blue / n).ToString("0.00")); return new[] { sum / n, red / n, blue / n }; }
    }
    [STAThread] static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Settings.Current.GlassLiquid = true; Settings.Current.GlassClear = 40; Settings.Current.GlassColor = 50; Theme.Start(app.Dispatcher, "dark"); _m = Native.MonitorAt(Native.Monitors().Count - 1, out _s); if (Native.Monitors().Count < 2) return 0;
        var a = Under(Color.FromRgb(240, 240, 240), Color.FromRgb(200, 60, 40)); var bb = Under(Color.FromRgb(30, 60, 160), Color.FromRgb(250, 250, 250)); Native.SetWindowPos(a, Native.HWND_TOPMOST, 0, 0, 0, 0, Stay);
        var w = new SettingsWindow { ShowActivated = false }; var h = new WindowInteropHelper(w).EnsureHandle(); Native.RECT r; int W = (int)(w.Width * _s), H = (int)(w.Height * _s);
        // Not through Open: that shows it on the main screen first.
        void Put() { Native.SetWindowPos(h, IntPtr.Zero, _m.Left + 60, _m.Top + 60, W, H, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER); typeof(SettingsWindow).GetMethod("Fit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(w, new object[] { _s }); }
        Put(); w.Show(); Put(); _mine.Add(a); _mine.Add((IntPtr)typeof(GlassWindow).GetProperty("Backing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(w)); _mine.Add(h); Win = w; Names[h] = "settings"; Names[a] = "red"; Names[bb] = "blue"; Names[_mine[1]] = "backing"; Wait(800); Native.GetWindowRect(h, out r); r.Right = Math.Min(r.Right, _m.Right); r.Bottom = Math.Min(r.Bottom, _m.Bottom - 80);
        Console.WriteLine("  note lit " + w.Clear); var one = Look("start", r); SendMessage(h, 6, (IntPtr)1, IntPtr.Zero); Wait(300); var act = Look("active", r); SendMessage(h, 6, IntPtr.Zero, IntPtr.Zero); Wait(400); var off = Look("inactive", r); Check("the same without the focus", Math.Abs(off[0] - act[0]) < .01);
        if (args.Contains("order"))
        {
            var good = 0; for (var i = 0; i < 12; i++) { var top = i % 2 == 0 ? bb : a; var low = i % 2 == 0 ? a : bb; if (args.Contains("down")) Native.SetWindowPos(low, top, 0, 0, 0, 0, Stay); else { Native.SetWindowPos(top, _mine[1], 0, 0, 0, 0, Stay); Native.SetWindowPos(low, top, 0, 0, 0, 0, Stay); } _mine[0] = top; Wait(350); var seen = string.Join(" ", w.Behind.Select(q => Names.ContainsKey(q) ? Names[q] : "other")); var c = Look("change " + i, r); if (i % 2 == 0 ? c[2] > .3 && c[1] < .05 : c[1] > .3) good++; else { var l = "  stuck at " + i + ", model " + seen; foreach (var ms in new[] { 200, 600, 1200 }) { Wait(ms); c = Look("later", r); l += c[2] > .3 ? " blue" : c[1] > .3 ? " red" : " ?"; } Console.WriteLine(l); } }
            Console.WriteLine("order right " + good + " of 12, lit " + w.Clear); Environment.Exit(0);
        }
        Native.SetWindowPos(bb, a, 0, 0, 0, 0, Stay); Native.SetWindowPos(a, bb, 0, 0, 0, 0, Stay); Wait(400); var other = Look("other window behind", r); Check("glass over another window", w.Clear);
        Native.SetWindowPos(bb, a, 0, 0, 0, 0, Stay); Wait(400); var back = Look("first window again", r); Check("the same again", Math.Abs(back[0] - act[0]) < .01);
        Check("shows the window that is behind now", other[2] > .3 && other[1] < .05 && act[1] > .3);
        var nav = (System.Windows.Controls.Primitives.Selector)typeof(SettingsWindow).GetField("_nav", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(w);
        foreach (var i in new[] { 1, 7 }) { nav.SelectedIndex = i; Wait(40); Look("page " + i + " at once", r); Wait(500); Look("page " + i, r); }
        nav.SelectedIndex = 0; Wait(500); Theme.Restyle(); foreach (var ms in new[] { 15, 30, 60, 400 }) { Wait(ms); Look("restyled +" + ms, r); } Settings.Current.GlassClear = 41; Theme.Restyle(); foreach (var ms in new[] { 15, 30, 60, 400 }) { Wait(ms); Look("changed +" + ms, r); }
        // A window that leaves its background to Windows: the striped one behind it must not show in the glass.
        var mica = CreateWindowEx(0x200000 | 0x08000000 | 0x80 | 8, "Static", "", unchecked((int)0x80000000) | 0x40000, _m.Left, _m.Top + 40, _m.Width, _m.Height - 120, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); Names[mica] = "mica"; int two = 2, yes = 1; Native.DwmSetWindowAttribute(mica, 38, ref two, 4); Native.DwmSetWindowAttribute(mica, 20, ref yes, 4); Native.SetWindowPos(mica, a, 0, 0, 0, 0, Stay | 0x40); Native.SetWindowPos(a, mica, 0, 0, 0, 0, Stay); _mine.Remove(a); _mine.Insert(0, mica); Wait(400);
        var hole = Look("see-through app", r); Check("does not look through an app without a background", hole[1] < .05); DestroyWindow(mica); _mine.Remove(mica); _mine.Insert(0, a); Wait(300);
        Settings.Current.GlassLiquid = false; Theme.Restyle(); Wait(500); var frosted = Look("frosted", r); Settings.Current.GlassLiquid = true; Theme.Restyle(); Wait(1200); var again = Look("liquid again", r);
        Liquid.Quiet = x => true; Liquid.Ask(); Wait(1300); var rest = Look("resting for a game", r); Check("resting looks like the frosted glass, lit " + w.Clear, !w.Clear && Math.Abs(rest[0] - frosted[0]) < .01);
        Console.WriteLine(_bad + " failed"); Environment.Exit(_bad); return 0;
    }
}
