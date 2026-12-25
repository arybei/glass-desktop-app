using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// After a click on a background app: its Windows menu is moved off the screen, ours shows the same entries, and the choice is handed back to it.
    /// Menus an app draws itself, very long ones and those of apps running as administrator stay as they are. UI thread.
    internal static class AppMenus
    {
        delegate void Ev(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [StructLayout(LayoutKind.Sequential)] struct GuiInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, Moving, Caret; public Native.RECT At; }
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, Ev e, int pid, uint thread, uint flags); [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n); [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint ms, out IntPtr r); [DllImport("user32")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32")] static extern int GetMenuItemCount(IntPtr m); [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetMenuString(IntPtr m, uint i, StringBuilder s, int n, uint f); [DllImport("user32")] static extern uint GetMenuState(IntPtr m, uint i, uint f); [DllImport("user32")] static extern IntPtr GetSubMenu(IntPtr m, int i);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Native.RECT r); [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid); [DllImport("user32")] static extern bool GetGUIThreadInfo(uint t, ref GuiInfo g);
        const int Longest = 22; static readonly Ev OnEvent = Event; static IntPtr _hook, _focus, _root; static uint _thread; static DockMenu _ours; static bool _chosen; static DispatcherTimer _wait; internal static DockMenu Shown => _ours;

        /// The app was just clicked: for three seconds, a menu of it is ours to show.
        public static void Expect(int pid)
        {
            Forget(); if (!Settings.Current.GlassTrayMenus || GameMode.Active) return;
            _hook = SetWinEventHook(6, 7, IntPtr.Zero, OnEvent, pid, 0, 0); _focus = SetWinEventHook(0x8005, 0x8005, IntPtr.Zero, OnEvent, pid, 0, 0);
            _wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; _wait.Tick += (s, e) => { _wait.Stop(); if (_root == IntPtr.Zero) Forget(); }; _wait.Start();
        }
        internal static void Forget() { _wait?.Stop(); if (_hook != IntPtr.Zero) UnhookWinEvent(_hook); if (_focus != IntPtr.Zero) UnhookWinEvent(_focus); _hook = _focus = _root = IntPtr.Zero; _guard?.Stop(); _from.Clear(); ClickAway.Catch(default(System.Windows.Int32Rect), null); var m = _ours; _ours = null; m?.Dismiss(false); }
        static void Event(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
        {
            if (hook != _hook && hook != _focus) return;
            if (ev == 0x8005) { if (h == _top && child > 0) _ours?.Point_(child - 1); return; }
            if (ev == 7) { if (_root != IntPtr.Zero && (h == _root || !IsWindow(_root))) Forget(); return; }
            var name = new StringBuilder(32); GetClassName(h, name, 32); if (name.ToString() != "#32768") return; var items = Items(h); if (items == null) { if (_root != IntPtr.Zero) { See(_root, true); var m = _ours; _ours = null; _chosen = true; ClickAway.Catch(default(System.Windows.Int32Rect), null); m?.Dismiss(false); } return; }
            See(h, false); if (_root == IntPtr.Zero) { _root = h; _thread = thread; } Show(h, items);
        }
        static IntPtr _top;
        /// Making it see-through does not last: Windows takes that back when its own fade ends. So it goes far off every screen, and is looked after while ours is open.
        const int Away = -31000; static readonly Dictionary<IntPtr, Native.RECT> _from = new Dictionary<IntPtr, Native.RECT>(); static DispatcherTimer _guard;
        internal static IEnumerable<IntPtr> Hidden => _from.Keys;
        static void See(IntPtr h, bool on)
        {
            Native.RECT r; if (on) { if (_from.TryGetValue(h, out r)) { _from.Remove(h); SetWindowPos(h, IntPtr.Zero, r.Left, r.Top, 0, 0, 0x15); } return; }
            if (!GetWindowRect(h, out r)) return; if (r.Left > Away + 500) _from[h] = r; SetWindowPos(h, IntPtr.Zero, Away, Away, 0, 0, 0x15);
            if (_guard == null) { _guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; _guard.Tick += (s, e) => { foreach (var w in _from.Keys.ToList()) { Native.RECT n; if (GetWindowRect(w, out n) && n.Left > Away + 500) SetWindowPos(w, IntPtr.Zero, Away, Away, 0, 0, 0x15); } }; } _guard.Start();
        }
        /// Null when it has to be left alone.
        static List<MenuEntry> Items(IntPtr h)
        {
            IntPtr menu; SendMessageTimeout(h, 0x1E1, IntPtr.Zero, IntPtr.Zero, 2, 300, out menu); var n = menu == IntPtr.Zero ? 0 : GetMenuItemCount(menu); if (n < 1 || n > Longest) return null; var all = new List<MenuEntry>(); var look = new MenuLook(h, menu);
            for (uint i = 0; i < n; i++)
            {
                var state = GetMenuState(menu, i, 0x400); var sub = GetSubMenu(menu, (int)i) != IntPtr.Zero; if (!sub && (state & 0x800) != 0) { all.Add(new MenuEntry()); continue; }
                var s = new StringBuilder(260); GetMenuString(menu, i, s, 260, 0x400); var text = s.ToString().Split('\t')[0].Replace("&&", "\u0001").Replace("&", "").Replace('\u0001', '&').Trim(); if (text.Length == 0 || !sub && (state & 0x100) != 0) return null;
                var at = (int)i; all.Add(new MenuEntry { Text = text, Off = (state & 3) != 0, Ticked = (state & 8) != 0, Sub = sub, Leaves = true, Strong = (state & 0x1000) != 0, Picture = look.Of(i), Run = () => Choose(h, at) });
            }
            return all;
        }
        static void Show(IntPtr h, List<MenuEntry> items)
        {
            _top = h; Native.POINT p; if (AtForTest != null) p = AtForTest.Value; else Native.GetCursorPos(out p); double s; var m = Native.Area(Native.MonitorFromPoint(p, 2), out s); var below = p.Y < m.Top + m.Height / 2; _chosen = false; if (_ours != null) { p = _at; below = _below; } _at = p; _below = below;
            var old = _ours; var ours = _ours = new DockMenu(items, p.X, below ? p.Y + 4 * s : p.Y - 4 * s, false) { Below = below }; old?.Dismiss(false); // A chosen row closes the menu before it runs, so look a moment later.
            ours.Closed += (o, e) => ours.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (_ours != ours) return; ClickAway.Catch(default(System.Windows.Int32Rect), null); if (_chosen) return; _ours = null; Cancel(); Forget(); })); ours.Show(); ClickAway.Catch(ours.Bounds, ours.Press);
        }
        static Native.POINT _at; static bool _below; internal static Native.POINT? AtForTest;
        static void Cancel() { var g = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) }; if (_root != IntPtr.Zero && GetGUIThreadInfo(_thread, ref g) && g.MenuOwner != IntPtr.Zero) PostMessage(g.MenuOwner, 0x1F, IntPtr.Zero, IntPtr.Zero); }
        static void Choose(IntPtr h, int at)
        {
// Marked and then Enter, both as messages to the menu itself: the way of screen readers is a real click, which lands on whatever lies at that place.
            _chosen = true; IntPtr r; SendMessageTimeout(h, 0x1E5, (IntPtr)at, IntPtr.Zero, 2, 300, out r); PostMessage(h, 0x100, (IntPtr)13, (IntPtr)0x1C0001); PostMessage(h, 0x101, (IntPtr)13, unchecked((IntPtr)(int)0xC01C0001));
        }
    }
}
