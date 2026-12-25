using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// How long since the last key or mouse movement.
    internal static class Idle
    {
        [StructLayout(LayoutKind.Sequential)] struct Last { public int Size; public uint At; } [DllImport("user32")] static extern bool GetLastInputInfo(ref Last l);
        public static TimeSpan For { get { var l = new Last { Size = 8 }; return GetLastInputInfo(ref l) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - l.At)) : TimeSpan.Zero; } }
    }

    /// Seconds per app and day, for five weeks, in a file beside the settings. Only names of apps, no window titles. Never sent anywhere. UI thread.
    internal static class ScreenTime
    {
        internal const int Keep = 35; internal static readonly TimeSpan Away = TimeSpan.FromMinutes(5); internal static string File_ = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "screentime.json"); internal static Func<DateTime> Now = () => DateTime.Now;
        static Dictionary<string, Dictionary<string, double>> _days; static DispatcherTimer _timer; static string _app; static DateTime _since, _saved; public static event Action Changed;
        static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        internal static Dictionary<string, Dictionary<string, double>> Days { get { if (_days == null) { _days = new Dictionary<string, Dictionary<string, double>>(); try { if (File.Exists(File_)) _days = new JavaScriptSerializer { MaxJsonLength = 1 << 24 }.Deserialize<Dictionary<string, Dictionary<string, double>>>(File.ReadAllText(File_)) ?? _days; } catch (Exception x) { Log.Write("screen time: " + x.GetType().Name); } } return _days; } }
        public static void Follow() { var on = Settings.Current.ScreenTime; if (on == (_timer != null)) return; if (on) { _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) }; _timer.Tick += (s, e) => Look(); _timer.Start(); WindowTracker.Changed += Look; Look(); } else Stop(); }
        public static void Stop() { if (_timer == null) return; _timer.Stop(); _timer = null; WindowTracker.Changed -= Look; Count(null, Now(), true); Save(); }
        static void Look()
        {
            var w = WindowTracker.Foreground; var watching = WindowTracker.FullScreen || SongService.Shared.Current.Playing; var here = Idle.For < (watching ? TimeSpan.FromHours(3) : Away); var id = w == null || !here ? null : !string.IsNullOrEmpty(w.AppId) ? w.AppId : w.ExePath; if (id != null && id.IndexOf("LockApp", StringComparison.OrdinalIgnoreCase) >= 0) id = null;
            Count(id == null ? null : id + "\n" + (string.IsNullOrEmpty(w.AppName) ? Path.GetFileNameWithoutExtension(w.ExePath ?? "") : w.AppName), Now(), true);
        }
        /// The time since the last look belongs to the app that was in front then. More than two minutes means the PC slept.
        internal static void Count(string app, DateTime now, bool tell = false)
        {
            if (_app != null) { var s = (now - _since).TotalSeconds; if (s > 0 && s < 120) { Dictionary<string, double> d; var k = Day(now); if (!Days.TryGetValue(k, out d)) { Days[k] = d = new Dictionary<string, double>(); foreach (var old in Days.Keys.OrderByDescending(x => x).Skip(Keep).ToList()) Days.Remove(old); } double had; d.TryGetValue(_app, out had); d[_app] = had + s; } }
            _app = app; _since = now; if (!tell) return; if ((now - _saved).TotalMinutes >= 5 || now < _saved) { _saved = now; Save(); } Changed?.Invoke();
        }
        static void Save() { try { if (Days.Count == 0) File.Delete(File_); else File.WriteAllText(File_, new JavaScriptSerializer { MaxJsonLength = 1 << 24 }.Serialize(Days)); } catch (Exception x) { Log.Write("screen time not saved: " + x.GetType().Name); } }
        public static void Clear() { Days.Clear(); Save(); Changed?.Invoke(); }
        internal static void ResetForTest() { _days = null; _app = null; }
        public static double Total(DateTime day) { Dictionary<string, double> d; return Days.TryGetValue(Day(day), out d) ? d.Values.Sum() : 0; }
        /// Id, name and seconds, the longest first.
        public static List<Tuple<string, string, double>> Apps(IEnumerable<DateTime> days) { var sum = new Dictionary<string, double>(); foreach (var x in days) { Dictionary<string, double> d; if (Days.TryGetValue(Day(x), out d)) foreach (var a in d) { double had; sum.TryGetValue(a.Key, out had); sum[a.Key] = had + a.Value; } } return sum.OrderByDescending(a => a.Value).Select(a => { var p = a.Key.Split('\n'); return Tuple.Create(p[0], p[p.Length - 1], a.Value); }).ToList(); }
        public static string Text(double s) => s < 60 ? "under 1 min" : s < 3600 ? (int)(s / 60) + " min" : (int)(s / 3600) + " h" + ((int)(s / 60) % 60 == 0 ? "" : " " + (int)(s / 60) % 60 + " min");
    }

    internal sealed class ScreenTimeWindow : ToolWindow
    {
        bool _week; StackPanel _all; internal override bool Stays => true; internal override bool Resizes => true; internal override Size Least => new Size(340, 300); readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) }; static readonly Dictionary<string, ImageSource> Icons = new Dictionary<string, ImageSource>();
        internal static Func<string, ImageSource> Icon = id => AppCatalog.GetIcon(id, 48);
        public ScreenTimeWindow() : base(true, Elevation.Window, 14, "Screen time") { _tick.Tick += (s, e) => Fill(); Rebuild(); }
        public void Toggle() { if (Returned()) return; if (IsOpen) { Dismiss(); return; } Fill(); Appear(); _tick.Start(); }
        protected override void OnHidden() => _tick.Stop();
        protected override void OnClosed(EventArgs e) { _tick.Stop(); base.OnClosed(e); }
        protected override void Lay() { double s; var m = Native.PanelMonitor(out s); Fit(m.Right - 392 * s, m.Top + 60 * s, 380, 500, s); }
        protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; Dismiss(); } else base.OnPreviewKeyDown(e); }
        internal void ShowWeek(bool week) { _week = week; Rebuild(); }
        protected override UIElement Build()
        {
            var t = Theme.Current; PanelButton Tab(string s, bool week) { var b = DailyParts.Button(s, () => ShowWeek(week)); b.Background = _week == week ? t.HoverB : Brushes.Transparent; AutomationProperties.SetItemStatus(b, _week == week ? "Selected" : ""); b.Margin = new Thickness(0, 0, 4, 0); return b; }
            var head = DailyParts.Head("Screen time", ToolButton.Make(ToolIcons.Trash, "Forget everything", ScreenTime.Clear), ToolButton.Make(DailyParts.Cross, "Close", Dismiss)); var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 14, 8), Children = { Tab("Today", false), Tab("Last 7 days", true) } };
            DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(tabs, Dock.Top); _all = new StackPanel { Margin = new Thickness(18, 0, 18, 14) }; Fill(); return new DockPanel { Children = { head, tabs, SlimScroll.Around(_all) } };
        }
        void Fill()
        {
            if (_all == null) return; var t = Theme.Current; _all.Children.Clear(); var today = ScreenTime.Now().Date; var days = Enumerable.Range(0, _week ? 7 : 1).Select(i => today.AddDays(-i)).ToList(); var apps = ScreenTime.Apps(days); var sum = apps.Sum(a => a.Item3);
            if (!Settings.Current.ScreenTime) { _all.Children.Add(DailyParts.Quiet("Screen time is off. Turn it on in the settings, under Tools.")); if (sum == 0) return; } if (sum == 0) { _all.Children.Add(DailyParts.Quiet("Nothing counted yet. Come back in a few minutes.")); return; }
            _all.Children.Add(WidgetParts.Digits(Ui.Text(ScreenTime.Text(sum), t.InkB, 26, FontWeights.SemiBold))); if (_week) _all.Children.Add(DailyParts.Quiet(ScreenTime.Text(sum / Math.Max(1, days.Count(d => ScreenTime.Total(d) > 0))) + " a day"));
            if (_week)
            {
                var most = days.Max(d => ScreenTime.Total(d)); var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 104, Margin = new Thickness(-4, 14, -4, 0) };
                foreach (var d in days.AsEnumerable().Reverse()) { var v = ScreenTime.Total(d); var name = Ui.Text(CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(d.DayOfWeek), d == today ? t.InkB : t.SubB, 12); name.HorizontalAlignment = HorizontalAlignment.Center; name.Margin = new Thickness(0, 6, 0, 0); DockPanel.SetDock(name, Dock.Bottom); g.Children.Add(new DockPanel { ToolTip = d.ToString("d") + ", " + ScreenTime.Text(v), Margin = new Thickness(4, 0, 4, 0), Children = { name, new Border { Height = Math.Max(v > 0 ? 4 : 2, 78 * v / most), VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(4), Background = v > 0 ? t.AccentB : t.LineB } } }); }
                _all.Children.Add(g);
            }
            _all.Children.Add(new Border { Height = 12 });
            foreach (var a in apps.Where(x => x.Item3 >= 30).Take(20))
            {
                var pic = new Image { Width = 24, Height = 24, Margin = new Thickness(0, 0, 12, 0), Source = Of(a.Item1) }; DockPanel.SetDock(pic, Dock.Left); var time = WidgetParts.Digits(Ui.Text(ScreenTime.Text(a.Item3), t.SubB, 13)); time.Margin = new Thickness(12, 0, 0, 0); var share = a.Item3 / apps[0].Item3; var bar = new Grid { Height = 4, Margin = new Thickness(0, 5, 0, 0) };
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(.01, share), GridUnitType.Star) }); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 1 - share), GridUnitType.Star) }); bar.Children.Add(new Border { Background = t.AccentB, CornerRadius = new CornerRadius(2), MinWidth = 4 });
                _all.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 14), Children = { pic, new StackPanel { Children = { WidgetParts.Pair(Ui.Text(a.Item2, t.InkB, 13), time), bar } } } });
            }
        }
        static ImageSource Of(string id) { ImageSource i; if (Icons.TryGetValue(id, out i)) return i; try { i = id.Contains(":\\") ? AppCatalog.GetFileIcon(id, 48) : Icon(id); } catch (Exception x) { Log.Write("screen time icon: " + x.GetType().Name); } return Icons[id] = i; }
    }
}
