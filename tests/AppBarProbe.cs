// Asks Windows for a strip on monitor 2 with an invisible window, reports, gives it back.
using System; using System.Threading; using System.Runtime.InteropServices; using GlassDesktop;
static class AppBarProbe
{
    [DllImport("shell32")] static extern UIntPtr SHAppBarMessage(uint m, ref SpaceReservation.APPBARDATA d);
    static string Work() { var i = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(Native.MonitorFromPoint(new Native.POINT { X = 2600, Y = 500 }, 2), ref i); return i.rcWork.Top + ".." + i.rcWork.Bottom; }
    [STAThread] static void Main()
    {
        var w = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("probe") { Width = 1, Height = 1, PositionX = 2600, PositionY = 0, WindowStyle = unchecked((int)0x80000000) }); Console.WriteLine("before " + Work());
        var d = new SpaceReservation.APPBARDATA { cbSize = Marshal.SizeOf(typeof(SpaceReservation.APPBARDATA)), hWnd = w.Handle, uCallbackMessage = 0x8001, uEdge = 1 };
        var n = SHAppBarMessage(0, ref d); d.rc = new Native.RECT { Left = 2560, Top = 0, Right = 4480, Bottom = 28 }; SHAppBarMessage(2, ref d); Console.WriteLine("new " + n + " query " + d.rc.Left + "," + d.rc.Top + "," + d.rc.Right + "," + d.rc.Bottom);
        SHAppBarMessage(3, ref d); Console.WriteLine("set " + d.rc.Left + "," + d.rc.Top + "," + d.rc.Right + "," + d.rc.Bottom); for (var i = 0; i < 6; i++) { Thread.Sleep(300); Console.WriteLine(Work()); }
        SHAppBarMessage(1, ref d); Thread.Sleep(300); Console.WriteLine("removed " + Work());
    }
}
