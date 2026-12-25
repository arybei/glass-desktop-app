using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace GlassDesktop
{
    /// Talks to GlassFiles.exe, which keeps the name of every file in memory. Without it, search uses the Windows index.
    /// Neither queries nor names are ever logged.
    static class FastFiles
    {
        static readonly object Gate = new object(), Ask = new object();
        static Process _process; static Stream _in; static volatile bool _ready; static int _id, _answered; static List<FileHit> _hits; static Timer _later; static int _starts;

        public static bool Ready => _ready;
        /// False while a game runs or when switched off. Reading the disk takes some seconds, so it starts a little after the app does.
        public static void Update(bool wanted, bool now = false)
        {
            if (!wanted) { Stop(); return; }
            lock (Gate) { if (_process != null || _later != null) return; _later = new Timer(_ => Start(), null, now ? 0 : 5000, Timeout.Infinite); }
        }
        static void Start()
        {
            lock (Gate)
            {
                if (_later == null) return; _later.Dispose(); _later = null; if (_process != null || _starts >= 3) return;
                var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "GlassFiles.exe"); if (!File.Exists(exe)) return;
                try
                {
                    _starts++;
                    var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = new UTF8Encoding(false) });
                    _process = p; _in = p.StandardInput.BaseStream; new Thread(() => Read(p)) { IsBackground = true, Name = "File finder" }.Start();
                }
                catch (Exception x) { Log.Write("file finder did not start: " + x.GetType().Name); }
            }
        }
        public static void Stop()
        {
            Process p; lock (Gate) { _later?.Dispose(); _later = null; p = _process; _process = null; _ready = false; _starts = 0; }
            if (p == null) return;
            try { p.StandardInput.Close(); if (!p.WaitForExit(500)) p.Kill(); } catch { }      // it ends by itself when its input closes
        }

        static void Read(Process p)
        {
            try
            {
                string line; var o = p.StandardOutput;
                while ((line = o.ReadLine()) != null)
                {
                    var f = line.Split('\t');
                    if (f[0] == "ready") { if (!_ready) Log.Write("file finder ready, " + f[1] + " names in " + f[2] + " ms"); lock (Gate) if (_process == p) _ready = true; continue; }
                    var id = int.Parse(f[0]); var n = int.Parse(f[1]); var hits = new List<FileHit>();
                    for (var i = 0; i < n && (line = o.ReadLine()) != null; i++) { var h = Parse(line); if (h != null) hits.Add(h); }
                    lock (Ask) { _answered = id; _hits = hits; Monitor.PulseAll(Ask); }
                }
            }
            catch (Exception x) { Log.Write("file finder: " + x.GetType().Name); }
            lock (Gate) { if (_process != p) return; _process = null; _ready = false; }
            Log.Write("file finder ended, using the Windows index");
        }
        static readonly double[] Kinds = { 450, 500, 710, 780, 880, 1000 };
        internal static FileHit Parse(string line)
        {
            var f = line.Split(new[] { '\t' }, 5); if (f.Length < 5) return null; var name = f[4].Substring(f[4].LastIndexOf('\\') + 1);
            return new FileHit { Path = f[4], Name = name, Text = new MatchText(name), Folder = f[0] == "d", Low = f[1] == "1", Score = Kinds[Math.Min(5, int.Parse(f[2]))], Modified = new DateTime(1970, 1, 1).AddSeconds(uint.Parse(f[3])).ToLocalTime(), Where = FileIndex.Where(f[4]) };
        }
        /// Blocking. Best first; null when the finder cannot answer.
        public static List<FileHit> Find(string text, string folder, int limit)
        {
            if (!_ready) return null;
            lock (Ask)
            {
                var id = ++_id; var line = Encoding.UTF8.GetBytes(id + "\t" + limit + "\t" + (folder ?? "") + "\t" + new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray()) + "\n");
                try { _in.Write(line, 0, line.Length); _in.Flush(); } catch (Exception) { return null; }
                var t = Stopwatch.StartNew(); while (_answered != id) { var left = 2000 - (int)t.ElapsedMilliseconds; if (left <= 0 || !_ready) return null; Monitor.Wait(Ask, Math.Min(left, 250)); }
                return _hits;
            }
        }
    }
}
