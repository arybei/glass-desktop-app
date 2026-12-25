using System;
using System.Runtime.InteropServices;

namespace GlassDesktop
{
    /// Shared P/Invoke used by the Core. Feature folders keep their own private natives in their own files.
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; public int Width => Right - Left; public int Height => Bottom - Top; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct MARGINS { public int L, R, T, B; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }

        public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 8;
        public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2), HWND_BOTTOM = new IntPtr(1);

        [DllImport("user32", SetLastError = true)] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32", SetLastError = true)] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32", SetLastError = true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
        [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32")] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
        [DllImport("shcore")] public static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
        [DllImport("user32")] public static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
        [DllImport("gdi32")] public static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
        [DllImport("dwmapi")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
        [DllImport("dwmapi")] public static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);

        /// Bounds of the primary monitor in physical pixels, and its scale (1.0 = 96 dpi).
        delegate bool MonitorProc(IntPtr m, IntPtr dc, IntPtr r, IntPtr l);
        [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc p, IntPtr l);
        /// Every monitor, the primary one first, then from left to right. The position in this list is the monitor's number for the bar and the dock.
        public static System.Collections.Generic.List<IntPtr> Monitors()
        {
            var main = MonitorFromPoint(new POINT(), 1); var rest = new System.Collections.Generic.List<IntPtr>(); EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, dc, r, l) => { if (m != main) rest.Add(m); return true; }, IntPtr.Zero);
            double s; rest.Sort((a, b) => { var x = Area(a, out s); var y = Area(b, out s); return x.Left != y.Left ? x.Left.CompareTo(y.Left) : x.Top.CompareTo(y.Top); }); rest.Insert(0, main); return rest;
        }
        /// Falls back to the primary monitor when number k is gone.
        public static RECT MonitorAt(int k, out double scale) { if (k <= 0) return PrimaryMonitor(out scale); var all = Monitors(); return Area(all[k < all.Count ? k : 0], out scale); }
        /// The one Start and search open on: where the pointer is if that monitor has a bar of ours, else the primary one.
        internal static int PanelForTest = -1;
        public static RECT PanelMonitor(out double scale) { POINT p; return PanelForTest >= 0 ? MonitorAt(PanelForTest, out scale) : Settings.Current.SecondMonitor && GetCursorPos(out p) ? Area(MonitorFromPoint(p, 2), out scale) : PrimaryMonitor(out scale); }
        public static RECT PrimaryMonitor(out double scale) => Area(MonitorFromPoint(new POINT(), 1), out scale);
        public static RECT Area(IntPtr m, out double scale)
        {
            var i = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            GetMonitorInfo(m, ref i);
            uint x, y; scale = GetDpiForMonitor(m, 0, out x, out y) == 0 ? x / 96.0 : 1.0;
            return i.rcMonitor;
        }
    }
}
