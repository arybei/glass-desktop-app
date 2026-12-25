using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace GlassDesktop
{
    internal sealed class Release { public Version Version; public string Url, Sha; public long Size; }

    /// Asks GitHub for a newer version, and on the user's word fetches the installer, checks it and lets it replace this copy. UI thread, the work on the pool.
    internal static class Updates
    {
        internal const string Repo = "arybei/glass-desktop-app", Asset = "GlassDesktop-Setup.exe"; const long Most = 60000000;
        public static readonly Version Mine = Short(Assembly.GetExecutingAssembly().GetName().Version);
        public static Release Ready { get; private set; }
        /// For the settings: what is going on.
        public static string State { get; private set; } = ""; public static bool Busy { get; private set; }
        public static event Action Changed; public static event Action<Release> Found;
        static DispatcherTimer _timer; static Version _told;
        static Version Short(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        internal static string Text(Version v) => v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);

        public static void Start() { if (_timer != null) return; _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) }; _timer.Tick += (s, e) => { _timer.Interval = TimeSpan.FromHours(24); if (Settings.Current.LookForUpdates && !GameMode.Active) Check(false); }; _timer.Start(); }
        public static void Stop() { _timer?.Stop(); _timer = null; }
        static void Say(string s, bool busy) { State = s; Busy = busy; Changed?.Invoke(); }

        public static async void Check(bool asked)
        {
            if (Busy) return; Say("Looking", true); Release r = null; var ok = true; try { r = await Task.Run(() => Find()); } catch (Exception x) { ok = false; Log.Write("updates: " + x.GetType().Name); }
            Ready = r != null && r.Version > Mine ? r : null; Say(!ok ? "GitHub could not be reached" : Ready != null ? "Version " + Text(Ready.Version) + " is ready" : "Up to date", false);
            if (Ready != null && !asked && _told != Ready.Version) { _told = Ready.Version; Found?.Invoke(Ready); }
        }
        public static async void Install()
        {
            var r = Ready; if (Busy || r == null) return; Say("Downloading", true);
            try { var f = await Task.Run(() => Fetch(r)); using (Process.Start(new ProcessStartInfo(f, Arguments(AppDomain.CurrentDomain.BaseDirectory)) { UseShellExecute = false })) { } Say("Installing", true); }      // it asks us to quit
            catch (Exception x) { Log.Write("update: " + x.GetType().Name); Say(x is InvalidDataException ? "The download was damaged, nothing was changed" : "The download did not work, nothing was changed", false); }
        }
        internal static string Arguments(string dir) => "/update \"/dir=" + dir.TrimEnd('\\') + "\"";

        // ---- pool thread
        static HttpWebRequest Ask(string url) { var q = (HttpWebRequest)WebRequest.Create(url); q.UserAgent = "GlassDesktop"; q.Timeout = q.ReadWriteTimeout = 15000; return q; }
        internal static Release Find()
        {
            try { using (var a = Ask("https://api.github.com/repos/" + Repo + "/releases/latest").GetResponse()) using (var s = new StreamReader(a.GetResponseStream())) return Parse(s.ReadToEnd()); }
            catch (WebException x) when ((x.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound) { return null; }      // nothing released yet
        }
        /// Null unless it is a full release with our installer and its checksum.
        internal static Release Parse(string json)
        {
            var o = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>; object At(Dictionary<string, object> d, string k) { object v = null; d?.TryGetValue(k, out v); return v; }
            Version v; if (o == null || !Version.TryParse((At(o, "tag_name") as string ?? "").TrimStart('v'), out v)) return null;
            var f = (At(o, "assets") as object[] ?? new object[0]).OfType<Dictionary<string, object>>().FirstOrDefault(x => At(x, "name") as string == Asset); string url = At(f, "browser_download_url") as string, sha = At(f, "digest") as string;
            if (url == null || !url.StartsWith("https://github.com/" + Repo + "/", StringComparison.OrdinalIgnoreCase) || sha == null || !sha.StartsWith("sha256:") || sha.Length != 71) return null;
            return new Release { Version = Short(v), Url = url, Sha = sha.Substring(7), Size = Convert.ToInt64(At(f, "size")) };
        }
        internal static string Fetch(Release r)
        {
            var dir = Path.Combine(Path.GetTempPath(), "GlassDesktop-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); var to = Path.Combine(dir, Asset); long n = 0;
            using (var a = Ask(r.Url).GetResponse()) using (var s = a.GetResponseStream()) using (var f = File.Create(to)) { var b = new byte[81920]; int k; while ((k = s.Read(b, 0, b.Length)) > 0) { n += k; if (n > Most) throw new InvalidDataException(); f.Write(b, 0, k); } }
            string got; using (var h = SHA256.Create()) using (var f = File.OpenRead(to)) got = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "");
            if (!string.Equals(got, r.Sha, StringComparison.OrdinalIgnoreCase)) { try { Directory.Delete(dir, true); } catch (IOException) { } throw new InvalidDataException(); } return to;
        }
    }
}
