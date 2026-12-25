// Signs our two bars off behind their back, the way Explorer sometimes does, and watches whether they come back.
using System; using System.Diagnostics; using System.Text; using System.Threading; using System.Collections.Generic; using System.Runtime.InteropServices; using GlassDesktop;
static class AppBarAsk
{
    delegate bool E(IntPtr h, IntPtr l); [DllImport("user32")] static extern bool EnumWindows(E e, IntPtr l); [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n); [DllImport("shell32")] static extern UIntPtr SHAppBarMessage(uint m, ref SpaceReservation.APPBARDATA d);
    static string Work() { var s = ""; foreach (var m in Native.Monitors()) { var i = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(m, ref i); s += i.rcWork.Top + " "; } return s; }
    static void Main()
    {
        var bars = new List<IntPtr>(); EnumWindows((h, l) => { uint p; Win.GetWindowThreadProcessId(h, out p); var s = new StringBuilder(50); GetWindowText(h, s, 50); if (s.ToString() == "Top bar" && Process.GetProcessById((int)p).ProcessName == "GlassDesktop") bars.Add(h); return true; }, IntPtr.Zero);
        Console.WriteLine("bars " + bars.Count + ", tops " + Work()); uint me = 0xC123;
        foreach (var b in bars)
        {
            Native.RECT r; Native.GetWindowRect(b, out r); double sc; var m = Native.Area(Native.MonitorFromWindow(b, 2), out sc); Console.WriteLine("bar " + r.Left + "," + r.Top + " " + r.Width + "x" + r.Height);
            var d = new SpaceReservation.APPBARDATA { cbSize = Marshal.SizeOf(typeof(SpaceReservation.APPBARDATA)), hWnd = b, uCallbackMessage = me, uEdge = 1 };
            var a = SHAppBarMessage(0, ref d); Console.Write("new " + a + " "); if (a == UIntPtr.Zero) { SHAppBarMessage(1, ref d); Console.Write("(was known) new " + SHAppBarMessage(0, ref d) + " "); }
            d.rc = new Native.RECT { Left = m.Left, Top = m.Top, Right = m.Right, Bottom = m.Top + r.Height }; SHAppBarMessage(2, ref d); Console.Write("query " + d.rc.Top + ".." + d.rc.Bottom + " "); SHAppBarMessage(3, ref d); Console.WriteLine("set " + d.rc.Top + ".." + d.rc.Bottom); for (var i = 0; i < 8; i++) { Thread.Sleep(150); Console.Write(Work() + "| "); } Console.WriteLine();
        }
    }
}
