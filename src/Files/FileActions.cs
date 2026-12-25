using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassDesktop
{
    /// Copy, move, delete, rename, undo, clipboard and drag for the file explorer. Call it from the UI thread. Windows does the work, on a thread of its own, with its own progress and conflict windows.
    /// A result of true means all of it was done; false means refused, cancelled or only partly done. What was done can be undone either way.
    internal static class FileActions
    {
        // ---- What Windows offers ----------------------------------------------------------------------------------------

        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            [PreserveSig] int Advise(IFileOperationProgressSink s, out uint cookie); [PreserveSig] int Unadvise(uint cookie); [PreserveSig] int SetOperationFlags(uint f); [PreserveSig] int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string s);
            [PreserveSig] int SetProgressDialog(IntPtr d); [PreserveSig] int SetProperties(IntPtr p); [PreserveSig] int SetOwnerWindow(IntPtr h); [PreserveSig] int ApplyPropertiesToItem(IntPtr i); [PreserveSig] int ApplyPropertiesToItems(IntPtr i);
            [PreserveSig] int RenameItem(Shell.IShellItem2 i, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink); [PreserveSig] int RenameItems(IntPtr i, [MarshalAs(UnmanagedType.LPWStr)] string name);
            [PreserveSig] int MoveItem(Shell.IShellItem2 i, Shell.IShellItem2 to, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink); [PreserveSig] int MoveItems(IntPtr i, IntPtr to);
            [PreserveSig] int CopyItem(Shell.IShellItem2 i, Shell.IShellItem2 to, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink); [PreserveSig] int CopyItems(IntPtr i, IntPtr to);
            [PreserveSig] int DeleteItem(Shell.IShellItem2 i, IntPtr sink); [PreserveSig] int DeleteItems(IntPtr i);
            [PreserveSig] int NewItem(Shell.IShellItem2 to, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string template, IntPtr sink);
            [PreserveSig] int PerformOperations(); [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool any);
        }
        [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")] class FileOperation { }
        [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperationProgressSink
        {
            [PreserveSig] int StartOperations(); [PreserveSig] int FinishOperations(int hr);
            [PreserveSig] int PreRenameItem(uint f, Shell.IShellItem2 i, [MarshalAs(UnmanagedType.LPWStr)] string name); [PreserveSig] int PostRenameItem(uint f, Shell.IShellItem2 i, [MarshalAs(UnmanagedType.LPWStr)] string name, int hr, Shell.IShellItem2 made);
            [PreserveSig] int PreMoveItem(uint f, Shell.IShellItem2 i, Shell.IShellItem2 to, [MarshalAs(UnmanagedType.LPWStr)] string name); [PreserveSig] int PostMoveItem(uint f, Shell.IShellItem2 i, Shell.IShellItem2 to, [MarshalAs(UnmanagedType.LPWStr)] string name, int hr, Shell.IShellItem2 made);
            [PreserveSig] int PreCopyItem(uint f, Shell.IShellItem2 i, Shell.IShellItem2 to, [MarshalAs(UnmanagedType.LPWStr)] string name); [PreserveSig] int PostCopyItem(uint f, Shell.IShellItem2 i, Shell.IShellItem2 to, [MarshalAs(UnmanagedType.LPWStr)] string name, int hr, Shell.IShellItem2 made);
            [PreserveSig] int PreDeleteItem(uint f, Shell.IShellItem2 i); [PreserveSig] int PostDeleteItem(uint f, Shell.IShellItem2 i, int hr, Shell.IShellItem2 made);
            [PreserveSig] int PreNewItem(uint f, Shell.IShellItem2 to, [MarshalAs(UnmanagedType.LPWStr)] string name); [PreserveSig] int PostNewItem(uint f, Shell.IShellItem2 to, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string template, uint attributes, int hr, Shell.IShellItem2 made);
            [PreserveSig] int UpdateProgress(uint total, uint done); [PreserveSig] int ResetTimer(); [PreserveSig] int PauseTimer(); [PreserveSig] int ResumeTimer();
        }
        const uint Silent = 0x4, RenameOnCollision = 0x8, NoConfirmation = 0x10, AllowUndo = 0x40, NoConfirmMkDir = 0x200, NoErrorUi = 0x400, WantNukeWarning = 0x4000, ShowElevation = 0x40000, RecycleOnDelete = 0x80000;
        const uint ToBin = AllowUndo | RecycleOnDelete | WantNukeWarning; const uint NoFile = 0xFFFFFFFF;
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromRelativeName(Shell.IShellItem2 parent, string name, IntPtr bc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out Shell.IShellItem2 o);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern uint GetFileAttributesW(string p);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool CreateDirectoryW(string p, IntPtr sec);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateFileW(string p, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr template);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern uint GetFinalPathNameByHandleW(IntPtr h, char[] b, uint n, uint flags);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern uint GetLongPathNameW(string p, char[] b, uint n);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool DeleteFileW(string p);
        [DllImport("shell32")] static extern void SHUpdateRecycleBinIcon();
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("user32")] static extern bool IsClipboardFormatAvailable(uint f);
        [DllImport("user32")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32")] static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32")] static extern bool RemoveClipboardFormatListener(IntPtr h);

        /// For tests: no window of Windows appears, conflicts are answered with yes, and nothing is deleted that the Recycle Bin does not take.
        internal static bool Quiet;

        // ---- Paths. Not System.IO: without a switch it refuses paths over 260 characters ---------------------------------

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        static string Raw(string p) => p.StartsWith(@"\\?\") ? p : p.StartsWith(@"\\") ? @"\\?\UNC\" + p.Substring(2) : @"\\?\" + p;
        static string Bare(string p) => p.StartsWith(@"\\?\UNC\") ? @"\\" + p.Substring(8) : p.StartsWith(@"\\?\") ? p.Substring(4) : p;
        static string Clean(string p) { p = Bare((p ?? "").Replace('/', '\\')); var t = p.TrimEnd('\\'); return t.EndsWith(":") ? t + "\\" : t; }
        /// "C:\" or "\\server\share"
        static string Root(string p) { if (!p.StartsWith(@"\\")) return p.Length > 1 && p[1] == ':' ? p.Substring(0, 2) + "\\" : ""; var a = p.IndexOf('\\', 2); var b = a < 0 ? -1 : p.IndexOf('\\', a + 1); return b < 0 ? p : p.Substring(0, b); }
        static bool IsRoot(string p) => p.Length <= Root(p).Length;
        static string Parent(string p) { if (IsRoot(p)) return null; var i = p.LastIndexOf('\\'); return i < 0 ? null : Clean(p.Substring(0, i)); }
        static string NameOf(string p) => p.Substring(p.LastIndexOf('\\') + 1);
        static string Join(string folder, string name) => folder.EndsWith("\\") ? folder + name : folder + "\\" + name;
        static bool Inside(string p, string folder) => p.Length > folder.Length && p.StartsWith(folder.EndsWith("\\") ? folder : folder + "\\", StringComparison.OrdinalIgnoreCase);
        internal static bool Exists(string p) => GetFileAttributesW(Raw(p)) != NoFile;
        static bool IsFolder(string p) { var a = GetFileAttributesW(Raw(p)); return a != NoFile && (a & 0x10) != 0; }
        static List<string> CleanAll(IEnumerable<string> paths) => (paths ?? new string[0]).Where(p => !string.IsNullOrWhiteSpace(p)).Select(Clean).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        /// Where a folder really is, behind links and short names.
        static string Real(string p)
        {
            var h = CreateFileW(Raw(p), 0, 7, IntPtr.Zero, 3, 0x02000000 /* folders too */, IntPtr.Zero); if (h == new IntPtr(-1)) return p;
            try { var b = new char[32768]; var n = GetFinalPathNameByHandleW(h, b, (uint)b.Length, 0); return n == 0 || n >= b.Length ? p : Clean(new string(b, 0, (int)n)); } finally { CloseHandle(h); }
        }
        /// "name", or "name (2)" when that is taken.
        static string FreeName(string folder, string name, bool isFolder)
        {
            var dot = isFolder ? -1 : name.LastIndexOf('.'); string a = dot > 0 ? name.Substring(0, dot) : name, b = dot > 0 ? name.Substring(dot) : ""; var r = name;
            for (var i = 2; Exists(Join(folder, r)); i++) r = a + " (" + i + ")" + b; return r;
        }
        static bool MakeFolder(string p) { if (p == null) return false; if (IsFolder(p)) return true; return !IsRoot(p) && MakeFolder(Parent(p)) && CreateDirectoryW(Raw(p), IntPtr.Zero); }

        /// What Windows calls this file. Steps down from the nearest short parent when the path is too long to ask for at once. The caller releases it.
        internal static Shell.IShellItem2 Item(string path)
        {
            path = Clean(path); var it = Shell.Parse(path); if (it != null || path.Length < 240 || !Exists(path)) return it;
            var parent = Parent(path); if (parent == null) return null; var up = Item(parent); if (up == null) return null;
            try { var iid = typeof(Shell.IShellItem2).GUID; return SHCreateItemFromRelativeName(up, NameOf(path), IntPtr.Zero, ref iid, out it) == 0 ? it : null; } finally { Free(up); }
        }
        internal static void Free(object o) { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }
        static string PathOf(Shell.IShellItem2 i) { if (i == null) return null; var s = Shell.DisplayName(i, 0x80058000) ?? Shell.DisplayName(i, 0x80028000); return s == null ? null : Clean(s); }
        /// Windows shortens parts of long paths to "DDDDDD~1". This gives the real names back; null when the file is not there.
        static string LongOf(string p) { if (p.IndexOf('~') < 0) return p; var b = new char[32768]; var n = GetLongPathNameW(Raw(p), b, (uint)b.Length); return n == 0 || n >= b.Length ? null : Clean(new string(b, 0, (int)n)); }

        static readonly HashSet<string> Reserved = new HashSet<string>(new[] { "CON", "PRN", "AUX", "NUL" }.Concat("123456789\u00B9\u00B2\u00B3".SelectMany(c => new[] { "COM" + c, "LPT" + c })), StringComparer.OrdinalIgnoreCase);
        /// Why Windows would not take this name, or null when it is fine.
        public static string NameProblem(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Type a name";
            if (name.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0) return "A name cannot contain \\ / : * ? \" < > |";
            if (name.Any(c => c < 32)) return "A name cannot contain line breaks or tabs";
            if (name.EndsWith(".") || name.EndsWith(" ")) return "A name cannot end with a dot or a space";
            if (name.Length > 255) return "This name is too long";
            return Reserved.Contains(name.Split('.')[0].TrimEnd()) ? "Windows keeps this name for itself" : null;
        }
        /// Why these cannot go into that folder, or null when they can.
        public static string PlaceProblem(IList<string> paths, string toFolder)
        {
            var to = Clean(toFolder); var all = CleanAll(paths); if (all.Count == 0 || to == "") return "There is nothing to move or copy";
            if (all.Any(IsRoot)) return "A whole drive cannot be moved or copied"; return all.Any(p => Same(p, to) || Inside(to, p)) ? "A folder cannot go into itself" : null;
        }

        // ---- One piece of work ------------------------------------------------------------------------------------------

        sealed class Done { public string From, To; public byte[] Bin; public bool Folder; }

        /// Runs one file operation and notes what really happened to each item.
        sealed class Job : IFileOperationProgressSink
        {
            public readonly List<Done> Moved = new List<Done>(), Binned = new List<Done>(); public string Renamed, Made; public bool Ok; bool _failed; readonly bool _bin;
            readonly HashSet<string> _new = new HashSet<string>(StringComparer.OrdinalIgnoreCase), _there = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, string> _long = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Job(bool bin) { _bin = bin; }
            /// The full path of an item. Kept from before the action, because afterwards it may no longer be there to ask.
            string Of(Shell.IShellItem2 i)
            {
                var p = PathOf(i); if (p == null || p.IndexOf('~') < 0) return p; string r; if (_long.TryGetValue(p, out r)) return r; r = LongOf(p); if (r != null) { _long[p] = r; return r; }
                var up = Parent(p); return up == null ? p : Join(LongOf(up) ?? up, NameOf(p));
            }

            public static Job Run(uint flags, IntPtr owner, Func<IFileOperation, bool> fill)
            {
                var j = new Job((flags & RecycleOnDelete) != 0); var op = (IFileOperation)new FileOperation(); uint cookie = 0; var listening = false;
                try
                {
                    op.SetOperationFlags(flags | NoConfirmMkDir | (Quiet ? Silent | NoConfirmation | NoErrorUi : ShowElevation)); if (owner != IntPtr.Zero && !Quiet) op.SetOwnerWindow(owner);
                    listening = op.Advise(j, out cookie) == 0; if (!listening) { Log.Write("file action: no reports"); return j; }     // without them nothing could be undone
                    var all = fill(op); var hr = op.PerformOperations(); bool any; op.GetAnyOperationsAborted(out any); j.Ok = all && hr >= 0 && !any && !j._failed;
                    if (hr < 0 && hr != unchecked((int)0x800704C7) && hr != unchecked((int)0x8000FFFF)) Log.Write("file action ended with 0x" + hr.ToString("X8")); return j;
                }
                finally { if (listening) op.Unadvise(cookie); Free(op); }
            }
            /// Copies that were not there before. What was merged into or replaced is left out: it cannot be taken away again without loss.
            public List<Done> Copies() => Tops(_new.Select(p => new Done { To = p }), d => Exists(d.To));
            public List<Done> Moves() => Tops(Moved.Where(d => !(_there.Contains(d.To) && IsFolder(d.To))), d => Exists(d.To) && !Exists(d.From));       // of a merged folder only what came in
            /// Leaves out what lies in a folder that is in the list itself.
            static List<Done> Tops(IEnumerable<Done> all, Func<Done, bool> real)
            {
                var r = new Dictionary<string, Done>(StringComparer.OrdinalIgnoreCase);
                foreach (var d in all.OrderBy(x => x.To.Length)) { if (r.ContainsKey(d.To) || Under(r.ContainsKey, d.To) || !real(d)) continue; d.Folder = IsFolder(d.To); r[d.To] = d; }
                return r.Values.ToList();
            }
            static bool Under(Func<string, bool> has, string p) { while ((p = Parent(p)) != null) if (has(p)) return true; return false; }

            int Note(Action a, params object[] free) { try { a(); } catch (Exception x) { Log.Write("file report failed: " + x.GetType().Name); } finally { foreach (var o in free) Free(o); } return 0; }
            void Check(int hr) { if (hr < 0) _failed = true; }
            public int StartOperations() => 0; public int FinishOperations(int hr) => 0; public int UpdateProgress(uint t, uint d) => 0; public int ResetTimer() => 0; public int PauseTimer() => 0; public int ResumeTimer() => 0;
            public int PreRenameItem(uint f, Shell.IShellItem2 i, string name) => Note(() => Of(i), i);
            public int PostRenameItem(uint f, Shell.IShellItem2 i, string name, int hr, Shell.IShellItem2 made) => Note(() => { Check(hr); if (hr >= 0) Renamed = Of(made); }, i, made);
            public int PreMoveItem(uint f, Shell.IShellItem2 i, Shell.IShellItem2 to, string name) => Note(() => { string a = Of(i), b = Of(to); if (a == null || b == null) return; var p = Join(b, string.IsNullOrEmpty(name) ? NameOf(a) : name); if (Exists(p)) _there.Add(p); }, i, to);
            public int PostMoveItem(uint f, Shell.IShellItem2 i, Shell.IShellItem2 to, string name, int hr, Shell.IShellItem2 made) => Note(() => { Check(hr); string a = Of(i), b = Of(made); if (hr >= 0 && a != null && b != null) Moved.Add(new Done { From = a, To = b }); }, i, to, made);
            public int PreCopyItem(uint f, Shell.IShellItem2 i, Shell.IShellItem2 to, string name) => Note(() =>
            {
                string a = Of(i), b = Of(to); if (a == null || b == null) return; var p = Join(b, string.IsNullOrEmpty(name) ? NameOf(a) : name);
                if (_new.Contains(p) || Under(_new.Contains, p)) return; if (Exists(p)) _there.Add(p); else _new.Add(p);
            }, i, to);
            public int PostCopyItem(uint f, Shell.IShellItem2 i, Shell.IShellItem2 to, string name, int hr, Shell.IShellItem2 made) => Note(() => { Check(hr); var p = Of(made); if (hr >= 0 && p != null && !_there.Contains(p) && !Under(_new.Contains, p)) _new.Add(p); }, i, to, made);
            public int PreDeleteItem(uint f, Shell.IShellItem2 i) { Note(() => Of(i), i); return Quiet && _bin && (f & 0x80 /* will go to the bin */) == 0 ? unchecked((int)0x80004004) : 0; }
            public int PostDeleteItem(uint f, Shell.IShellItem2 i, int hr, Shell.IShellItem2 made) => Note(() => { Check(hr); if (hr >= 0 && made != null) Binned.Add(new Done { From = Of(i), To = Of(made), Bin = Shell.PidlOf(made) }); }, i, made);
            public int PreNewItem(uint f, Shell.IShellItem2 to, string name) => Note(() => { }, to);
            public int PostNewItem(uint f, Shell.IShellItem2 to, string name, string template, uint attributes, int hr, Shell.IShellItem2 made) => Note(() => { Check(hr); if (hr >= 0) Made = Of(made); }, to, made);
        }
        /// Hands every path to `each`; false when one of them is gone.
        static bool Each(IEnumerable<string> paths, Func<Shell.IShellItem2, string, int> each)
        {
            var all = true; foreach (var p in paths) { var i = Item(p); if (i == null) { all = false; continue; } try { if (each(i, p) < 0) all = false; } finally { Free(i); } }
            return all;
        }
        static int _running;
        /// Jobs at work right now. The explorer does not end before they are done.
        public static int Running => Volatile.Read(ref _running);
        static Task<T> OnSta<T>(Func<T> f)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Increment(ref _running); var t = new Thread(() => { var r = default(T); try { r = f(); } catch (Exception x) { Log.Write("file action failed: " + x.GetType().Name); } finally { Interlocked.Decrement(ref _running); } done.TrySetResult(r); }) { IsBackground = true, Name = "File action" };
            t.SetApartmentState(ApartmentState.STA); t.Start(); return done.Task;
        }

        // ---- Actions ----------------------------------------------------------------------------------------------------

        public static Task<bool> Copy(IList<string> paths, string toFolder, IntPtr owner) => Bring(paths, toFolder, owner, false);
        /// Items that are already in that folder stay as they are.
        public static Task<bool> Move(IList<string> paths, string toFolder, IntPtr owner) => Bring(paths, toFolder, owner, true);
        static async Task<bool> Bring(IList<string> paths, string toFolder, IntPtr owner, bool move)
        {
            var all = CleanAll(paths); var to = Clean(toFolder); if (PlaceProblem(all, to) != null) return false; var step = new Step { Kind = move ? Kind.Move : Kind.Copy };
            var ok = await OnSta(() =>
            {
                string real = Real(to); if (all.Any(p => { var q = Join(Real(Parent(p)), NameOf(p)); return Same(q, real) || Inside(real, q); })) return false;
                var here = all.Where(p => Same(Real(Parent(p)), real)).ToList(); var others = all.Except(here).ToList(); var folder = Item(to); if (folder == null) return false; var good = true;
                try
                {
                    if (move) { if (others.Count == 0) return false; var j = Job.Run(0, owner, op => Each(others, (i, p) => op.MoveItem(i, folder, null, IntPtr.Zero))); step.Items = j.Moves(); return j.Ok; }
                    foreach (var part in new[] { here, others }) if (part.Count > 0)
                    {
                        var j = Job.Run(part == here ? RenameOnCollision : 0, owner, op => Each(part, (i, p) => op.CopyItem(i, folder, null, IntPtr.Zero))); step.Items.AddRange(j.Copies()); good &= j.Ok;
                    }
                    return good;
                }
                finally { Free(folder); }
            });
            Remember(step); return ok;
        }
        /// To the Recycle Bin. Where a drive has none, Windows asks before it deletes for good.
        public static async Task<bool> Recycle(IList<string> paths, IntPtr owner)
        {
            var all = CleanAll(paths); if (all.Count == 0 || all.Any(IsRoot)) return false; var step = new Step { Kind = Kind.Recycle };
            var ok = await OnSta(() =>
            {
                var j = Job.Run(ToBin, owner, op => Each(all, (i, p) => op.DeleteItem(i, IntPtr.Zero)));
                step.Items = j.Binned.Where(d => d.From != null && d.Bin != null).ToList(); foreach (var d in step.Items) d.Folder = IsFolder(d.To); return j.Ok;
            });
            Remember(step); return ok;
        }
        /// Cannot be undone; Windows asks first.
        public static async Task<bool> DeleteForever(IList<string> paths, IntPtr owner)
        {
            var all = CleanAll(paths); if (all.Count == 0 || all.Any(IsRoot)) return false;
            return await OnSta(() => Job.Run(WantNukeWarning, owner, op => Each(all, (i, p) => op.DeleteItem(i, IntPtr.Zero))).Ok);
        }
        /// The new path, or null when nothing was renamed. newName is the whole name, with its ending.
        public static async Task<string> Rename(string path, string newName, IntPtr owner)
        {
            path = Clean(path); if (NameProblem(newName) != null || path == "" || IsRoot(path)) return null; if (NameOf(path) == newName) return path; var step = new Step { Kind = Kind.Rename };
            var r = await OnSta(() => { var n = RenameNow(path, newName, owner); if (n != null) step.Items.Add(new Done { From = path, To = n, Folder = IsFolder(n) }); return n; }); Remember(step); return r;
        }
        static string RenameNow(string path, string name, IntPtr owner)
        {
            if (Quiet && !Same(NameOf(path), name) && Exists(Join(Parent(path), name))) return null;       // nobody there to ask
            var j = Job.Run(0, owner, op => Each(new[] { path }, (i, p) => op.RenameItem(i, name, IntPtr.Zero))); return j.Renamed != null && Exists(j.Renamed) ? j.Renamed : null;
        }
        public static Task<string> NewFolder(string inFolder, IntPtr owner) => Create(inFolder, "New folder", true, owner);
        public static Task<string> NewTextFile(string inFolder, IntPtr owner) => Create(inFolder, "New text file.txt", false, owner);
        static async Task<string> Create(string inFolder, string name, bool isFolder, IntPtr owner)
        {
            var to = Clean(inFolder); if (to == "") return null; var step = new Step { Kind = Kind.New };
            var r = await OnSta(() =>
            {
                var folder = Item(to); if (folder == null) return null;
                try { var free = FreeName(to, name, isFolder); var made = to.Length + free.Length > 240 ? MakeDeep(Join(to, free), isFolder) : Job.Run(0, owner, op => op.NewItem(folder, isFolder ? 0x10u : 0x80u, free, null, IntPtr.Zero) >= 0).Made; if (made == null || !Exists(made)) return null; step.Items.Add(new Done { To = made, Folder = isFolder }); return made; }
                finally { Free(folder); }
            });
            Remember(step); return r;
        }

        /// Explorer's own way refuses to make new things this deep.
        static string MakeDeep(string p, bool isFolder) { if (isFolder) return CreateDirectoryW(Raw(p), IntPtr.Zero) ? p : null; var h = CreateFileW(Raw(p), 0x40000000, 0, IntPtr.Zero, 1 /* only when new */, 0x80, IntPtr.Zero); if (h == new IntPtr(-1)) return null; CloseHandle(h); return p; }

        // ---- Undo -------------------------------------------------------------------------------------------------------

        enum Kind { Copy, Move, Rename, Recycle, New }
        sealed class Step { public Kind Kind; public List<Done> Items = new List<Done>(); public int Tries; }
        const int MaxSteps = 20; static readonly List<Step> Steps = new List<Step>(); static bool _undoing;
        /// What can be undone is different now.
        public static event Action Changed;
        public static bool CanUndo { get { lock (Steps) return Steps.Count > 0 && !_undoing; } }
        /// "Undo move of 3 files", or null when there is nothing to undo.
        public static string UndoText
        {
            get
            {
                Step s; lock (Steps) s = Steps.LastOrDefault(); if (s == null) return null; var n = s.Items.Count; var what = s.Items.All(i => i.Folder) ? "folder" : s.Items.Any(i => i.Folder) ? "item" : "file";
                if (s.Kind == Kind.Rename) return "Undo rename"; if (s.Kind == Kind.New) return "Undo new " + what;
                return "Undo " + (s.Kind == Kind.Copy ? "copy" : s.Kind == Kind.Move ? "move" : "delete") + " of " + n + " " + what + (n == 1 ? "" : "s");
            }
        }
        static void Remember(Step s) { if (s.Items == null || s.Items.Count == 0) return; lock (Steps) { Steps.Add(s); if (Steps.Count > MaxSteps) Steps.RemoveAt(0); } Changed?.Invoke(); }

        /// Takes back the last action. Where a name is taken by now, both stay: the returning one becomes "name (2)".
        public static async Task<bool> Undo(IntPtr owner)
        {
            Step s; lock (Steps) { if (_undoing || Steps.Count == 0) return false; _undoing = true; s = Steps[Steps.Count - 1]; } Changed?.Invoke(); List<Done> left = null;
            try { left = await OnSta(() => Back(s, owner)); }
            finally { lock (Steps) { _undoing = false; if (left != null && left.Count > 0 && ++s.Tries < 2) s.Items = left; else Steps.Remove(s); } }      // a file in use or a cancel gets one more chance
            Changed?.Invoke(); return left != null && left.Count == 0;
        }
        /// Does it and returns what is still to do. Things that are gone by now count as failed only when nothing else was left to undo.
        static List<Done> Back(Step s, IntPtr owner)
        {
            var there = s.Items.Where(d => Exists(d.To)).ToList(); if (there.Count == 0) return null;
            if (s.Kind == Kind.Copy || s.Kind == Kind.New) { Job.Run(ToBin, owner, op => Each(there.Select(d => d.To), (i, p) => op.DeleteItem(i, IntPtr.Zero))); return there.Where(d => Exists(d.To)).ToList(); }
            if (s.Kind == Kind.Rename)
            {
                var d = there[0]; var folder = Parent(d.To); var name = NameOf(d.From); if (!Same(d.From, d.To)) name = FreeName(folder, name, d.Folder); return RenameNow(d.To, name, owner) != null ? new List<Done>() : there;
            }
            Job.Run(RenameOnCollision, owner, op =>
            {
                var all = true; foreach (var d in there)
                {
                    var folder = Parent(d.From); if (!MakeFolder(folder)) { all = false; continue; } Shell.IShellItem2 i = null, to = null;
                    try { i = d.Bin != null ? Shell.FromPidl(d.Bin) : Item(d.To); to = Item(folder); if (i == null || to == null || op.MoveItem(i, to, NameOf(d.From), IntPtr.Zero) < 0) all = false; } finally { Free(i); Free(to); }
                }
                return all;
            });
            // Windows forgets its own small note ("$I...") about an item that left the bin this way.
            if (s.Kind == Kind.Recycle) { foreach (var d in there) if (NameOf(d.To).StartsWith("$R") && !Exists(d.To)) DeleteFileW(Raw(Join(Parent(d.To), "$I" + NameOf(d.To).Substring(2)))); SHUpdateRecycleBinIcon(); }
            return there.Where(d => Exists(d.To)).ToList();
        }

        // ---- Clipboard --------------------------------------------------------------------------------------------------

        const string DropEffect = "Preferred DropEffect"; static ISet<string> _cut = new HashSet<string>(StringComparer.OrdinalIgnoreCase); static uint _cutTurn; static HwndSource _ear; static bool _listening;
        /// Paths that were cut here and are still on the clipboard. Replaced, never changed, so it is safe to keep.
        public static ISet<string> Cut => _cut;
        public static event Action CutChanged;
        static void SetCut(IEnumerable<string> paths)
        {
            var n = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase); _cutTurn = GetClipboardSequenceNumber(); if (n.Count == 0 && _cut.Count == 0) return; _cut = n;
            try
            {
                if (n.Count > 0 && !_listening) { if (_ear == null) { _ear = new HwndSource(new HwndSourceParameters("Files clipboard") { ParentWindow = new IntPtr(-3), WindowStyle = 0 }); _ear.AddHook(Hear); } _listening = AddClipboardFormatListener(_ear.Handle); }
                else if (n.Count == 0 && _listening) { RemoveClipboardFormatListener(_ear.Handle); _listening = false; }
            }
            catch (Exception x) { Log.Write("clipboard watch failed: " + x.GetType().Name); }
            CutChanged?.Invoke();
        }
        static IntPtr Hear(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled) { if (m == 0x31D && _cut.Count > 0 && GetClipboardSequenceNumber() != _cutTurn) SetCut(new string[0]); return IntPtr.Zero; }

        /// What goes on the clipboard, in the form Explorer uses.
        internal static DataObject ClipboardData(IList<string> paths, bool cut) { var d = DragData(paths); d.SetData(DropEffect, new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)), false); return d; }
        /// The files in there and whether they were cut. Null when there are none.
        internal static List<string> FilesIn(IDataObject d, out bool cut)
        {
            cut = false;
            try
            {
                if (d == null || !d.GetDataPresent(DataFormats.FileDrop)) return null; var p = CleanAll(d.GetData(DataFormats.FileDrop) as string[]); if (p.Count == 0) return null;
                var s = d.GetDataPresent(DropEffect) ? d.GetData(DropEffect) as Stream : null; if (s != null) { var b = new byte[4]; s.Position = 0; cut = s.Read(b, 0, 4) == 4 && (BitConverter.ToInt32(b, 0) & 3) == 2; }
                return p;
            }
            catch (Exception x) { Log.Write("dropped files unreadable: " + x.GetType().Name); return null; }
        }
        /// A picture in there as something every thread can use. Null when there is none.
        internal static BitmapSource PictureIn(IDataObject d)
        {
            try
            {
                var s = d.GetDataPresent("PNG") ? d.GetData("PNG") as Stream : null; BitmapSource b;
                if (s != null) { s.Position = 0; b = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); if (!b.IsFrozen) b.Freeze(); return b; }
                b = d.GetDataPresent(DataFormats.Bitmap, true) ? d.GetData(DataFormats.Bitmap, true) as BitmapSource : null; if (b == null) return null;
                // Many programs leave the transparency of a screenshot at zero; it is meant to be solid.
                int w = b.PixelWidth, h = b.PixelHeight; var c = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0); var px = new byte[w * h * 4]; c.CopyPixels(px, w * 4, 0); var any = false; for (var i = 3; i < px.Length && !any; i += 4) any = px[i] != 0;
                b = BitmapSource.Create(w, h, 96, 96, any ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, px, w * 4); b.Freeze(); return b;
            }
            catch (Exception x) { Log.Write("picture unreadable: " + x.GetType().Name); return null; }
        }
        /// False when another program would not let go of the clipboard.
        public static bool ToClipboard(IList<string> paths, bool cut)
        {
            var all = CleanAll(paths); if (all.Count == 0) return false;
            try { Clipboard.SetDataObject(ClipboardData(all, cut), false); }       // tries again for a second by itself
            catch (Exception x) { Log.Write("clipboard not set: " + x.GetType().Name); return false; }
            try { Clipboard.Flush(); } catch (Exception) { /* It is there; it only would not outlive this app. */ }
            SetCut(cut ? all : new List<string>()); return true;
        }
        /// Asks without opening the clipboard, so it may be called often.
        public static bool CanPaste => IsClipboardFormatAvailable(15) || IsClipboardFormatAvailable(2) || IsClipboardFormatAvailable(8) || IsClipboardFormatAvailable(17);
        public static async Task<bool> Paste(string toFolder, IntPtr owner)
        {
            IDataObject d = null; for (var i = 0; d == null && i < 4; i++) { try { d = Clipboard.GetDataObject(); } catch (Exception) { } if (d == null) await Task.Delay(60); }
            if (d == null) { Log.Write("clipboard busy"); return false; }
            var turn = GetClipboardSequenceNumber(); bool cut; var paths = FilesIn(d, out cut);
            if (paths == null) { var p = PictureIn(d); return p != null && await SavePicture(p, toFolder, owner); }
            if (!cut) return await Copy(paths, toFolder, owner);
            var ok = await Move(paths, toFolder, owner); if (!ok && !await OnSta(() => !paths.Any(Exists))) return false;       // what is left can be pasted again
            if (GetClipboardSequenceNumber() == turn) { try { Clipboard.Clear(); } catch (Exception x) { Log.Write("clipboard not cleared: " + x.GetType().Name); } SetCut(new string[0]); }
            return ok;
        }
        internal static async Task<bool> SavePicture(BitmapSource picture, string toFolder, IntPtr owner)
        {
            var to = Clean(toFolder); var name = "Picture " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture) + ".png"; var step = new Step { Kind = Kind.New };
            var ok = await OnSta(() =>
            {
                var folder = Item(to); if (folder == null) return false; var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png");
                try
                {
                    var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(picture)); using (var f = File.Create(temp)) e.Save(f);
                    var j = Job.Run(RenameOnCollision, owner, op => Each(new[] { temp }, (i, p) => op.CopyItem(i, folder, FreeName(to, name, false), IntPtr.Zero))); step.Items = j.Copies(); return j.Ok && step.Items.Count == 1;
                }
                finally { Free(folder); try { File.Delete(temp); } catch (Exception) { } }      // our own copy in the temp folder
            });
            Remember(step); return ok;
        }

        // ---- Drag -------------------------------------------------------------------------------------------------------

        public static DataObject DragData(IList<string> paths) { var d = new DataObject(); d.SetData(DataFormats.FileDrop, CleanAll(paths).ToArray(), false); return d; }
        /// What a drop would do, by Explorer's rules. No disk access, so it can run on every mouse move. Shortcuts (Alt, or Ctrl and Shift) are not offered.
        public static DragDropEffects EffectFor(IDataObject data, string targetFolder, DragDropKeyStates keys)
        {
            bool cut; var all = FilesIn(data, out cut); var to = Clean(targetFolder); if (all == null || PlaceProblem(all, to) != null) return DragDropEffects.None;
            bool ctrl = (keys & DragDropKeyStates.ControlKey) != 0, shift = (keys & DragDropKeyStates.ShiftKey) != 0; if (ctrl && shift || (keys & DragDropKeyStates.AltKey) != 0) return DragDropEffects.None;
            var move = shift || !ctrl && all.All(p => Same(Root(p), Root(to))); if (!move) return DragDropEffects.Copy; return all.All(p => Same(Parent(p), to)) ? DragDropEffects.None : DragDropEffects.Move;
        }
        public static Task<bool> Drop(IDataObject data, string targetFolder, DragDropEffects effect, IntPtr owner)
        {
            bool cut; var all = FilesIn(data, out cut); if (all == null) return Task.FromResult(false);
            return (effect & DragDropEffects.Move) != 0 ? Move(all, targetFolder, owner) : (effect & DragDropEffects.Copy) != 0 ? Copy(all, targetFolder, owner) : Task.FromResult(false);
        }
    }
}
