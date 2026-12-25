using System;
using System.Linq;

namespace GlassDesktop
{
    /// Bar, dock and shortcuts step aside while one of the chosen programs is in front. UI thread.
    public static class GameMode
    {
        public static bool Active { get; private set; }
        public static event Action Changed;
        /// After every change of the window in front or of the settings. The dock and the bars ask Active when they refresh, so this comes first.
        public static void Update()
        {
            var on = Is(WindowTracker.Foreground?.ExePath, Settings.Current.GameApps); if (on == Active) return; Active = on; Changed?.Invoke();
        }
        internal static bool Is(string exe, System.Collections.Generic.List<string> apps) => !string.IsNullOrEmpty(exe) && apps != null && apps.Contains(exe, StringComparer.OrdinalIgnoreCase);
    }
}
