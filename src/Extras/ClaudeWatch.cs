using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Says when Claude Code has finished or asks something. It looks at the end of the session files Claude Code writes on this PC: who spoke last, and the
    /// title of the session. Nothing is changed, kept or logged.
    internal static class ClaudeWatch
    {
        internal static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects"); internal const int Short = 15;
        internal const string Icon = "M5 12.500l4.500 4.500 9.500-10", Asks = "M9 9.500a3 3 0 1 1 4.300 2.700c-.900 .450-1.300 1-1.300 1.800M12 17.500v.010";
        /// (icon, head, sub). UI thread.
        public static Action<string, string, string> Tell; internal static Func<bool> InFront = () => IsClaude(WindowTracker.Foreground);
        static FileSystemWatcher _watch; static Dispatcher _ui; static readonly Dictionary<string, Timer> Soon = new Dictionary<string, Timer>(); static readonly Dictionary<string, string> Told = new Dictionary<string, string>(); static readonly object Lock = new object();
        internal static bool IsClaude(WinInfo w) => w != null && string.Equals(Path.GetFileNameWithoutExtension(w.ExePath ?? ""), "claude", StringComparison.OrdinalIgnoreCase);
        /// To the window of Claude, if there is one.
        public static void Go() { var w = WindowTracker.Windows.FirstOrDefault(IsClaude); if (w != null) WindowTracker.Activate(w.Handle); }
        public static void Follow()
        {
            var on = Settings.Current.ClaudeDone && Directory.Exists(Root); if (on == (_watch != null)) return; if (!on) { Stop(); return; } _ui = Dispatcher.CurrentDispatcher;
            try { _watch = new FileSystemWatcher(Root, "*.jsonl") { IncludeSubdirectories = true, InternalBufferSize = 65536, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName }; _watch.Changed += (s, e) => Later(e.FullPath); _watch.Created += (s, e) => Later(e.FullPath); _watch.EnableRaisingEvents = true; }
            catch (Exception e) when (e is IOException || e is ArgumentException) { Log.Write("claude watch: " + e.GetType().Name); Stop(); }
        }
        public static void Stop() { _watch?.Dispose(); _watch = null; lock (Lock) { foreach (var t in Soon.Values) t.Dispose(); Soon.Clear(); } }
        /// Once the file has been quiet for a moment.
        static void Later(string file)
        {
            if (file.IndexOf("\\subagents\\", StringComparison.OrdinalIgnoreCase) >= 0 || Path.GetFileName(file).StartsWith("agent-", StringComparison.OrdinalIgnoreCase)) return;
            lock (Lock) { if (_watch == null) return; Timer t; if (!Soon.TryGetValue(file, out t)) Soon[file] = t = new Timer(_ => Look(file)); t.Change(900, Timeout.Infinite); }
        }
        static void Look(string file)
        {
            lock (Lock) { Timer t; if (Soon.TryGetValue(file, out t)) { t.Dispose(); Soon.Remove(file); } }
            try
            {
                string id, title; bool asks; if (!Read(Tail(file, 600000), DateTime.UtcNow, out id, out title, out asks)) return; lock (Lock) { string was; if (Told.TryGetValue(file, out was) && was == id) return; Told[file] = id; }
                _ui.BeginInvoke(new Action(() => { if (_watch != null && !InFront()) Tell?.Invoke(asks ? Asks : Icon, asks ? "Claude has a question" : "Claude is done", title); }));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
        static string Tail(string file, int most) { using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { if (s.Length > most) s.Seek(-most, SeekOrigin.End); using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd(); } }
        /// True when the last word is Claude's, came within the last half minute, and the work before it took a while.
        internal static bool Read(string tail, DateTime now, out string id, out string title, out bool asks)
        {
            id = title = null; asks = false; Dictionary<string, object> last = null; DateTime? began = null; var json = new JavaScriptSerializer { MaxJsonLength = 2000000, RecursionLimit = 200 }; var lines = tail.Split('\n'); string folder = null;
            for (var i = lines.Length - 1; i >= 0; i--)
            {
                var l = lines[i]; var said = l.Contains("\"type\":\"assistant\"") || l.Contains("\"type\":\"user\""); var named = title == null && l.Contains("\"type\":\"custom-title\""); if (!said && !named || l.Length > 1900000) continue;
                Dictionary<string, object> j; try { j = json.DeserializeObject(l) as Dictionary<string, object>; } catch (ArgumentException) { continue; } if (j == null) continue; var type = Get(j, "type") as string;
                if (type == "custom-title") { title = Get(j, "customTitle") as string; if (began != null) break; continue; }
                if (type != "assistant" && type != "user" || Get(j, "isSidechain") as bool? == true) continue; if (folder == null) folder = Get(j, "cwd") as string;
                if (last == null) { if (type != "assistant" || !Ends(j, out asks)) return false; last = j; id = Get(j, "uuid") as string; var at = When(j); if (id == null || at == null || now - at > TimeSpan.FromSeconds(30)) return false; continue; }
                // Results of tools come as "user" too; a person's message is plain text or has a text part.
                if (began == null && type == "user" && Person(j)) { began = When(j); if (title != null) break; }
            }
            if (last == null) return false; if (string.IsNullOrWhiteSpace(title)) title = string.IsNullOrEmpty(folder) ? "" : Path.GetFileName(folder.TrimEnd('\\', '/'));
            return asks || began == null || (When(last).Value - began.Value).TotalSeconds >= Short;
        }
        static object Get(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) ? o : null; }
        static DateTime? When(Dictionary<string, object> j) { DateTimeOffset t; return DateTimeOffset.TryParse(Get(j, "timestamp") as string, CultureInfo.InvariantCulture, DateTimeStyles.None, out t) ? t.UtcDateTime : (DateTime?)null; }
        static bool Ends(Dictionary<string, object> j, out bool asks)
        {
            var m = Get(j, "message") as Dictionary<string, object>; var parts = Get(m, "content") as object[] ?? new object[0]; asks = parts.OfType<Dictionary<string, object>>().Any(p => Get(p, "type") as string == "tool_use" && (Get(p, "name") as string == "AskUserQuestion" || Get(p, "name") as string == "ExitPlanMode"));
            return asks || Get(m, "stop_reason") as string == "end_turn";
        }
        static bool Person(Dictionary<string, object> j) { var c = Get(Get(j, "message") as Dictionary<string, object>, "content"); return c is string || c is object[] a && a.OfType<Dictionary<string, object>>().Any(p => Get(p, "type") as string == "text") && !a.OfType<Dictionary<string, object>>().Any(p => Get(p, "type") as string == "tool_result"); }
    }
}
