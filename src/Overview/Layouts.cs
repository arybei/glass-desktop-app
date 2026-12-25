using System;
using System.Collections.Generic;
using System.Linq;

namespace GlassDesktop
{
    /// The geometry of the overview and the previews, free of any window so it can be tested. Physical pixels.
    internal static class Layouts
    {
        internal struct Cell { public Native.RECT Thumb, Box; }        // Box = picture and the title under it
        static Native.RECT R(double l, double t, double w, double h) { int x = (int)Math.Round(l), y = (int)Math.Round(t); return new Native.RECT { Left = x, Top = y, Right = x + Math.Max(1, (int)Math.Floor(w)), Bottom = y + Math.Max(1, (int)Math.Floor(h)) }; }

        /// Spreads windows over `area` in rows, top to bottom and left to right as they are on the screen, all at one scale (small ones a
        /// little larger, so they stay recognisable). Tries every number of rows and keeps the one with the largest pictures.
        internal static Cell[] Spread(IList<Native.RECT> win, Native.RECT area, double gap, double label, double minCell)
        {
            int n = win.Count; var res = new Cell[n]; if (n == 0) return res;
            double[] w = new double[n], h = new double[n], boost = new double[n]; const double cap = .95;
            for (var i = 0; i < n; i++) { w[i] = Math.Max(1, win[i].Width); h[i] = Math.Max(1, win[i].Height); boost[i] = 1.5 - .5 * Math.Min(1, h[i] / Math.Max(1, area.Height)); }
            var order = Enumerable.Range(0, n).OrderBy(i => win[i].Top + win[i].Bottom).ThenBy(i => win[i].Left + win[i].Right).ThenBy(i => i).ToArray();
            var total = w.Sum(); List<int[]> best = null; double bestS = 0, bestMin = 0;
            for (var rows = 1; rows <= n; rows++)
            {
                var split = new List<int>[rows]; double run = 0;
                foreach (var i in order) { var r = Math.Min(rows - 1, (int)((run + w[i] / 2) / total * rows)); (split[r] ?? (split[r] = new List<int>())).Add(i); run += w[i]; }
                var list = split.Where(r => r != null).Select(r => r.OrderBy(i => win[i].Left + win[i].Right).ThenBy(i => i).ToArray()).ToList();
                double most = list.Max(r => r.Length), min = Math.Min(minCell, (area.Width - gap * (most - 1)) / most), room = area.Height - list.Count * label - (list.Count - 1) * gap;
                if (min < 1 || room < list.Count) continue;
                bool Fits(double s)
                {
                    double high = 0; foreach (var r in list) { double wide = gap * (r.Length - 1), tall = 0; foreach (var i in r) { var z = Math.Min(cap, s * boost[i]); wide += Math.Max(min, w[i] * z); tall = Math.Max(tall, h[i] * z); } if (wide > area.Width) return false; high += tall; }
                    return high <= room;
                }
                double lo = 0, hi = cap; if (Fits(hi)) lo = hi; else for (var k = 0; k < 24; k++) { var mid = (lo + hi) / 2; if (Fits(mid)) lo = mid; else hi = mid; }
                if (lo > bestS * 1.001) { bestS = lo; best = list; bestMin = min; }
            }
            if (best == null) { best = new List<int[]> { order }; bestS = 0; bestMin = Math.Max(1, area.Width / n - gap); }
            double Pw(int i) => w[i] * Math.Min(cap, bestS * boost[i]); double Ph(int i) => h[i] * Math.Min(cap, bestS * boost[i]);
            var y = area.Top + (area.Height - best.Sum(r => r.Max(Ph) + label) - gap * (best.Count - 1)) / 2.0;
            foreach (var r in best)
            {
                double tall = r.Max(Ph), x = area.Left + (area.Width - r.Sum(i => Math.Max(bestMin, Pw(i))) - gap * (r.Length - 1)) / 2;
                foreach (var i in r)
                {
                    double cw = Math.Max(bestMin, Pw(i)), top = y + (tall - Ph(i)) / 2;
                    res[i] = new Cell { Thumb = R(x + (cw - Pw(i)) / 2, top, Pw(i), Ph(i)), Box = R(x, top, cw, Ph(i) + label) }; x += cw + gap;
                }
                y += tall + label + gap;
            }
            return res;
        }

        internal static bool Overlap(Native.RECT a, Native.RECT b) => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

        /// The next cell in a direction (dx, dy one of -1, 0, 1): the nearest one that lies that way, sideways distance counting double. Stays when there is none.
        internal static int Next(IList<Native.RECT> cells, int from, int dx, int dy)
        {
            if (cells.Count == 0) return -1; if (from < 0 || from >= cells.Count) return 0;
            double X(int i) => (cells[i].Left + cells[i].Right) / 2.0; double Y(int i) => (cells[i].Top + cells[i].Bottom) / 2.0;
            int best = from; var least = double.MaxValue;
            for (var i = 0; i < cells.Count; i++)
            {
                if (i == from) continue; double ax = X(i) - X(from), ay = Y(i) - Y(from), along = ax * dx + ay * dy, aside = Math.Abs(ax * dy) + Math.Abs(ay * dx);
                if (along < 2 || aside > along * 3) continue; var d = along + 2 * aside; if (d < least) { least = d; best = i; }
            }
            return best;
        }

        /// The popup of previews: cards of one height in rows, smaller when there are many. Positions are relative to the popup's corner.
        /// Fewer cells than windows come back only when even the smallest cards do not fit.
        internal static Cell[] Previews(IList<Native.RECT> win, double maxW, double maxH, double s, out int width, out int height)
        {
            for (var f = 1.0; ; f -= .1)
            {
                double pad = 10 * s, gap = 6 * s, inner = 8 * s, title = 28 * s, tw = 232 * f * s, th = 138 * f * s, min = Math.Max(76, 132 * f) * s, card = Math.Round(inner + th + title);
                var last = f < .35; var res = new List<Cell>(); double x = pad, y = pad, right = 0; var rows = new List<int> { 0 };
                foreach (var r in win)
                {
                    double w = Math.Max(1, r.Width), h = Math.Max(1, r.Height), k = Math.Min(1, Math.Min(tw / w, th / h)), pw = Math.Max(8, w * k), ph = Math.Max(8, h * k), cw = Math.Round(Math.Max(min, pw + 2 * inner));
                    if (x > pad && x + cw + pad > maxW) { x = pad; y += card + gap; rows.Add(res.Count); }
                    if (last && y + card + pad > maxH && res.Count > 0) { if (rows[rows.Count - 1] == res.Count) { rows.RemoveAt(rows.Count - 1); y -= card + gap; } break; }
                    res.Add(new Cell { Box = R(x, y, cw, card), Thumb = R(x + (cw - pw) / 2, y + inner + (th - ph) / 2, pw, ph) }); x += cw + gap; right = Math.Max(right, x - gap);
                }
                if (!last && y + card + pad > maxH) continue;
                width = (int)Math.Ceiling(right + pad); height = (int)Math.Ceiling(y + card + pad);
                // Centre shorter rows.
                for (var j = 0; j < rows.Count; j++)
                {
                    int a = rows[j], b = j + 1 < rows.Count ? rows[j + 1] : res.Count; if (b <= a) continue; var shift = (int)((right - res[b - 1].Box.Right) / 2);
                    for (var i = a; i < b; i++) { var c = res[i]; c.Box.Left += shift; c.Box.Right += shift; c.Thumb.Left += shift; c.Thumb.Right += shift; res[i] = c; }
                }
                return res.ToArray();
            }
        }
    }
}
