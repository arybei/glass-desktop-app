// Signs our two bars off behind their back, the way Explorer sometimes does, and watches whether they come back.
using System; using System.Diagnostics; using System.Text; using System.Threading; using System.Collections.Generic; using System.Runtime.InteropServices; using GlassDesktop;
static class AppBarLose
{
    delegate bool E(IntPtr h, IntPtr l); [DllImport("user32")] static extern bool EnumWindows(E e, IntPtr l); [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n); [DllImport("shell32")] static extern UIntPtr SHAppBarMessage(uint m, ref SpaceReservation.APPBARDATA d);
    static string Work() { var s = ""; foreach (var m in Native.Monitors()) { var i = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(m, ref i); s += i.rcWork.Top + " "; } return s; }
    static void Main()
    {
        var bars = new List<IntPtr>(); EnumWindows((h, l) => { uint p; Win.GetWindowThreadProcessId(h, out p); var s = new StringBuilder(50); GetWindowText(h, s, 50); if (s.ToString() == "Top bar" && Process.GetProcessById((int)p).ProcessName == "GlassDesktop") bars.Add(h); return true; }, IntPtr.Zero);
        Console.WriteLine("bars " + bars.Count + ", tops " + Work()); foreach (var b in bars) { var d = new SpaceReservation.APPBARDATA { cbSize = Marshal.SizeOf(typeof(SpaceReservation.APPBARDATA)), hWnd = b }; SHAppBarMessage(1, ref d); }
        var c = Stopwatch.StartNew(); var last = ""; while (c.ElapsedMilliseconds < 14000) { var w = Work(); if (w != last) Console.WriteLine((c.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s: " + (last = w)); Thread.Sleep(50); }
    }
}
