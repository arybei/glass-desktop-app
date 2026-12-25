using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Tells when the Windows key was pressed and let go on its own, and keeps the Windows Start menu from opening then.
    /// Combinations such as Win+E or Win+L are untouched. It only ever compares keys with the Windows key; nothing is kept or logged.
    public static class WindowsKey
    {
        [StructLayout(LayoutKind.Sequential)] struct KBD { public int Vk, Scan, Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public int Type; int _pad; public ushort Vk, Scan; public uint Flags; public int Time; int _pad2; public IntPtr Extra; long _rest; }
        delegate IntPtr HookProc(int code, IntPtr w, ref KBD k);
        [DllImport("user32", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint thread);
        [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, ref KBD k);
        [DllImport("user32", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] i, int size);
        [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
        const int LWin = 0x5B, RWin = 0x5C, Unused = 0xE8; const uint Up = 2, Extended = 1;
        static readonly IntPtr Mine = new IntPtr(0x47443031);       // marks key presses of our own

        static readonly HookProc Proc = Hook;       // the hook keeps only a native pointer
        static Dispatcher _thread; static IntPtr _hook; static Action _pressed; static Action<int> _volume; static Dispatcher _ui; static bool _held, _alone, _mute;

        /// Both run on the ui dispatcher. pressed: the Windows key alone. volume: a volume key, -1, +1 or 0 for mute; Windows then does not see it.
        /// Null leaves the key to Windows; with both null nothing is hooked.
        public static void Listen(Dispatcher ui, Action pressed, Action<int> volume)
        {
            _ui = ui; _pressed = pressed; _volume = volume; if (pressed == null && volume == null && !KeyTaps.Any) { Stop(); return; } if (_thread != null) return;
            var ready = new ManualResetEventSlim();
            // A thread of its own: Windows waits for this hook on every key press, so it must never sit behind our drawing.
            var t = new Thread(() =>
            {
                _thread = Dispatcher.CurrentDispatcher;
                _hook = SetWindowsHookEx(13, Proc, GetModuleHandle(null), 0); if (_hook == IntPtr.Zero) Log.Write("windows key: " + Marshal.GetLastWin32Error());
                ready.Set(); Dispatcher.Run();
                if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero;
            }) { IsBackground = true, Name = "Windows key", Priority = ThreadPriority.Highest };
            t.Start(); ready.Wait();
        }
        public static void Stop() { var t = _thread; _thread = null; _held = _alone = false; KeyTaps.Forget(); if (t != null) { t.InvokeShutdown(); } }

        static IntPtr Hook(int code, IntPtr w, ref KBD k)
        {
            if (code == 0 && k.Extra != Mine)
            {
                var up = (k.Flags & 0x80) != 0;
                var v = _volume; if (v != null && k.Vk >= 0xAD && k.Vk <= 0xAF)
                {
                    // Holding mute must not flip it over and over.
                    if (k.Vk == 0xAD) { if (up) _mute = false; else if (_mute) return new IntPtr(1); else _mute = true; }
                    if (!up) { var step = k.Vk == 0xAD ? 0 : k.Vk == 0xAE ? -1 : 1; _ui.BeginInvoke(DispatcherPriority.Input, new Action(() => v(step))); }
                    return new IntPtr(1);
                }
                if (KeyTaps.Take(k.Vk, up, (k.Flags & 0x20) != 0, _ui)) { _alone = false; return new IntPtr(1); }
                var pressed = _pressed; if (pressed == null) { }
                else if (k.Vk == LWin || k.Vk == RWin)
                {
                    // After Win+L the release never arrives, so also believe Windows when it says the key was up until now.
                    if (!up) { if (!_held || (GetAsyncKeyState(k.Vk) & 0x8000) == 0) _alone = true; _held = true; }
                    else
                    {
                        var alone = _held && _alone; _held = _alone = false;
                        if (alone && Release((ushort)k.Vk)) { _ui.BeginInvoke(DispatcherPriority.Input, pressed); return new IntPtr(1); }
                    }
                }
                else if (!up) _alone = false;
            }
            return CallNextHookEx(_hook, code, w, ref k);
        }
        /// Replaces the release with "unused key, then release": Windows then takes it for a combination and leaves Start closed.
        static bool Release(ushort win)
        {
            var i = new[] { Key(Unused, 0), Key(Unused, Up), Key(win, Up | Extended) };
            return SendInput(3, i, Marshal.SizeOf(typeof(INPUT))) == 3;
        }
        static INPUT Key(ushort vk, uint flags) => new INPUT { Type = 1, Vk = vk, Flags = flags, Extra = Mine };
        /// Presses the Windows key, with another key or alone (0), for Windows itself.
        public static void Press(ushort with)
        {
            var i = with == 0 ? new[] { Key(LWin, Extended), Key(LWin, Up | Extended) } : new[] { Key(LWin, Extended), Key(with, 0), Key(with, Up), Key(LWin, Up | Extended) };
            SendInput((uint)i.Length, i, Marshal.SizeOf(typeof(INPUT)));
        }
        /// Presses and releases one key.
        internal static void Tap(ushort vk) { var i = new[] { Key(vk, 0), Key(vk, Up) }; SendInput(2, i, Marshal.SizeOf(typeof(INPUT))); }
        /// Ctrl+V for the window that has the keyboard.
        public static void Paste() { var i = new[] { Key(0x11, 0), Key(0x56, 0), Key(0x56, Up), Key(0x11, Up) }; SendInput((uint)i.Length, i, Marshal.SizeOf(typeof(INPUT))); }
        internal static int InputSize => Marshal.SizeOf(typeof(INPUT));
    }
}
