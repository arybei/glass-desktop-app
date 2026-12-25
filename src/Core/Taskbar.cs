using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// Hides the Windows taskbar on the primary monitor while the app runs. Only the window is hidden: no setting or file of
    /// Windows changes, Explorer keeps running, and a small second process shows the taskbar again if this one dies.
    public static class Taskbar
    {
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc p, uint pid, uint tid, uint flags);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr h);

        public static bool Hidden { get; private set; }
        static readonly WinEventProc Proc = Shown;
        static DispatcherTimer _check; static IntPtr _bar, _hook; static Process _watcher;

        /// UI thread.
        public static void Hide()
        {
            if (Hidden) return;
            if (!StartWatcher()) { Log.Write("taskbar left alone: no watcher"); return; }
            Hidden = true;
            if (_check == null) { _check = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; _check.Tick += (s, e) => Enforce(); }
            _check.Start(); Enforce();
        }
        /// Any thread, any number of times.
        public static void Restore()
        {
            if (!Hidden) return;
            Hidden = false; ShowNow();
            var c = _check; if (c != null) c.Dispatcher.BeginInvoke(new Action(() => { if (!Hidden) { c.Stop(); Unhook(); } }));
        }
        static void ShowNow() { var h = Find(); if (h != IntPtr.Zero) ShowWindowAsync(h, 8); foreach (var o in Others()) ShowWindowAsync(o, 8); }     // SW_SHOWNA
        /// The taskbars of the other monitors. Hidden along when those have a dock of ours.
        static System.Collections.Generic.IEnumerable<IntPtr> Others() { var h = IntPtr.Zero; while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) yield return h; }
        static bool _othersHidden;
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h, string name);
        /// Marks our own stand-in for the taskbar (see TrayHost).
        internal const string StandIn = "GlassDesktopTray";
        /// The taskbar of Explorer.
        internal static IntPtr Find() { var h = IntPtr.Zero; while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero) if (GetProp(h, StandIn) == IntPtr.Zero) return h; return IntPtr.Zero; }

        /// Explorer shows the taskbar again now and then, and makes a new one when it restarts.
        static void Enforce()
        {
            if (!Hidden) return;
            var h = Find();
            if (h != _bar)
            {
                Unhook(); _bar = h;
                if (h != IntPtr.Zero) { uint pid, tid = GetWindowThreadProcessId(h, out pid); _hook = SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, Proc, pid, tid, 0); }
            }
            if (h != IntPtr.Zero && IsWindowVisible(h)) ShowWindowAsync(h, 0);
            var hide = Settings.Current.SecondMonitor;
            if (hide || _othersHidden) foreach (var o in Others()) if (IsWindowVisible(o) == hide) ShowWindowAsync(o, hide ? 0 : 8);
            _othersHidden = hide;
            if (_watcher == null || _watcher.HasExited) StartWatcher();
        }
        static void Shown(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time) { if (Hidden && obj == 0 && h == _bar) ShowWindowAsync(h, 0); }
        static void Unhook() { if (_hook != IntPtr.Zero) UnhookWinEvent(_hook); _hook = IntPtr.Zero; _bar = IntPtr.Zero; }

        // ---- the watcher: "GlassDesktop.exe --watch <pid>"

        static bool StartWatcher()
        {
            try
            {
                if (_watcher != null && !_watcher.HasExited) return true;
                _watcher = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--watch " + Process.GetCurrentProcess().Id) { UseShellExecute = false, CreateNoWindow = true });
                return _watcher != null;
            }
            catch (Exception x) { Log.Write("watcher: " + x.GetType().Name); return false; }
        }
        public static void OpenTaskManager()
        {
            System.Threading.Tasks.Task.Run(() => { try { using (Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true })) { } } catch (Exception x) { Log.Write("task manager: 0x" + x.HResult.ToString("X8")); } });
        }
        /// Runs in the second process: waits for the first to end, however that happens.
        public static void Watch(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(); } catch (ArgumentException) { }
            ShowNow();
        }

        // ---- Start

        /// Opens the Start menu, or the Win+X menu, by pressing the Windows key.
        public static void OpenStart(bool tools)
        {
            WindowsKey.Press(tools ? (ushort)0x58 : (ushort)0);
        }
    }

    /// "Start with Windows" for this user only, in the documented place that Task Manager and Settings also show.
    public static class Autostart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "GlassDesktop";
        static string Command => "\"" + Assembly.GetExecutingAssembly().Location + "\"";
        /// Writes or removes the entry; false when Windows refused.
        public static bool Set(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    if (!on) k.DeleteValue(Name, false); else if ((k.GetValue(Name) as string) != Command) k.SetValue(Name, Command);
                return true;
            }
            catch (Exception x) { Log.Write("autostart: " + x.GetType().Name); return false; }
        }
    }
}
