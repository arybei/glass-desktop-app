using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace GlassDesktop
{
    public sealed class WinInfo
    {
        /// AppId equals AppEntry.Id when the app is in the catalog; otherwise it is the exe path (GetIcon and Launch accept that too).
        public IntPtr Handle; public string Title, AppId, AppName, ExePath; public bool Minimized;
    }

    /// The windows the taskbar would show, kept current by window events (no polling). UI thread only.
    /// Hooks, enumeration and app lookup run on one background thread; finished snapshots are posted to the UI thread.
    public static class WindowTracker
    {
        public static IReadOnlyList<WinInfo> Windows { get; private set; } = new List<WinInfo>();  // most recently used first
        public static WinInfo Foreground { get; private set; }      // null when the desktop has focus; ignores our own windows
        /// The window on top of that monitor, or null when only the desktop shows there. The one in use counts first on its own monitor.
        public static WinInfo FrontOn(int monitor) => monitor < _fronts.Length ? _fronts[monitor] : null;
        static WinInfo[] _fronts = new WinInfo[0];
        public static bool FullScreen => FullScreenOn(0);         // a full-screen app covers the primary monitor
        public static bool Covered => CoveredOn(0);            // a window overlaps the place where the dock rests
        static int _fulls, _covereds;       // one bit per monitor, numbered as in Native.Monitors
        public static bool FullScreenOn(int monitor) => (_fulls >> monitor & 1) != 0;
        public static bool CoveredOn(int monitor) => (_covereds >> monitor & 1) != 0;
        static readonly Native.RECT[] _zones = new Native.RECT[8]; static readonly object _zoneLock = new object();
        /// Physical pixels.
        public static void SetDockZone(Native.RECT r, int monitor = 0) { if (monitor > 7) return; lock (_zoneLock) _zones[monitor] = r; var w = _w; if (w != null) w.Poke(); }
        internal static bool Overlaps(Native.RECT w, Native.RECT zone) { const int border = 10; /* invisible resize borders */ return zone.Width > 0 && w.Left + border < zone.Right && w.Right - border > zone.Left && w.Top + border < zone.Bottom && w.Bottom - border > zone.Top; }
        static int InZones(IntPtr h) { Native.RECT r; var bits = 0; if (IsIconic(h) || !Native.GetWindowRect(h, out r)) return 0; lock (_zoneLock) for (var k = 0; k < 8; k++) if (Overlaps(r, _zones[k])) bits |= 1 << k; return bits; }
        public static event Action Changed;                         // coalesced, UI thread

        static Worker _w;
        public static void Start(Dispatcher ui) { if (_w == null) _w = new Worker(ui); }
        public static void Stop() { var w = _w; _w = null; if (w != null) w.Stop(); }

        static void Apply(Worker from, List<WinInfo> list, WinInfo fg, WinInfo[] fronts, int fulls, int covereds)
        {
            if (from != _w) return;
            Windows = list; Foreground = fg; _fronts = fronts; _fulls = fulls; _covereds = covereds;
            var c = Changed; if (c != null) c();
        }

        /// Brings a window (or its open dialog) to the front, restoring it if minimized. Call it from a click or key handler of ours:
        /// Windows grants the right to change the foreground to the process that got the last input, even if its window never activates.
        public static void Activate(IntPtr h)
        {
            if (!IsWindow(h)) return;
            if (IsIconic(h)) ShowWindowAsync(h, 9);                             // SW_RESTORE; async, so a hung app cannot hang us
            var t = GetLastActivePopup(h); if (t == IntPtr.Zero || !IsWindowVisible(t)) t = h;
            if (SetForegroundWindow(t) && InFront(t)) return;
            // Refused: the last input went elsewhere (say, a timer or a hot key fired us). Share the input state of the current
            // foreground thread for a moment, which is allowed to pass the foreground on. Never with a hung window: that would hang us.
            var fg = Native.GetForegroundWindow(); uint pid, me = GetCurrentThreadId(), other = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out pid);
            if (other != 0 && other != me && !IsHungAppWindow(fg) && !IsHungAppWindow(t) && AttachThreadInput(me, other, true))
            {
                try { BringWindowToTop(t); SetForegroundWindow(t); } finally { AttachThreadInput(me, other, false); }
            }
            if (!InFront(t)) SwitchToThisWindow(t, true);
        }
        static bool InFront(IntPtr h) { var f = Native.GetForegroundWindow(); return f == h || (f != IntPtr.Zero && GetAncestor(f, 3) == GetAncestor(h, 3)); }
        public static void Minimize(IntPtr h) { if (IsWindow(h) && !ShowWindowAsync(h, 6)) Log.Write("minimize refused: " + Marshal.GetLastWin32Error()); }
        public static void Close(IntPtr h) { if (IsWindow(h) && !PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero)) Log.Write("close refused: " + Marshal.GetLastWin32Error()); }

        // ---- rules (kept apart so they can be tested) ------------------------------------------------------------------

        const int WS_CAPTION = 0xC00000, WS_THICKFRAME = 0x40000;
        /// Full screen = covers the whole monitor and is not merely maximized (a maximized frame covers it when the taskbar hides itself).
        internal static bool IsFullScreen(Native.RECT w, Native.RECT m, int style, bool zoomed) =>
            m.Width > 0 && w.Left <= m.Left && w.Top <= m.Top && w.Right >= m.Right && w.Bottom >= m.Bottom &&
            !(zoomed && ((style & WS_CAPTION) == WS_CAPTION || (style & WS_THICKFRAME) != 0));
        /// The style half of the taskbar's rule.
        internal static bool HasButton(int ex, bool owned)
        {
            if ((ex & Native.WS_EX_APPWINDOW) != 0) return true;
            return !owned && (ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) == 0;
        }
        static readonly HashSet<string> ShellClasses = new HashSet<string> { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow", "Shell_InputSwitchTopLevelWindow" };

        // ---- background worker -----------------------------------------------------------------------------------------

        sealed class Worker
        {
            const int MinGapMs = 80, FirstMs = 20, TitleMs = 250;
            readonly Dispatcher _ui; Dispatcher _me; readonly ManualResetEventSlim _ready = new ManualResetEventSlim();
            readonly WinEventProc _proc, _locProc;          // fields: the hooks hold only native pointers to these
            readonly List<IntPtr> _hooks = new List<IntPtr>();
            IntPtr _locHook; uint _locThread; IntPtr _locWnd;
            DispatcherTimer _timer; DateTime _due; readonly Stopwatch _clock = Stopwatch.StartNew(); long _last = -1000;
            HashSet<IntPtr> _known = new HashSet<IntPtr>(); readonly List<IntPtr> _mru = new List<IntPtr>();
            struct Resolved { public uint Pid; public string Prop, Id, Name, Exe; }
            readonly Dictionary<IntPtr, Resolved> _apps = new Dictionary<IntPtr, Resolved>();
            readonly Dictionary<string, string> _exeNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            readonly uint _pid = (uint)Process.GetCurrentProcess().Id;
            List<WinInfo> _list; WinInfo _fg; int _full, _covered, _frontIn; IntPtr _fsWnd;
            AppResolver _resolver;

            public Worker(Dispatcher ui)
            {
                _ui = ui; _proc = OnEvent; _locProc = OnMoved;
                AppCatalog.Changed += OnCatalog;
                var t = new Thread(Run) { IsBackground = true, Name = "Windows" };
                t.SetApartmentState(ApartmentState.STA); t.Start(); _ready.Wait();
            }
            public void Stop() { AppCatalog.Changed -= OnCatalog; _me.BeginInvokeShutdown(DispatcherPriority.Send); }
            public void Poke() { _me.BeginInvoke(new Action(() => Schedule(FirstMs))); }
            void OnCatalog() { _me.BeginInvoke(new Action(() => { _apps.Clear(); Schedule(FirstMs); })); }

            void Run()
            {
                _me = Dispatcher.CurrentDispatcher; _ready.Set();
                try
                {
                    _timer = new DispatcherTimer(DispatcherPriority.Normal, _me); _timer.Tick += (s, e) => { _timer.Stop(); SafeRefresh(); };
                    _resolver = AppResolver.Create();
                    Hook(0x0003, 0x0003);       // foreground
                    Hook(0x0016, 0x0017);       // minimize start, end
                    Hook(0x8001, 0x8003);       // destroy, show, hide
                    Hook(0x800C, 0x800C);       // title
                    Hook(0x8017, 0x8018);       // cloaked, uncloaked (virtual desktops, suspended store apps)
                    SafeRefresh();
                    Dispatcher.Run();
                }
                catch (Exception x) { Log.Write("window tracking stopped: " + x.Message); }
                foreach (var h in _hooks) UnhookWinEvent(h);
                if (_locHook != IntPtr.Zero) UnhookWinEvent(_locHook);
                if (_resolver != null) _resolver.Dispose();
                GC.KeepAlive(_proc); GC.KeepAlive(_locProc);
            }
            void Hook(uint a, uint b)
            {
                var h = SetWinEventHook(a, b, IntPtr.Zero, _proc, 0, 0, 2);     // OUTOFCONTEXT | SKIPOWNPROCESS
                if (h == IntPtr.Zero) Log.Write("window events " + a.ToString("x") + " unavailable"); else _hooks.Add(h);
            }

            void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
            {
                if (ev == 3) { Schedule(FirstMs); return; }
                if (obj != 0 || child != 0 || h == IntPtr.Zero) return;
                bool known = _known.Contains(h);
                if (!known)
                {
                    // Menus, tooltips and child controls make up nearly all of the traffic: drop what could never get a button.
                    if (ev == 0x8001 || ev == 0x8003 || ev == 0x8017) return;
                    if (!IsWindowVisible(h) || GetAncestor(h, 2) != h || !HasButton(Native.GetWindowLong(h, Native.GWL_EXSTYLE), GetWindow(h, 4) != IntPtr.Zero)) return;
                }
                Schedule(ev == 0x800C && known ? TitleMs : FirstMs);
            }
            void OnMoved(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time) { if (obj == 0 && h == _locWnd && (((CheckFull(h) ? 1 : 0) | Others(h, _full)) != _full || InZones(h) != _frontIn || Native.MonitorFromWindow(h, 2) != _locMon)) Schedule(FirstMs); }

            /// One refresh at a time, at least MinGapMs apart; an earlier deadline replaces a later one.
            void Schedule(int ms)
            {
                var wait = Math.Max(ms, MinGapMs - (_clock.ElapsedMilliseconds - _last)); var due = DateTime.UtcNow.AddMilliseconds(wait);
                if (_timer.IsEnabled && _due <= due) return;
                _timer.Stop(); _due = due; _timer.Interval = TimeSpan.FromMilliseconds(wait); _timer.Start();
            }
            void SafeRefresh() { try { Refresh(); } catch (Exception x) { Log.Write("window refresh failed: " + x.GetType().Name + " " + x.Message); } _last = _clock.ElapsedMilliseconds; }

            void Refresh()
            {
                var found = new Dictionary<IntPtr, WinInfo>(); var z = new List<IntPtr>();
                EnumWindows((h, l) => { try { var w = Describe(h); if (w != null) { found[h] = w; z.Add(h); } } catch (Exception x) { Log.Write("window skipped: " + x.GetType().Name); } return true; }, IntPtr.Zero);
                foreach (var h in _apps.Keys.Where(h => !IsWindow(h)).ToList()) _apps.Remove(h);

                var fg = Native.GetForegroundWindow(); var owner = Climb(fg, found);
                _mru.RemoveAll(h => !IsWindow(h));      // cloaked or hidden windows keep their place
                foreach (var h in z) if (!_mru.Contains(h)) _mru.Add(h);
                if (owner != IntPtr.Zero) { _mru.Remove(owner); _mru.Insert(0, owner); }
                var list = _mru.Where(found.ContainsKey).Select(h => found[h]).ToList();
                _known = new HashSet<IntPtr>(z);

                WinInfo front;
                if (owner != IntPtr.Zero) front = found[owner];
                else if (IsDesktop(fg)) front = null;
                // Our own windows, Start, the tray and tool windows: whatever was in front still is, as far as the user is concerned.
                else front = _fg != null && found.ContainsKey(_fg.Handle) && !found[_fg.Handle].Minimized ? found[_fg.Handle] : null;

                var on = CheckFull(fg); FollowMoves(on ? _fsWnd : fg); var full = on ? 1 : 0;
                // On the other monitors: whatever lies on top there.
                var all = Native.Monitors(); for (var k = 1; k < all.Count && k < 8; k++) { var top = z.FirstOrDefault(h => !IsIconic(h) && Native.MonitorFromWindow(h, 0) == all[k]); double s; if (top != IntPtr.Zero && Covers(top, Native.Area(all[k], out s))) full |= 1 << k; }
                _frontIn = _locWnd == IntPtr.Zero ? 0 : InZones(_locWnd); var covered = 0; foreach (var w in list) if (!w.Minimized) covered |= InZones(w.Handle);
                _locMon = _locWnd == IntPtr.Zero ? IntPtr.Zero : Native.MonitorFromWindow(_locWnd, 2);
                var fronts = new WinInfo[all.Count]; if (front != null && !front.Minimized) { var at = all.IndexOf(Native.MonitorFromWindow(front.Handle, 2)); if (at >= 0) fronts[at] = front; }
                foreach (var h in z) { if (found[h].Minimized) continue; var at = all.IndexOf(Native.MonitorFromWindow(h, 2)); if (at >= 0 && fronts[at] == null) fronts[at] = found[h]; }
                if (_fronts2 != null && _fronts2.Length == fronts.Length && _fronts2.Zip(fronts, Same).All(x => x) && _list != null && full == _full && covered == _covered && Same(front, _fg) && _list.Count == list.Count && _list.Zip(list, Same).All(x => x)) return;
                _list = list; _fronts2 = fronts; _fg = front; _full = full; _covered = covered;
                _ui.BeginInvoke(new Action(() => Apply(this, list, front, fronts, full, covered)));
            }
            WinInfo[] _fronts2; IntPtr _locMon;
            static bool Same(WinInfo a, WinInfo b) => a == b || (a != null && b != null && a.Handle == b.Handle && a.Minimized == b.Minimized && a.Title == b.Title && a.AppId == b.AppId && a.AppName == b.AppName && a.ExePath == b.ExePath);
            /// The listed window a dialog belongs to.
            static IntPtr Climb(IntPtr h, Dictionary<IntPtr, WinInfo> found)
            {
                for (int i = 0; h != IntPtr.Zero && i < 16; i++) { if (found.ContainsKey(h)) return h; h = GetWindow(h, 4); }
                return IntPtr.Zero;
            }
            static bool IsDesktop(IntPtr h) { if (h == IntPtr.Zero) return false; var c = ClassOf(h); return c == "Progman" || c == "WorkerW"; }

            bool CheckFull(IntPtr fg)
            {
                if (Covers(fg)) { _fsWnd = fg; return true; }
                // A film keeps the primary monitor while the user works on the other one, or has our search or Start open over it.
                if (_fsWnd == IntPtr.Zero) return false;
                uint pid; GetWindowThreadProcessId(fg, out pid);
                bool elsewhere = fg == IntPtr.Zero || pid == _pid || ShellClasses.Contains(ClassOf(fg)) || Native.MonitorFromWindow(fg, 2) != Native.MonitorFromPoint(new Native.POINT(), 1);
                if (elsewhere && Covers(_fsWnd)) return true;
                _fsWnd = IntPtr.Zero; return false;
            }
            /// What the moved window changes on the monitors beside the primary one.
            int Others(IntPtr h, int before)
            {
                var all = Native.Monitors(); var at = all.IndexOf(Native.MonitorFromWindow(h, 2)); if (at <= 0 || at > 7) return before & ~1; double s;
                return Covers(h, Native.Area(all[at], out s)) ? before & ~1 | 1 << at : before & ~1 & ~(1 << at);
            }
            bool Covers(IntPtr h) { double s; return Covers(h, Native.PrimaryMonitor(out s)); }
            bool Covers(IntPtr h, Native.RECT monitor)
            {
                if (h == IntPtr.Zero || !IsWindowVisible(h) || IsIconic(h) || IsCloaked(h)) return false;
                Native.RECT r; if (!Native.GetWindowRect(h, out r) || !IsFullScreen(r, monitor, Native.GetWindowLong(h, Native.GWL_STYLE), IsZoomed(h))) return false;
                // Click-through overlays (recorders, performance counters) also span the screen, but nobody is looking at them.
                if ((Native.GetWindowLong(h, Native.GWL_EXSTYLE) & 0x20) != 0) return false;
                uint pid; GetWindowThreadProcessId(h, out pid);
                return pid != _pid && !ShellClasses.Contains(ClassOf(h));
            }
            /// Going full screen only moves the window, and move events are noisy: listen to the one thread that matters.
            void FollowMoves(IntPtr h)
            {
                uint pid = 0, tid = h == IntPtr.Zero ? 0 : GetWindowThreadProcessId(h, out pid); _locWnd = h;
                if (pid == _pid) tid = 0;
                if (tid == _locThread) return;
                if (_locHook != IntPtr.Zero) UnhookWinEvent(_locHook);
                _locThread = tid; _locHook = tid == 0 ? IntPtr.Zero : SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, _locProc, pid, tid, 2);
            }

            WinInfo Describe(IntPtr h)
            {
                if (!IsWindowVisible(h) || !HasButton(Native.GetWindowLong(h, Native.GWL_EXSTYLE), GetWindow(h, 4) != IntPtr.Zero)) return null;
                uint pid; GetWindowThreadProcessId(h, out pid); if (pid == _pid || pid == 0) return null;
                if (IsCloaked(h)) return null;                                  // other virtual desktop, or a suspended store app
                var title = TitleOf(h); if (title.Length == 0) return null;
                var cls = ClassOf(h); if (ShellClasses.Contains(cls)) return null;
                if (GetProp(h, "ITaskList_Deleted") != IntPtr.Zero) return null;    // the app asked the taskbar to drop its button
                var app = AppOf(h, pid, cls == "ApplicationFrameWindow");
                return new WinInfo { Handle = h, Title = title, Minimized = IsIconic(h), AppId = app.Id, AppName = app.Name, ExePath = app.Exe };
            }

            Resolved AppOf(IntPtr h, uint pid, bool frame)
            {
                string prop = null; try { prop = Shell.WindowAppId(h); } catch (Exception) { }
                Resolved r; if (_apps.TryGetValue(h, out r) && r.Pid == pid && r.Prop == prop) return r;
                r = new Resolved { Pid = pid, Prop = prop };
                uint real = pid;
                if (frame)      // the frame belongs to ApplicationFrameHost; the app's own window sits inside it (not while minimized)
                {
                    var core = FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
                    if (core != IntPtr.Zero) GetWindowThreadProcessId(core, out real);
                }
                string packaged; r.Exe = ProcessInfo(real, out packaged);
                if (frame && real == pid) r.Exe = null;
                var app = AppCatalog.Find(prop) ?? AppCatalog.Find(packaged);
                if (app == null && _resolver != null) app = AppCatalog.Find(_resolver.ForWindow(h));
                if (app == null) app = AppCatalog.FindByExe(r.Exe);
                r.Id = app != null ? app.Id : packaged ?? r.Exe ?? prop ?? "pid:" + pid;
                r.Name = app != null ? app.Name : NameOf(r.Exe);
                _apps[h] = r; return r;
            }
            string NameOf(string exe)
            {
                if (exe == null) return "App"; string n; if (_exeNames.TryGetValue(exe, out n)) return n;
                try { n = FileVersionInfo.GetVersionInfo(exe).FileDescription; } catch (Exception) { }
                return _exeNames[exe] = string.IsNullOrWhiteSpace(n) ? Path.GetFileNameWithoutExtension(exe) : n.Trim();
            }
            /// Works for elevated processes too; both results are null when access is refused.
            static string ProcessInfo(uint pid, out string aumid)
            {
                aumid = null; var p = OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return null;     // QUERY_LIMITED_INFORMATION
                try
                {
                    uint n = 512; var b = new StringBuilder(512); if (GetApplicationUserModelId(p, ref n, b) == 0) aumid = b.ToString();
                    n = 2048; b = new StringBuilder(2048); return QueryFullProcessImageName(p, 0, b, ref n) ? b.ToString() : null;
                }
                finally { CloseHandle(p); }
            }
        }

        /// The taskbar's own window-to-app lookup. It is the only way to see an id that another process set for itself
        /// (SetCurrentProcessExplicitAppUserModelID). Undocumented but unchanged since Windows 8; if it is missing we fall back to exe paths.
        sealed class AppResolver : IDisposable
        {
            [ComImport, Guid("DE25675A-72DE-44b4-9373-05170450C140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IApplicationResolver
            {
                [PreserveSig] int GetAppIDForShortcut(IntPtr item, out IntPtr id);
                [PreserveSig] int GetAppIDForShortcutObject(IntPtr link, IntPtr item, out IntPtr id);
                [PreserveSig] int GetAppIDForWindow(IntPtr h, out IntPtr id, out int pinningPrevented, out int isExplicit, out int embedded);
            }
            IApplicationResolver _r;
            public static AppResolver Create()
            {
                try { return new AppResolver { _r = (IApplicationResolver)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("660b90c8-73a9-4b58-8cae-355b7f55341b"))) }; }
                catch (Exception x) { Log.Write("app resolver unavailable: " + x.GetType().Name); return null; }
            }
            public string ForWindow(IntPtr h)
            {
                try { IntPtr p; int a, b, c; int hr = _r.GetAppIDForWindow(h, out p, out a, out b, out c); if (p == IntPtr.Zero) return null; var s = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); return hr == 0 ? s : null; }
                catch (Exception) { return null; }
            }
            public void Dispose() { if (_r != null) Marshal.ReleaseComObject(_r); _r = null; }
        }

        // ---- natives ----------------------------------------------------------------------------------------------------

        static bool IsCloaked(IntPtr h) { int c; return DwmGetWindowAttribute(h, 14, out c, 4) == 0 && c != 0; }
        static string ClassOf(IntPtr h) { var b = new StringBuilder(256); GetClassName(h, b, 256); return b.ToString(); }
        static string TitleOf(IntPtr h) { var b = new StringBuilder(512); GetWindowText(h, b, 512); return b.ToString().Trim(); }

        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc p, uint pid, uint tid, uint flags);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint f);
        [DllImport("user32")] static extern IntPtr GetLastActivePopup(IntPtr h);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h, string n);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32")] static extern void SwitchToThisWindow(IntPtr h, bool alt);
        [DllImport("user32")] static extern bool AttachThreadInput(uint a, uint b, bool on);
        [DllImport("user32", SetLastError = true)] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32", SetLastError = true)] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        [DllImport("kernel32")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, uint flags, StringBuilder s, ref uint n);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr p, ref uint n, StringBuilder s);
    }
}
