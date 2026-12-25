using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GlassDesktop
{
    /// Columns of a screen, saved as their widths: "25,75". Any unit, only the proportions count.
    internal static class ZoneMath
    {
        public const int Most = 5; const double Least = .1;
        /// Shares that add up to 1. Whatever cannot be read becomes two halves.
        public static double[] Parse(string s)
        {
            var w = new List<double>(); foreach (var p in (s ?? "").Split(',')) { double v; if (double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0 && v < 1e6) w.Add(v); else { w.Clear(); break; } }
            if (w.Count < 1 || w.Count > Most) return new[] { .5, .5 }; var sum = w.Sum(); return w.Select(v => v / sum).ToArray();
        }
        public static string Text(double[] w) => string.Join(",", w.Select(v => (v * 100).ToString("0.##", CultureInfo.InvariantCulture)));
        public static string Of(int monitor) { var l = Settings.Current.ZoneLayouts; return l != null && monitor < l.Count && l[monitor] != null ? l[monitor] : "50,50"; }
        public static void Save(int monitor, double[] w) { var l = Enumerable.Range(0, Math.Max(monitor + 1, Settings.Current.ZoneLayouts?.Count ?? 0)).Select(Of).ToList(); l[monitor] = Text(w); Settings.Current.ZoneLayouts = l; }

        /// Columns without gaps or overlaps, in pixels.
        public static Native.RECT[] Split(Native.RECT a, double[] w)
        {
            var r = new Native.RECT[w.Length]; double at = 0; var left = a.Left;
            for (var i = 0; i < w.Length; i++) { at += w[i]; var right = i == w.Length - 1 ? a.Right : a.Left + (int)Math.Round(a.Width * at); r[i] = new Native.RECT { Left = left, Top = a.Top, Right = right, Bottom = a.Bottom }; left = right; }
            return r;
        }
        /// The columns under the pointer: two when it is close to the line between them.
        public static void Under(Native.RECT[] z, int x, int near, out int first, out int last)
        {
            first = 0; while (first < z.Length - 1 && x >= z[first].Right) first++; last = first;
            if (first > 0 && x - z[first].Left < Math.Min(near, z[first].Width / 3)) first--; else if (last < z.Length - 1 && z[last].Right - x <= Math.Min(near, z[last].Width / 3)) last++;
        }
        public static Native.RECT Join(Native.RECT a, Native.RECT b) => new Native.RECT { Left = a.Left, Top = a.Top, Right = b.Right, Bottom = b.Bottom };
        /// The columns a window fills already. The height may be off by a bar that came or went. False when it stands elsewhere.
        public static bool Fills(Native.RECT[] z, Native.RECT w, out int first, out int last)
        {
            const int Side = 12, High = 64; last = 0;
            for (first = 0; first < z.Length; first++) for (last = first; last < z.Length; last++)
            {
                if (first == 0 && last == z.Length - 1 && z.Length > 1) continue;       // the whole screen is not a zone anyone chose
                if (Math.Abs(w.Left - z[first].Left) <= Side && Math.Abs(w.Right - z[last].Right) <= Side && Math.Abs(w.Top - z[first].Top) <= High && Math.Abs(w.Bottom - z[first].Bottom) <= High) return true;
            }
            first = last = 0; return false;
        }

        /// Moves the line right of column i, keeping both sides usable.
        public static double[] MoveLine(double[] w, int i, double to)
        {
            var r = (double[])w.Clone(); var start = w.Take(i).Sum(); var pair = w[i] + w[i + 1]; if (pair < 2 * Least) return r;
            r[i] = Math.Round(Math.Max(Least, Math.Min(pair - Least, to - start)), 3); r[i + 1] = pair - r[i]; return r;
        }
        public static double[] Add(double[] w) { if (w.Length >= Most) return w; var n = w.Length + 1; return w.Select(v => v * w.Length / n).Concat(new[] { 1.0 / n }).ToArray(); }
        public static double[] Remove(double[] w) { if (w.Length < 2) return w; var r = w.Take(w.Length - 1).ToArray(); r[r.Length - 1] += w[w.Length - 1]; return r; }
    }
}
