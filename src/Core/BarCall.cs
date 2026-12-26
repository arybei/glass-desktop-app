using System;

namespace GlassDesktop
{
    /// While Start is open over a full-screen window, bar and dock of that monitor come along. Not in chosen games: there the Windows key is not ours. UI thread.
    internal static class BarCall
    {
        static int _at = -1;
        public static bool On(int monitor) => monitor >= 0 && monitor == _at;
        public static bool Any => _at >= 0;
        public static event Action Changed;
        /// Number of the monitor as in Native.Monitors, -1 = none.
        public static void Set(int monitor) { if (monitor == _at) return; _at = monitor; Changed?.Invoke(); }
    }
}
