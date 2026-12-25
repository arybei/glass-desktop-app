using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// While we press something inside another app, that app may come to the front by itself. Our panel would take that for the user going
    /// there, and close under their hand. Between Begin and a moment after it, such a change is undone and nothing closes.
    internal static class StayInFront
    {
        [DllImport("user32")] static extern bool LockSetForegroundWindow(uint code);
        [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, int what);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h, int how);
        internal static Func<IntPtr, bool> Take = FocusReturn.Take;
        static readonly object Lock = new object(); static int _pid, _until; static bool _on, _small; static IntPtr _mine, _target, _above;
        const int Ms = 1200; internal static bool Locked;

        /// Something of ours is being done in another app right now.
        public static bool Active { get { lock (Lock) return _on && unchecked(Environment.TickCount - _until) < 0; } }
        /// Any thread. target: the window we are about to press something in.
        public static void Begin(IntPtr target)
        {
            int pid, me; var front = Native.GetForegroundWindow(); GetWindowThreadProcessId(target, out pid); GetWindowThreadProcessId(front, out me);
            if (target == IntPtr.Zero || me != Me) return;      // our panel is not in front, so it cannot lose that place
            lock (Lock)
            {
                // During a drag the steps overlap: where the window was before the first one is what counts.
                if (!(_on && _target == target && unchecked(Environment.TickCount - _until) < 0)) { _target = target; _pid = pid; _mine = front; _above = GetWindow(target, 3); _small = IsIconic(target); }
                _on = true; _until = unchecked(Environment.TickCount + Ms);
            }
            Locked = LockSetForegroundWindow(1);
        }
        public static void End() { LockSetForegroundWindow(2); }
        static readonly int Me = System.Diagnostics.Process.GetCurrentProcess().Id;

        /// UI thread: a foreign window came to the front. True when it was that app reacting to us; then it is put back.
        public static bool Undo(IntPtr h)
        {
            int pid; GetWindowThreadProcessId(h, out pid); IntPtr mine, target, above; bool small;
            lock (Lock) { if (!_on || pid != _pid || unchecked(Environment.TickCount - _until) >= 0) return false; mine = _mine; target = _target; above = _above; small = _small; }
            if (!Take(mine)) Log.Write("panel could not keep the keyboard");
            if (small) ShowWindowAsync(target, 7);                                      // minimised, without activating the next one
            else if (above != IntPtr.Zero) Native.SetWindowPos(target, above, 0, 0, 0, 0, 0x4013);      // back below the window it was under
            return true;
        }
    }
}
