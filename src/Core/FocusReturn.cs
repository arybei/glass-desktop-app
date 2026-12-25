using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GlassDesktop
{
    /// Gives the keyboard back to the window the user was in, after one of our own windows closes. UI thread.
    public static class FocusReturn
    {
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetShellWindow();
        [DllImport("user32")] static extern IntPtr GetLastActivePopup(IntPtr h);
        [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        static readonly int Me = Process.GetCurrentProcess().Id;
        static IntPtr _before;

        /// Call before showing a window that takes the keyboard. Exact, so a dialog gets it back and not its blocked owner.
        public static void Remember() { var h = Native.GetForegroundWindow(); if (h != IntPtr.Zero && !Ours(h)) _before = h; }
        public static void Now()
        {
            if (!Ours(Native.GetForegroundWindow())) return;    // the user already went somewhere else
            var h = _before;
            if (!Usable(h)) { var w = WindowTracker.Foreground; h = w == null ? IntPtr.Zero : GetLastActivePopup(w.Handle); }
            SetForegroundWindow(Usable(h) ? h : GetShellWindow());
        }
        [DllImport("user32")] static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32")] static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr none);
        [DllImport("user32")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
        [DllImport("kernel32")] static extern uint GetCurrentThreadId();
        /// Makes our window the foreground one, also when Windows refuses the plain request. False when it still is not.
        public static bool Take(IntPtr mine)
        {
            SetForegroundWindow(mine);
            var front = Native.GetForegroundWindow();
            if (front != mine && front != IntPtr.Zero && !IsHungAppWindow(front))
            {
                uint me = GetCurrentThreadId(), other = GetWindowThreadProcessId(front, IntPtr.Zero);
                if (other != 0 && other != me && AttachThreadInput(me, other, true))
                    try { BringWindowToTop(mine); SetForegroundWindow(mine); } finally { AttachThreadInput(me, other, false); }
            }
            return Native.GetForegroundWindow() == mine;
        }
        static bool Ours(IntPtr h) { int pid; GetWindowThreadProcessId(h, out pid); return pid == Me; }
        static bool Usable(IntPtr h) { int cloaked; return h != IntPtr.Zero && IsWindowVisible(h) && IsWindowEnabled(h) && !IsIconic(h) && !Ours(h) && !(DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0); }
    }
}
