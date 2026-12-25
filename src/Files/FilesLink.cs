using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// What the main program shares with the file explorer, which runs in a process of its own: the file finder and the phone.
    /// The main program calls Follow and Stop, the explorer the rest. Without the main program Find still works, only slower.
    internal static class FilesLink
    {
        internal const int MostText = 400, MostHits = 500, MostFiles = 200, MostWaitMs = 15000;
        internal static string Name => FilesApp.Prefix + ".link." + UserPipe.Session;

        // ---- in the main program

        /// Replaced by tests.
        internal static Func<string, string, int, List<FileHit>> Finder = FastFiles.Find; internal static Func<bool> Phone = () => PhoneLink.Paired; internal static Action<IEnumerable<string>> Send = PhoneLink.SendFiles;
        static UserPipe _pipe; static Dispatcher _ui;
        /// UI thread. Serving costs nothing while nobody asks.
        public static void Follow(bool on) { if (on == (_pipe != null)) return; if (!on) { Stop(); return; } _ui = Dispatcher.CurrentDispatcher; _pipe = new UserPipe(Name, Answer); }
        public static void Stop() { _pipe?.Dispose(); _pipe = null; }

        /// Pool thread. Null = no answer: the question makes no sense.
        static async Task<Dictionary<string, object>> Answer(Dictionary<string, object> q)
        {
            switch (UserPipe.Text(q, "op"))
            {
                case "find":
                    string text = UserPipe.Text(q, "text"), folder = UserPipe.Text(q, "folder"); object n; if (!q.TryGetValue("limit", out n) || !(n is int)) return null;
                    // The finder reads lines with tabs between the parts, so neither may come in from here.
                    if (string.IsNullOrWhiteSpace(text) || text.Length > MostText || folder != null && (folder.Length > 32000 || folder.Any(char.IsControl))) return null;
                    var hits = Finder(text, folder, Math.Max(1, Math.Min(MostHits, (int)n))); if (hits == null) return new Dictionary<string, object> { { "ok", false } };
                    return new Dictionary<string, object> { { "ok", true }, { "hits", hits.Select(h => new object[] { h.Path, h.Folder, h.Low, h.Score, h.Modified.ToUniversalTime().Ticks.ToString() }).ToArray() } };
                case "phone": return new Dictionary<string, object> { { "ok", await _ui.InvokeAsync(Phone) } };
                case "send":
                    object l; var files = (q.TryGetValue("files", out l) ? l as object[] : null)?.OfType<string>().ToList(); if (files == null || files.Count == 0 || files.Count > MostFiles) return null;
                    files = files.Where(f => DockHost.IsPath(f) && File.Exists(f)).ToList();
                    return new Dictionary<string, object> { { "ok", files.Count > 0 && await _ui.InvokeAsync(() => { if (!Phone()) return false; Send(files); return true; }) } };
                default: return null;
            }
        }

        // ---- in the explorer; any thread

        /// Files and folders by name, best first, in this folder and everything below it (null = the whole PC, or the user's own folder when only the slow way is left).
        /// Never throws. The slow way ends as soon as somebody asks again without a token of their own, or the token says so; the answer is then what was found by then.
        public static async Task<List<FileHit>> Find(string text, string folder, int limit, CancellationToken stop = default(CancellationToken))
        {
            text = (text ?? "").Trim(); if (text.Length > MostText) text = text.Substring(0, MostText); limit = Math.Max(1, Math.Min(MostHits, limit)); var own = Interlocked.Increment(ref _turn); if (text.Length == 0) return new List<FileHit>();
            var a = await UserPipe.Ask(Name, new Dictionary<string, object> { { "op", "find" }, { "text", text }, { "folder", folder }, { "limit", limit } }, 0, 4000).ConfigureAwait(false);
            var hits = Read(a); if (hits != null) return hits;
            var free = !stop.CanBeCanceled; return await Task.Run(() => Slow(text, folder ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), limit, () => stop.IsCancellationRequested || free && Volatile.Read(ref _turn) != own)).ConfigureAwait(false);
        }
        static int _turn;
        /// A phone is paired and the main program can reach it.
        public static async Task<bool> PhoneOn() => Yes(await UserPipe.Ask(Name, new Dictionary<string, object> { { "op", "phone" } }, 0, 2000).ConfigureAwait(false));
        /// Files only, no folders. True when the main program has taken them.
        public static async Task<bool> SendToPhone(IList<string> paths)
        {
            if (paths == null || paths.Count == 0 || paths.Count > MostFiles) return false;
            return Yes(await UserPipe.Ask(Name, new Dictionary<string, object> { { "op", "send" }, { "files", paths.ToArray() } }, 0, 5000).ConfigureAwait(false));
        }
        static bool Yes(Dictionary<string, object> a) { object ok; return a != null && a.TryGetValue("ok", out ok) && ok is bool && (bool)ok; }
        static List<FileHit> Read(Dictionary<string, object> a)
        {
            object l; if (!Yes(a) || !a.TryGetValue("hits", out l) || !(l is object[])) return null; var hits = new List<FileHit>();
            try
            {
                foreach (object[] h in (object[])l)
                {
                    var path = (string)h[0]; var name = NameOf(path);
                    hits.Add(new FileHit { Path = path, Name = name, Text = new MatchText(name), Folder = (bool)h[1], Low = (bool)h[2], Score = Convert.ToDouble(h[3]), Modified = new DateTime(long.Parse((string)h[4]), DateTimeKind.Utc).ToLocalTime(), Where = FileIndex.Where(path) });
                }
                return hits;
            }
            catch (Exception x) { Log.Write("files: answer unreadable: " + x.GetType().Name); return null; }
        }
        static string NameOf(string path) => path.Substring(path.TrimEnd('\\').LastIndexOf('\\') + 1);

        /// Looks through the folders one after the other, the near ones first. Every word has to be in the name.
        internal static List<FileHit> Slow(string text, string folder, int limit, Func<bool> stop)
        {
            var words = text.Split(new[] { ' ', '*' }, StringSplitOptions.RemoveEmptyEntries); var q = new MatchText(text); var hits = new List<FileHit>(); var clock = Stopwatch.StartNew(); if (words.Length == 0) return hits;
            var next = new Queue<KeyValuePair<string, int>>(); next.Enqueue(new KeyValuePair<string, int>(folder, 0));
            while (next.Count > 0 && hits.Count < 2000)
            {
                var at = next.Dequeue();
                try
                {
                    foreach (var f in new DirectoryInfo(at.Key).EnumerateFileSystemInfos())
                    {
                        if (stop() || clock.ElapsedMilliseconds > MostWaitMs) { next.Clear(); break; }
                        var dir = (f.Attributes & FileAttributes.Directory) != 0; if (dir && at.Value < 40 && Enter(f)) next.Enqueue(new KeyValuePair<string, int>(f.FullName, at.Value + 1));
                        if (!words.All(w => f.Name.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0)) continue;
                        var name = new MatchText(f.Name); hits.Add(new FileHit { Path = f.FullName, Name = f.Name, Text = name, Folder = dir, Low = (f.Attributes & FileAttributes.Hidden) != 0, Score = Math.Max(400, Matcher.Score(q, name)), Modified = f.LastWriteTime });
                    }
                }
                catch (Exception x) when (x is IOException || x is UnauthorizedAccessException || x is System.Security.SecurityException || x is ArgumentException || x is NotSupportedException) { }      // not ours to read, or gone by now
            }
            hits = hits.OrderBy(h => h.Low).ThenByDescending(h => h.Score).ThenByDescending(h => h.Modified).Take(limit).ToList(); foreach (var h in hits) h.Where = FileIndex.Where(h.Path); return hits;
        }
        /// Links to elsewhere could lead round in circles. Cloud folders look like links too, but carry marks of their own.
        static bool Enter(FileSystemInfo f) => ((f.Attributes & FileAttributes.ReparsePoint) == 0 || ((int)f.Attributes & (0x80000 | 0x100000 | 0x400000)) != 0) && (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != (FileAttributes.Hidden | FileAttributes.System);
    }

    /// A named pipe between programs of the same user on this PC: one question and one answer per connection, as JSON behind its length.
    /// Waits without a thread. What comes in is limited in size and time, and nonsense only ends its own connection.
    internal sealed class UserPipe : IDisposable
    {
        internal const int MostAsked = 1 << 20, MostAnswered = 8 << 20, Lines = 3; const int ReadMs = 3000, AnswerMs = 30000;
        internal static readonly int Session = Process.GetCurrentProcess().SessionId;
        readonly string _name; readonly Func<Dictionary<string, object>, Task<Dictionary<string, object>>> _answer; readonly HashSet<PipeStream> _open = new HashSet<PipeStream>(); bool _closed;

        /// answer runs on a pool thread; null = close without an answer.
        public UserPipe(string name, Func<Dictionary<string, object>, Task<Dictionary<string, object>>> answer) { _name = name; _answer = answer; for (var i = 0; i < Lines; i++) Task.Run(Serve); }
        public void Dispose() { List<PipeStream> l; lock (_open) { _closed = true; l = _open.ToList(); } foreach (var p in l) p.Dispose(); }

        NamedPipeServerStream Make()
        {
            // Only this user, and nobody over the network. Naming the owner lets the other side see who is answering.
            var me = Me(); var s = new PipeSecurity(); s.SetAccessRuleProtection(true, false); s.SetOwner(me);
            s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny)); s.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.FullControl, AccessControlType.Allow));
            return new NamedPipeServerStream(_name, PipeDirection.InOut, Lines, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, s);
        }
        static SecurityIdentifier Me() { using (var i = WindowsIdentity.GetCurrent()) return i.User; }

        async Task Serve()
        {
            for (var failed = 0; ;)
            {
                NamedPipeServerStream p = null;
                try
                {
                    try { p = Make(); failed = 0; } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { if (++failed == 5) { Log.Write("files: no connection: " + x.GetType().Name); return; } }
                    if (p == null) { await Task.Delay(500 * failed).ConfigureAwait(false); lock (_open) if (_closed) return; continue; }
                    lock (_open) { if (_closed) return; _open.Add(p); }
                    await p.WaitForConnectionAsync().ConfigureAwait(false);
                    // Closing the pipe is what ends a read that never gets anything.
                    using (var late = new Timer(x => ((PipeStream)x).Dispose(), p, ReadMs, Timeout.Infinite))
                    {
                        var q = Parse(await Take(p, MostAsked).ConfigureAwait(false)); late.Change(AnswerMs, Timeout.Infinite);
                        var a = q == null ? null : await _answer(q).ConfigureAwait(false); if (a == null) continue;
                        late.Change(ReadMs, Timeout.Infinite); await Put(p, a, MostAnswered).ConfigureAwait(false); await p.ReadAsync(new byte[1], 0, 1).ConfigureAwait(false);      // until the other side has read it and hung up
                    }
                }
                catch (Exception x) { lock (_open) if (_closed) return; if (!Usual(x)) Log.Write("files: question failed: " + x.GetType().Name); }
                finally { if (p != null) { lock (_open) _open.Remove(p); p.Dispose(); } }
            }
        }
        static bool Usual(Exception x) => x is IOException || x is ObjectDisposedException || x is OperationCanceledException || x is InvalidDataException || x is ArgumentException || x is InvalidOperationException || x is UnauthorizedAccessException;

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool WaitNamedPipe(string name, uint ms);
        /// Null when nobody answers. absentMs: how long to wait for somebody to start serving.
        public static async Task<Dictionary<string, object>> Ask(string name, Dictionary<string, object> question, int absentMs, int answerMs)
        {
            try
            {
                var clock = Stopwatch.StartNew();
                while (!WaitNamedPipe(@"\\.\pipe\" + name, 1)) { var none = Marshal.GetLastWin32Error() == 2; if (clock.ElapsedMilliseconds >= (none ? absentMs : Math.Max(absentMs, 1500))) return null; await Task.Delay(20).ConfigureAwait(false); }
                using (var p = new NamedPipeClientStream(".", name, PipeAccessRights.ReadWrite, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous, HandleInheritability.None))
                {
                    await Task.Run(() => p.Connect(500)).ConfigureAwait(false);
                    if (!Me().Equals(p.GetAccessControl().GetOwner(typeof(SecurityIdentifier)))) { Log.Write("files: somebody else answers"); return null; }
                    using (new Timer(x => ((PipeStream)x).Dispose(), p, answerMs, Timeout.Infinite)) { await Put(p, question, MostAsked).ConfigureAwait(false); return Parse(await Take(p, MostAnswered).ConfigureAwait(false)); }
                }
            }
            catch (Exception x) when (Usual(x) || x is TimeoutException || x is Win32Exception) { return null; }
        }

        static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = MostAnswered, RecursionLimit = 8 };
        static Dictionary<string, object> Parse(byte[] b) => Json().DeserializeObject(Encoding.UTF8.GetString(b)) as Dictionary<string, object>;
        internal static string Text(Dictionary<string, object> d, string key) { object v; return d.TryGetValue(key, out v) ? v as string : null; }
        static async Task Put(PipeStream p, Dictionary<string, object> what, int most)
        {
            var b = Encoding.UTF8.GetBytes(Json().Serialize(what)); if (b.Length > most) throw new InvalidDataException(); await p.WriteAsync(BitConverter.GetBytes(b.Length).Concat(b).ToArray(), 0, b.Length + 4).ConfigureAwait(false);
        }
        static async Task<byte[]> Take(PipeStream p, int most) { var n = BitConverter.ToInt32(await Exactly(p, 4).ConfigureAwait(false), 0); if (n <= 0 || n > most) throw new InvalidDataException(); return await Exactly(p, n).ConfigureAwait(false); }
        static async Task<byte[]> Exactly(PipeStream p, int n)
        {
            var b = new byte[n]; for (var at = 0; at < n;) { var k = await p.ReadAsync(b, at, n - at).ConfigureAwait(false); if (k == 0) throw new EndOfStreamException(); at += k; } return b;
        }
    }
}
