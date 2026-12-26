using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassDesktop
{
    public sealed class AppEntry
    {
        public string Id;       // parsing name under shell:AppsFolder (AUMID or path-like id)
        public string Name;
        public string ExePath;  // null for packaged apps or when unknown
        internal string Args;   // arguments of the Start menu shortcut, if any
        internal bool Hidden;   // uninstaller, document or web link: findable, but not in All
        internal byte[] Pidl;
        public ImageSource Icon(int px) => AppCatalog.GetIcon(Id, px);
    }

    /// Installed apps, their icons and how to start them. Lookups are free; icon misses and LoadAsync talk to the shell,
    /// so ask for icons from Task.Run when many are needed at once.
    public static class AppCatalog
    {
        sealed class Index
        {
            public List<AppEntry> Shown = new List<AppEntry>();
            public readonly Dictionary<string, AppEntry> ById = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, AppEntry> ByExe = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        }
        static volatile Index _ix = new Index();
        static readonly object LoadLock = new object();
        static Task _loading;
        static Dispatcher _ui;

        public static IReadOnlyList<AppEntry> All => _ix.Shown;
        public static event Action Changed;     // raised on the UI thread when All changes

        /// Enumerates off the UI thread. Safe to call again to refresh; Changed fires only if the list differs.
        /// Call it from the UI thread: that thread gets Changed, and later installs and uninstalls are picked up by themselves.
        public static Task LoadAsync()
        {
            lock (LoadLock)
            {
                if (_ui == null)
                {
                    _ui = Application.Current != null ? Application.Current.Dispatcher : Dispatcher.FromThread(Thread.CurrentThread);
                    if (_ui != null) _ui.BeginInvoke(new Action(Watch), DispatcherPriority.Background);
                }
                if (_loading != null && !_loading.IsCompleted) return _loading;
                return _loading = Shell.RunSta(() =>
                {
                    var next = Enumerate(); var old = _ix;
                    if (next.ById.Count == 0) { Log.Write("apps: enumeration returned nothing, keeping the old list"); return; }
                    bool same = old.Shown.Count == next.Shown.Count && old.Shown.Zip(next.Shown, (a, b) => a.Id == b.Id && a.Name == b.Name && a.ExePath == b.ExePath).All(x => x);
                    _ix = next;
                    foreach (var k in Icons.Where(p => p.Value == null).Select(p => p.Key).ToList()) { ImageSource x; Icons.TryRemove(k, out x); }
                    if (same) return;
                    if (_ui != null) _ui.BeginInvoke(new Action(RaiseChanged)); else RaiseChanged();
                });
            }
        }
        static void RaiseChanged() { var c = Changed; if (c != null) c(); }

        public static AppEntry Find(string id) { AppEntry e; if (FilesApp.Is(id)) return FilesApp.Entry; return id != null && _ix.ById.TryGetValue(id, out e) ? e : null; }

        /// The app that a running exe belongs to, or null.
        internal static AppEntry FindByExe(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (string.Equals(path, ExplorerExe, StringComparison.OrdinalIgnoreCase)) return Find("Microsoft.Windows.Explorer");
            AppEntry e; return _ix.ByExe.TryGetValue(NormalExe(path), out e) ? e : null;
        }
        static readonly string ExplorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        // Squirrel installs run from <root>\app-1.2.3\X.exe while the shortcut points at <root>\X.exe or <root>\Update.exe.
        static string NormalExe(string p) => Regex.Replace(p, @"\\app-\d[^\\]*\\", @"\");

        // ---- enumeration -------------------------------------------------------------------------------------------

        static Index Enumerate()
        {
            var ix = new Index(); var all = new List<AppEntry>();
            Shell.IShellItem2 folder = null; Shell.IEnumShellItems en = null;
            try
            {
                folder = Shell.Parse("shell:AppsFolder"); if (folder == null) return ix;
                object o; var bhid = Shell.BHID_EnumItems; var iid = typeof(Shell.IEnumShellItems).GUID;
                Marshal.ThrowExceptionForHR(folder.BindToHandler(IntPtr.Zero, ref bhid, ref iid, out o)); en = (Shell.IEnumShellItems)o;
                for (; ; )
                {
                    Shell.IShellItem2 it; uint n;
                    if (en.Next(1, out it, out n) != 0 || n == 0) break;
                    try { var e = Read(it); if (e != null) all.Add(e); }
                    catch (Exception x) { Log.Write("apps: one entry skipped: " + x.GetType().Name); }
                    finally { Marshal.ReleaseComObject(it); }
                }
            }
            catch (Exception x) { Log.Write("apps: enumeration failed: " + x.Message); }
            finally { if (en != null) Marshal.ReleaseComObject(en); if (folder != null) Marshal.ReleaseComObject(folder); }

            foreach (var e in all) if (!ix.ById.ContainsKey(e.Id)) ix.ById[e.Id] = e;
            ix.Shown = ix.ById.Values.Where(e => !e.Hidden).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Id, StringComparer.Ordinal).ToList();
            // An exe stands for one app: the plain shortcut wins; one with arguments counts only when it is the only one and not a script host.
            foreach (var g in ix.Shown.Where(e => e.ExePath != null).GroupBy(ExeKey, StringComparer.OrdinalIgnoreCase))
            {
                var plain = g.FirstOrDefault(e => string.IsNullOrEmpty(e.Args) || IsSquirrel(e));
                if (plain == null && g.Count() == 1 && !Hosts.Contains(Path.GetFileNameWithoutExtension(g.Key))) plain = g.First();
                if (plain != null) ix.ByExe[g.Key] = plain;
            }
            return ix;
        }
        static readonly HashSet<string> Hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "cmd", "powershell", "pwsh", "mmc", "rundll32", "msiexec", "explorer", "python", "pythonw", "node", "java", "javaw", "wscript", "cscript", "conhost", "control", "wsl", "bash", "git-bash", "Update" };
        static bool IsSquirrel(AppEntry e) => e.Args != null && e.Args.IndexOf("--processStart", StringComparison.OrdinalIgnoreCase) >= 0;
        static string ExeKey(AppEntry e)
        {
            if (IsSquirrel(e))
            {
                var m = Regex.Match(e.Args, "--processStart[ =]+\"?([^\"]+?\\.exe)", RegexOptions.IgnoreCase);
                if (m.Success) return NormalExe(Path.Combine(Path.GetDirectoryName(e.ExePath), m.Groups[1].Value));
            }
            return NormalExe(e.ExePath);
        }

        static AppEntry Read(Shell.IShellItem2 it)
        {
            var id = Shell.DisplayName(it, 0x80018001); var name = Shell.DisplayName(it, 0);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) return null;
            var target = TargetOf(id) ?? Shell.GetString(it, Shell.PKEY_LinkTarget);
            var e = new AppEntry { Id = id, Name = name, Args = Shell.GetString(it, Shell.PKEY_LinkArguments), Pidl = Shell.PidlOf(it) };
            if (target != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) e.ExePath = target;
            e.Hidden = IsNoise(e, target);
            return e;
        }
        /// Real path for path-like ids, else null.
        static string TargetOf(string id)
        {
            if (id.Length > 3 && id[1] == ':' && id[2] == '\\') return id;
            if (id.Length > 39 && id[0] == '{' && id[37] == '}' && id[38] == '\\') { Guid g; if (Guid.TryParse(id.Substring(0, 38), out g)) { var r = Shell.KnownFolder(g); if (r != null) return Path.Combine(r, id.Substring(39)); } }
            return null;
        }
        static readonly HashSet<string> DocExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".chm", ".hlp", ".pdf", ".htm", ".html", ".mht", ".txt", ".rtf", ".md", ".doc", ".docx", ".url", ".xml", ".log", ".nfo" };
        static readonly Regex UninstallName = new Regex(@"^(un-?install|deinstall|remove)\b", RegexOptions.IgnoreCase);
        static readonly Regex UninstallExe = new Regex(@"^(unins\d*|uninst|uninstall(er)?)\.exe$", RegexOptions.IgnoreCase);
        static readonly Regex HelpName = new Regex(@"\b(docs|documentation|manual|user guide|read ?me|release notes|website|faqs?)\b", RegexOptions.IgnoreCase);
        static bool IsNoise(AppEntry e, string target)
        {
            if (e.Id.IndexOf('!') > 0 && target == null) return false;      // packaged app
            if (Regex.IsMatch(e.Id, "^(https?|ftp|mailto|file):", RegexOptions.IgnoreCase)) return true;
            if (UninstallName.IsMatch(e.Name)) return true;
            if (e.Id.StartsWith("Microsoft.AutoGenerated.", StringComparison.Ordinal) && HelpName.IsMatch(e.Name)) return true;
            if (target == null) return false;
            if (Regex.IsMatch(target, "^https?:", RegexOptions.IgnoreCase)) return true;
            try
            {
                if (DocExt.Contains(Path.GetExtension(target)) || UninstallExe.IsMatch(Path.GetFileName(target))) return true;
                return !target.StartsWith(@"\\") && Directory.Exists(target);
            }
            catch (ArgumentException) { return false; }
        }

        // ---- installs and uninstalls while running -------------------------------------------------------------------

        static HwndSource _watch; static DispatcherTimer _reload;
        static void Watch()
        {
            try
            {
                _reload = new DispatcherTimer(DispatcherPriority.Background, _ui) { Interval = TimeSpan.FromSeconds(3) };
                _reload.Tick += (s, e) => { _reload.Stop(); LoadAsync(); };
                _watch = new HwndSource(new HwndSourceParameters("GlassApps") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
                _watch.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
                {
                    if (msg == 0x8001) { handled = true; _reload.Stop(); _reload.Start(); }
                    return IntPtr.Zero;
                });
                var apps = Shell.Parse("shell:AppsFolder"); if (apps == null) return;
                IntPtr pidl; int hr = Shell.SHGetIDListFromObject(apps, out pidl); Marshal.ReleaseComObject(apps); if (hr != 0) return;
                var e1 = new Shell.NotifyEntry { Pidl = pidl, Recursive = false };
                // shell-level + new delivery; create, delete, rename, updateitem, updatedir
                uint id = Shell.SHChangeNotifyRegister(_watch.Handle, 0x0002, 0x1 | 0x2 | 0x4 | 0x2000 | 0x1000, 0x8001, 1, ref e1);
                Marshal.FreeCoTaskMem(pidl);
                if (id != 0) _ui.ShutdownStarted += (s, e) => Shell.SHChangeNotifyDeregister(id);
            }
            catch (Exception x) { Log.Write("apps: no change notifications: " + x.Message); }
        }

        // ---- icons -------------------------------------------------------------------------------------------------

        static readonly ConcurrentDictionary<string, ImageSource> Icons = new ConcurrentDictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        /// Physical px; cached and frozen; any thread. Null when there is none. Ids that are plain exe paths work too.
        public static ImageSource GetIcon(string id, int px)
        {
            if (string.IsNullOrEmpty(id) || px <= 0) return null; var chosen = AppIcons.Of(id, px); if (chosen != null) return chosen;
            if (FilesApp.Is(id)) { ImageSource own; var key = "a|" + px + "|" + id; if (!Icons.TryGetValue(key, out own)) Icons[key] = own = RecycleBin.Stock(3, px); return own; }      // a folder
            return Cached("a|" + px + "|" + id, true, () =>
            {
                var e = Find(id); Shell.IShellItem2 it = null;
                if (e != null) it = Shell.FromPidl(e.Pidl);
                if (it == null) it = Shell.Parse(@"shell:AppsFolder\" + id);
                if (it == null) { var p = TargetOf(id); if (p != null) it = Shell.Parse(p); }
                return it;
            }, px);
        }
        static readonly HashSet<string> OwnIcon = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "", ".exe", ".lnk", ".ico", ".cur", ".ani", ".url", ".scr", ".msc", ".cpl", ".appref-ms", ".website", ".library-ms", ".search-ms" };
        /// File, folder or shell: path; cached and frozen; any thread. Ordinary files share one icon per extension.
        public static ImageSource GetFileIcon(string path, int px)
        {
            if (string.IsNullOrEmpty(path) || px <= 0) return null;
            string ext = "";
            try { if (path.IndexOf(':') == 1 || path.StartsWith(@"\\")) ext = Path.GetExtension(path); } catch (ArgumentException) { return null; }
            bool own = OwnIcon.Contains(ext) || Directory.Exists(path);
            return Cached("f|" + px + "|" + (own ? path : "*" + ext), own, () => Shell.Parse(path), px);
        }
        static ImageSource Cached(string key, bool keepMiss, Func<Shell.IShellItem2> open, int px)
        {
            ImageSource r; if (Icons.TryGetValue(key, out r)) return r;
            Func<ImageSource> load = () =>
            {
                Shell.IShellItem2 it = null;
                try { it = open(); return it == null ? null : Shell.Image(it, px); }
                catch (Exception x) { Log.Write("icon failed: " + x.GetType().Name + " 0x" + x.HResult.ToString("x")); return null; }
                finally { if (it != null) Marshal.ReleaseComObject(it); }
            };
            // Shell items want an STA. Pool threads are MTA, so hand those over to one long-lived STA thread.
            r = Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? load() : IconThread.Value.Invoke(load, DispatcherPriority.Normal);
            if (r != null || keepMiss)
            {
                if (Icons.Count > 3000) Icons.Clear();
                Icons[key] = r;
            }
            return r;
        }
        internal static T OnIconThread<T>(Func<T> f) => IconThread.Value.Invoke(f, DispatcherPriority.Normal);
        static readonly Lazy<Dispatcher> IconThread = new Lazy<Dispatcher>(() =>
        {
            Dispatcher d = null; var ready = new ManualResetEventSlim();
            var t = new Thread(() => { d = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true, Name = "Icons" };
            t.SetApartmentState(ApartmentState.STA); t.Start(); ready.Wait(); return d;
        });

        // ---- starting things -----------------------------------------------------------------------------------------

        /// Starts the app (new instance). Returns at once.
        public static void Launch(string id)
        {
            if (string.IsNullOrEmpty(id)) return; if (FilesApp.Is(id)) { FilesApp.Launch(); return; }
            var e = Find(id);
            Shell.RunSta(() =>
            {
                Shell.AllowSetForegroundWindow(-1);     // let the new window come to the front
                if (id.IndexOf('!') > 0 && (e == null || e.ExePath == null))
                {
                    object mgr = null;
                    try
                    {
                        mgr = new Shell.ApplicationActivationManager(); Shell.CoAllowSetForegroundWindow(mgr, IntPtr.Zero);
                        uint pid; int hr = ((Shell.IApplicationActivationManager)mgr).ActivateApplication(id, null, 0, out pid);
                        if (hr >= 0) return;
                        Log.Write("launch: activation failed 0x" + hr.ToString("x"));
                    }
                    catch (Exception x) { Log.Write("launch: activation failed: " + x.Message); }
                    finally { if (mgr != null) Marshal.ReleaseComObject(mgr); }
                }
                if (e != null && e.Pidl != null && Shell.Execute(null, e.Pidl)) return;
                if (Shell.Execute(@"shell:AppsFolder\" + id, null)) return;
                var p = TargetOf(id); if (p != null) Shell.Execute(p, null); else Log.Write("launch: nothing left to try");
            });
        }
        /// File, folder, shell: or ms-settings: target. Returns at once. Folders open in our explorer while that is on.
        public static void Open(string pathOrUri)
        {
            if (string.IsNullOrEmpty(pathOrUri)) return;
            Shell.RunSta(() => { Shell.AllowSetForegroundWindow(-1); if (!FilesApp.TryOpen(pathOrUri)) Shell.Execute(pathOrUri, null); });
        }

        // ---- taskbar pins ----------------------------------------------------------------------------------------------

        /// App ids of the user's taskbar pins, in taskbar order. Best after LoadAsync (packaged pins need the catalog).
        public static IReadOnlyList<string> TaskbarPins()
        {
            var found = new List<KeyValuePair<int, string>>(); byte[] blob = null;
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband")) blob = k == null ? null : k.GetValue("Favorites") as byte[]; }
            catch (Exception x) { Log.Write("pins: order unknown: " + x.Message); }
            // The blob is a list of shell item ids in taskbar order; each holds the shortcut's file name, or the id of a packaged app.
            string even = blob == null ? "" : Encoding.Unicode.GetString(blob), odd = blob == null || blob.Length < 2 ? "" : Encoding.Unicode.GetString(blob, 1, blob.Length - 1);
            Func<string, int> at = s =>
            {
                int a = even.IndexOf(s, StringComparison.OrdinalIgnoreCase), b = odd.IndexOf(s, StringComparison.OrdinalIgnoreCase);
                a = a < 0 ? int.MaxValue : a * 2; b = b < 0 ? int.MaxValue : b * 2 + 1; return Math.Min(a, b);
            };
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
                if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "*.lnk").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    var id = ShortcutId(f);
                    if (id != null) found.Add(new KeyValuePair<int, string>(at(Path.GetFileName(f)), id));
                }
            }
            catch (Exception x) { Log.Write("pins: " + x.Message); }
            foreach (var e in All) if (e.Id.IndexOf('!') > 0) { int i = at(e.Id + "\0"); if (i != int.MaxValue) found.Add(new KeyValuePair<int, string>(i, e.Id)); }
            return found.OrderBy(p => p.Key).Select(p => p.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        static string ShortcutId(string lnk)
        {
            Shell.IShellItem2 it = null;
            try
            {
                it = Shell.Parse(lnk); if (it == null) return null;
                var id = Shell.GetString(it, Shell.PKEY_AppId); var known = Find(id); if (known != null) return known.Id;
                var target = Shell.GetString(it, Shell.PKEY_LinkTarget); known = FindByExe(target);
                if (known != null) return known.Id;
                return id ?? (target != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target : null);
            }
            catch (Exception x) { Log.Write("pins: one shortcut unreadable: " + x.GetType().Name); return null; }
            finally { if (it != null) Marshal.ReleaseComObject(it); }
        }
    }

    /// Shell COM used by AppCatalog and WindowTracker.
    static class Shell
    {
        [StructLayout(LayoutKind.Sequential)] public struct PropKey { public Guid Fmt; public int Pid; public PropKey(string g, int p) { Fmt = new Guid(g); Pid = p; } }
        [StructLayout(LayoutKind.Sequential)] public struct PropVariant { public ushort Vt, R1, R2, R3; public IntPtr P, P2; }
        public static readonly PropKey PKEY_AppId = new PropKey("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 5),
            PKEY_LinkTarget = new PropKey("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25", 2), PKEY_LinkArguments = new PropKey("436F2667-14E2-4FEB-B30A-146C53B5B674", 100);
        public static readonly Guid BHID_EnumItems = new Guid("94f60519-2850-4924-aa5a-d15e84868039");

        [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IShellItem2
        {
            [PreserveSig] int BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int GetParent(out IntPtr p);
            [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name);
            [PreserveSig] int GetAttributes(uint mask, out uint attrs);
            [PreserveSig] int Compare(IntPtr other, uint hint, out int order);
            [PreserveSig] int GetPropertyStore(int flags, ref Guid riid, out IntPtr p);
            [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, IntPtr unk, ref Guid riid, out IntPtr p);
            [PreserveSig] int GetPropertyStoreForKeys(IntPtr keys, uint n, int flags, ref Guid riid, out IntPtr p);
            [PreserveSig] int GetPropertyDescriptionList(ref PropKey k, ref Guid riid, out IntPtr p);
            [PreserveSig] int Update(IntPtr bc);
            [PreserveSig] int GetProperty(ref PropKey k, out PropVariant v);
            [PreserveSig] int GetCLSID(ref PropKey k, out Guid g);
            [PreserveSig] int GetFileTime(ref PropKey k, out long t);
            [PreserveSig] int GetInt32(ref PropKey k, out int i);
            [PreserveSig] int GetString(ref PropKey k, out IntPtr s);
        }
        [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IEnumShellItems { [PreserveSig] int Next(uint n, [MarshalAs(UnmanagedType.Interface)] out IShellItem2 item, out uint got); }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbm); }
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IPropertyStore { [PreserveSig] int GetCount(out uint n); [PreserveSig] int GetAt(uint i, out PropKey k); [PreserveSig] int GetValue(ref PropKey k, out PropVariant v); }
        [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IApplicationActivationManager { [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string args, int options, out uint pid); }
        [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] public class ApplicationActivationManager { }

        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string name, IntPtr bc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem2 o);
        [DllImport("shell32")] static extern int SHCreateItemFromIDList(byte[] pidl, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem2 o);
        [DllImport("shell32")] public static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object o, out IntPtr pidl);
        [DllImport("shell32")] static extern uint ILGetSize(IntPtr pidl);
        [DllImport("shell32")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
        [DllImport("shell32")] public static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore s);
        [StructLayout(LayoutKind.Sequential)] public struct NotifyEntry { public IntPtr Pidl; [MarshalAs(UnmanagedType.Bool)] public bool Recursive; }
        [DllImport("shell32")] public static extern uint SHChangeNotifyRegister(IntPtr h, int sources, int events, uint msg, int n, ref NotifyEntry e);
        [DllImport("shell32")] public static extern bool SHChangeNotifyDeregister(uint id);
        [DllImport("ole32")] static extern int PropVariantClear(ref PropVariant v);
        [DllImport("ole32")] public static extern int CoAllowSetForegroundWindow([MarshalAs(UnmanagedType.IUnknown)] object o, IntPtr r);
        [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int pid);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ExecInfo { public int cb; public uint mask; public IntPtr hwnd; public string verb, file, args, dir; public int show; public IntPtr inst, pidl; public string cls; public IntPtr hkey; public uint hotkey; public IntPtr icon, process; }
        [DllImport("shell32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ShellExecuteEx(ref ExecInfo i);

        public static IShellItem2 Parse(string name) { var iid = typeof(IShellItem2).GUID; IShellItem2 o; return SHCreateItemFromParsingName(name, IntPtr.Zero, ref iid, out o) == 0 ? o : null; }
        public static IShellItem2 FromPidl(byte[] pidl) { if (pidl == null) return null; var iid = typeof(IShellItem2).GUID; IShellItem2 o; return SHCreateItemFromIDList(pidl, ref iid, out o) == 0 ? o : null; }
        public static byte[] PidlOf(IShellItem2 it)
        {
            IntPtr p; if (SHGetIDListFromObject(it, out p) != 0) return null;
            var b = new byte[ILGetSize(p)]; Marshal.Copy(p, b, 0, b.Length); Marshal.FreeCoTaskMem(p); return b;
        }
        static string Take(IntPtr p) { if (p == IntPtr.Zero) return null; var s = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); return string.IsNullOrEmpty(s) ? null : s; }
        public static string DisplayName(IShellItem2 it, uint sigdn) { IntPtr p; return it.GetDisplayName(sigdn, out p) == 0 ? Take(p) : null; }
        public static string GetString(IShellItem2 it, PropKey k) { IntPtr p; return it.GetString(ref k, out p) == 0 ? Take(p) : null; }
        static readonly ConcurrentDictionary<Guid, string> Known = new ConcurrentDictionary<Guid, string>();
        public static string KnownFolder(Guid g) => Known.GetOrAdd(g, x => { IntPtr p; int hr = SHGetKnownFolderPath(ref x, 0, IntPtr.Zero, out p); var s = Take(p); return hr == 0 ? s : null; });

        /// AppUserModel.ID set on a window, or null.
        public static string WindowAppId(IntPtr h)
        {
            var iid = typeof(IPropertyStore).GUID; IPropertyStore s;
            if (SHGetPropertyStoreForWindow(h, ref iid, out s) != 0 || s == null) return null;
            try
            {
                var k = PKEY_AppId; PropVariant v; if (s.GetValue(ref k, out v) != 0) return null;
                var r = v.Vt == 31 ? Marshal.PtrToStringUni(v.P) : v.Vt == 8 ? Marshal.PtrToStringBSTR(v.P) : null;
                PropVariantClear(ref v); return string.IsNullOrEmpty(r) ? null : r;
            }
            finally { Marshal.ReleaseComObject(s); }
        }

        public static bool Execute(string file, byte[] pidl)
        {
            var pin = pidl == null ? default(GCHandle) : GCHandle.Alloc(pidl, GCHandleType.Pinned);
            try
            {
                // NOASYNC (the thread ends right after) | FLAG_NO_UI | IDLIST
                var i = new ExecInfo { cb = Marshal.SizeOf(typeof(ExecInfo)), mask = 0x100u | 0x400u | (pidl == null ? 0u : 4u), file = file, show = 1, pidl = pidl == null ? IntPtr.Zero : pin.AddrOfPinnedObject() };
                if (ShellExecuteEx(ref i)) return true;
                int err = Marshal.GetLastWin32Error(); Log.Write("open failed: " + err + ", " + (file == null || pidl != null ? "app" : file.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "web page" : file.StartsWith("ms-", StringComparison.OrdinalIgnoreCase) ? "Windows page" : file.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || file.StartsWith("::") ? "shell" : file.Length > 2 && file[1] == ':' ? "path" : "other"));
                return err == 1223;     // the user said no to the elevation prompt: do not ask again
            }
            finally { if (pin.IsAllocated) pin.Free(); }
        }

        public static Task RunSta(Action a)
        {
            var done = new TaskCompletionSource<int>();
            var t = new Thread(() => { try { a(); } catch (Exception x) { Log.Write("shell work failed: " + x.Message); } done.TrySetResult(0); }) { IsBackground = true, Name = "Shell work" };
            t.SetApartmentState(ApartmentState.STA); t.Start(); return done.Task;
        }

        // ---- HBITMAP to a frozen BitmapSource --------------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, W, H, Stride; public ushort Planes, Bpp; public IntPtr Bits; }
        [StructLayout(LayoutKind.Sequential)] struct BMIH { public int Size, W, H; public ushort Planes, Bpp; public int Comp, ImgSize, X, Y, Used, Important; }
        [DllImport("gdi32")] static extern int GetObject(IntPtr h, int n, out BITMAP b);
        [DllImport("gdi32")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BMIH i, uint usage);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

        public static ImageSource Image(IShellItem2 it, int px)
        {
            IntPtr hbm; int hr = ((IShellItemImageFactory)it).GetImage(new SIZE { W = px, H = px }, 4 /* ICONONLY, RESIZETOFIT is 0 */, out hbm);
            if (hr != 0 || hbm == IntPtr.Zero) return null;
            try
            {
                BITMAP b; if (GetObject(hbm, Marshal.SizeOf(typeof(BITMAP)), out b) == 0) return null;
                int w = b.W, h = Math.Abs(b.H); var px4 = new byte[w * h * 4];
                // A negative height asks GDI for top-down rows whichever way the source is stored.
                var i = new BMIH { Size = 40, W = w, H = -h, Planes = 1, Bpp = 32 };
                var dc = GetDC(IntPtr.Zero); int got = GetDIBits(dc, hbm, 0, (uint)h, px4, ref i, 0); ReleaseDC(IntPtr.Zero, dc);
                if (got == 0) return null;
                bool anyAlpha = false, straight = false;
                for (int p = 0; p < px4.Length; p += 4) { byte a = px4[p + 3]; if (a != 0) anyAlpha = true; if (px4[p] > a || px4[p + 1] > a || px4[p + 2] > a) straight = true; }
                if (!anyAlpha) { for (int p = 3; p < px4.Length; p += 4) px4[p] = 255; straight = false; }
                var s = BitmapSource.Create(w, h, 96, 96, straight ? PixelFormats.Bgra32 : PixelFormats.Pbgra32, null, px4, w * 4);
                s.Freeze(); return s;
            }
            finally { DeleteObject(hbm); }
        }
    }
}
