using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GlassDesktop
{
    /// One window of a workspace. The place is a share of its screen's work area, so it survives a change of resolution.
    public sealed class WorkspaceWindow
    {
        public string App { get; set; }
        public string Name { get; set; }
        /// A web address the browser opens when the window has to be started.
        public string Page { get; set; } = "";
        public string Device { get; set; }
        public int Screen { get; set; }
        public double L { get; set; }
        public double T { get; set; }
        public double R { get; set; }
        public double B { get; set; }
        public bool Zoomed { get; set; }
        /// Numbers made from the words of the title, to tell two windows of one program apart. The title itself is never kept.
        public List<int> Marks { get; set; }
    }
    public sealed class Workspace { public string Name { get; set; } public List<WorkspaceWindow> Windows { get; set; } = new List<WorkspaceWindow>(); }

    /// The parts of workspaces that need no real window.
    internal static class WorkspaceMath
    {
        public static List<int> Marks(string title)
        {
            var w = new string((title ?? "").ToLowerInvariant().Select(c => char.IsLetter(c) ? c : ' ').ToArray()).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return w.Where(x => x.Length > 1).Distinct().Take(16).Select(Hash).ToList();
        }
        static int Hash(string s) { unchecked { var h = (int)2166136261; foreach (var c in s) h = (h ^ c) * 16777619; return h; } }
        public static double Alike(List<int> a, List<int> b) { if (a == null || b == null || a.Count == 0 || b.Count == 0) return 0; var both = a.Intersect(b).Count(); return both / (double)(a.Count + b.Count - both); }

        public static void Place(WorkspaceWindow w, Native.RECT f, Native.RECT work)
        {
            double x = Math.Max(1, work.Width), y = Math.Max(1, work.Height); w.L = Math.Round((f.Left - work.Left) / x, 4); w.R = Math.Round((f.Right - work.Left) / x, 4); w.T = Math.Round((f.Top - work.Top) / y, 4); w.B = Math.Round((f.Bottom - work.Top) / y, 4);
        }
        public static Native.RECT Rect(WorkspaceWindow w, Native.RECT work) => new Native.RECT { Left = work.Left + (int)Math.Round(w.L * work.Width), Top = work.Top + (int)Math.Round(w.T * work.Height), Right = work.Left + (int)Math.Round(w.R * work.Width), Bottom = work.Top + (int)Math.Round(w.B * work.Height) };

        /// Which open window (index, or -1) belongs to which entry. The most alike titles find each other first; the rest goes by order.
        public static int[] Match(IList<WorkspaceWindow> want, IList<KeyValuePair<string, List<int>>> open)
        {
            var r = Enumerable.Repeat(-1, want.Count).ToArray(); var used = new bool[open.Count];
            var pairs = from i in Enumerable.Range(0, want.Count) from k in Enumerable.Range(0, open.Count) where string.Equals(want[i].App, open[k].Key, StringComparison.OrdinalIgnoreCase) select new { i, k, s = Alike(want[i].Marks, open[k].Value) };
            foreach (var p in pairs.OrderByDescending(p => p.s).ThenBy(p => p.i).ThenBy(p => p.k)) if (r[p.i] < 0 && !used[p.k]) { r[p.i] = p.k; used[p.k] = true; }
            // Of several windows of a program, one with a page of its own and nothing in common is better opened than taken from another page.
            for (var i = 0; i < r.Length; i++) if (r[i] >= 0 && !string.IsNullOrEmpty(want[i].Page) && Alike(want[i].Marks, open[r[i]].Value) < .15) r[i] = -1;
            return r;
        }

        static readonly string[] Browsers = { "msedge", "chrome", "brave", "vivaldi", "opera", "firefox" };
        public static bool IsBrowser(string exe) { try { return !string.IsNullOrEmpty(exe) && Browsers.Contains(Path.GetFileNameWithoutExtension(exe).ToLowerInvariant()); } catch (ArgumentException) { return false; } }
        /// The address as it may be handed to a browser, or null. Only web pages, never something that starts a program.
        public static string Web(string text)
        {
            text = (text ?? "").Trim(); if (text.Length == 0) return null; if (text.IndexOf("://", StringComparison.Ordinal) < 0) text = "https://" + text; Uri u;
            return Uri.TryCreate(text, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http") && u.Host.Length > 0 && (u.Host.Contains(".") || u.Host == "localhost") ? u.AbsoluteUri : null;
        }
        public static string FreeName(IEnumerable<string> taken) { var t = new HashSet<string>(taken, StringComparer.CurrentCultureIgnoreCase); for (var n = 1; ; n++) if (!t.Contains("Workspace " + n)) return "Workspace " + n; }
    }
}
