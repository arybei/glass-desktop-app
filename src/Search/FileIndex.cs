using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GlassDesktop
{
    sealed class FileHit { public string Path, Name, Where; public bool Folder, Low; public DateTime Modified; public double Score; public MatchText Text; }

    /// Answers from the file finder, or from the Windows Search index (the user's own folders only) until that is ready. One background thread, newest request wins.
    /// Neither queries nor names are ever logged.
    sealed class FileIndex : IDisposable
    {
        const string Connection = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows'";
        const int DebounceMs = 80;
        readonly object _lock = new object(); readonly AutoResetEvent _wake = new AutoResetEvent(false);
        readonly Action<int, List<FileHit>> _done;
        Thread _thread; int _wanted; string _query; bool _closed; OleDbCommand _running; static bool _failed;

        /// done runs on the background thread with the ticket of the request it answers.
        public FileIndex(Action<int, List<FileHit>> done) { _done = done; }

        public void Request(int ticket, string query)
        {
            lock (_lock)
            {
                if (_closed) return;
                _wanted = ticket; _query = query; StopRunning();
                if (_thread == null) { _thread = new Thread(Work) { IsBackground = true, Name = "File search" }; _thread.SetApartmentState(ApartmentState.MTA); _thread.Start(); }
            }
            _wake.Set();
        }
        public void Cancel() { lock (_lock) { _query = null; _wanted = -1; StopRunning(); } }
        public void Dispose() { lock (_lock) { _closed = true; _query = null; _wanted = -1; StopRunning(); } _wake.Set(); }
        void StopRunning() { var c = _running; _running = null; if (c != null) Task.Run(() => { try { c.Cancel(); } catch { } }); }

        void Work()
        {
            while (true)
            {
                _wake.WaitOne();
                while (_wake.WaitOne(FastFiles.Ready ? 10 : DebounceMs)) { }            // still typing
                int ticket; string q;
                lock (_lock) { if (_closed) return; ticket = _wanted; q = _query; _query = null; }
                if (q == null) continue;
                List<FileHit> hits;
                try { var path = FolderBrowser.PathOf(q); hits = path != null ? FolderBrowser.Find(path, () => Volatile.Read(ref _wanted) != ticket) : FastFiles.Find(q, null, 60) ?? Find(q, c => { lock (_lock) { if (_wanted != ticket) return false; _running = c; return true; } }, () => Volatile.Read(ref _wanted) != ticket); }
                catch (Exception x)
                {
                    hits = new List<FileHit>();
                    if (Volatile.Read(ref _wanted) == ticket && !_failed) { _failed = true; Log.Write("file search unavailable: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
                }
                finally { lock (_lock) _running = null; }
                if (Volatile.Read(ref _wanted) == ticket) _done(ticket, hits);
            }
        }

        /// Text in single quotes for the index's SQL.
        internal static string Quote(string s) => "'" + s.Replace("'", "''") + "'";
        /// Null when there is nothing to look for.
        internal static string Sql(string query, IEnumerable<string> folders)
        {
            // CONTAINS has its own syntax on top of SQL's, so only letters, digits and inner underscores ever reach it: quotes, %, [ and the rest become spaces.
            // Word prefixes also answer in under 100 ms where LIKE takes seconds.
            var words = Words(query, false); if (words.Length == 0) return null;
            var match = Prefixes(words); if (query.IndexOf('_') >= 0) match = "(" + match + " OR " + Prefixes(Words(query, true)) + ")";
            var scope = string.Join(" OR ", folders.Select(f => "SCOPE=" + Quote("file:" + f.Replace('\\', '/'))));
            if (scope.Length == 0) return null;
            return "SELECT TOP 60 System.ItemUrl, System.FileName, System.DateModified, System.ItemType FROM SystemIndex WHERE (" + scope + ") AND " + match
                + " AND NOT CONTAINS(System.ItemPathDisplay, '\"node_modules\"') ORDER BY System.DateModified DESC";
        }
        static string[] Words(string query, bool underscores) => new string(query.Select(c => char.IsLetterOrDigit(c) || (underscores && c == '_') ? c : ' ').ToArray())
            .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('_')).Where(w => w.Length > 0).Take(8).ToArray();
        static string Prefixes(string[] words) => "CONTAINS(System.FileName, " + Quote(string.Join(" AND ", words.Select(w => "\"" + w + "*\""))) + ")";

        /// Blocking. started gets the command so it can be cancelled, and returns false to give up.
        internal static List<FileHit> Find(string query, Func<OleDbCommand, bool> started = null, Func<bool> stale = null)
        {
            var hits = new List<FileHit>(); var roots = Roots(); var sql = Sql(query, roots.Select(r => r.Key));
            if (sql == null) return hits;
            var q = new MatchText(query);
            using (var c = new OleDbConnection(Connection))
            {
                c.Open();
                using (var cmd = new OleDbCommand(sql, c) { CommandTimeout = 3 })
                {
                    if (started != null && !started(cmd)) return hits;
                    using (var r = cmd.ExecuteReader())
                        while (r.Read())
                        {
                            if (stale != null && stale()) return hits;
                            var path = LocalPath(r[0] as string); var name = r[1] as string;
                            if (path == null || string.IsNullOrEmpty(name) || Noise(path)) continue;
                            var text = new MatchText(name); var score = Matcher.Score(q, text);
                            if (score < 400) continue;           // loose spelling is for apps only
                            hits.Add(new FileHit { Path = path, Name = name, Text = text, Score = score, Where = Where(path, roots), Folder = (r[3] as string) == "Directory", Modified = r[2] is DateTime d ? d : DateTime.MinValue });
                        }
                }
            }
            return Order(hits);
        }
        /// Better kind of match first, then newest.
        internal static List<FileHit> Order(IEnumerable<FileHit> hits) => hits.OrderBy(h => h.Low).ThenByDescending(h => h.Score >= 840 ? 2 : h.Score >= Matcher.Strong ? 1 : 0).ThenByDescending(h => h.Modified).ToList();

        static string LocalPath(string url)
        {
            if (url == null || !url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;
            var p = url.Substring(5); if (p.StartsWith("///")) p = p.Substring(3);
            return p.Replace('/', '\\');
        }
        static readonly string[] NoiseFolders = { "\\node_modules\\", "\\.git\\", "\\.venv\\", "\\__pycache__\\", "\\AppData\\" };
        static bool Noise(string path) => NoiseFolders.Any(n => path.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0);

        internal static string Where(string path) => Where(path, Roots());
        /// "Music, Projects" for ...\Music\Projects\low tide\file
        internal static string Where(string path, IEnumerable<KeyValuePair<string, string>> roots)
        {
            foreach (var r in roots)
                if (path.StartsWith(r.Key + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    var rest = path.Substring(r.Key.Length + 1).Split('\\');
                    return rest.Length > 1 ? r.Value + ", " + rest[0] : r.Value;
                }
            return System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path) ?? "");
        }

        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
        static KeyValuePair<string, string>[] _roots;
        static KeyValuePair<string, string>[] Roots()
        {
            if (_roots != null) return _roots;
            var ids = new[] { "B4BFCC3A-DB2C-424C-B029-7FE99A87C641", "FDD39AD0-238F-46AF-ADB4-6C85480369C7", "374DE290-123F-4565-9164-39C4925E467B", "4BD8D571-6D19-48D3-BE97-422220080E43", "33E28130-4E1E-4676-835A-98395C3BC3BB", "18989B1D-99B5-455B-841C-AB7C74E4DDFC" };
            var names = new[] { "Desktop", "Documents", "Downloads", "Music", "Pictures", "Videos" };
            var list = new List<KeyValuePair<string, string>>();
            for (var i = 0; i < ids.Length; i++)
            {
                if (SHGetKnownFolderPath(new Guid(ids[i]), 0x4000, IntPtr.Zero, out var p) == 0) list.Add(new KeyValuePair<string, string>(Marshal.PtrToStringUni(p).TrimEnd('\\'), names[i]));
                Marshal.FreeCoTaskMem(p);
            }
            return _roots = list.ToArray();
        }
    }
}
