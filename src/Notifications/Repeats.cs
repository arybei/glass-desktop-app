using System;
using System.Collections.Generic;
using System.Linq;

namespace GlassDesktop
{
    /// Finds a message that comes a second time: from two programs of the same kind, or from the PC and the phone. Each message shown swallows one copy per app, so somebody who writes "ok" twice is still seen twice. Kept in memory for seconds, never logged.
    internal static class Repeats
    {
        /// The same app may really bring the same text again soon, so its time is short; a phone can be late.
        internal static readonly TimeSpan SameApp = TimeSpan.FromSeconds(3), OtherApp = TimeSpan.FromSeconds(30);
        sealed class Seen { public Notice N; public readonly HashSet<string> Copies = new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
        static readonly List<Seen> _seen = new List<Seen>();
        public static void Forget() => _seen.Clear();
        static string App(Notice n) => string.IsNullOrEmpty(n.AppId) ? n.App ?? "" : n.AppId;
        static string Plain(string s) => string.Join(" ", (s ?? "").ToLowerInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        static string Last(string s) => Plain((s ?? "").Split('\n').LastOrDefault(x => x.Trim().Length > 0));

        /// UI thread. False remembers the message as shown.
        public static bool Is(Notice n)
        {
            _seen.RemoveAll(s => (n.When - s.N.When).Duration() > OtherApp); var app = App(n);
            foreach (var s in _seen)
            {
                var same = string.Equals(App(s.N), app, StringComparison.OrdinalIgnoreCase); if ((n.When - s.N.When).Duration() > (same ? SameApp : OtherApp) || s.Copies.Contains(app) || !Alike(s.N, n)) continue;
                s.Copies.Add(app); return true;
            }
            _seen.Add(new Seen { N = n }); return false;
        }

        /// The same words from the same person. A phone may add a line with the app's name, name the person without the channel, or cut a long text.
        internal static bool Alike(Notice a, Notice b)
        {
            string ta = Plain(a.Title), tb = Plain(b.Title), ba = Plain(a.Body), bb = Plain(b.Body); if (ba.Length == 0 || bb.Length == 0) return ba == bb && ta == tb;
            if (!Has(ta + " " + ba, tb) && !Has(tb + " " + bb, ta)) return false;
            return ba == bb || Last(a.Body) == Last(b.Body) || Cut(ba, bb) || Cut(bb, ba);
        }
        /// Whole words only: "Al" is not in "Alex".
        static bool Has(string text, string name) => name.Length > 0 && System.Text.RegularExpressions.Regex.IsMatch(text, @"(?<!\w)" + System.Text.RegularExpressions.Regex.Escape(name) + @"(?!\w)");
        static bool Cut(string whole, string part) { var p = part.TrimEnd('.', '\u2026', ' '); return p.Length >= 20 && p.Length < part.Length && whole.StartsWith(p, StringComparison.Ordinal); }
    }
}
