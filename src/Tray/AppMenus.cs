using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// After a click on a background app: its Windows menu is made invisible, ours shows the same entries, and the choice is handed back the way screen readers do it.
    /// Menus an app draws itself, very long ones and those of apps running as administrator stay as they are. UI thread.
    internal static class AppMenus
    {
        delegate void Ev(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [StructLayout(LayoutKind.Sequential)] struct GuiInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, Moving, Caret; public Native.RECT At; }
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, Ev e, int pid, uint thread, uint flags); [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n); [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint ms, out IntPtr r); [DllImport("user32")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32")] static extern int GetMenuItemCount(IntPtr m); [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetMenuString(IntPtr m, uint i, StringBuilder s, int n, uint f); [DllImport("user32")] static extern uint GetMenuState(IntPtr m, uint i, uint f); [DllImport("user32")] static extern IntPtr GetSubMenu(IntPtr m, int i);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i); [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v); [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte a, uint f);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid); [DllImport("user32")] static extern bool GetGUIThreadInfo(uint t, ref GuiInfo g);
        [DllImport("oleacc")] static extern int AccessibleObjectFromWindow(IntPtr h, uint id, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        const int Longest = 22; static readonly Ev OnEvent = Event; static IntPtr _hook, _focus, _root; static uint _thread; static DockMenu _ours; static bool _chosen; static DispatcherTimer _wait; internal static DockMenu Shown => _ours;

        /// The app was just clicked: for three seconds, a menu of it is ours to show.
        public static void Expect(int pid)
        {
            Forget(); if (!Settings.Current.GlassTrayMenus || GameMode.Active) return;
            _hook = SetWinEventHook(6, 7, IntPtr.Zero, OnEvent, pid, 0, 0); _focus = SetWinEventHook(0x8005, 0x8005, IntPtr.Zero, OnEvent, pid, 0, 0);
            _wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; _wait.Tick += (s, e) => { _wait.Stop(); if (_root == IntPtr.Zero) Forget(); }; _wait.Start();
        }
        internal static void Forget() { _wait?.Stop(); if (_hook != IntPtr.Zero) UnhookWinEvent(_hook); if (_focus != IntPtr.Zero) UnhookWinEvent(_focus); _hook = _focus = _root = IntPtr.Zero; var m = _ours; _ours = null; m?.Dismiss(false); }
        static void Event(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
        {
            if (hook != _hook && hook != _focus) return;
            if (ev == 0x8005) { if (h == _top && child > 0) _ours?.Point_(child - 1); return; }
            if (ev == 7) { if (_root != IntPtr.Zero && (h == _root || !IsWindow(_root))) Forget(); return; }
            var name = new StringBuilder(32); GetClassName(h, name, 32); if (name.ToString() != "#32768") return; var items = Items(h); if (items == null) { if (_root != IntPtr.Zero) { See(_root, true); var m = _ours; _ours = null; _chosen = true; m?.Dismiss(false); } return; }
            See(h, false); if (_root == IntPtr.Zero) { _root = h; _thread = thread; } Show(h, items);
        }
        static IntPtr _top;
        static void See(IntPtr h, bool on) { SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80000); SetLayeredWindowAttributes(h, 0, on ? (byte)255 : (byte)0, 2); }
        /// Null when it has to be left alone.
        static List<MenuEntry> Items(IntPtr h)
        {
            IntPtr menu; SendMessageTimeout(h, 0x1E1, IntPtr.Zero, IntPtr.Zero, 2, 300, out menu); var n = menu == IntPtr.Zero ? 0 : GetMenuItemCount(menu); if (n < 1 || n > Longest) return null; var all = new List<MenuEntry>();
            for (uint i = 0; i < n; i++)
            {
                var state = GetMenuState(menu, i, 0x400); var sub = GetSubMenu(menu, (int)i) != IntPtr.Zero; if (!sub && (state & 0x800) != 0) { all.Add(new MenuEntry()); continue; }
                var s = new StringBuilder(260); GetMenuString(menu, i, s, 260, 0x400); var text = s.ToString().Split('\t')[0].Replace("&&", "\u0001").Replace("&", "").Replace('\u0001', '&').Trim(); if (text.Length == 0 || !sub && (state & 0x100) != 0) return null;
                var at = (int)i; all.Add(new MenuEntry { Text = text, Off = (state & 3) != 0, Ticked = (state & 8) != 0, Sub = sub, Leaves = true, Run = () => Choose(h, at) });
            }
            return all;
        }
        static void Show(IntPtr h, List<MenuEntry> items)
        {
            _top = h; Native.POINT p; Native.GetCursorPos(out p); double s; var m = Native.Area(Native.MonitorFromPoint(p, 2), out s); var below = p.Y < m.Top + m.Height / 2; _chosen = false; if (_ours != null) { p = _at; below = _below; } _at = p; _below = below;
            var old = _ours; var ours = _ours = new DockMenu(items, p.X, below ? p.Y + 4 * s : p.Y - 4 * s, false) { Below = below }; old?.Dismiss(false); // A chosen row closes the menu before it runs, so look a moment later.
            ours.Closed += (o, e) => ours.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (_ours != ours || _chosen) return; _ours = null; Cancel(); Forget(); })); ours.Show();
        }
        static Native.POINT _at; static bool _below;
        static void Cancel() { var g = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) }; if (_root != IntPtr.Zero && GetGUIThreadInfo(_thread, ref g) && g.MenuOwner != IntPtr.Zero) PostMessage(g.MenuOwner, 0x1F, IntPtr.Zero, IntPtr.Zero); }
        static void Choose(IntPtr h, int at)
        {
            _chosen = true; Task.Run(() => { var iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71"); object o; if (AccessibleObjectFromWindow(h, 0xFFFFFFFC, ref iid, out o) == 0) for (var n = 0; ; n++) try { ((Accessibility.IAccessible)o).accDoDefaultAction(at + 1); return; } catch (COMException) when (n < 8) { System.Threading.Thread.Sleep(60); } /* a submenu needs a moment */ }).ContinueWith(t => Log.Write("app menu: " + t.Exception.GetBaseException().GetType().Name), TaskContinuationOptions.OnlyOnFaulted);
        }
    }
}
