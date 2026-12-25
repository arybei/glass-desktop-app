using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace GlassDesktop
{
    /// A name prepared for matching: lower case, no accents, punctuation as single spaces, word starts remembered.
    sealed class MatchText
    {
        public readonly string Norm, Tight, Initials; public readonly int[] Starts;
        public MatchText(string name)
        {
            var b = new StringBuilder(); var starts = new List<int>(); var prev = ' ';
            foreach (var c in (name ?? "").Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(c))
                {
                    if (b.Length == 0 || b[b.Length - 1] == ' ' || (char.IsLower(prev) && char.IsUpper(c))) starts.Add(b.Length);
                    b.Append(char.ToLowerInvariant(c));
                }
                else if (b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' ');
                prev = c;
            }
            Norm = b.ToString().TrimEnd(); Tight = Norm.Replace(" ", ""); Starts = starts.ToArray();
            Initials = new string(Starts.Select(i => Norm[i]).ToArray());
        }
    }

    static class Matcher
    {
        /// At or above this a match is on the start of a word or better; below it is a loose match.
        public const double Strong = 700;

        /// 0 = no match. Tiers: exact 1000, prefix 900, no-spaces prefix 850, word start 800, initials 750, words in any order 700, substring 500, typo 200-250.
        public static double Score(MatchText q, MatchText n)
        {
            var s = q.Norm; if (s.Length == 0 || n.Norm.Length == 0) return 0;
            var shorter = Math.Min(n.Norm.Length, 40) * .2;
            if (n.Norm == s) return 1000;
            if (n.Norm.StartsWith(s, StringComparison.Ordinal)) return 900 - shorter;
            if (n.Tight.StartsWith(q.Tight, StringComparison.Ordinal)) return 850 - shorter;
            if (AtWordStart(n, s)) return 800 - shorter;
            if (s.Length > 1 && n.Initials.StartsWith(s, StringComparison.Ordinal)) return 750 - shorter;
            if (s.IndexOf(' ') > 0 && s.Split(' ').All(t => AtWordStart(n, t))) return 710 - shorter;
            if (n.Norm.Contains(s) || (s.IndexOf(' ') > 0 && s.Split(' ').All(n.Norm.Contains))) return 500 - shorter;
            if (s.Length < 4) return 0;
            int allowed = s.Length >= 8 ? 2 : 1, best = allowed + 1;
            foreach (var i in n.Starts)
                for (var len = s.Length - 1; len <= s.Length + 1; len++)
                {
                    if (i + len > n.Norm.Length) break;
                    var c = n.Norm.Substring(i, len);
                    if (c[0] != s[0] && !(c[0] == s[1] && c[1] == s[0])) continue;
                    best = Math.Min(best, Distance(s, c));
                }
            return best <= allowed ? 300 - 50 * best - shorter : 0;
        }
        static bool AtWordStart(MatchText n, string s)
        {
            foreach (var i in n.Starts) if (string.CompareOrdinal(n.Norm, i, s, 0, s.Length) == 0) return true;
            return false;
        }
        /// Edits between two words; swapping two neighbouring letters counts as one.
        internal static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (var j = 0; j <= b.Length; j++) d[0, j] = j;
            for (var i = 1; i <= a.Length; i++)
                for (var j = 1; j <= b.Length; j++)
                {
                    var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            return d[a.Length, b.Length];
        }
    }

    /// How often each app was opened from search: app id and a count that halves every 30 days, nothing else.
    /// The file's own modified time says how old the counts are. UI thread, except the write.
    sealed class SearchUsage
    {
        const double HalfLifeDays = 30;
        readonly string _file; readonly object _io = new object();
        Dictionary<string, double> _counts = new Dictionary<string, double>(); DateTime _asOf = DateTime.UtcNow;

        public SearchUsage(string file)
        {
            _file = file;
            try
            {
                if (!File.Exists(file)) return;
                _counts = new JavaScriptSerializer().Deserialize<Dictionary<string, double>>(File.ReadAllText(file)) ?? _counts;
                _asOf = File.GetLastWriteTimeUtc(file);
            }
            catch (Exception x) { Log.Write("search usage unreadable, starting again: " + x.GetType().Name); }
        }
        static double Fade(DateTime from, DateTime to) => Math.Pow(.5, Math.Max(0, (to - from).TotalDays) / HalfLifeDays);
        public double Count(string id) => Count(id, DateTime.UtcNow);
        internal double Count(string id, DateTime now) => id != null && _counts.TryGetValue(id, out var c) ? c * Fade(_asOf, now) : 0;
        /// 0..150: enough to lift a favourite past a slightly better name match, never a loose match past a strong one.
        public double Bonus(string id) => 150 * (1 - Math.Exp(-Count(id) / 5));

        public Task Record(string id)
        {
            if (string.IsNullOrEmpty(id)) return Task.FromResult(0);
            var now = DateTime.UtcNow; var fade = Fade(_asOf, now);
            _counts = _counts.Select(p => new KeyValuePair<string, double>(p.Key, p.Value * fade)).Where(p => p.Value > .05)
                .OrderByDescending(p => p.Value).Take(300).ToDictionary(p => p.Key, p => p.Value);
            _counts.TryGetValue(id, out var c); _counts[id] = c + 1; _asOf = now;
            var json = new JavaScriptSerializer().Serialize(_counts.ToDictionary(p => p.Key, p => Math.Round(p.Value, 3)));
            return Task.Run(() =>
            {
                lock (_io)
                    try { var t = _file + ".tmp"; File.WriteAllText(t, json); if (File.Exists(_file)) File.Replace(t, _file, null); else File.Move(t, _file); File.SetLastWriteTimeUtc(_file, now); }
                    catch (Exception x) { Log.Write("search usage not saved: " + x.GetType().Name); }
            });
        }
    }
}
