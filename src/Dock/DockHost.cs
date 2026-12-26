using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassDesktop
{
    /// What the dock needs from the rest of the app. Tests derive from it to supply sample apps.
    internal class DockHost
    {
        public const string BinPath = "shell:RecycleBinFolder";
        public virtual IReadOnlyList<WinInfo> Windows => WindowTracker.Windows;
        public virtual WinInfo Foreground => WindowTracker.Foreground;
        /// Number of the monitor, see Native.Monitors.
        public int Monitor;
        public virtual bool FullScreen => !BarCall.On(Monitor) && (WindowTracker.FullScreenOn(Monitor) || GameMode.Active);
        /// A window is where the dock rests.
        public virtual bool Covered => !BarCall.On(Monitor) && Settings.Current.DockHidesForWindows && WindowTracker.CoveredOn(Monitor);
        public virtual void SetZone(Native.RECT r) => WindowTracker.SetDockZone(r, Monitor);
        /// Without the Windows taskbar the dock carries the Start button and owns the whole bottom edge.
        public virtual bool ReplacesTaskbar => Taskbar.Hidden;
        public virtual bool ShowsStart => true;
        public virtual void OpenStart(bool tools) => Taskbar.OpenStart(tools);
        /// 1 = the size in the design. Growth in DIPs of the icon under the pointer, at that size.
        public virtual double Size => Math.Max(50, Math.Min(110, Settings.Current.DockSize)) / 100.0;
        public virtual double Growth => Math.Max(0, Math.Min(100, Settings.Current.DockMagnify)) * .4;
        public virtual bool ShowsBin => Settings.Current.DockShowsBin;
        public virtual bool CatalogReady => AppCatalog.All.Count > 0;
        public virtual AppEntry Find(string id) => AppCatalog.Find(id);
        public virtual IReadOnlyList<string> LoadPins() => Settings.Current.DockApps;
        public virtual IReadOnlyList<string> TaskbarPins() => AppCatalog.TaskbarPins();
        public virtual void Activate(IntPtr h) => WindowTracker.Activate(h);
        public virtual void Minimize(IntPtr h) => WindowTracker.Minimize(h);
        public virtual void Close(IntPtr h) => WindowTracker.Close(h);
        public virtual void Launch(string id) { if (FilesApp.On && id == FilesApp.Explorer && Windows.All(w => w.AppId != id)) FilesApp.Open(null); else if (IsPath(id)) AppCatalog.Open(id); else AppCatalog.Launch(id); }
        public virtual void OpenBin() => AppCatalog.Open(BinPath);
        public virtual void Listen(Action changed) { WindowTracker.Changed += changed; BarCall.Changed += changed; AppCatalog.Changed += changed; Attention.Changed += changed; }
        public virtual void Unlisten(Action changed) { WindowTracker.Changed -= changed; BarCall.Changed -= changed; AppCatalog.Changed -= changed; Attention.Changed -= changed; }
        /// Any thread.
        public virtual ImageSource Icon(string id, int px) => AppIcons.Of(id, px) ?? (IsPath(id) ? AppCatalog.GetFileIcon(id, px) : AppCatalog.GetIcon(id, px));

        public virtual DockGroup Group(string pin) => DockGroups.Find(Settings.Current.DockGroups, pin);
        /// Copies go in, and only what was changed on purpose is saved.
        public virtual List<DockGroup> Groups() => (Settings.Current.DockGroups ?? new List<DockGroup>()).Where(g => g != null && g.Id != null).Select(g => new DockGroup { Id = g.Id, Name = g.Name, Apps = (g.Apps ?? new List<string>()).ToList() }).ToList();
        public virtual void SaveGroups(List<DockGroup> g) => Settings.Current.DockGroups = g;
        static Task _save = Task.FromResult(0);
        public virtual void SavePins(List<string> ids) { Settings.Current.DockApps = ids; Settings.Tell(); _save = _save.ContinueWith(_ => Settings.Save(), TaskScheduler.Default); }

        public virtual void Open(string path) => Task.Run(() => { try { if (FilesApp.TryOpen(path)) return; using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true })) { } } catch (Exception x) { Log.Write("dock: folder: 0x" + x.HResult.ToString("X8")); } });
        /// Folders to show before the bin.
        public virtual List<string> Folders()
        {
            var s = Settings.Current; if (s.DockFolders == null) { var d = Downloads(); s.DockFolders = d == null ? new List<string>() : new List<string> { d }; }
            return s.DockFolders;
        }
        public virtual void SaveFolders(List<string> f) { Settings.Current.DockFolders = f; Settings.Apply(); }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath(ref Guid id, int flags, IntPtr token, out IntPtr path);
        static string Downloads()
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B"); IntPtr p; if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }
        public virtual ImageSource FolderIcon(string path, int px) => AppCatalog.GetFileIcon(path, px);
        public virtual bool ShowsBadges => Settings.Current.DockBadges;
        static readonly HashSet<string> Browsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "brave", "firefox", "opera", "vivaldi", "arc", "zen" };
        /// Chat apps put the number of unread messages in front of their window title: "(3) Friends". In a browser that number belongs to some page, so those are left out.
        internal static int Unread(IEnumerable<WinInfo> windows)
        {
            var most = 0;
            foreach (var w in windows)
            {
                if (string.IsNullOrEmpty(w.Title) || w.Title[0] != '(' || Browsers.Contains(System.IO.Path.GetFileNameWithoutExtension(w.ExePath ?? ""))) continue;
                int end = w.Title.IndexOf(')'), n; if (end > 1 && end < 7 && int.TryParse(w.Title.Substring(1, end - 1).TrimEnd('+'), out n)) most = Math.Max(most, n);
            }
            return most;
        }

        /// At exit: lets a save that is still queued finish.
        public static void FlushSaves() { try { _save.Wait(2000); } catch (Exception) { } }

        /// Apps the catalogue does not know are identified by the full path of their program.
        public static bool IsPath(string id) => id != null && id.Length > 3 && id[1] == ':' && id[2] == '\\';
    }

    /// State and icon of the Recycle Bin. The state is read on any thread; changes arrive as a window message.
    internal static class RecycleBin
    {
        [StructLayout(LayoutKind.Sequential)] struct QueryInfo { public int Size; public long Bytes, Items; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct StockIcon { public int Size; public IntPtr Icon; public int SysIndex, Index; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path; }
        [StructLayout(LayoutKind.Sequential)] struct NotifyEntry { public IntPtr Pidl; [MarshalAs(UnmanagedType.Bool)] public bool Recursive; }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref QueryInfo i);
        [DllImport("shell32")] static extern int SHGetStockIconInfo(int id, uint flags, ref StockIcon i);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, out IntPtr icon, out uint id, uint n, uint flags);
        [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr bc, out IntPtr pidl, uint attrIn, out uint attrOut);
        [DllImport("shell32")] static extern uint SHChangeNotifyRegister(IntPtr h, int sources, int events, uint msg, int n, ref NotifyEntry e);
        [DllImport("shell32")] static extern bool SHChangeNotifyDeregister(uint id);

        public static bool IsFull()
        {
            var i = new QueryInfo { Size = Marshal.SizeOf(typeof(QueryInfo)) };
            return SHQueryRecycleBin(null, ref i) == 0 && i.Items > 0;
        }
        public static ImageSource Icon(bool full, int px) => Stock(full ? 32 : 31, px);
        /// One of the icons Windows uses itself, by its SHSTOCKICONID. Any thread.
        internal static ImageSource Stock(int id, int px)
        {
            var i = new StockIcon { Size = Marshal.SizeOf(typeof(StockIcon)) };
            if (SHGetStockIconInfo(id, 0, ref i) != 0) return null;
            if (PrivateExtractIcons(Environment.ExpandEnvironmentVariables(i.Path), i.Index, px, px, out var h, out _, 1, 0) == 0 || h == IntPtr.Zero) return null;
            try { var b = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b; }
            finally { DestroyIcon(h); }
        }
        /// Posts msg to the window whenever the bin changes. 0 = not available.
        public static uint Watch(IntPtr hwnd, uint msg)
        {
            if (SHParseDisplayName(DockHost.BinPath, IntPtr.Zero, out var pidl, 0, out _) != 0) return 0;
            try { var e = new NotifyEntry { Pidl = pidl, Recursive = true }; return SHChangeNotifyRegister(hwnd, 3, 0x7FFFFFFF, msg, 1, ref e); }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }
        public static void Unwatch(uint id) { if (id != 0) SHChangeNotifyDeregister(id); }
    }
}
