using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace GlassDesktop
{
    /// At is in seconds, or -1 for lyrics without times.
    internal sealed class LyricLine { public double At = -1; public string Text = ""; }
    internal sealed class Lyrics { public List<LyricLine> Lines = new List<LyricLine>(); public bool Timed, Instrumental, /* follows Spotify, so At only counts the lines */ Live; }

    /// Lyrics from LRCLIB.net, a free and open collection. Only the title, artist and length of the song are sent, while the
    /// panel is open or the bar shows the line being sung. Kept in memory only; nothing of it is logged.
    internal static class LyricsService
    {
        internal static Func<string, string> Get = WeatherService.Get; const string Site = "https://lrclib.net/api/";
        static readonly Dictionary<string, Lyrics> Known = new Dictionary<string, Lyrics>(); static readonly List<string> Age = new List<string>();
        public static string Key(SongState s) => s.Artist + "\n" + s.Title;

        /// Null when nobody has them. Throws when the site can't be reached.
        public static Task<Lyrics> Find(string title, string artist, double seconds) => Task.Run(() =>
        {
            var key = artist + "\n" + title; Lyrics l; lock (Known) if (Known.TryGetValue(key, out l)) return l;
            l = Load(Clean(title), First(artist), seconds); lock (Known) { if (!Known.ContainsKey(key)) Age.Add(key); Known[key] = l; while (Age.Count > 30) { Known.Remove(Age[0]); Age.RemoveAt(0); } } return l;
        });
        static Lyrics Load(string title, string artist, double seconds)
        {
            var q = "track_name=" + Uri.EscapeDataString(title) + "&artist_name=" + Uri.EscapeDataString(artist); if (title.Length == 0 || artist.Length == 0) return null;
            if (seconds > 0)
                try { var one = Read(Json(Get(Site + "get?" + q + "&duration=" + (int)Math.Round(seconds)))); if (one != null && (one.Timed || one.Instrumental)) return one; }
                catch (WebException x) when ((x.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound) { }
            var found = Best(Json(Get(Site + "search?" + q)) as object[], seconds); if (found != null) return found;
            // Some are filed with title and artist the wrong way round, or with more artists than the player names.
            var loose = Json(Get(Site + "search?q=" + Uri.EscapeDataString(title + " " + artist))) as object[] ?? new object[0]; return Best(loose.Where(o => Fits(At(o, "trackName") as string, At(o, "artistName") as string, title, artist)).ToArray(), seconds);
        }
        static string Bare(string s) => new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        /// The same song: the title exactly, the artist at least among those named. In either order.
        internal static bool Fits(string t, string a, string title, string artist)
        {
            string x = Bare(Clean(t)), y = Bare(a), p = Bare(title), q = Bare(artist); if (p.Length == 0 || q.Length == 0) return false; return x == p && y.Contains(q) || y == p && Bare(t).Contains(q);
        }
        /// Another recording has other times, so the length has to fit for timed lyrics; without times any version will do.
        internal static Lyrics Best(object[] all, double seconds)
        {
            var l = (all ?? new object[0]).Select(o => new { Off = Math.Abs(Num(At(o, "duration")) - seconds), L = Read(o) }).Where(x => x.L != null).ToList();
            var timed = l.Where(x => x.L.Timed && (seconds <= 0 || x.Off <= 3)).OrderBy(x => x.Off).FirstOrDefault(); if (timed != null) return timed.L;
            var any = l.OrderBy(x => x.Off).FirstOrDefault(); if (any == null) return null; return any.L.Timed ? new Lyrics { Lines = any.L.Lines.Select(x => new LyricLine { Text = x.Text }).ToList() } : any.L;
        }
        static object Json(string s) => new JavaScriptSerializer { MaxJsonLength = 20000000 }.DeserializeObject(s);
        static object At(object o, string k) { object v; return o is Dictionary<string, object> d && d.TryGetValue(k, out v) ? v : null; }
        static double Num(object o) => o == null || o is string ? 0 : Convert.ToDouble(o, CultureInfo.InvariantCulture);
        internal static Lyrics Read(object o)
        {
            if (At(o, "instrumental") is bool i && i) return new Lyrics { Instrumental = true };
            var timed = Parse(At(o, "syncedLyrics") as string); if (timed.Count > 0) return new Lyrics { Lines = timed, Timed = true };
            var plain = At(o, "plainLyrics") as string; return string.IsNullOrWhiteSpace(plain) ? null : new Lyrics { Lines = plain.Replace("\r", "").Trim().Split('\n').Select(x => new LyricLine { Text = x.Trim() }).ToList() };
        }
        static readonly Regex Stamp = new Regex(@"^\s*\[(\d+):(\d+(?:[.:]\d+)?)\]");
        /// "[01:02.34] words"; a line that is sung several times has several times in front.
        internal static List<LyricLine> Parse(string text)
        {
            var r = new List<LyricLine>(); foreach (var raw in (text ?? "").Split('\n'))
            {
                var line = raw; var at = new List<double>(); Match m;
                while ((m = Stamp.Match(line)).Success) { at.Add(int.Parse(m.Groups[1].Value) * 60 + double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture)); line = line.Substring(m.Length); }
                foreach (var a in at) r.Add(new LyricLine { At = a, Text = line.Trim() });
            }
            return r.OrderBy(x => x.At).ToList();
        }
        /// The line being sung, or -1 before the first.
        internal static int Now(List<LyricLine> l, double at) { int a = 0, b = l.Count; while (a < b) { var m = (a + b) / 2; if (l[m].At <= at) a = m + 1; else b = m; } return a - 1; }

        /// Players add what is not part of the title: "- 2011 Remaster", "(feat. Somebody)".
        internal static string Clean(string t)
        {
            t = Regex.Replace(t ?? "", @"\s*[\(\[](feat|ft|with|official|lyric|remaster|\d{4} remaster|audio|video|explicit)\b[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"\s+-\s+[^-]*\b(remaster(ed)?|version|edit|mono|stereo|mix)\b.*$", "", RegexOptions.IgnoreCase); return t.Trim();
        }
        internal static string First(string artist) { artist = Regex.Replace(artist ?? "", @"\s+-\s+Topic$", ""); var i = artist.IndexOf(", ", StringComparison.Ordinal); var j = artist.IndexOf(';'); if (j > 0 && (i < 0 || j < i)) i = j; return (i > 0 ? artist.Substring(0, i) : artist).Trim(); }
    }
}
