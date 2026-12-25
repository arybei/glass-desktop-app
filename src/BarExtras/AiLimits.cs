using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace GlassDesktop
{
    /// Used is 0 to 100. Resets is UTC.
    internal sealed class AiLimit { public string Label; public double Used; public DateTime Resets; public TimeSpan Length;
        public double Left(DateTime now) => now >= Resets ? 100 : Math.Max(0, 100 - Used);
        /// When it runs out if it goes on like this; null when it lasts, or when it is too early to say.
        public DateTime? Empty(DateTime now, DateTime read) { if (now >= Resets || Used < 5 || Used >= 100) return null; var gone = read - (Resets - Length); if (gone.TotalMinutes < 10 || gone.TotalSeconds < Length.TotalSeconds * .05) return null; var at = read + TimeSpan.FromSeconds(gone.TotalSeconds * (100 - Used) / Used); return at < Resets && at > now ? at : (DateTime?)null; }
    }
    internal sealed class AiPlan { public string Name; public DateTime Read; public List<AiLimit> Limits = new List<AiLimit>();
        public double Left(DateTime now) => Limits.Count == 0 ? 100 : Limits.Min(l => l.Left(now)); }

    /// How much of the Claude and Codex plans is left, from what Claude Code and Codex note down on this PC. Claude Code only renews its note when asked for /usage,
    /// so its own program is asked now and then. That uses none of the plan. Sign-ins are never touched and values never logged.
    internal static class AiLimits
    {
        internal static string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static List<AiPlan> All { get; private set; } = new List<AiPlan>(); public static event Action Changed;
        static Timer _timer; static int _users; static SynchronizationContext _ui; static readonly Dictionary<string, Tuple<DateTime, long, AiPlan>> Seen = new Dictionary<string, Tuple<DateTime, long, AiPlan>>();
        /// UI thread.
        public static void Start() { if (_users++ > 0) return; _ui = SynchronizationContext.Current; _timer = new Timer(_ => Look(), null, 0, 60000); }
        public static void Stop() { if (--_users > 0) return; _timer?.Dispose(); _timer = null; }
        static int _busy;
        static void Look()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try { if (Asks) Ask(DateTime.UtcNow); var all = Read(DateTime.UtcNow); _ui?.Post(_ => { All = all; Changed?.Invoke(); }, null); }
            catch (Exception e) { Log.Write("ai limits: " + e.GetType().Name); } finally { _busy = 0; }
        }
        // ---- asking Claude Code. Older versions do not know /usage here and could take it for a message, which costs something, so they are never asked.
        internal static bool Asks = true; internal static readonly Version Knows = new Version(2, 1, 358); static DateTime _next;
        internal static Version VersionOf(string exe) { try { var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe); return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart); } catch (IOException) { return new Version(0, 0, 0); } }
        /// The newest one there is: beside Claude's desktop app, or installed for the terminal.
        internal static string Program()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); var roots = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude-code") }; var data = Path.Combine(local, "Claude-Data"); if (Directory.Exists(data)) roots.AddRange(Directory.GetDirectories(data).Select(d => Path.Combine(d, "claude-code")));
            var all = new List<string> { Path.Combine(Home, ".local", "bin", "claude.exe") }; foreach (var v in roots.Where(Directory.Exists).SelectMany(Directory.GetDirectories)) { all.Add(Path.Combine(v, "claude.exe")); all.AddRange(Directory.GetDirectories(v).Select(d => Path.Combine(d, "claude.exe"))); }
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) if (d.Length > 0 && d.IndexOfAny(Path.GetInvalidPathChars()) < 0) all.Add(Path.Combine(d, "claude.exe"));
            return all.Where(File.Exists).Select(f => new { f, v = VersionOf(f) }).Where(x => x.v >= Knows).OrderByDescending(x => x.v).Select(x => x.f).FirstOrDefault();
        }
        static void Ask(DateTime now)
        {
            if (now < _next || GameMode.Active) return; _next = now.AddMinutes(5); var note = Path.Combine(Home, ".claude.json"); if (!File.Exists(note)) return;
            var old = Kept(note, Claude); if (old != null && now - old.Read < TimeSpan.FromMinutes(4)) return; var exe = Program(); if (exe == null) { _next = now.AddHours(1); return; }
            using (var p = new System.Diagnostics.Process { StartInfo = new System.Diagnostics.ProcessStartInfo(exe, "-p /usage --output-format json --no-session-persistence --strict-mcp-config") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = Path.GetTempPath() } })
            {
                p.OutputDataReceived += (s, e) => { }; p.ErrorDataReceived += (s, e) => { }; p.Start(); p.StandardInput.Close(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                if (!p.WaitForExit(40000)) { try { p.Kill(); } catch (InvalidOperationException) { } Log.Write("ai limits: Claude Code did not answer"); _next = now.AddMinutes(30); return; }
            }
            var fresh = Kept(note, Claude); if (fresh == null || fresh.Read < now.AddMinutes(-1)) { Log.Write("ai limits: Claude Code gave no new numbers, is it signed in?"); _next = now.AddMinutes(30); }
        }
        /// Plans whose every limit has started over since are left out: nothing is known about them any more.
        internal static List<AiPlan> Read(DateTime now) => new[] { Kept(Path.Combine(Home, ".claude.json"), Claude), Codex(now) }.Where(p => p != null && p.Limits.Any(l => l.Resets > now)).ToList();
        static AiPlan Kept(string file, Func<string, AiPlan> read)
        {
            var f = new FileInfo(file); if (!f.Exists || f.Length > 50000000) return null; Tuple<DateTime, long, AiPlan> old; if (Seen.TryGetValue(file, out old) && old.Item1 == f.LastWriteTimeUtc && old.Item2 == f.Length) return old.Item3;
            AiPlan p = null; try { p = read(file); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return old?.Item3; } catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is FormatException || e is InvalidCastException) { }
            Seen[file] = Tuple.Create(f.LastWriteTimeUtc, f.Length, p); return p;
        }
        static object At(object o, params string[] path) { foreach (var k in path) { var d = o as Dictionary<string, object>; if (d == null || !d.TryGetValue(k, out o)) return null; } return o; }
        static double Num(object o) => Convert.ToDouble(o, CultureInfo.InvariantCulture); static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static string Text(string file, int most = int.MaxValue) { using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { if (s.Length > most) s.Seek(-most, SeekOrigin.End); using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd(); } }
        internal static AiPlan Claude(string file)
        {
            var c = At(new JavaScriptSerializer { MaxJsonLength = 60000000, RecursionLimit = 200 }.DeserializeObject(Text(file)), "cachedUsageUtilization"); var at = At(c, "fetchedAtMs"); if (at == null) return null;
            var p = new AiPlan { Name = "Claude", Read = Epoch.AddMilliseconds(Num(at)) };
            foreach (var x in new[] { new[] { "five_hour", "5 hours", "5" }, new[] { "seven_day", "Week", "168" }, new[] { "seven_day_opus", "Week, Opus", "168" }, new[] { "seven_day_sonnet", "Week, Sonnet", "168" } })
            {
                var l = At(c, "utilization", x[0]); var used = At(l, "utilization"); var ends = At(l, "resets_at") as string; if (used == null || ends == null) continue;
                p.Limits.Add(new AiLimit { Label = x[1], Used = Num(used), Resets = DateTimeOffset.Parse(ends, CultureInfo.InvariantCulture).UtcDateTime, Length = TimeSpan.FromHours(int.Parse(x[2])) });
            }
            return p.Limits.Count > 0 ? p : null;
        }
        /// The newest session that says something.
        static AiPlan Codex(DateTime now)
        {
            var root = new DirectoryInfo(Path.Combine(Home, ".codex", "sessions")); if (!root.Exists) return null;
            foreach (var f in root.EnumerateFiles("*.jsonl", SearchOption.AllDirectories).Where(f => now - f.LastWriteTimeUtc < TimeSpan.FromDays(8)).OrderByDescending(f => f.LastWriteTimeUtc).Take(6)) { var p = Kept(f.FullName, Session); if (p != null) return p; }
            return null;
        }
        internal static AiPlan Session(string file)
        {
            var lines = Text(file, 4000000).Split('\n');
            for (var i = lines.Length - 1; i >= 0; i--)
            {
                if (!lines[i].Contains("\"rate_limits\"")) continue; object j; try { j = new JavaScriptSerializer { MaxJsonLength = 5000000 }.DeserializeObject(lines[i]); } catch (ArgumentException) { continue; }
                var r = At(j, "payload", "rate_limits"); var at = At(j, "timestamp") as string; if (r == null || at == null) continue; var p = new AiPlan { Name = "Codex", Read = DateTimeOffset.Parse(at, CultureInfo.InvariantCulture).UtcDateTime };
                foreach (var k in new[] { "primary", "secondary" })
                {
                    var l = At(r, k); var used = At(l, "used_percent"); var ends = At(l, "resets_at"); var len = At(l, "window_minutes"); if (used == null || ends == null || len == null) continue; var span = TimeSpan.FromMinutes(Num(len));
                    p.Limits.Add(new AiLimit { Label = span.TotalDays >= 6.5 && span.TotalDays < 8 ? "Week" : span.TotalHours >= 48 ? Math.Round(span.TotalDays) + " days" : Math.Round(span.TotalHours) + " hours", Used = Num(used), Resets = Epoch.AddSeconds(Num(ends)), Length = span });
                }
                if (p.Limits.Count > 0) return p;
            }
            return null;
        }
        internal static string For(TimeSpan t) => t.TotalDays >= 1 ? (int)t.TotalDays + " d " + t.Hours + " h" : t.TotalHours >= 1 ? (int)t.TotalHours + " h " + t.Minutes + " min" : Math.Max(1, (int)Math.Ceiling(t.TotalMinutes)) + " min";
    }

    /// A ring that empties. Drawn, so it stays sharp at any size.
    internal sealed class LimitRing : FrameworkElement
    {
        double _left = 100; public double Left_ { get => _left; set { if (_left == value) return; _left = value; InvalidateVisual(); } }
        internal static Brush Track => Theme.B(Theme.Current.IsDark ? Color.FromArgb(56, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0)); internal static readonly Brush Low = Theme.B(Color.FromRgb(226, 150, 52));
        public LimitRing(double size) { Width = Height = size; IsHitTestVisible = false; VerticalAlignment = VerticalAlignment.Center; }
        protected override void OnRender(DrawingContext dc)
        {
            const double w = 2.5; var c = new Point(Width / 2, Height / 2); var r = (Width - w) / 2; dc.DrawEllipse(null, new Pen(Track, w), c, r, r); var share = Math.Max(0, Math.Min(100, _left)) / 100; if (share <= 0) return; var pen = new Pen(_left <= 20 ? Low : Theme.Current.InkB, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (share > .995) { dc.DrawEllipse(null, pen, c, r, r); return; } var a = share * 2 * Math.PI; var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(new Point(c.X, c.Y - r), false, false); x.ArcTo(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, share > .5, SweepDirection.Clockwise, true, false); } g.Freeze(); dc.DrawGeometry(null, pen, g);
        }
    }

    /// One ring for each plan in the top bar, with a number once little is left. Gone while nothing is known.
    internal sealed class LimitsItem : BarItem
    {
        public event Action<double, double> Clicked; StackPanel _row; bool _running;
        public LimitsItem() { AiLimits.Changed += Update; IsVisibleChanged += (s, e) => Run(); Begin(); }
        protected override void Build() { _row = new StackPanel { Orientation = Orientation.Horizontal }; Child = Button = new BarButton(_row, 24, new Thickness(8, 0, 8, 0), false, () => Anchor((x, y) => Clicked?.Invoke(x, y))); }
        protected override void Configure() => Run();
        // It hides itself while it has nothing, so it cannot wait for being seen.
        void Run() { var on = Settings.Current.TopBarLimits && !Disposed; if (on == _running) return; _running = on; if (on) AiLimits.Start(); else AiLimits.Stop(); }
        protected override void Update()
        {
            var t = Theme.Current; var now = DateTime.UtcNow; var all = AiLimits.All; _row.Children.Clear();
            foreach (var p in all) { var left = p.Left(now); var name = Ui.Text(p.Name, t.SubB, 12); name.Margin = new Thickness(_row.Children.Count == 0 ? 0 : 12, 0, 5, 0); _row.Children.Add(name); _row.Children.Add(new LimitRing(13) { Left_ = left }); if (left <= 20) { var n = CoinItem.Digits(Ui.Text(Math.Round(left) + "%", t.InkB, 13)); n.Margin = new Thickness(5, 0, 0, 0); _row.Children.Add(n); } }
            Visibility = Settings.Current.TopBarLimits && all.Count > 0 ? Visibility.Visible : Visibility.Collapsed; AutomationProperties.SetName(Button, "AI limits: " + string.Join(", ", all.Select(p => p.Name + " " + Math.Round(p.Left(now)) + "% left")));
        }
        protected override void Release() { if (_running) { _running = false; AiLimits.Stop(); } AiLimits.Changed -= Update; }
    }

    internal sealed class LimitsPanel : BarPanel
    {
        StackPanel _all; bool _running; public LimitsPanel() : base("AI limits", 320, 560) { AiLimits.Changed += () => { if (IsOpen) Fill(); }; }
        protected override UIElement Build(Theme t) { _all = new StackPanel { Margin = new Thickness(20, 12, 20, 16) }; Fill(); return _all; }
        protected override void Opening() { if (!_running) { _running = true; AiLimits.Start(); } Fill(); }
        protected override void Closing_() { if (_running) { _running = false; AiLimits.Stop(); } }
        void Fill()
        {
            if (_all == null) return; var t = Theme.Current; var now = DateTime.UtcNow; _all.Children.Clear();
            FrameworkElement Pair(string l, string r, Brush lb, Brush rb, double size, bool bold = false) { var x = CoinItem.Digits(Ui.Text(r, rb, size)); x.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(x, Dock.Right); var y = Ui.Text(l, lb, bold ? 14 : size, bold ? FontWeights.SemiBold : FontWeights.Normal); y.VerticalAlignment = VerticalAlignment.Center; return new DockPanel { Children = { x, y } }; }
            foreach (var p in AiLimits.All)
            {
                var ago = now - p.Read; var head = Pair(p.Name, ago.TotalMinutes < 2 ? "Now" : AiLimits.For(ago) + " ago", t.InkB, t.SubB, 12, true); head.Height = 28; if (_all.Children.Count > 0) head.Margin = new Thickness(0, 12, 0, 0); _all.Children.Add(head);
                foreach (var l in p.Limits)
                {
                    var left = l.Left(now); var row = Pair(l.Label, Math.Round(left) + "% left", t.InkB, left <= 20 ? LimitRing.Low : t.InkB, 13); row.Margin = new Thickness(0, 6, 0, 4); _all.Children.Add(row);
                    var bar = new Grid { Height = 6, Children = { new Border { CornerRadius = new CornerRadius(3), Background = LimitRing.Track }, new Border { CornerRadius = new CornerRadius(3), Background = left <= 20 ? LimitRing.Low : t.AccentB, HorizontalAlignment = HorizontalAlignment.Left, Width = left <= 0 ? 0 : Math.Max(6, 280 * left / 100) } } }; _all.Children.Add(bar);
                    var end = l.Empty(now, p.Read); var say = now >= l.Resets ? "Started over" : "Starts over in " + AiLimits.For(l.Resets - now) + (end == null ? "" : ". At this pace it is used up in " + AiLimits.For(end.Value - now)); var note = Ui.Text(say, t.SubB, 12); note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 4, 0, 6); _all.Children.Add(note);
                    AutomationProperties.SetName(bar, p.Name + ", " + l.Label + ", " + Math.Round(left) + "% left. " + say);
                }
            }
            if (AiLimits.All.Count == 0) { var none = Ui.Text("Nothing known yet. Use Claude Code or Codex once.", t.SubB, 13); none.TextWrapping = TextWrapping.Wrap; _all.Children.Add(none); }
        }
    }
}
