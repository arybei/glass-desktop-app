using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GlassDesktop
{
    /// A live picture of another window, drawn by the desktop compositor into a window of ours: above that window's own content and
    /// below the windows above it. A later registration draws above an earlier one. Costs this process nothing between calls.
    internal sealed class Thumbnail : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Props { public int Flags; public Native.RECT Dest, Source; public byte Opacity; [MarshalAs(UnmanagedType.Bool)] public bool Visible, ClientOnly; }
        [DllImport("dwmapi")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr t);
        [DllImport("dwmapi")] static extern int DwmUnregisterThumbnail(IntPtr t);
        [DllImport("dwmapi")] static extern int DwmUpdateThumbnailProperties(IntPtr t, ref Props p);
        [DllImport("dwmapi")] static extern int DwmQueryThumbnailSourceSize(IntPtr t, out Native.POINT size);
        IntPtr _t;
        internal static int Alive;      // for the leak check in the tests

        /// Null when the window is gone or cannot be shown.
        public static Thumbnail Create(IntPtr dest, IntPtr source)
        {
            IntPtr t; var hr = DwmRegisterThumbnail(dest, source, out t); if (hr != 0 || t == IntPtr.Zero) { Log.Write("thumbnail refused: 0x" + hr.ToString("X8")); return null; }
            Alive++; return new Thumbnail { _t = t };
        }
        /// Pixels of `dest`; `source` cuts a part out of the window.
        public void Set(Native.RECT dest, double opacity, Native.RECT? source = null)
        {
            if (_t == IntPtr.Zero) return;
            var p = new Props { Flags = 1 | 4 | 8 | (source.HasValue ? 2 : 0), Dest = dest, Source = source ?? default(Native.RECT), Opacity = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, opacity))), Visible = opacity > 0 && dest.Width > 0 && dest.Height > 0 };
            DwmUpdateThumbnailProperties(_t, ref p);
        }
        public Native.POINT SourceSize { get { Native.POINT p; return _t != IntPtr.Zero && DwmQueryThumbnailSourceSize(_t, out p) == 0 ? p : default(Native.POINT); } }
        public void Dispose() { if (_t == IntPtr.Zero) return; DwmUnregisterThumbnail(_t); _t = IntPtr.Zero; Alive--; }
    }

    /// Window facts shared by the previews, the overview and the arranger.
    internal static class Win
    {
        [StructLayout(LayoutKind.Sequential)] public struct Placement { public int Length, Flags, Show; public Native.POINT Min, Max; public Native.RECT Normal; }
        delegate bool EnumProc(IntPtr h, IntPtr l);
        delegate bool MonitorProc(IntPtr m, IntPtr dc, ref Native.RECT r, IntPtr l);
        [DllImport("user32")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc p, IntPtr l);
        [DllImport("user32")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] public static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32", SetLastError = true)] public static extern bool GetWindowPlacement(IntPtr h, ref Placement p);
        [DllImport("user32", SetLastError = true)] public static extern bool SetWindowPlacement(IntPtr h, ref Placement p);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Native.RECT r, int size);

        /// Replaced in tests, which may not take the focus.
        public static Action<IntPtr> Activate = WindowTracker.Activate;

        /// What the user sees of a window, without the invisible resize borders.
        public static Native.RECT Frame(IntPtr h)
        {
            Native.RECT r; if (DwmGetWindowAttribute(h, 9, out r, 16) != 0 || r.Width <= 0 || r.Height <= 0) { Native.GetWindowRect(h, out r); return r; }
            if (!Flat.Contains(h) || IsZoomed(h)) return r; var m = Monitor(Native.MonitorFromWindow(h, 2)).rcMonitor; if (r.Width >= m.Width && r.Height >= m.Height) return r;      // full screen
            int b = 1; if (DwmGetWindowAttribute(h, 37, out b, 4) != 0 || b < 1 || b > 4) b = 1; r.Left += b; r.Top += b; r.Right -= b; r.Bottom -= b; return r;
        }
        /// Windows whose border line is hidden. That line is see-through, so the desktop would shine through where windows meet: it does not count as part of these.
        internal static readonly HashSet<IntPtr> Flat = new HashSet<IntPtr>();
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        /// Visible size, also of a minimized window (then the size it will come back with).
        public static Native.RECT RestingRect(IntPtr h)
        {
            if (!IsIconic(h)) return Frame(h);
            var p = new Placement { Length = Marshal.SizeOf(typeof(Placement)) }; return GetWindowPlacement(h, ref p) ? p.Normal : default(Native.RECT);
        }
        public static double Scale(IntPtr monitor) { uint x, y; return Native.GetDpiForMonitor(monitor, 0, out x, out y) == 0 ? x / 96.0 : 1; }
        public static Native.MONITORINFO Monitor(IntPtr m) { var i = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(m, ref i); return i; }
        public static List<IntPtr> Monitors() { var l = new List<IntPtr>(); EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref Native.RECT r, IntPtr p) => { l.Add(m); return true; }, IntPtr.Zero); return l; }
        /// Every top-level window with its place in the stack, 0 = front.
        public static Dictionary<IntPtr, int> Stack() { var d = new Dictionary<IntPtr, int>(); EnumWindows((h, l) => { d[h] = d.Count; return true; }, IntPtr.Zero); return d; }
    }
}
