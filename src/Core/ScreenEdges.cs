using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Notices the pointer resting in a corner or at the top edge. Looks ten times a second, and only while one of the two is in use.
    public static class ScreenEdges
    {
        [DllImport("user32")] static extern short GetAsyncKeyState(int k);
        static DispatcherTimer _timer; static int _corner = -1, _ticks; static bool _spent;
        /// 0..3: top left, top right, bottom left, bottom right.
        public static event Action<int> Corner;
        /// Every look, for the bar that hides itself.
        public static event Action<Native.POINT> Looked;
        const int Rest = 3;     // looks in a row, about a third of a second

        /// UI thread, after the settings changed.
        public static void Update()
        {
            var on = Settings.Current.TopBarHides; for (var k = 0; k < 4; k++) on |= Settings.CornerAt(k) != ""; on &= !GameMode.Active;      // nothing listens during a game
            if (_timer == null) { if (!on) return; _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) }; _timer.Tick += (s, e) => { Native.POINT p; if (Native.GetCursorPos(out p)) Look(p, GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0); }; }
            if (on) _timer.Start(); else _timer.Stop();
        }
        public static void Stop() => _timer?.Stop();
        internal static void Look(Native.POINT p, bool pressed)
        {
            Looked?.Invoke(p);
            var k = CornerOf(p); if (k != _corner) { _corner = k; _ticks = 0; _spent = false; }
            if (k < 0 || _spent) return; if (pressed) { _spent = true; return; }      // dragging something there means something else
            if (++_ticks >= Rest) { _spent = true; if (Settings.CornerAt(k) != "") Corner?.Invoke(k); }
        }
        static int CornerOf(Native.POINT p)
        {
            double s; var m = Native.Area(Native.MonitorFromPoint(p, 2), out s); bool left = p.X <= m.Left + 1, right = p.X >= m.Right - 2, top = p.Y <= m.Top + 1, bottom = p.Y >= m.Bottom - 2;
            if (!(left || right) || !(top || bottom)) return -1;
            // Where the next monitor begins, the pointer only passes through.
            if (Native.MonitorFromPoint(new Native.POINT { X = left ? m.Left - 5 : m.Right + 5, Y = p.Y }, 0) != IntPtr.Zero) return -1;
            return (top ? 0 : 2) + (right ? 1 : 0);
        }
    }
}
