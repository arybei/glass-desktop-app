using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// A file, a folder, a drive or a place in the explorer.
    internal sealed class FileEntry : INotifyPropertyChanged
    {
        public string Path { get; set; } public string Name { get; set; }
        public bool Folder, Hidden, Online, Picture; public DateTime Changed; public long Bytes = -1; public string Kind = "", Where = "", Free; public double Used = -1;
        /// A place whose folder only Windows can show, such as the Recycle Bin.
        public bool Foreign; public string Glyph;
        ImageSource _icon; public ImageSource Icon { get => _icon; set { _icon = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Icon")); } }
        /// The size in pixels the icon was asked for, so that it is asked once.
        internal int Asked; internal bool HasPicture;
        public event PropertyChangedEventHandler PropertyChanged;
        public override string ToString() => Name;       // screen readers and typing a name
        public string When => Changed == DateTime.MinValue ? "" : Day(Changed);
        public string Size => Bytes < 0 ? "" : LookFile.Size(Bytes);
        static string Day(DateTime d)
        {
            var days = (DateTime.Today - d.Date).Days; var t = d.ToString("HH:mm");
            return days == 0 ? "Today, " + t : days == 1 ? "Yesterday, " + t : days > 1 && days < 7 ? d.ToString("dddd") + ", " + t : d.Year == DateTime.Today.Year ? d.ToString("d MMMM") + ", " + t : d.ToString("d MMMM yyyy");
        }

        static readonly HashSet<string> Pics = Set(".jpg .jpeg .jfif .png .gif .bmp .webp .heic .heif .avif .tif .tiff .dng .cr2 .nef .arw"), Films = Set(".mp4 .m4v .mov .mkv .webm .avi .wmv"), Sounds = Set(".mp3 .wav .flac .m4a .aac .wma .ogg .opus"), Texts = Set(".txt .md .log .csv .json .xml .ini"), Docs = Set(".pdf .doc .docx .odt .rtf .xls .xlsx .ods .ppt .pptx .txt .md .csv"), Zips = Set(".zip .rar .7z .tar .gz"), Apps = Set(".exe .msi .bat .cmd");
        static HashSet<string> Set(string s) => new HashSet<string>(s.Split(' '), StringComparer.OrdinalIgnoreCase);
        static string KindOf(string ext) => Pics.Contains(ext) ? "Picture" : Films.Contains(ext) ? "Video" : Sounds.Contains(ext) ? "Sound" : Texts.Contains(ext) ? "Text" : Docs.Contains(ext) ? "Document" : Zips.Contains(ext) ? "Archive" : Apps.Contains(ext) ? "App" : ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase) ? "Link" : ext.Length > 1 ? ext.Substring(1).ToUpperInvariant() + " file" : "File";
        public bool Is(string group) => group == "All" || (group == "Folders" ? Folder : !Folder && (group == "Pictures" ? Kind == "Picture" : group == "Videos" ? Kind == "Video" : Docs.Contains(System.IO.Path.GetExtension(Path))));

        public static FileEntry Of(FileSystemInfo f)
        {
            var dir = (f.Attributes & FileAttributes.Directory) != 0; var ext = dir ? "" : f.Extension; var online = ((int)f.Attributes & (0x1000 | 0x40000 | 0x400000)) != 0;
            var link = ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase);
            return new FileEntry { Path = f.FullName, Name = link ? System.IO.Path.GetFileNameWithoutExtension(f.Name) : f.Name, Folder = dir, Hidden = (f.Attributes & FileAttributes.Hidden) != 0, Online = online, Changed = f.LastWriteTime, Bytes = dir ? -1 : ((FileInfo)f).Length, Kind = dir ? "Folder" : KindOf(ext), Picture = !dir && !online && (Pics.Contains(ext) || Films.Contains(ext) || ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) };
        }
        public static FileEntry Of(FileHit h)
        {
            var ext = h.Folder ? "" : System.IO.Path.GetExtension(h.Path); return new FileEntry { Path = h.Path, Name = h.Name ?? System.IO.Path.GetFileName(h.Path), Folder = h.Folder, Changed = h.Modified, Kind = h.Folder ? "Folder" : KindOf(ext), Where = Places_.Short(System.IO.Path.GetDirectoryName(h.Path)), Picture = false };
        }
    }

    /// Reads a folder and tells when something in it changes. One per list on the screen.
    internal sealed class FolderReader : IDisposable
    {
        readonly Dispatcher _ui = Dispatcher.CurrentDispatcher; readonly DispatcherTimer _soon; FileSystemWatcher _watch; volatile int _turn; public string Folder { get; private set; }
        /// What was read, or a plain sentence that says why not. UI thread.
        public event Action<List<FileEntry>, string> Came;
        public FolderReader() { _soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; _soon.Tick += (s, e) => { _soon.Stop(); Read(); }; }
        public void Open(string folder) { Folder = folder; Unwatch(); Read(true); }
        public void Read(bool watch = false)
        {
            var folder = Folder; var turn = ++_turn; if (folder == null) return;
            Task.Run(() =>
            {
                string problem; var l = List(folder, () => turn != _turn, out problem); if (turn != _turn) return;
                _ui.BeginInvoke(new Action(() => { if (turn != _turn) return; if (watch && problem == null) Watch(folder); Came?.Invoke(l, problem); }));
            });
        }
        internal static List<FileEntry> List(string folder, Func<bool> stop, out string problem)
        {
            var l = new List<FileEntry>(); problem = null; var n = 0;
            try
            {
                var d = new DirectoryInfo(folder); if (!d.Exists) { problem = "This folder is no longer there"; return l; }
                foreach (var f in d.EnumerateFileSystemInfos())
                {
                    if ((++n & 255) == 0 && stop()) return l; var a = f.Attributes; if ((a & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System)) continue;
                    if ((a & FileAttributes.Hidden) != 0 && !FilesState.Now.Hidden) continue; try { l.Add(FileEntry.Of(f)); } catch (IOException) { }
                }
            }
            catch (UnauthorizedAccessException) { problem = "You have no access to this folder"; }
            catch (Exception x) { Log.Write("files: folder unreadable: " + x.GetType().Name); problem = "This folder cannot be read"; }
            return l;
        }
        void Watch(string folder)
        {
            Unwatch(); try
            {
                var w = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size, InternalBufferSize = 16384 };
                // Whatever happens, the folder is read again a moment later; a download that grows asks at most four times a second.
                Action later = () => _ui.BeginInvoke(new Action(() => { if (_watch == w && !_soon.IsEnabled) _soon.Start(); })); w.Created += (s, e) => later(); w.Deleted += (s, e) => later(); w.Renamed += (s, e) => later(); w.Changed += (s, e) => later(); w.Error += (s, e) => later();
                w.EnableRaisingEvents = true; _watch = w;
            }
            catch (Exception x) { Log.Write("files: folder not watched: " + x.GetType().Name); }
        }
        // A folder on a slow or lost network drive can make the watcher wait.
        void Unwatch() { var w = _watch; _watch = null; _soon.Stop(); if (w != null) Task.Run(() => { try { w.Dispose(); } catch (Exception) { } }); }
        public void Dispose() { _turn++; Unwatch(); }
    }

    /// The order of a list, by the chosen column.
    internal sealed class FileOrder : IComparer<FileEntry>
    {
        [DllImport("shlwapi", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
        readonly string _by; readonly bool _down; public FileOrder(string by, bool down) { _by = by; _down = down; }
        public int Compare(FileEntry a, FileEntry b)
        {
            // As in the explorer of Windows: by name, size and kind the folders are together, first or last; by date everything is mixed.
            if (a.Folder != b.Folder && _by != "changed" && _by != "where") return a.Folder != _down ? -1 : 1; var r = _by == "changed" ? a.Changed.CompareTo(b.Changed) : _by == "size" ? a.Bytes.CompareTo(b.Bytes) : _by == "kind" ? string.Compare(a.Kind, b.Kind, StringComparison.CurrentCulture) : _by == "where" ? StrCmpLogicalW(a.Where, b.Where) : 0;
            if (r == 0) { r = StrCmpLogicalW(a.Name, b.Name); if (_by != "name") return r != 0 ? r : string.CompareOrdinal(a.Path, b.Path); } if (r == 0) r = string.CompareOrdinal(a.Path, b.Path); return _down ? -r : r;
        }
    }

    /// Where the user goes: known folders, pinned folders, drives.
    internal static class Places_
    {
        static string Known(string g) => Shell.KnownFolder(new Guid(g));
        public static readonly string Desktop = Known("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), Downloads = Known("374DE290-123F-4565-9164-39C4925E467B"), Documents = Known("FDD39AD0-238F-46AF-ADB4-6C85480369C7"), Pictures = Known("33E28130-4E1E-4676-835A-98395C3BC3BB"), Videos = Known("18989B1D-99B5-455B-841C-AB7C74E4DDFC"), Music = Known("4BD8D571-6D19-48D3-BE97-422220080E43"), Home = Known("5E6C858F-0E22-4760-9AFE-EA3317B67173");
        /// The page with pinned folders, recent files and drives. Not a folder, so it has a name no path can have.
        public const string Start = "home:"; public static bool IsStart(string p) => p == Start;
        /// What Windows knows as the icon of a place.
        public static string IconPath(string p) => IsStart(p) ? "shell:::{f874310e-b6b7-47dc-bc84-b9e6b38f5903}" : p;
        public static readonly FileEntry Bin = new FileEntry { Path = "shell:RecycleBinFolder", Name = "Recycle Bin", Folder = true, Foreign = true };
        public static List<string> Standard => new[] { Desktop, Downloads, Documents, Pictures, Videos, Music }.Where(p => p != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        public static List<FileEntry> Pinned() => (FilesState.Now.Pins ?? Standard).Select(p => new FileEntry { Path = p, Name = NameOf(p), Folder = true }).ToList();
        /// Off the UI thread: a drive that sleeps takes a while.
        public static List<FileEntry> Drives()
        {
            var l = new List<FileEntry>();
            foreach (var d in DriveInfo.GetDrives()) try
            {
                if (!d.IsReady) continue; var label = d.VolumeLabel; if (string.IsNullOrWhiteSpace(label)) label = d.DriveType == DriveType.Removable ? "USB drive" : d.DriveType == DriveType.Network ? "Network" : string.Equals(System.IO.Path.GetPathRoot(Environment.SystemDirectory), d.Name, StringComparison.OrdinalIgnoreCase) ? "Windows" : "Drive";
                l.Add(new FileEntry { Path = d.Name, Name = label + " (" + d.Name.TrimEnd('\\') + ")", Folder = true, Kind = "Drive", Free = LookFile.Size(d.AvailableFreeSpace), Used = d.TotalSize == 0 ? 0 : 1 - (double)d.TotalFreeSpace / d.TotalSize });
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return l;
        }
        /// What Windows keeps under Home: folders used often, and files opened lately, the latest first.
        public static List<string> LatelyInWindows()
        {
            var l = new List<string>(); try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")); var home = shell.NameSpace("shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}"); if (home == null) return l;
                foreach (var i in home.Items()) { object pinned = i.ExtendedProperty("System.Home.IsPinned"); if (pinned is bool && (bool)pinned) continue; string p = i.Path; if (p != null && p.IndexOf(":\\") == 1 && !l.Contains(p)) l.Add(p); }
            }
            catch (Exception x) { Log.Write("files: recent files unreadable: " + x.GetType().Name); }
            return l;
        }
        /// Tests: recent files of their own.
        internal static Func<List<string>> Lately = () => AppCatalog.OnIconThread(LatelyInWindows);
        /// The folders pinned under Quick access. Needs a thread with a message loop.
        public static List<string> PinnedInWindows()
        {
            var l = new List<string>(); try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")); var home = shell.NameSpace("shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}"); if (home == null) return l;
                foreach (var i in home.Items()) { object pinned = i.ExtendedProperty("System.Home.IsPinned"); if (!(pinned is bool) || !(bool)pinned) continue; string p = i.Path; if (p != null && p.IndexOf(":\\") == 1 && Directory.Exists(p) && !l.Any(x => Same(x, p))) l.Add(p); }
            }
            catch (Exception x) { Log.Write("files: pinned folders unreadable: " + x.GetType().Name); }
            return l;
        }
        public static string NameOf(string p)
        {
            if (string.IsNullOrEmpty(p)) return ""; if (IsStart(p)) return "Home"; if (Same(p, Desktop)) return "Desktop"; if (Same(p, Downloads)) return "Downloads"; if (Same(p, Documents)) return "Documents"; if (Same(p, Pictures)) return "Pictures"; if (Same(p, Videos)) return "Videos"; if (Same(p, Music)) return "Music"; if (Same(p, Home)) return "Your folder";
            var n = System.IO.Path.GetFileName(p.TrimEnd('\\')); return n.Length == 0 ? p.TrimEnd('\\') : n;
        }
        public static bool Same(string a, string b) => a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        public static bool Inside(string p, string root) => Same(p, root) || p != null && root != null && p.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        /// The place a path belongs to: the longest one that contains it.
        public static string RootOf(string p, IEnumerable<string> places) => IsStart(p) ? p : places.Where(r => r != null && Inside(p, r)).OrderByDescending(r => r.TrimEnd('\\').Length).FirstOrDefault() ?? System.IO.Path.GetPathRoot(p);
        /// The folders from the place down to p, both included.
        public static List<string> Chain(string p, string root) { var l = new List<string>(); while (p != null) { l.Insert(0, p); if (Same(p, root)) break; p = System.IO.Path.GetDirectoryName(p); } return l; }
        public static string Short(string p) { if (p == null) return ""; var r = RootOf(p, Standard.Concat(FilesState.Now.Pins ?? new List<string>()).Concat(new[] { Home })); var l = Chain(p, r).Select(NameOf).ToList(); return l.Count > 3 ? "… " + string.Join(", ", l.Skip(l.Count - 3)) : string.Join(", ", l); }
    }

    /// Fetches icons and small pictures for what is on the screen. What was asked last comes first: that is where the user is looking.
    internal static class FileIcons
    {
        static readonly LinkedList<Action> Work = new LinkedList<Action>(); static bool _running; static readonly LinkedList<Tuple<string, ImageSource>> Recent = new LinkedList<Tuple<string, ImageSource>>(); static readonly Dictionary<string, LinkedListNode<Tuple<string, ImageSource>>> Known = new Dictionary<string, LinkedListNode<Tuple<string, ImageSource>>>();
        /// px: physical pixels. big: a picture of the content where there is one.
        public static void Want(FileEntry f, int px, bool big, Dispatcher ui)
        {
            if (f.Asked >= px || f.Glyph != null) return; f.Asked = px;
            lock (Work)
            {
                Work.AddFirst(() =>
                {
                    try
                    {
                        ImageSource i; if (!f.HasPicture) { i = AppCatalog.GetFileIcon(f.Path, px); if (i != null) ui.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (!f.HasPicture) f.Icon = i; })); }
                        if (!f.Picture) return; var key = px + "|" + f.Changed.Ticks + "|" + f.Path; i = Recall(key);
                        if (i == null) { i = AppCatalog.OnIconThread(() => FolderPopup.Thumbnail(f.Path, px)); if (i != null) Keep(key, i); } if (i != null) ui.BeginInvoke(DispatcherPriority.Background, new Action(() => { f.HasPicture = true; f.Icon = i; }));
                    }
                    catch (Exception x) { Log.Write("files: icon failed: " + x.GetType().Name); }
                });
                while (Work.Count > 600) Work.RemoveLast(); if (_running) return; _running = true;
            }
            Task.Run(() => { while (true) { Action a; lock (Work) { if (Work.Count == 0) { _running = false; return; } a = Work.First.Value; Work.RemoveFirst(); } a(); } });
        }
        static ImageSource Recall(string k) { lock (Known) { LinkedListNode<Tuple<string, ImageSource>> n; if (!Known.TryGetValue(k, out n)) return null; Recent.Remove(n); Recent.AddFirst(n); return n.Value.Item2; } }
        static void Keep(string k, ImageSource i) { lock (Known) { if (Known.ContainsKey(k)) return; Known[k] = Recent.AddFirst(Tuple.Create(k, i)); while (Recent.Count > 400) { Known.Remove(Recent.Last.Value.Item1); Recent.RemoveLast(); } } }
    }

    /// What the explorer remembers. A file of its own: settings.json belongs to the main program.
    internal sealed class FilesState
    {
        public string View { get; set; } public string Sort { get; set; } = "name"; public bool Down { get; set; } public bool Hidden { get; set; } public double Tile { get; set; } = 45; public string Last { get; set; } public List<string> Pins { get; set; }
        public double X { get; set; } public double Y { get; set; } public double W { get; set; } public double H { get; set; } public bool Max { get; set; } public string Layout { get; set; } public bool Imported { get; set; } public bool Preview { get; set; } = true;
        internal static string Place = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "files.json"); static FilesState _now; static int _busy;
        public static event Action PinsChanged;
        public static FilesState Now { get { if (_now == null) { try { if (File.Exists(Place)) _now = new JavaScriptSerializer().Deserialize<FilesState>(File.ReadAllText(Place)); } catch (Exception x) { Log.Write("files: state unreadable: " + x.GetType().Name); } _now = _now ?? new FilesState(); } return _now; } }
        public static void Save()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            Task.Delay(400).ContinueWith(_ => { Interlocked.Exchange(ref _busy, 0); SaveNow(); });
        }
        public static void SaveNow() { lock (typeof(FilesState)) try { var t = Place + ".tmp"; File.WriteAllText(t, new JavaScriptSerializer().Serialize(Now)); if (File.Exists(Place)) File.Replace(t, Place, null, true); else File.Move(t, Place); } catch (Exception x) { Log.Write("files: state not saved: " + x.GetType().Name); } }
        /// Takes over the folders pinned in the explorer of Windows, in their order; own pins that are not among them stay behind them.
        public static async Task<int> FromWindows()
        {
            var found = await Task.Run(() => AppCatalog.OnIconThread(Places_.PinnedInWindows)); if (found.Count == 0) return 0; var l = Now.Pins ?? new List<string>(); var fresh = found.Count(p => !l.Any(x => Places_.Same(x, p)));
            Now.Pins = found.Concat(l.Where(p => !found.Any(x => Places_.Same(x, p)))).ToList(); Now.Imported = true; Save(); PinsChanged?.Invoke(); return fresh;
        }
        public static bool IsPinned(string p) => (Now.Pins ?? Places_.Standard).Any(x => Places_.Same(x, p));
        public static void Pin(string p, bool on) { var l = Now.Pins ?? Places_.Standard; l.RemoveAll(x => Places_.Same(x, p)); if (on) l.Add(p); Now.Pins = l; Save(); PinsChanged?.Invoke(); }
        public static void Move(string p, int by) { var l = Now.Pins ?? Places_.Standard; var i = l.FindIndex(x => Places_.Same(x, p)); var to = i + by; if (i < 0 || to < 0 || to >= l.Count) return; l.RemoveAt(i); l.Insert(to, p); Now.Pins = l; Save(); PinsChanged?.Invoke(); }
    }
}
