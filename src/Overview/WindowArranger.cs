using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace GlassDesktop
{
    public enum Spot { Left, Right, Top, Bottom, TopLeft, TopRight, BottomLeft, BottomRight, Full, Centre, Restore }

    /// Moves a window to a part of its monitor. UI thread.
    public static class WindowArranger
    {
        sealed class Before { public uint Pid; public Win.Placement Place; public Native.RECT Rect, Set; public bool Zoomed, Edge; }
        static readonly Dictionary<IntPtr, Before> Known = new Dictionary<IntPtr, Before>();
        const int WS_THICKFRAME = 0x40000;

        /// The place inside a work area. Centre keeps the size, as far as it fits.
        internal static Native.RECT Target(Native.RECT a, Spot s, int w, int h)
        {
            int mx = a.Left + a.Width / 2, my = a.Top + a.Height / 2; var r = a;
            if (s == Spot.Centre || s == Spot.Restore)
            {
                w = Math.Min(w, a.Width); h = Math.Min(h, a.Height); r.Left = a.Left + (a.Width - w) / 2; r.Top = a.Top + (a.Height - h) / 2; r.Right = r.Left + w; r.Bottom = r.Top + h; return r;
            }
            if (s == Spot.Left || s == Spot.TopLeft || s == Spot.BottomLeft) r.Right = mx;
            if (s == Spot.Right || s == Spot.TopRight || s == Spot.BottomRight) r.Left = mx;
            if (s == Spot.Top || s == Spot.TopLeft || s == Spot.TopRight) r.Bottom = my;
            if (s == Spot.Bottom || s == Spot.BottomLeft || s == Spot.BottomRight) r.Top = my;
            return r;
        }
        /// A window that did not take the size keeps to the side it was sent to, and inside the work area with its title bar.
        internal static Native.POINT Anchor(Native.RECT a, Native.RECT t, Spot s, int w, int h)
        {
            bool right = s == Spot.Right || s == Spot.TopRight || s == Spot.BottomRight, bottom = s == Spot.Bottom || s == Spot.BottomLeft || s == Spot.BottomRight, middle = s == Spot.Full || s == Spot.Centre;
            int x = right ? t.Right - w : middle || s == Spot.Top || s == Spot.Bottom ? t.Left + (t.Width - w) / 2 : t.Left, y = bottom ? t.Bottom - h : middle || s == Spot.Left || s == Spot.Right ? t.Top + (t.Height - h) / 2 : t.Top;
            return new Native.POINT { X = Math.Max(a.Left, Math.Min(x, a.Right - w)), Y = Math.Max(a.Top, Math.Min(y, a.Bottom - h)) };
        }

        /// There is an earlier place to go back to.
        public static bool CanRestore(IntPtr hwnd) => Find(hwnd) != null;
        /// Still where Arrange put it, against an edge.
        internal static bool Stands(IntPtr h) { var b = Find(h); if (b == null || !b.Edge) return false; if (Win.IsIconic(h)) return true; Native.RECT r; Native.GetWindowRect(h, out r); return Same(r, b.Set); }
        static Before Find(IntPtr h) { Before b; uint pid; Win.GetWindowThreadProcessId(h, out pid); return Known.TryGetValue(h, out b) && b.Pid == pid && Win.IsWindow(h) ? b : null; }
        static bool Same(Native.RECT a, Native.RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

        /// False when the window is gone, hangs or refuses (one that runs as administrator does).
        public static bool Arrange(IntPtr hwnd, Spot spot)
        {
            if (!Win.IsWindow(hwnd) || Win.IsHungAppWindow(hwnd)) { Log.Write("arrange: window gone or not responding"); return false; }
            foreach (var k in Known.Keys.Where(k => !Win.IsWindow(k)).ToList()) Known.Remove(k);
            var old = Find(hwnd); if (spot == Spot.Restore) return old != null && Back(hwnd, old);

            Native.RECT now; Native.GetWindowRect(hwnd, out now); bool zoomed = Win.IsZoomed(hwnd), iconic = Win.IsIconic(hwnd);
            var place = new Win.Placement { Length = Marshal.SizeOf(typeof(Win.Placement)) }; if (!Win.GetWindowPlacement(hwnd, ref place)) return Refused();
            var mon = Win.Monitor(Native.MonitorFromWindow(hwnd, 2));
            if (zoomed || iconic)
            {
                // In one step to a normal window that is about right already; the exact move follows below.
                var p = place; p.Show = 4; p.Flags = 0; int dx = mon.rcWork.Left - mon.rcMonitor.Left, dy = mon.rcWork.Top - mon.rcMonitor.Top;
                if (spot != Spot.Centre && Resizable(hwnd)) { p.Normal = Target(mon.rcWork, spot, 0, 0); p.Normal.Left -= dx; p.Normal.Right -= dx; p.Normal.Top -= dy; p.Normal.Bottom -= dy; }
                if (!Win.SetWindowPlacement(hwnd, ref p)) return Refused();
            }
            var edge = spot != Spot.Centre && WindowZones.Running && Resizable(hwnd); if (edge) WindowZones.Corners(hwnd, true); var f = Win.Frame(hwnd); var to = Target(mon.rcWork, spot, f.Width, f.Height);
            if (!Move(hwnd, mon.rcWork, to, spot)) return false;
            // Arranging twice still goes back to where the user had it; a move by hand in between starts anew.
            uint pid; Win.GetWindowThreadProcessId(hwnd, out pid);
            if (old == null || zoomed || iconic || !Same(old.Set, now)) old = new Before { Pid = pid, Place = place, Rect = now, Zoomed = zoomed || (iconic && (place.Flags & 2) != 0) };
            if (iconic) { old.Rect = place.Normal; old.Rect.Left += mon.rcWork.Left - mon.rcMonitor.Left; old.Rect.Right += mon.rcWork.Left - mon.rcMonitor.Left; old.Rect.Top += mon.rcWork.Top - mon.rcMonitor.Top; old.Rect.Bottom += mon.rcWork.Top - mon.rcMonitor.Top; }
            Native.GetWindowRect(hwnd, out old.Set); old.Edge = edge; Known[hwnd] = old; return true;
        }
        /// Fills a rectangle on a monitor, also with a maximized window or one from another monitor.
        internal static bool Put(IntPtr h, IntPtr monitor, Native.RECT to)
        {
            var mon = Win.Monitor(monitor);
            if (Win.IsZoomed(h))
            {
                var p = new Win.Placement { Length = Marshal.SizeOf(typeof(Win.Placement)) }; if (!Win.GetWindowPlacement(h, ref p)) return Refused(); int dx = mon.rcWork.Left - mon.rcMonitor.Left, dy = mon.rcWork.Top - mon.rcMonitor.Top;
                p.Show = 4; p.Flags = 0; p.Normal = to; p.Normal.Left -= dx; p.Normal.Right -= dx; p.Normal.Top -= dy; p.Normal.Bottom -= dy; if (!Win.SetWindowPlacement(h, ref p)) return Refused();
            }
            return Move(h, mon.rcWork, to, Spot.TopLeft);
        }
        internal static bool Resizable(IntPtr h) => (Native.GetWindowLong(h, Native.GWL_STYLE) & WS_THICKFRAME) != 0;
        static bool Refused() { Log.Write("arrange refused: " + Marshal.GetLastWin32Error()); return false; }

        static bool Move(IntPtr h, Native.RECT area, Native.RECT to, Spot spot)
        {
            const uint f = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE;
            if (Resizable(h) && spot != Spot.Centre)
                for (var pass = 0; pass < 4; pass++)        // the borders are only right after the first move when it was maximized, and a screen with another scale makes it resize itself
                {
                    Native.RECT w; Native.GetWindowRect(h, out w); var v = Win.Frame(h); if (Same(v, to)) return true;
                    if (!Native.SetWindowPos(h, IntPtr.Zero, to.Left - (v.Left - w.Left), to.Top - (v.Top - w.Top), to.Width + (w.Width - v.Width), to.Height + (w.Height - v.Height), f)) return Refused();
                }
            var got = Win.Frame(h); if (Same(got, to)) return true;
            Native.RECT win; Native.GetWindowRect(h, out win); var at = Anchor(area, to, spot, got.Width, got.Height);
            return Native.SetWindowPos(h, IntPtr.Zero, at.X - (got.Left - win.Left), at.Y - (got.Top - win.Top), 0, 0, f | Native.SWP_NOSIZE) || Refused();
        }
        static bool Back(IntPtr h, Before b)
        {
            bool ok;
            if (b.Zoomed) { b.Place.Show = 3; b.Place.Flags = 0; ok = Win.SetWindowPlacement(h, ref b.Place); }
            else
            {
                if (Win.IsZoomed(h) || Win.IsIconic(h)) Win.ShowWindow(h, 4);
                ok = Native.SetWindowPos(h, IntPtr.Zero, b.Rect.Left, b.Rect.Top, b.Rect.Width, b.Rect.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            }
            if (!ok) return Refused(); Known.Remove(h); return true;
        }
    }
}
