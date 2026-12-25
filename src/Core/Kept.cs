using System;
using System.Collections.Generic;

namespace GlassDesktop
{
    /// The windows that stay when the user clicks elsewhere: in front of everything, except of an app that fills their screen.
    internal static class Kept
    {
        static readonly List<GlassWindow> All = new List<GlassWindow>(), Under = new List<GlassWindow>(); static bool _on;
        public static bool Any => All.Count > 0;
        /// Call once, in the constructor.
        public static void Add(GlassWindow w)
        {
            if (!_on) { _on = true; WindowTracker.Changed += Look; }
            w.IsVisibleChanged += (s, e) => { All.Remove(w); Under.Remove(w); if (w.IsVisible) All.Add(w); }; w.Closed += (s, e) => { All.Remove(w); Under.Remove(w); }; w.Activated += (s, e) => { if (Under.Remove(w)) w.KeepInFront(true); };
        }
        static void Look() { foreach (var w in All.ToArray()) { var under = !w.IsActive && Filled(w.Screen); if (under == Under.Contains(w)) continue; if (under) Under.Add(w); else Under.Remove(w); w.KeepInFront(!under); } }
        static bool Filled(IntPtr screen) { for (var i = 0; i < 8; i++) if (WindowTracker.FullScreenOn(i)) { var f = WindowTracker.FrontOn(i); if (f != null && Native.MonitorFromWindow(f.Handle, 2) == screen) return true; } return false; }
    }
}
