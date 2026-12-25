// The test windows are cloaked: they exist for Windows, but nobody sees them. No focus taken. Run a copy in an empty folder.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Reflection; using System.Windows; using System.Windows.Interop; using System.Windows.Threading; using GlassDesktop;
static class ZonesTest
{
    static int _failed; static void Check(string what, bool ok) { if (!ok) _failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static IntPtr Hidden(double min = 0) { var w = new Window { Width = 500, Height = 400, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 200, Top = 200, MinWidth = min, Title = "t" }; var h = new WindowInteropHelper(w).EnsureHandle(); int on = 1; Native.DwmSetWindowAttribute(h, 13, ref on, 4); w.Show(); Native.SetWindowPos(h, Native.HWND_BOTTOM, 0, 0, 0, 0, 0x13); return h; }
    static bool At(IntPtr h, Native.RECT z) { var f = Win.Frame(h); return Math.Abs(f.Left - z.Left) <= 2 && Math.Abs(f.Right - z.Right) <= 2 && Math.Abs(f.Top - z.Top) <= 2 && Math.Abs(f.Bottom - z.Bottom) <= 2; }
    static void Move(IntPtr h, int x, int y) => Native.SetWindowPos(h, IntPtr.Zero, x, y, 700, 500, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    static void Looks(int n) { for (var i = 0; i < n; i++) { WindowZones.Look(); Wait(60); } }
    static void ScreensChanged() => typeof(WindowZones).GetField("_signature", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, "other");
    [STAThread] static int Main()
    {
        var dir = AppDomain.CurrentDomain.BaseDirectory; if (File.Exists(Path.Combine(dir, "GlassDesktop.exe")) || File.Exists(Path.Combine(dir, "settings.json"))) { Console.WriteLine("refused"); return 2; }
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; var S = Settings.Current; var a = new Native.RECT { Left = 0, Top = 35, Right = 2560, Bottom = 1440 };
        var z = ZoneMath.Split(a, ZoneMath.Parse("24.89,75.11")); Check("same edges as FancyZones", z.Length == 2 && z[0].Right == 637 && z[1].Left == 637 && z[1].Right == 2560 && z[0].Top == 35);
        Check("bad text gives halves", new[] { null, "", "a,b", "50,-1", "0,0", "1,1,1,1,1,1" }.All(t => ZoneMath.Text(ZoneMath.Parse(t)) == "50,50")); Check("thirds", ZoneMath.Split(a, ZoneMath.Parse("1,1,1")).Sum(r => r.Width) == 2560);
        int f, l; ZoneMath.Under(z, 100, 40, out f, out l); Check("left", f == 0 && l == 0); ZoneMath.Under(z, 1500, 40, out f, out l); Check("right", f == 1 && l == 1); ZoneMath.Under(z, 620, 40, out f, out l); Check("line, from the left", f == 0 && l == 1); ZoneMath.Under(z, 650, 40, out f, out l); Check("line, from the right", f == 0 && l == 1);
        Check("fills", ZoneMath.Fills(z, new Native.RECT { Left = 0, Top = 0, Right = 637, Bottom = 1440 }, out f, out l) && f == 0 && l == 0 && !ZoneMath.Fills(z, new Native.RECT { Left = 100, Top = 35, Right = 737, Bottom = 1440 }, out f, out l) && !ZoneMath.Fills(z, a, out f, out l));
        var w = ZoneMath.MoveLine(ZoneMath.Parse("25,75"), 0, .02); Check("line stops at 10 %", Math.Abs(w[0] - .1) < 1e-9 && Math.Abs(w.Sum() - 1) < 1e-9); Check("add, remove", ZoneMath.Text(ZoneMath.Add(ZoneMath.Parse("50,50"))) == "33.33,33.33,33.33" && ZoneMath.Remove(ZoneMath.Parse("50,50")).Length == 1);
        S.ZonesOn = true; S.ZoneLayouts = new List<string> { "24.89,75.11", "24.89,75.11" }; var sc = WindowZones.Screens(); Check("screens " + sc.Count, sc.Count > 0 && sc.All(x => x.Device.Length > 0)); Looks(2);
        var h = Hidden(); Check("snap left", WindowZones.Snap(h, sc[0], 0, 0) && At(h, sc[0].Zones[0])); Check("snap both", WindowZones.Snap(h, sc[0], 0, 1) && At(h, sc[0].Work)); WindowZones.Snap(h, sc[0], 0, 0);
        Looks(2); Check("stays", WindowZones.Known.ContainsKey(h) && At(h, sc[0].Zones[0]));
        if (sc.Count > 1)
        {
            var other = Hidden(); WindowZones.Snap(other, sc[1], 0, 0); Looks(2); Check("same program, other screen", At(other, sc[1].Zones[0]));
            ScreensChanged(); Move(h, sc[1].Work.Left + 50, 100); Move(other, 100, 100); Looks(5); Check("each goes back to its own screen", At(h, sc[0].Zones[0]) && At(other, sc[1].Zones[0]));
        }
        Move(h, 300, 300); Looks(4); Check("a move by the user is respected", !WindowZones.Known.ContainsKey(h) && Win.Frame(h).Left > 250);
        Native.SetWindowPos(h, IntPtr.Zero, sc[0].Zones[0].Left - 7, sc[0].Zones[0].Top, sc[0].Zones[0].Width + 14, sc[0].Zones[0].Height + 7, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); WindowZones.Adopt(new[] { h }, sc); Check("taken over from before", WindowZones.Known.ContainsKey(h) && WindowZones.Known[h].First == 0);
        S.ZoneLayouts = new List<string> { "40,60", "24.89,75.11" }; Looks(4); Check("follows a new width", At(h, WindowZones.Screens()[0].Zones[0]));
        var big = Hidden(1200); WindowZones.Snap(big, WindowZones.Screens()[0], 0, 0); Looks(3); Check("too wide for its zone: kept at its corner", WindowZones.Known.ContainsKey(big) && Math.Abs(Win.Frame(big).Left - sc[0].Work.Left) <= 2);
        Console.WriteLine(_failed + " failed"); foreach (var x in Directory.GetFiles(dir, "settings.json*")) File.Delete(x); return _failed;
    }
}
