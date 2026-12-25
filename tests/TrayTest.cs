// Feeds the tray made-up messages; talks only to a window of its own. "real" starts the stand-in for 6 s and prints counts, never names.
using System; using System.Collections.Generic; using System.Linq; using System.Runtime.InteropServices; using System.Windows; using System.Windows.Interop; using System.Windows.Threading; using GlassDesktop;
static class TrayTest
{
    static int _failed; static void Check(string w, bool ok) { if (!ok) _failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + w); }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static bool Feed(int what, IntPtr w, int id, int flags, string tip = "", int version = 0, int state = 0)
    {
        var p = Marshal.AllocHGlobal(8 + 956); for (var i = 0; i < 964; i++) Marshal.WriteByte(p, i, 0); Marshal.WriteInt32(p, 0x34753423); Marshal.WriteInt32(p, 4, what); var n = p + 8; Marshal.WriteInt32(n, 4, (int)w); Marshal.WriteInt32(n, 8, id); Marshal.WriteInt32(n, 12, flags); Marshal.WriteInt32(n, 16, 0x8001);
        Marshal.WriteInt32(n, 20, (int)System.Drawing.SystemIcons.Information.Handle); for (var i = 0; i < tip.Length; i++) Marshal.WriteInt16(n, 24 + i * 2, tip[i]); Marshal.WriteInt32(n, 280, state); Marshal.WriteInt32(n, 284, 1); Marshal.WriteInt32(n, 800, version);
        try { return TrayHost.Take(p); } finally { Marshal.FreeHGlobal(p); }
    }
    [STAThread] static int Main(string[] a)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Theme.Start(app.Dispatcher, a.Length > 1 ? a[1] : "dark");
        if (a.Length > 0 && a[0] == "real")
        {
            TrayHost.Start(app.Dispatcher); Wait(6000); var l = TrayHost.Current(); Console.WriteLine("icons " + l.Count + ", with tip " + l.Count(i => i.Tip.Length > 0) + ", v4 " + l.Count(i => i.Version >= 4) + ", clickable " + l.Count(i => i.Message != 0) + ", explorer's taskbar found " + (Taskbar.Find() != IntPtr.Zero)); TrayHost.Stop(); Wait(500); return 0;
        }
        var got = new List<string>(); var src = new HwndSource(new HwndSourceParameters("tray test")); src.AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool d) => { if (m == 0x8001) got.Add(((long)l & 0xFFFF).ToString("X") + ":" + (((long)l >> 16) & 0xFFFF)); return IntPtr.Zero; });
        var own = src.Handle; Check("add", Feed(0, own, 7, 7, "Hello")); Check("window that does not exist", !Feed(0, new IntPtr(0x7ffffff0), 1, 7)); Feed(1, own, 7, 4, "Changed"); Check("modify", TrayHost.IconsForTest.Single().Tip == "Changed" && TrayHost.IconsForTest.Single().Image != null);
        Check("version", Feed(4, own, 7, 0, "", 4) && TrayHost.IconsForTest.Single().Version == 4); var i0 = TrayHost.IconsForTest.Single();
        TrayHost.Send(i0, TrayHost.Click.Right); Wait(80); Check("right click, version 4", string.Join(" ", got) == "204:7 205:7 7B:7"); got.Clear(); i0.Version = 0; TrayHost.Send(i0, TrayHost.Click.Left); Wait(80); Check("left click, old version", string.Join(" ", got) == "201:0 202:0"); i0.Version = 4;
        Feed(0, own, 8, 15, "Hidden", 0, 1); Check("hidden by its app", TrayHost.IconsForTest.Count(x => x.Hidden) == 1);
        for (var k = 20; k < 33; k++) Feed(0, own, k, 7, "App " + k);
        var sent = new List<string>(); var p = new TrayPanel(() => TrayHost.IconsForTest.Where(x => !x.Hidden).ToList(), (x, c) => sent.Add(x.Id + " " + c)) { ShowActivated = false }; double sc; var mon = Native.PrimaryMonitor(out sc); p.Toggle(mon.Right, mon.Top + 28 * sc); Wait(300);
        Check("columns fit the icons", string.Join(" ", new[] { 1, 4, 5, 6, 7, 12, 14, 16, 17, 20, 40 }.Select(n => TrayPanel.ColumnsFor(n))) == "4 4 5 6 7 6 7 4 6 5 6"); Check("no empty column", Math.Abs(p.GridForTest.ActualWidth - 7 * TrayPanel.Cell) < 1 && Math.Abs(p.GridForTest.ActualHeight - 2 * TrayPanel.Cell) < 1);
        Check("a cell per icon", p.IsOpen && p.GridForTest.Children.Count == 14); if (a.Length > 0 && a[0] == "shot") { Console.WriteLine("RECT " + (int)(mon.Right - 300 * sc) + " " + (int)(mon.Top + 28 * sc) + " " + (int)(300 * sc) + " " + (int)((p.HeightForTest + 50) * sc)); Wait(4000); }
        var first = p.GridForTest.Children[0]; Feed(2, own, 25, 0); TrayHost.TellForTest(); p.RefreshForTest(); Check("removed icon goes, others stay (open " + p.IsOpen + ", " + p.GridForTest.Children.Count + ")", p.GridForTest.Children.Count == 13 && p.GridForTest.Children[0] == first);
        p.Pressed(i0, TrayHost.Click.Right); Check("click is passed on and closes", sent.Single() == "7 Right" && !p.IsOpen); Wait(200); p.Close(); Console.WriteLine(_failed == 0 ? "all passed" : _failed + " failed"); return _failed;
    }
}
