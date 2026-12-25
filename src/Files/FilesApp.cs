using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The file explorer as a program of its own: "GlassDesktop.exe --files [folder] [--select file]". One process for all its windows, so the dock,
    /// Alt+Tab and zones treat them like those of any app, and a crash there leaves the dock alone. It reads the settings but never writes them.
    static class FilesApp
    {
        /// How Windows and our dock know its windows.
        public const string Id = "GlassDesktop.Files", Title = "Files", Explorer = "Microsoft.Windows.Explorer";
        internal const string Icon = "M4 7a2 2 0 0 1 2 -2h3.500l2.500 2.500h6a2 2 0 0 1 2 2v7.500a2 2 0 0 1 -2 2h-12a2 2 0 0 1 -2 -2z";
        /// Tests change these, so that they never meet a copy that is in use.
        internal static string Prefix = "GlassDesktop.Files.9b1f"; internal static string Exe = Assembly.GetExecutingAssembly().Location, Before = ""; internal static int KeepMs = 300000;
        internal static Func<string, string, Window> Make = (folder, select) => new FilesWindow(folder, select);
        internal static Action<Window> Present = w => { w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); WindowTracker.Activate(new WindowInteropHelper(w).Handle); };
        /// While this is true (files are being copied), the process neither ends by itself nor on request.
        internal static Func<bool> Busy = () => FileActions.Running > 0;

        static string Lock => @"Local\" + Prefix; static string QuitEvent => @"Local\" + Prefix + ".quit"; static string Door => Prefix + ".open." + UserPipe.Session;
        public static readonly AppEntry Entry = new AppEntry { Id = Id, Name = Title };
        public static bool Is(string id) => string.Equals(id, Id, StringComparison.OrdinalIgnoreCase);
        /// The user wants our explorer in place of the one of Windows.
        public static bool On => Settings.Current.Files;
        public static string OpenText => On ? "Open folder" : "Open in File Explorer";

        // ---- opening, from the main program or from the explorer itself; any thread, returns at once

        /// Opens a new window. folder: null = where the last one was. select: a file in it to choose.
        public static void Open(string folder, string select = null)
        {
            var app = _app; if (app != null) { app.Dispatcher.BeginInvoke(new Action(() => Show(folder, select))); return; }
            Task.Run(async () =>
            {
                try
                {
                    Shell.AllowSetForegroundWindow(-1);      // the click was ours, the window is not
                    if (await HandOver(folder, select, 0).ConfigureAwait(false)) return;
                    using (Process.Start(new ProcessStartInfo(Exe, Arguments(folder, select)) { UseShellExecute = false, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory })) { }
                }
                catch (Exception x) { Log.Write("files did not start: " + x.GetType().Name); InWindows(folder ?? "shell:MyComputerFolder", null); }
            });
        }
        /// From a click on its icon: our explorer, or the one of Windows when ours is off.
        public static void Launch() { if (On || _app != null) Open(null); else InWindows("shell:MyComputerFolder", null); }
        /// Opens a folder in our explorer. False: it is no folder, not one we show, or ours is off. Looks at the disk.
        public static bool TryOpen(string path) { if (!On || !Shows(path)) return false; Open(path); return true; }
        /// Opens the folder a file is in, with the file chosen.
        public static void Reveal(string file) => Task.Run(() =>
        {
            string folder = null; try { folder = Path.GetDirectoryName(file); } catch (ArgumentException) { }
            if (On && Shows(folder)) Open(folder, file); else InWindows(null, file);
        });
        static void InWindows(string open, string select)
        {
            Shell.RunSta(() => { Shell.AllowSetForegroundWindow(-1); if (select == null) Shell.Execute(open, null); else using (Process.Start("explorer.exe", "/select,\"" + select + "\"")) { } });
        }
        /// Folders on a drive of this PC. Network places, and folders Windows shows as something else (Control Panel and the like), stay with Windows.
        internal static bool Shows(string path)
        {
            try { return path != null && path.Length > 2 && path[1] == ':' && path[2] == '\\' && !Special.IsMatch(path) && Directory.Exists(path) && new DriveInfo(path.Substring(0, 1)).DriveType != DriveType.Network; }
            catch (Exception x) when (x is ArgumentException || x is IOException || x is UnauthorizedAccessException) { return false; }
        }
        static readonly Regex Special = new Regex(@"\.\{[0-9a-f]{8}-[0-9a-f-]{27}\}(\\|$)", RegexOptions.IgnoreCase);

        internal static string Arguments(string folder, string select) => Before + "--files" + (string.IsNullOrEmpty(folder) ? "" : " " + Quote(folder)) + (string.IsNullOrEmpty(select) ? "" : " --select " + Quote(select));
        /// A backslash before the closing quote would swallow it: "C:\" has to become "C:\\".
        static string Quote(string s) { var end = s.Length - s.TrimEnd('\\').Length; return "\"" + s.Replace("\"", "") + new string('\\', end) + "\""; }
        internal static void Parse(string[] args, out string folder, out string select)
        {
            folder = select = null;
            for (var i = 0; i < args.Length; i++) if (args[i] == "--select" && i + 1 < args.Length) select = args[++i]; else if (args[i] != "--files" && folder == null && args[i].Length > 0) folder = args[i];
            try { if (folder != null && !folder.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && !folder.StartsWith("::")) folder = Path.GetFullPath(folder); } catch (Exception x) when (x is ArgumentException || x is NotSupportedException || x is PathTooLongException) { folder = null; }
        }
        /// True when the running process has taken it.
        static async Task<bool> HandOver(string folder, string select, int absentMs)
        {
            object ok; var a = await UserPipe.Ask(Door, new Dictionary<string, object> { { "op", "open" }, { "folder", folder }, { "select", select } }, absentMs, 8000).ConfigureAwait(false);
            return a != null && a.TryGetValue("ok", out ok) && ok is bool && (bool)ok;
        }

        // ---- the process

        static Application _app; static readonly List<Window> _windows = new List<Window>(); static DispatcherTimer _idle, _reload, _soon; static bool _ending;
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);

        /// Main, for --files. The first one stays; every other gives its folder to it and ends.
        public static void Run(string[] args)
        {
            string folder, select; Parse(args, out folder, out select); var clock = Stopwatch.StartNew();
            using (var mine = new Mutex(false, Lock))
                while (true)
                {
                    bool first; try { first = mine.WaitOne(0); } catch (AbandonedMutexException) { first = true; }      // the one before crashed
                    if (first) { try { Serve(folder, select); } finally { mine.ReleaseMutex(); } return; }
                    Shell.AllowSetForegroundWindow(-1);      // it may be starting or ending right now, so both are tried in turn
                    if (HandOver(folder, select, 300).GetAwaiter().GetResult()) return;
                    if (clock.ElapsedMilliseconds > 10000) { Log.Write("files: the running one does not answer"); return; }
                    Thread.Sleep(50);
                }
        }
        static void Serve(string folder, string select)
        {
            Settings.ReadOnly = true; Settings.Load(); SetCurrentProcessExplicitAppUserModelID(Id);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; int errors = 0; var since = DateTime.UtcNow;
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("files, fatal: " + Plain(e.ExceptionObject as Exception));
            app.DispatcherUnhandledException += (s, e) =>
            {
                Log.Write("files, error: " + Plain(e.Exception)); if (DateTime.UtcNow - since > TimeSpan.FromSeconds(30)) { errors = 0; since = DateTime.UtcNow; } if (++errors <= 10) e.Handled = true;
            };
            _idle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(KeepMs) }; _idle.Tick += (s, e) => { _idle.Stop(); if (Any() || Busy()) Rest(); else End(); };
            _reload = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; _reload.Tick += (s, e) => { _reload.Stop(); Reload(); };
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEvent))
            using (var watch = Watch(app.Dispatcher))
            {
                quit.Reset(); UserPipe door = null; RegisteredWaitHandle wait = null;
                app.Startup += (s, e) =>
                {
                    _app = app; Theme.Start(app.Dispatcher, Settings.Current.Theme); wait = ThreadPool.RegisterWaitForSingleObject(quit, (a, b) => app.Dispatcher.BeginInvoke(new Action(End)), null, -1, false);
                    door = new UserPipe(Door, Asked); Log.Write("files started"); Show(folder, select);
                };
                try { app.Run(); } finally { _ending = true; door?.Dispose(); wait?.Unregister(null); }
            }
        }
        /// Pool thread: another start, or the main program, wants a window.
        static async Task<Dictionary<string, object>> Asked(Dictionary<string, object> q)
        {
            string op = UserPipe.Text(q, "op"), folder = UserPipe.Text(q, "folder"), select = UserPipe.Text(q, "select"); if (op != "open" || (folder?.Length ?? 0) > 32000 || (select?.Length ?? 0) > 32000) return null;
            // It answers when the window is there: until then the other side keeps its right to bring something to the front.
            // "No" makes the other side start a process instead, which is right only when this one is ending, not when a window failed.
            var ok = !_ending; try { if (ok) ok = await _app.Dispatcher.InvokeAsync(() => Show(folder, select)); } catch (Exception x) { ok = !_ending; Log.Write("files, error: " + Plain(x)); }
            return new Dictionary<string, object> { { "ok", ok } };
        }
        static bool Show(string folder, string select)
        {
            if (_ending) return false; _idle.Stop();
            try
            {
                var w = Make(folder, select); _windows.Add(w); w.Closed += (s, e) => { _windows.Remove(w); Rest(); }; w.SourceInitialized += (s, e) => Mark(w); if (new WindowInteropHelper(w).Handle != IntPtr.Zero) Mark(w);
                try { if (w.Icon == null) w.Icon = AppCatalog.GetIcon(Id, 32); } catch (Exception x) { Log.Write("files: no icon: " + x.GetType().Name); }
                Present(w); return true;
            }
            finally { Rest(); }
        }
        static bool Any() => _windows.Count > 0 || _app.Windows.Cast<Window>().Any(w => w.IsVisible);
        /// After the last window it waits a while, so the next one opens at once; switched off it goes right away.
        static void Rest() { _idle.Stop(); if (_ending || Any()) return; _idle.Interval = TimeSpan.FromMilliseconds(On ? KeepMs : 50); _idle.Start(); }
        static void End()
        {
            if (_ending) return;
            if (Busy()) { if (_soon == null) { _soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) }; _soon.Tick += (s, e) => { _soon.Stop(); End(); }; } _soon.Start(); return; }
            _ending = true; _app.Shutdown();
        }
        /// For --quit, updates and removal: asks the process to end, and waits for it. True when none is left.
        public static bool Quit(int ms)
        {
            Mutex m; if (!Mutex.TryOpenExisting(Lock, out m)) return true; var clock = Stopwatch.StartNew();
            using (m) while (true)
                {
                    EventWaitHandle q; if (EventWaitHandle.TryOpenExisting(QuitEvent, out q)) using (q) q.Set();
                    bool gone; try { gone = m.WaitOne(300); } catch (AbandonedMutexException) { gone = true; }
                    if (gone) { m.ReleaseMutex(); return true; } if (clock.ElapsedMilliseconds > ms) return false;
                }
        }

        // ---- settings, as the main program writes them

        static FileSystemWatcher Watch(Dispatcher ui)
        {
            try
            {
                var w = new FileSystemWatcher(AppDomain.CurrentDomain.BaseDirectory, "settings.json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size }; Action soon = () => ui.BeginInvoke(new Action(() => { _reload.Stop(); _reload.Start(); }));
                w.Changed += (s, e) => soon(); w.Created += (s, e) => soon(); w.Renamed += (s, e) => soon(); w.EnableRaisingEvents = true; return w;
            }
            catch (Exception x) { Log.Write("files: settings are not followed: " + x.GetType().Name); return null; }
        }
        static string Looks(Settings s) => string.Join("|", s.GlassClear, s.GlassColor, s.Accent, s.ShadowStrength, s.TextSize, s.AnimationSpeed);
        static void Reload()
        {
            var was = Looks(Settings.Current); if (!Settings.Reload()) return; var s = Settings.Current;
            if (s.Theme != Theme.Mode) Theme.SetMode(s.Theme); if (Looks(s) != was) Theme.Restyle(); Settings.Tell(); Rest();
        }

        // ---- how Windows sees a window of it

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore { [PreserveSig] int GetCount(out uint n); [PreserveSig] int GetAt(uint i, out Shell.PropKey k); [PreserveSig] int GetValue(ref Shell.PropKey k, out Shell.PropVariant v); [PreserveSig] int SetValue(ref Shell.PropKey k, ref Shell.PropVariant v); [PreserveSig] int Commit(); }
        [DllImport("shell32")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IStore s);
        /// Name, icon and command for the taskbar of Windows, should somebody pin it there; our dock goes by the id.
        static void Mark(Window w)
        {
            try
            {
                var iid = typeof(IStore).GUID; IStore s; if (SHGetPropertyStoreForWindow(new WindowInteropHelper(w).Handle, ref iid, out s) != 0) return;
                void Set(int pid, string text) { var k = new Shell.PropKey("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", pid); var v = new Shell.PropVariant { Vt = 31, P = Marshal.StringToCoTaskMemUni(text) }; try { s.SetValue(ref k, ref v); } finally { Marshal.FreeCoTaskMem(v.P); } }
                try { Set(2, Quote(Exe) + " --files"); Set(3, @"%SystemRoot%\System32\imageres.dll,-3"); Set(4, Title); Set(5, Id); s.Commit(); } finally { Marshal.ReleaseComObject(s); }
            }
            catch (Exception x) { Log.Write("files: window not marked: " + x.GetType().Name); }
        }

        /// What went wrong and where, without the message, which may name a file.
        internal static string Plain(Exception x)
        {
            var b = new StringBuilder(); for (; x != null; x = x.InnerException) b.Append(x.GetType().Name + " 0x" + x.HResult.ToString("X8") + Environment.NewLine + Regex.Replace(x.StackTrace ?? "", @" in [^\r\n]*?:(line \d+)", " $1") + Environment.NewLine); return b.ToString().TrimEnd();
        }
    }
}
