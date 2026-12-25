// Copy, move, delete, rename, undo, drag and the menu of Windows. Works in a folder of its own in the temp folder; no windows, the clipboard is not touched, and in the Recycle Bin only its own items.
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Runtime.InteropServices; using System.Security.Principal; using System.Text; using System.Threading.Tasks; using System.Windows; using System.Windows.Media; using System.Windows.Media.Imaging;
namespace GlassDesktop
{
    static class FileActionsTest
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool CreateDirectoryW(string p, IntPtr s);
        [DllImport("user32")] static extern uint GetClipboardSequenceNumber();
        static int _bad; static string _root; static void Is(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) _bad++; }
        static T Go<T>(Task<T> t) { if (!t.Wait(20000)) { Console.WriteLine("FAIL  took too long"); End(1); } return t.Result; }
        static string At(string p) => Path.Combine(_root, p);
        static string Put(string p, string text = null) { p = At(p); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text ?? Path.GetFileName(p)); return p; }
        static string Dir(string p) { p = At(p); Directory.CreateDirectory(p); return p; }
        static string Read(string p) { p = At(p); return File.Exists(p) ? File.ReadAllText(p) : null; }
        static string All(string p) => string.Join(",", Directory.GetFileSystemEntries(At(p), "*", SearchOption.AllDirectories).Select(x => x.Substring(At(p).Length + 1)).OrderBy(x => x, StringComparer.Ordinal));
        static bool Undo() => Go(FileActions.Undo(IntPtr.Zero));
        static bool Copy(string to, params string[] p) => Go(FileActions.Copy(p, At(to), IntPtr.Zero)); static bool Move(string to, params string[] p) => Go(FileActions.Move(p, At(to), IntPtr.Zero)); static bool Recycle(params string[] p) => Go(FileActions.Recycle(p, IntPtr.Zero)); static string Rename(string p, string n) => Go(FileActions.Rename(p, n, IntPtr.Zero));
        /// The notes Windows keeps in the bin about items from our folder.
        static List<string> InBin()
        {
            var r = new List<string>(); var bin = Path.Combine(Path.GetPathRoot(_root), "$Recycle.Bin", WindowsIdentity.GetCurrent().User.Value); if (!Directory.Exists(bin)) return r;
            foreach (var f in Directory.GetFiles(bin, "$I*")) try { var b = File.ReadAllBytes(f); if (b.Length > 28 && Encoding.Unicode.GetString(b, 28, b.Length - 28).TrimEnd('\0').StartsWith(_root + "\\", StringComparison.OrdinalIgnoreCase)) r.Add(f); } catch (Exception) { }
            return r;
        }
        static void Rd(string p, bool file = false) { var c = Process.Start(new ProcessStartInfo("cmd", "/c " + (file ? "del /f /q" : "rd /s /q") + " \"\\\\?\\" + p + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true }); c.WaitForExit(10000); }
        static void End(int code)
        {
            foreach (var i in InBin()) { var r = Path.Combine(Path.GetDirectoryName(i), "$R" + Path.GetFileName(i).Substring(2)); Rd(r, !Directory.Exists(r)); Rd(i, true); }
            Rd(_root); Is(!Directory.Exists(_root) && InBin().Count == 0, "nothing left behind"); Console.WriteLine(_bad == 0 && code == 0 ? "all passed" : _bad + " failed"); Environment.Exit(_bad + code);
        }
        [STAThread] static void Main()
        {
            _root = Path.Combine(Shell.KnownFolder(new Guid("F1B32785-6FBA-4FCF-9D55-7B8E7F157091")), "Temp", "GlassFiles-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_root); FileActions.Quiet = true;
            try { Run(); } catch (Exception x) { Console.WriteLine("FAIL  Exception " + x); _bad++; }
            End(0);
        }
        static void Run()
        {
            var clip = GetClipboardSequenceNumber(); var told = 0; FileActions.Changed += () => told++; Is(!FileActions.CanUndo && FileActions.UndoText == null, "nothing to undo at first");

            string a = Put(@"src\a.txt"), b = Put(@"src\b.txt"), d = Path.GetDirectoryName(Put(@"src\Folder\in\deep.txt")); d = Path.GetDirectoryName(d); Dir("to");
            Is(Copy("to", a, b, d) && All("to") == @"Folder,Folder\in,Folder\in\deep.txt,a.txt,b.txt" && File.Exists(a), "copy"); Is(FileActions.UndoText == "Undo copy of 3 items" && told == 1, "undo text: " + FileActions.UndoText);
            Is(Undo() && All("to") == "" && File.Exists(a) && InBin().Count == 3 && !FileActions.CanUndo, "undo of a copy: the copies are in the bin");
            Is(Copy("src", a, d) && File.Exists(At(@"src\a - Copy.txt")) && File.Exists(At(@"src\Folder - Copy\in\deep.txt")), "copy into the same folder: " + All("src")); Is(FileActions.UndoText == "Undo copy of 2 items" && Undo() && All("src") == @"Folder,Folder\in,Folder\in\deep.txt,a.txt,b.txt", "undo of that");

            Put(@"to\a.txt", "old"); Is(Copy("to", a, b) && FileActions.UndoText == "Undo copy of 1 file" && Undo() && All("to") == "a.txt", "a replaced file is not taken away by undo");
            Put(@"to\Folder\mine.txt"); Copy("to", d); Is(File.Exists(At(@"to\Folder\in\deep.txt")) && Undo() && All("to") == @"Folder,Folder\mine.txt,a.txt", "undo of a copy into an existing folder leaves what was there: " + All("to"));
            var gone = At(@"src\gone.txt"); Is(!Copy("to", gone, b) && Read(@"to\b.txt") == "b.txt" && Undo(), "a missing file does not stop the others"); Is(!Copy("nowhere", a) && !Directory.Exists(At("nowhere")), "missing target folder");

            Dir("m"); Is(Move("m", a, d) && All("m") == @"Folder,Folder\in,Folder\in\deep.txt,a.txt" && !File.Exists(a) && !Directory.Exists(d) && FileActions.UndoText == "Undo move of 2 items", "move"); Is(Undo() && All("m") == "" && File.Exists(a) && Directory.Exists(d), "undo of a move");
            Is(!Move("src", a) && File.Exists(a) && !FileActions.CanUndo, "move into its own folder does nothing"); Put(@"m\Folder\mine.txt"); Is(Move("m", d) && File.Exists(At(@"m\Folder\in\deep.txt")), "move into an existing folder"); Is(FileActions.CanUndo && Undo() && All("m") == @"Folder,Folder\mine.txt" && File.Exists(At(@"src\Folder\in\deep.txt")), "undo of that: " + All("m"));
            Move("m", a); Put(@"src\a.txt", "newer"); Is(Undo() && Read(@"src\a.txt") == "newer" && Directory.GetFiles(At("src"), "a*").Length == 2, "undo never overwrites: " + All("src")); foreach (var f in Directory.GetFiles(At("src"), "a*")) File.Delete(f); Put(@"src\a.txt");
            Dir(@"src\once"); var o = Put(@"src\once\o.txt"); Move("m", o); Directory.Delete(At(@"src\once")); Is(Undo() && File.Exists(o), "undo brings back a folder that is gone"); Directory.Delete(At(@"src\once"), true);

            Is(!Copy(@"src\Folder\in", d) && !Move(@"src\Folder\in", d) && !Move(@"src\Folder", d) && !Copy(@"src\Folder", d) && All("src") == @"Folder,Folder\in,Folder\in\deep.txt,a.txt,b.txt", "a folder does not go into itself"); Is(FileActions.PlaceProblem(new[] { d }, d + @"\in") != null && FileActions.PlaceProblem(new[] { d }, d + "2") == null && FileActions.PlaceProblem(new[] { @"C:\" }, _root) != null, "and it is explained");

            var n = InBin().Count; Is(Recycle(a, d) && All("src") == "b.txt" && InBin().Count == n + 2 && FileActions.UndoText == "Undo delete of 2 items", "to the bin"); Is(Undo() && Read(@"src\a.txt") == "a.txt" && Read(@"src\Folder\in\deep.txt") == "deep.txt" && InBin().Count == n, "and back, names intact: " + All("src"));
            Recycle(a); Put(@"src\a.txt", "second"); Is(Undo() && Read(@"src\a.txt") == "second" && Directory.GetFiles(At("src"), "a*").Any(f => File.ReadAllText(f) == "a.txt"), "restore next to a new file of the same name: " + All("src")); foreach (var f in Directory.GetFiles(At("src"), "a*")) File.Delete(f); Put(@"src\a.txt");

            var r = Rename(a, "A new name.md"); Is(r == At(@"src\A new name.md") && File.Exists(r) && !File.Exists(a) && FileActions.UndoText == "Undo rename", "rename"); Is(Undo() && File.Exists(a) && !File.Exists(r), "undo of a rename"); r = Rename(a, "A.txt"); Is(r != null && Directory.GetFiles(At("src"), "a.txt").Single().EndsWith("A.txt"), "capital letters only"); Is(Undo() && Directory.GetFiles(At("src"), "a.txt").Single().EndsWith("a.txt"), "and back");
            r = Rename(d, "Other"); Is(r == At(@"src\Other") && Undo() && Directory.Exists(d), "rename a folder"); r = Rename(a, "c.txt"); Put(@"src\a.txt", "taken"); Is(Undo() && Read(@"src\a.txt") == "taken" && Read(@"src\a (2).txt") == "a.txt", "undo of a rename when the name is taken"); File.Delete(At(@"src\a (2).txt")); Put(@"src\a.txt");
            Is(Rename(a, "b.txt") == null && Read(@"src\b.txt") == "b.txt" && Rename(a, "x?.txt") == null && Rename(gone, "y.txt") == null && Rename(@"C:\", "Disk") == null && !FileActions.CanUndo, "renames that must not happen");
            Is(new[] { "", "  ", null, "a/b", "a\\b", "a:b", "a*", "a?", "a\"", "<a", "a>", "a|b", "a.", "a ", "..", "CON", "nul.txt", "Com1", "lpt9.log", "a\tb", new string('x', 256) }.All(x => FileActions.NameProblem(x) != null), "invalid names"); Is(new[] { "a", ".git", "a b.txt", "console", "com10", "\u00E4\u00F6\u00FC \u65E5\u672C", new string('x', 255) }.All(x => FileActions.NameProblem(x) == null), "valid names");

            r = Go(FileActions.NewFolder(At("m"), IntPtr.Zero)); var r2 = Go(FileActions.NewFolder(At("m"), IntPtr.Zero)); Is(r == At(@"m\New folder") && r2 == At(@"m\New folder (2)") && Directory.Exists(r2) && FileActions.UndoText == "Undo new folder", "new folder"); Is(Undo() && Undo() && !Directory.Exists(r) && !Directory.Exists(r2), "undo of that"); r = Go(FileActions.NewTextFile(At("m"), IntPtr.Zero)); Is(r == At(@"m\New text file.txt") && new FileInfo(r).Length == 0 && Undo() && !File.Exists(r), "new text file");
            Put(@"m\bye.txt"); n = InBin().Count; Is(Go(FileActions.DeleteForever(new[] { At(@"m\bye.txt") }, IntPtr.Zero)) && !File.Exists(At(@"m\bye.txt")) && InBin().Count == n && !FileActions.CanUndo, "delete for good, no undo");

            for (var i = 0; i < 22; i++) Rename(At(i == 0 ? @"src\b.txt" : @"src\n" + (i - 1)), "n" + i); var steps = 0; while (FileActions.CanUndo && steps < 30 && Undo()) steps++; Is(steps == 20 && File.Exists(At(@"src\n1")), "keeps 20 steps"); File.Move(At(@"src\n1"), b);

            // A path of about 400 characters, made without the help of the code under test.
            var deep = At("long"); CreateDirectoryW(deep, IntPtr.Zero); while (deep.Length < 400) { deep += "\\" + new string('d', 60); CreateDirectoryW(@"\\?\" + deep, IntPtr.Zero); }
            Is(Go(FileActions.Copy(new[] { a, d }, deep, IntPtr.Zero)) && FileActions.Exists(deep + @"\a.txt") && FileActions.Exists(deep + @"\Folder\in\deep.txt"), "copy to a long path"); r = Rename(deep + @"\a.txt", "long.txt"); Is(r == deep + @"\long.txt" && FileActions.Exists(r), "rename there"); Is(Undo() && FileActions.Exists(deep + @"\a.txt"), "undo there");
            Is(Move("m", deep + @"\a.txt") && File.Exists(At(@"m\a.txt")) && Undo() && FileActions.Exists(deep + @"\a.txt"), "move out of it and back"); r = Go(FileActions.NewFolder(deep, IntPtr.Zero)); Is(r == deep + @"\New folder" && FileActions.Exists(r), "new folder there"); Is(ShellMenu.Entries(new[] { deep + @"\a.txt" }) > 3, "menu there");
            var binned = Recycle(deep + @"\a.txt"); Console.WriteLine("note  long path to the bin: " + (binned ? "taken" : "not taken, so Windows would ask")); Is(binned ? Undo() && FileActions.Exists(deep + @"\a.txt") : FileActions.Exists(deep + @"\a.txt"), "a long path is never lost");
            Is(Go(FileActions.DeleteForever(new[] { deep + @"\a.txt" }, IntPtr.Zero)) && !FileActions.Exists(deep + @"\a.txt"), "delete for good there");

            bool cut; var data = FileActions.ClipboardData(new[] { a, d }, true); var back = FileActions.FilesIn(data, out cut); Is(cut && back.SequenceEqual(new[] { a, d }), "cut files on the clipboard"); var raw = (MemoryStream)data.GetData("Preferred DropEffect"); Is(raw.Length == 4 && raw.ToArray()[0] == 2 && data.GetDataPresent("FileDrop"), "in Explorer's form");
            FileActions.FilesIn(FileActions.ClipboardData(new[] { a }, false), out cut); Is(!cut && FileActions.FilesIn(new DataObject("text"), out cut) == null && FileActions.PictureIn(new DataObject("text")) == null, "copied files, and no files");
            // The same data as another program would receive it, through COM.
            var p0 = Marshal.GetIUnknownForObject(FileActions.ClipboardData(new[] { a, deep + @"\Folder" }, true)); var hd = Hdrop(p0); Marshal.Release(p0); Is(hd != null && hd.SequenceEqual(new[] { a, deep + @"\Folder" }), "another program can read it, long paths too");
            var img = BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgra32, null, new byte[24], 12); var pic = FileActions.PictureIn(new DataObject(DataFormats.Bitmap, img)); Is(pic != null && pic.IsFrozen && pic.Format == PixelFormats.Bgr32, "a picture without transparency is solid"); Dir("pic"); Is(Go(FileActions.SavePicture(pic, At("pic"), IntPtr.Zero)) && System.Text.RegularExpressions.Regex.IsMatch(All("pic"), @"^Picture \d{4}-\d\d-\d\d \d\d-\d\d-\d\d\.png$") && Undo() && All("pic") == "", "picture saved, and undone");

            Func<string, DragDropKeyStates, DragDropEffects> e = (to, k) => FileActions.EffectFor(FileActions.DragData(new[] { a, d }), to, k); const DragDropKeyStates none = DragDropKeyStates.LeftMouseButton, ctrl = none | DragDropKeyStates.ControlKey, shift = none | DragDropKeyStates.ShiftKey;
            Is(e(At("m"), none) == DragDropEffects.Move && e(At("m"), ctrl) == DragDropEffects.Copy && e(At("m"), shift) == DragDropEffects.Move, "same drive"); Is(e(@"Q:\x", none) == DragDropEffects.Copy && e(@"Q:\", shift) == DragDropEffects.Move && e(@"\\pc\share\x", none) == DragDropEffects.Copy, "other drive"); Is(e(At("src"), none) == DragDropEffects.None && e(At("SRC") + "\\", shift) == DragDropEffects.None && e(At("src"), ctrl) == DragDropEffects.Copy, "own folder");
            Is(e(d, none) == DragDropEffects.None && e(d + @"\in", ctrl) == DragDropEffects.None, "onto itself"); Is(FileActions.EffectFor(new DataObject("text"), _root, none) == DragDropEffects.None && e(At("m"), ctrl | DragDropKeyStates.ShiftKey) == DragDropEffects.None && e("", none) == DragDropEffects.None, "nothing to drop");
            Is(Go(FileActions.Drop(FileActions.DragData(new[] { a }), At("pic"), DragDropEffects.Move, IntPtr.Zero)) && !File.Exists(a) && Undo() && Go(FileActions.Drop(FileActions.DragData(new[] { a }), At("pic"), DragDropEffects.Copy, IntPtr.Zero)) && File.Exists(a) && All("pic") == "a.txt", "drop");

            Is(ShellMenu.Entries(new[] { a }) > 3, "menu of a file, " + ShellMenu.Entries(new[] { a }) + " entries"); Is(ShellMenu.Entries(new[] { a, d }) > 3, "menu of several"); Is(ShellMenu.Entries(null, _root) > 2, "menu of a folder's empty space"); Is(ShellMenu.Entries(new[] { gone }) == 0, "no menu for what is gone");
            Is(GetClipboardSequenceNumber() == clip, "clipboard untouched (fails when you copied something meanwhile)");
        }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern uint DragQueryFileW(IntPtr h, uint i, StringBuilder b, uint n);
        [DllImport("ole32")] static extern void ReleaseStgMedium(ref System.Runtime.InteropServices.ComTypes.STGMEDIUM m);
        static List<string> Hdrop(IntPtr unknown)
        {
            var o = (System.Runtime.InteropServices.ComTypes.IDataObject)Marshal.GetObjectForIUnknown(unknown); var f = new System.Runtime.InteropServices.ComTypes.FORMATETC { cfFormat = 15, dwAspect = System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL };
            System.Runtime.InteropServices.ComTypes.STGMEDIUM m; o.GetData(ref f, out m); var r = new List<string>(); try { var n = DragQueryFileW(m.unionmember, NoIndex, null, 0); for (uint i = 0; i < n; i++) { var b = new StringBuilder(2000); DragQueryFileW(m.unionmember, i, b, 2000); r.Add(b.ToString()); } } finally { ReleaseStgMedium(ref m); } return r;
        }
        const uint NoIndex = 0xFFFFFFFF;
    }
}
