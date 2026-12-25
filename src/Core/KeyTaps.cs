using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Space on a file, Alt+Tab, Win+D and Win+E, for the one keyboard hook we have. Runs on the hook's thread and must answer at once: Windows waits for it.
    /// Keys are only compared, never kept.
    internal static class KeyTaps
    {
        [StructLayout(LayoutKind.Sequential)] struct GuiInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret; public Native.RECT CaretAt; }
        [DllImport("user32")] static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo i);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
        const int Tab = 9, Esc = 0x1B, Space = 0x20, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, Delete = 0x2E;

        /// Null switches a part off. All run on the ui dispatcher.
        public static volatile Action Look; public static volatile Action LookClose; public static volatile bool LookOpen; public static volatile Action Desk, Files;
        /// Steps through the windows: +1, -1; the arrow keys as (dx, dy); end true = take the chosen one, false = never mind.
        public static volatile Action<int> SwitchStep; public static volatile Action<int, int> SwitchMove; public static volatile Action<bool> SwitchEnd; public static volatile Action SwitchClose;
        static volatile bool _switching; static bool _tabDown, _spaceDown, _escDown, _deskDown, _filesDown; static int _typed;
        public static bool Any => Look != null || SwitchStep != null || Desk != null || Files != null;
        /// The switcher closed by itself (a click).
        public static void SwitchOver() => _switching = false;
        public static void Forget() { _switching = _tabDown = _spaceDown = _escDown = _deskDown = _filesDown = false; }

        internal static Func<int, bool> Held = vk => (GetAsyncKeyState(vk) & 0x8000) != 0; internal static Func<bool> OnFiles = FilesHaveKeys; internal static Action Unmenu = () => WindowsKey.Tap(0xE8);
        /// True: Windows and the app in front do not get this key.
        public static bool Take(int vk, bool up, bool alt, Dispatcher ui)
        {
            void Post(Action a) => ui.BeginInvoke(DispatcherPriority.Input, a);
            // ---- Win+D, alone: with Ctrl it makes a new desktop, with Alt it opens the calendar
            if (vk == 0x44 && WithWin(ref _deskDown, Desk, up, alt, Post)) return true;
            // ---- Win+E, alone as well
            if (vk == 0x45 && WithWin(ref _filesDown, Files, up, alt, Post)) return true;
            // ---- Alt+Tab
            var step = SwitchStep;
            if (step != null)
            {
                if (vk == Tab)
                {
                    if (up) { var was = _tabDown; _tabDown = false; return was; }
                    if ((alt || _switching) && !Held(0x11) && !Held(0x5B) && !Held(0x5C))
                    {
                        // The app in front has seen Alt go down; without another key in between, letting go would open its menu.
                        if (!_switching) { _switching = true; Unmenu(); }
                        _tabDown = true; var by = Held(0x10) ? -1 : 1; Post(() => step(by)); return true;
                    }
                }
                else if (_switching)
                {
                    if (vk == 0x12 || vk == 0xA4 || vk == 0xA5) { if (up) { _switching = false; var end = SwitchEnd; Post(() => end?.Invoke(true)); } return false; }
                    if (vk == Esc) { if (!up) { _switching = false; _escDown = true; var end = SwitchEnd; Post(() => end?.Invoke(false)); } return true; }
                    if (vk >= Left && vk <= Down) { if (!up) { var m = SwitchMove; int dx = vk == Left ? -1 : vk == Right ? 1 : 0, dy = vk == Up ? -1 : vk == Down ? 1 : 0; Post(() => m?.Invoke(dx, dy)); } return true; }
                    if (vk == Delete || vk == 0x57) { if (!up) { var c = SwitchClose; Post(() => c?.Invoke()); } return true; }
                    if (vk == 0x0D || vk == Space) { if (!up) { _switching = false; if (vk == Space) _spaceDown = true; var end = SwitchEnd; Post(() => end?.Invoke(true)); } return true; }
                }
            }
            if (vk == Esc && up && _escDown) { _escDown = false; return true; }

            // ---- quick look
            if (vk == Space && up) { var was = _spaceDown; _spaceDown = false; return was; }
            var look = Look; if (look == null || up) return false;
            if (vk == Space)
            {
                if (_spaceDown) return true;        // held down
                if (alt || Held(0x11) || Held(0x10) || Held(0x5B) || Held(0x5C)) return false;
                // In the middle of typing a name, Space belongs to the name.
                if (!LookOpen && unchecked(Environment.TickCount - _typed) < 1200) { _typed = Environment.TickCount; return false; }
                if (!OnFiles()) return false; _spaceDown = true; Post(look); return true;
            }
            if (vk == Esc && LookOpen && OnFiles()) { _escDown = true; var c = LookClose; Post(() => c?.Invoke()); return true; }
            if ((vk >= 0x30 && vk <= 0x5A || vk >= 0xBA && vk <= 0xE2) && !Held(0x11)) _typed = Environment.TickCount;
            return false;
        }
        /// A key together with the Windows key and nothing else. down remembers that the press was ours, so that its release is too.
        static bool WithWin(ref bool down, Action run, bool up, bool alt, Action<Action> post)
        {
            if (up) { var was = down; down = false; return was; }
            var win = Held(0x5B) || Held(0x5C); if (down && win) return true;      // held down
            down = run != null && win && !alt && !Held(0x11) && !Held(0x10); if (!down) return false; Unmenu(); post(run); return true;
        }
        static string ClassOf(IntPtr h) { var s = new StringBuilder(64); GetClassName(h, s, 64); return s.ToString(); }
        internal static bool IsFiles(string window) => window == "CabinetWClass" || window == "Progman" || window == "WorkerW";
        /// The list of files in an Explorer window or on the desktop has the keyboard, not a text field.
        static bool FilesHaveKeys()
        {
            var f = Native.GetForegroundWindow(); if (f == IntPtr.Zero || !IsFiles(ClassOf(f))) return false;
            var i = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) }; if (!GetGUIThreadInfo(GetWindowThreadProcessId(f, IntPtr.Zero), ref i)) return false;
            var c = ClassOf(i.Focus); return i.MenuOwner == IntPtr.Zero && (c == "DirectUIHWND" || c == "SysListView32");
        }
    }
}
