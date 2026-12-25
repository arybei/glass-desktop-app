// The file explorer's process and its line to the main program: pipe, broken input, slow search, hand-over between two starts, quitting, settings.
// Names of its own, so a copy in use is never met. The windows it makes are never shown, and no key is pressed. Run a copy in an empty folder (tests/check.sh does).
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.IO.Pipes; using System.Linq; using System.Security.AccessControl; using System.Security.Principal; using System.Text; using System.Threading; using System.Threading.Tasks; using System.Windows; using System.Windows.Interop; using System.Windows.Threading;
namespace GlassDesktop
{
    static class FilesLinkTest
    {
        static int _bad; static void Is(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) _bad++; }
        static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (x, y) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
        static bool Until(Func<bool> f, int ms = 8000) { var t = Stopwatch.StartNew(); while (!f()) { if (t.ElapsedMilliseconds > ms) return false; Wait(20); } return true; }
        static T Get<T>(Task<T> t, int ms = 12000) { if (!Until(() => t.IsCompleted, ms)) throw new TimeoutException("no answer"); return t.Result; }
        static string[] Lines(string f) { try { using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var r = new StreamReader(s)) return r.ReadToEnd().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries); } catch (IOException) { return new string[0]; } }

        /// What GlassDesktop.exe --files does, with a window nobody sees. Writes down what happens.
        static void Child(string[] a)
        {
            FilesApp.Prefix = a[1]; var log = a[2]; FilesApp.KeepMs = 700; FilesApp.Busy = () => File.Exists(log + ".busy"); new Thread(() => { Thread.Sleep(50000); Environment.Exit(9); }) { IsBackground = true }.Start(); var me = Process.GetCurrentProcess().Id;
            void Say(string s) { using (var f = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { var b = Encoding.UTF8.GetBytes(s + "\r\n"); f.Write(b, 0, b.Length); } }
            Settings.Changed += () => { if (Settings.Current.TextSize != 77) Say("settings|" + Settings.Current.FilesLayout + "|" + Theme.Mode + "|" + Theme.Current.IsDark); };
            FilesApp.Make = (folder, select) =>
            {
                if ((folder ?? "").EndsWith("bad")) throw new InvalidOperationException("C:\\secret\\name.txt");
                Say("open|" + me + "|" + folder + "|" + select); var w = new Window { Title = "test", ShowActivated = false }; Settings.Current.TextSize = 77; Settings.Apply(); Settings.Save(); Settings.Flush();
                if ((folder ?? "").EndsWith("close")) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) }; t.Tick += (s, e) => { t.Stop(); w.Close(); }; t.Start(); } return w;
            };
            FilesApp.Present = w => { var h = new WindowInteropHelper(w).EnsureHandle(); Say("mark|" + Shell.WindowAppId(h) + "|" + (w.Icon != null)); };
            FilesApp.Run(a.Skip(3).ToArray()); Say("end|" + me);
        }

        static void Raw(byte[] b, bool read)
        {
            using (var p = new NamedPipeClientStream(".", FilesLink.Name, PipeDirection.InOut, PipeOptions.Asynchronous)) { p.Connect(6000); try { p.Write(b, 0, b.Length); if (read) p.ReadAsync(new byte[9], 0, 9).Wait(5000); } catch (Exception x) when (x is IOException || x is AggregateException) { } }
        }
        static byte[] Packed(string json) { var b = Encoding.UTF8.GetBytes(json); return BitConverter.GetBytes(b.Length).Concat(b).ToArray(); }

        [STAThread] static int Main(string[] a)
        {
            if (a.Length > 2 && a[0] == "child") { Child(a); return 0; }
            var here = AppDomain.CurrentDomain.BaseDirectory; var saved = Path.Combine(here, "settings.json"); if (File.Exists(saved) || File.Exists(Path.Combine(here, "GlassDesktop.exe"))) { Console.WriteLine("refused: run a copy in an empty folder"); return 2; }
            var id = Guid.NewGuid().ToString("N"); FilesApp.Prefix = "GlassFilesTest." + id; var dir = Path.Combine(Path.GetTempPath(), "gd files " + id); Directory.CreateDirectory(dir);
            try { Settings_(saved); Paths(dir); Keys_(); Pipe(dir); Broken(dir); Slow(dir); Starts(dir, saved); }
            catch (Exception x) { Is(false, "stopped: " + x); }
            finally { FilesLink.Stop(); FilesApp.Quit(3000); try { Directory.Delete(Path.Combine(dir, "round"), false); } catch (IOException) { } try { Directory.Delete(dir, true); } catch (IOException) { } foreach (var f in new[] { saved, saved + ".bak" }) File.Delete(f); }
            Console.WriteLine(_bad == 0 ? "all passed" : _bad + " failed"); return _bad;
        }

        static void Settings_(string saved)
        {
            var s = new Settings(); Is(s.Files && s.FilesLayout == "columns", "on by default, with columns");
            File.WriteAllText(saved, "{\"Theme\":\"dark\"}"); Is(Settings.Reload() && Settings.Current.Files && Settings.Current.FilesLayout == "columns" && Settings.Current.Theme == "dark", "a file from before keeps the defaults");
            File.WriteAllText(saved, "{\"Files\":false,\"FilesLayout\":\"sidebar\"}"); Is(Settings.Reload() && !Settings.Current.Files && Settings.Current.FilesLayout == "sidebar", "both are read"); Is(FilesApp.OpenText == "Open in File Explorer" && !FilesApp.TryOpen(Path.GetTempPath()), "off: folders stay with Windows");
            File.WriteAllText(saved, "{\"FilesLayout\":null}"); Is(Settings.Reload() && Settings.Current.FilesLayout == "columns" && FilesApp.OpenText == "Open folder", "nonsense becomes the default"); File.WriteAllText(saved, "{\"Fil"); Is(!Settings.Reload() && Settings.Current.Files, "a half written file changes nothing"); File.Delete(saved);
        }
        static void Paths(string dir)
        {
            var file = Path.Combine(dir, "a.txt"); File.WriteAllText(file, ""); var odd = Path.Combine(dir, "x.{21EC2020-3AEA-1069-A2DD-08002B30309D}"); Directory.CreateDirectory(odd);
            Is(FilesApp.Shows(dir) && FilesApp.Shows("C:\\"), "folders and drives are ours"); Is(!new[] { file, odd, "\\\\localhost\\c$", "shell:RecycleBinFolder", "::{645FF040-5081-101B-9F08-00AA002F954E}", "ms-settings:display", "https://example.com", "C:", "", null, dir + "\\none", "C:\\a|b" }.Any(FilesApp.Shows), "everything else is left to Windows"); Directory.Delete(odd);
            string f, s; FilesApp.Parse(new[] { "--files" }, out f, out s); Is(f == null && s == null, "no folder"); FilesApp.Parse(new[] { "--files", "C:\\Windows\\", "--select", "C:\\Windows\\a b.txt" }, out f, out s); Is(f == "C:\\Windows\\" && s == "C:\\Windows\\a b.txt", "folder and file"); Is(FilesApp.Arguments("C:\\", null) == "--files \"C:\\\\\"", "a drive survives the quotes");
            Is(AppCatalog.Find(FilesApp.Id)?.Name == "Files" && AppCatalog.GetIcon(FilesApp.Id, 48)?.Width > 0, "the dock finds name and icon"); Is(AppCatalog.All.All(x => x.Id != FilesApp.Id), "but it is no installed app");
            var x_ = ""; try { throw new InvalidOperationException("C:\\secret", new FileNotFoundException("no", "D:\\other")); } catch (Exception x) { x_ = FilesApp.Plain(x); } Is(x_.Contains("InvalidOperationException") && x_.Contains("FileNotFoundException") && !x_.Contains(":\\"), "errors are logged without paths");
        }
        static void Keys_()
        {
            var held = new HashSet<int>(); var held0 = KeyTaps.Held; var un0 = KeyTaps.Unmenu; var log = ""; KeyTaps.Held = held.Contains; KeyTaps.Unmenu = () => log += "u"; var d = Dispatcher.CurrentDispatcher; bool K(int v, bool up = false) { var r = KeyTaps.Take(v, up, false, d); Wait(1); return r; }
            held.Add(0x5B); Is(!K(0x45) && !K(0x45, true) && !KeyTaps.Any, "Win+E is Windows' own while ours is off"); KeyTaps.Files = () => log += "E"; Is(KeyTaps.Any && K(0x45) && K(0x45) && K(0x45, true) && log == "uE", "Win+E opens once while held");
            held.Add(0x11); Is(!K(0x45) && !K(0x45, true), "Ctrl+Win+E is left alone"); held.Clear(); Is(!K(0x45) && !K(0x45, true) && log == "uE", "E alone is a letter"); log = ""; KeyTaps.Desk = () => log += "D"; held.Add(0x5C); Is(K(0x44) && K(0x44) && K(0x45) && K(0x44, true) && K(0x45, true) && !K(0x44, true) && log == "uDuE", "Win+D still does its own"); KeyTaps.Desk = null; KeyTaps.Files = null; KeyTaps.Held = held0; KeyTaps.Unmenu = un0; KeyTaps.Forget();
        }

        static List<string> _sent = new List<string>(); static string _asked; static bool _phone = true;
        static void Pipe(string dir)
        {
            var when = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc).ToLocalTime(); var ui = Thread.CurrentThread.ManagedThreadId; var on = 0;
            FilesLink.Finder = (t, f, n) => { _asked = t + "|" + f + "|" + n; return t == "off" ? null : Enumerable.Range(0, t == "many" ? n : 1).Select(i => new FileHit { Path = "C:\\Tests\\Gr\u00F6\u00DFe " + i + ".txt", Name = "", Folder = i == 1, Low = i == 2, Score = 880, Modified = when }).ToList(); };
            FilesLink.Phone = () => { on = Thread.CurrentThread.ManagedThreadId; return _phone; }; FilesLink.Send = f => _sent.AddRange(f); FilesLink.Follow(true); FilesLink.Follow(true); Wait(150);
            var clock = Stopwatch.StartNew(); var h = Get(FilesLink.Find(" gr\u00F6\u00DFe \"x\" ", dir, 20)); Is(h.Count == 1 && h[0].Path == "C:\\Tests\\Gr\u00F6\u00DFe 0.txt" && h[0].Name == "Gr\u00F6\u00DFe 0.txt" && h[0].Score == 880 && h[0].Modified == when && h[0].Text.Norm.Length > 0 && !h[0].Folder, "a search comes back whole, " + clock.ElapsedMilliseconds + " ms"); Is(_asked == "gr\u00F6\u00DFe \"x\"|" + dir + "|20", "and was asked as typed");
            h = Get(FilesLink.Find("many", null, 99999)); Is(h.Count == FilesLink.MostHits && h[1].Folder && h[2].Low, "many hits, but not endless"); clock.Restart(); for (var i = 0; i < 100; i++) Get(FilesLink.Find("one", dir, 5)); Is(clock.ElapsedMilliseconds < 5000, "100 searches in " + clock.ElapsedMilliseconds + " ms"); var ten = Enumerable.Range(0, 12).Select(i => FilesLink.Find("many", dir, 50)).ToArray(); Is(Until(() => ten.All(t => t.IsCompleted)) && ten.All(t => t.Result.Count == 50), "twelve at once");
            _asked = null; Get(FilesLink.Find("one", dir + "\t\n1\t9\t\tx", 5)); Is(_asked == null, "a folder cannot smuggle in a second question");
            Is(Get(FilesLink.PhoneOn()) && on == ui, "phone, asked on the thread it lives on"); var file = Path.Combine(dir, "a.txt"); Is(Get(FilesLink.SendToPhone(new[] { file, dir, dir + "\\none.txt", "a.txt" })) && _sent.SequenceEqual(new[] { file }), "only files that exist go to the phone"); Is(!Get(FilesLink.SendToPhone(new string[0])) && !Get(FilesLink.SendToPhone(new[] { dir })), "nothing to send"); _phone = false; Is(!Get(FilesLink.PhoneOn()) && !Get(FilesLink.SendToPhone(new[] { file })) && _sent.Count == 1, "no phone");
            using (var p = new NamedPipeClientStream(".", FilesLink.Name, PipeAccessRights.ReadWrite, PipeOptions.None, TokenImpersonationLevel.Anonymous, HandleInheritability.None)) { p.Connect(2000); var me = WindowsIdentity.GetCurrent().User; var ac = p.GetAccessControl(); var r = ac.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList(); Is(ac.GetOwner(typeof(SecurityIdentifier)).Equals(me) && r.Where(x => x.AccessControlType == AccessControlType.Allow).All(x => x.IdentityReference.Equals(me)) && r.Any(x => x.AccessControlType == AccessControlType.Deny), "only this user gets in"); }
        }
        static void Broken(string dir)
        {
            var bad = new[] { new byte[] { 1 }, new byte[] { 0, 0, 0, 0 }, BitConverter.GetBytes(-5), BitConverter.GetBytes(int.MaxValue), BitConverter.GetBytes(UserPipe.MostAsked + 1), Packed("nonsense"), Packed("[1,2]"), Packed("{}"), Packed("{\"op\":7}"), Packed("{\"op\":\"format\"}"), Packed("{\"op\":\"find\",\"text\":\"x\"}"), Packed("{\"op\":\"find\",\"text\":\"x\",\"limit\":\"9\"}"), Packed("{\"op\":\"find\",\"text\":\"" + new string('x', 9000) + "\",\"limit\":9}"), Packed("{\"op\":\"send\",\"files\":\"C:\\\\a\"}"), Packed("{\"op\":\"send\",\"files\":[" + string.Join(",", Enumerable.Repeat("\"C:\\\\a\"", 5000)) + "]}"), Packed(new string('[', 5000)), new byte[] { 2, 0, 0, 0, 0xFF, 0xFE }, new byte[0] };
            _asked = null; foreach (var b in bad) { Raw(b, b.Length > 4); Wait(1); } Is(_asked == null && _sent.Count == 1, "nonsense reaches neither finder nor phone"); Is(Get(FilesLink.Find("one", dir, 5)).Count == 1 && _asked != null, "and it still answers");
            var mute = Enumerable.Range(0, UserPipe.Lines).Select(i => { var p = new NamedPipeClientStream(".", FilesLink.Name, PipeDirection.InOut); p.Connect(4000); return p; }).ToList(); Wait(3400); Is(Get(FilesLink.Find("one", dir, 5)).Count == 1 && _asked != null, "callers that say nothing are shown out"); foreach (var p in mute) p.Dispose();
        }
        static void Slow(string dir)
        {
            void Put(string f) { f = Path.Combine(dir, f); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, ""); }
            Put("deep\\er\\holiday photo 1.jpg"); Put("Holiday.txt"); Put("deep\\other.txt"); Put("holiday plans\\x.txt"); using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/d /c mklink /J \"" + dir + "\\round\" \"" + dir + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) p.WaitForExit(5000); Is(Directory.Exists(dir + "\\round"), "(a link that leads round in a circle)");
            string Names(List<FileHit> l) => string.Join("|", l.Select(x => x.Name));
            FilesLink.Finder = (t, f, n) => null; Is(Names(Get(FilesLink.Find("holiday", dir, 9))).StartsWith("Holiday") && Get(FilesLink.Find("holiday", dir, 9)).Count == 3, "without the finder it looks itself"); FilesLink.Follow(false); Wait(50);
            Is(!Get(FilesLink.PhoneOn()) && !Get(FilesLink.SendToPhone(new[] { dir + "\\a.txt" })), "main program gone: no phone"); var clock = Stopwatch.StartNew(); var h = Get(FilesLink.Find("HOLIDAY", dir, 9)); Is(h.Count == 3 && h.Single(x => x.Folder).Name == "holiday plans" && clock.ElapsedMilliseconds < 1500, "main program gone: files are found all the same, " + clock.ElapsedMilliseconds + " ms"); Is(Names(Get(FilesLink.Find("*.jpg", dir, 9))) == "holiday photo 1.jpg" && Names(Get(FilesLink.Find("photo holi", dir, 9))) == "holiday photo 1.jpg" && Get(FilesLink.Find("holiday", dir, 1)).Count == 1, "endings, words in any order, limit"); Is(Get(FilesLink.Find("x", dir + "\\none", 9)).Count == 0 && Get(FilesLink.Find("  ", dir, 9)).Count == 0, "no folder, no text");
            var stop = new CancellationTokenSource(); stop.Cancel(); Is(Get(FilesLink.Find("holiday", dir, 9, stop.Token)).Count == 0, "stops when told to"); var asked = 0; FilesLink.Slow("o", dir, 9, () => ++asked > 1); Is(asked == 2, "at the next file"); FilesLink.Follow(true); Wait(150); FilesLink.Finder = (t, f, n) => { _asked = t; return new List<FileHit>(); }; Get(FilesLink.Find("back", dir, 3)); Is(_asked == "back", "switched on again");
        }

        static void Starts(string dir, string saved)
        {
            var log = Path.Combine(dir, "child.log"); FilesApp.Before = "child " + FilesApp.Prefix + " \"" + log + "\" "; FilesApp.Exe = System.Reflection.Assembly.GetExecutingAssembly().Location; var text = "{\"Theme\":\"dark\",\"TextSize\":90,\"FilesLayout\":\"columns\"}"; File.WriteAllText(saved, text); var time = File.GetLastWriteTimeUtc(saved); Settings.Reload();
            string[] Opened() => Lines(log).Where(l => l.StartsWith("open|")).ToArray(); string Pid(string l) => l.Split('|')[1];
            var one = Path.Combine(dir, "one"); Directory.CreateDirectory(one); Directory.CreateDirectory(Path.Combine(dir, "close")); Is(FilesApp.Quit(1000), "nothing to quit"); var clock = Stopwatch.StartNew(); Is(FilesApp.TryOpen(one) && Until(() => Opened().Length == 1) && Opened()[0].EndsWith("|" + one + "|"), "a folder starts the process, " + clock.ElapsedMilliseconds + " ms"); Is(Until(() => Lines(log).Contains("mark|" + FilesApp.Id + "|True")), "its window carries our id and an icon");
            clock.Restart(); FilesApp.Open("C:\\", "C:\\Windows"); Is(Until(() => Opened().Length == 2) && Opened()[1].EndsWith("|C:\\|C:\\Windows"), "the next folder goes to the running one, " + clock.ElapsedMilliseconds + " ms");
            clock.Restart(); using (var p = Process.Start(new ProcessStartInfo(FilesApp.Exe, FilesApp.Arguments("C:\\", null)) { UseShellExecute = false })) Is(p.WaitForExit(8000) && Until(() => Opened().Length == 3) && Opened()[2].EndsWith("|C:\\|"), "a second start hands over and ends, " + clock.ElapsedMilliseconds + " ms"); Is(Opened().Select(Pid).Distinct().Count() == 1, "all in one process");
            FilesApp.Reveal(Path.Combine(dir, "a.txt")); Is(Until(() => Opened().Length == 4) && Opened()[3].EndsWith("|" + dir + "|" + dir + "\\a.txt"), "a file is shown in its folder"); FilesApp.Launch(); Is(Until(() => Opened().Length == 5) && Opened()[4].EndsWith("||"), "its icon opens a window without a folder");
            Wait(800); Is(File.ReadAllText(saved) == text && File.GetLastWriteTimeUtc(saved) == time && Directory.GetFiles(Path.GetDirectoryName(saved), "settings.json*").Length == 1, "it never writes the settings");
            File.WriteAllText(saved + ".tmp", text.Replace("columns", "sidebar").Replace("dark", "light")); File.Replace(saved + ".tmp", saved, saved + ".bak"); Is(Until(() => Lines(log).Contains("settings|sidebar|light|False")), "it follows what the main program saves"); File.Delete(saved + ".bak");
            File.WriteAllText(log + ".busy", ""); Is(!FilesApp.Quit(900), "copying is not cut off by quitting"); File.Delete(log + ".busy"); clock.Restart(); var pid = int.Parse(Pid(Opened()[0])); Is(FilesApp.Quit(6000) && Until(() => { try { Process.GetProcessById(pid); return false; } catch (ArgumentException) { return true; } }) && Lines(log).Contains("end|" + pid), "quits with windows open, " + clock.ElapsedMilliseconds + " ms");
            File.Delete(log); FilesApp.Open(Path.Combine(dir, "close")); Is(Until(() => Opened().Length == 1), "starts again after that"); Wait(400); FilesApp.Open(Path.Combine(dir, "close")); Is(Until(() => Opened().Length == 2) && Opened().Select(Pid).Distinct().Count() == 1, "stays a while after the last window"); Is(Until(() => Lines(log).Any(l => l.StartsWith("end|")), 5000), "then ends by itself");
            File.Delete(log); for (var i = 0; i < 4; i++) FilesApp.Open(one); Is(Until(() => Opened().Length == 4, 12000) && Opened().Select(Pid).Distinct().Count() == 1, "four starts at once make one process with four windows"); FilesApp.Open(Path.Combine(dir, "bad")); Wait(600); FilesApp.Open(one); Is(Until(() => Opened().Length >= 5), "a window that fails does not take the others along"); Is(Opened().Select(Pid).Distinct().Count() == 1 && !Lines(log).Contains("end|" + Pid(Opened()[0])), "nor starts a second process"); Is(FilesApp.Quit(6000), "quits"); Wait(300); var said = string.Join("\n", Directory.GetFiles(Path.GetDirectoryName(saved), "*.log").SelectMany(File.ReadAllLines)); Is(said.Contains("files started") && !said.Contains(":\\") && !said.Contains("secret"), "no path in the log");
        }
    }
}
