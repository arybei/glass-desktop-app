using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GlassDesktop
{
    /// Windows that blink in the taskbar because they want the user. Kept until such a window is used or closed. UI thread.
    internal static class Attention
    {
        [DllImport("user32")] static extern bool RegisterShellHookWindow(IntPtr h);
        [DllImport("user32")] static extern bool DeregisterShellHookWindow(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        static HwndSource _ear; static int _msg; internal static readonly HashSet<IntPtr> Wanted = new HashSet<IntPtr>(); public static event Action Changed;
        public static bool Wants(IntPtr h) => Wanted.Contains(h);
        public static void Follow()
        {
            var on = Settings.Current.DockReacts; if (on == (_ear != null)) return; if (!on) { Stop(); Changed?.Invoke(); return; }
            _ear = new HwndSource(new HwndSourceParameters("Attention") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080 }); _msg = RegisterWindowMessage("SHELLHOOK");
            _ear.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool done) => { if (msg == _msg && ((long)w & 0xFFFF) == 0x8006) Flash(l); return IntPtr.Zero; }); if (!RegisterShellHookWindow(_ear.Handle)) Log.Write("attention: refused"); WindowTracker.Changed += Used;
        }
        public static void Stop() { if (_ear == null) return; WindowTracker.Changed -= Used; DeregisterShellHookWindow(_ear.Handle); _ear.Dispose(); _ear = null; Wanted.Clear(); }
        internal static void Flash(IntPtr h) { if (WindowTracker.Foreground?.Handle == h || !Wanted.Add(h)) return; Changed?.Invoke(); }
        static void Used() { var f = WindowTracker.Foreground?.Handle ?? IntPtr.Zero; if (Wanted.RemoveWhere(h => h == f || !IsWindowVisible(h)) > 0) Changed?.Invoke(); }
    }
}
