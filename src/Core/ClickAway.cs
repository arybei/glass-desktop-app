using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Closes our panels when the user clicks anywhere else or goes to another window. "Deactivated" is not enough for that: when Windows
    /// refuses us the keyboard on opening, the panel is never active and so is never deactivated either. The mouse hook exists only while a panel is open.
    public static class ClickAway
    {
        [StructLayout(LayoutKind.Sequential)] struct MSLL { public Native.POINT At; public int Data, Flags, Time; public IntPtr Extra; }
        delegate IntPtr HookProc(int code, IntPtr w, ref MSLL m);
        delegate void EventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [DllImport("user32")] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint thread);
        [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, ref MSLL m);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
        [DllImport("user32")] static extern IntPtr WindowFromPoint(Native.POINT p);
        [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, EventProc p, int pid, int thread, uint flags);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr h);
        static readonly HookProc Proc = Hook; static readonly EventProc OnFront = Front; static readonly int Me = Process.GetCurrentProcess().Id;
        static readonly Dictionary<Window, Action> Open = new Dictionary<Window, Action>(); static Dispatcher _ui, _thread; static IntPtr _hook, _front;

        /// UI thread. `dismiss` runs on every click outside our own windows and every change to a foreign window, while `w` is visible.
        /// Clicks on other windows of ours are theirs to handle.
        public static void Watch(Window w, Action dismiss)
        {
            void Update() { if (w.IsVisible) Open[w] = dismiss; else Open.Remove(w); Arm(); }
            w.IsVisibleChanged += (s, e) => Update(); w.Closed += (s, e) => { Open.Remove(w); Arm(); }; if (w.IsVisible) Update();
        }
        static void Arm()
        {
            if (_ui == null) _ui = Dispatcher.CurrentDispatcher; var on = Open.Count > 0; if (on == (_thread != null)) return;
            if (!on) { var t = _thread; _thread = null; t.InvokeShutdown(); UnhookWinEvent(_front); return; }
            _front = SetWinEventHook(3, 3, IntPtr.Zero, OnFront, 0, 0, 2);      // foreground changes, not our own
            var ready = new ManualResetEventSlim();
            var th = new Thread(() => { _thread = Dispatcher.CurrentDispatcher; var h = _hook = SetWindowsHookEx(14, Proc, GetModuleHandle(null), 0); ready.Set(); Dispatcher.Run(); UnhookWindowsHookEx(h); }) { IsBackground = true, Name = "Click away", Priority = ThreadPriority.Highest };
            th.Start(); ready.Wait();
        }
        sealed class Catcher { public System.Windows.Int32Rect In; public Action<Native.POINT> Then; } static volatile Catcher _catch; static int _held;
        /// Clicks in this part of the screen never reach Windows, "then" gets the place on release (UI thread). For copies of app menus: Windows closes the app's menu on any click it sees. Null ends it.
        internal static void Catch(System.Windows.Int32Rect r, Action<Native.POINT> then) => _catch = then == null ? null : new Catcher { In = r, Then = then };
        static IntPtr Hook(int code, IntPtr w, ref MSLL m)
        {
            if (code >= 0)
            {
                var what = (int)w; var c = _catch; var p = m.At; bool down = what == 0x201 || what == 0x204, up = what == 0x202 || what == 0x205, inside = c != null && p.X >= c.In.X && p.X < c.In.X + c.In.Width && p.Y >= c.In.Y && p.Y < c.In.Y + c.In.Height; var key = what == 0x201 || what == 0x202 ? 1 : 2;
                if (down && inside) { _held |= key; return (IntPtr)1; }
                if (up && (_held & key) != 0) { _held &= ~key; if (inside) _ui.BeginInvoke(new Action(() => c.Then(p))); return (IntPtr)1; }
            }
            int msg = (int)w; if (code == 0 && !DeafForTest && (msg == 0x201 || msg == 0x204 || msg == 0x207 || msg == 0x20B) && !Ours(WindowFromPoint(m.At))) { LastForTest = "a click elsewhere"; _ui.BeginInvoke(DispatcherPriority.Input, new Action(Dismiss)); }
            return CallNextHookEx(_hook, code, w, ref m);
        }
        static void Front(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
        {
            // A panel that has just opened may still be waiting for the keyboard: only a window that really is in front now counts.
            if (h != IntPtr.Zero && !DeafForTest && !Ours(h) && Native.GetForegroundWindow() == h && !StayInFront.Undo(h)) { LastForTest = "another window came to the front"; foreach (var p in Open.ToList()) p.Value(); }
        }
        static bool Ours(IntPtr h) { int pid; GetWindowThreadProcessId(h, out pid); return pid == Me; }
        internal static void Dismiss() { foreach (var a in Open.Values.ToList()) a(); }
        internal static string LastForTest = "";
        /// The user goes on working while tests run.
        internal static bool DeafForTest;
        internal static bool ArmedForTest => _thread != null;
    }
}
