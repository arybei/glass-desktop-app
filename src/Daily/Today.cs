using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The day in one place: weather, reminders, coins, the latest note. Comes by itself once a day, when the user first sits down. UI thread.
    internal sealed class TodayWindow : ToolWindow
    {
        internal static Func<DateTime> Now = () => DateTime.Now; StackPanel _all; bool _watching; internal Action NotesRequested, TimeRequested; internal override bool Stays => true; internal override bool Remembers => false; const double W = 380;
        public TodayWindow() : base(true, Elevation.Window, 16, "Today") { Rebuild(); }
        public void Toggle() { if (Returned()) return; if (IsOpen) { Dismiss(); return; } Open(); }
        public void Open() { Watch(true); Rebuild(); Appear(); }
        void Watch(bool on)
        {
            if (on == _watching) return; _watching = on; if (on) { WeatherService.Shared.Changed += Again; CoinService.Shared.Changed += Again; Reminders.Changed += Again; WeatherService.Shared.Start(); CoinService.Shared.Start(); }
            else { WeatherService.Shared.Changed -= Again; CoinService.Shared.Changed -= Again; Reminders.Changed -= Again; WeatherService.Shared.Stop(); CoinService.Shared.Stop(); }
        }
        void Again() { if (IsOpen) Rebuild(); }
        protected override void OnHidden() => Watch(false);
        protected override void OnClosed(EventArgs e) { Watch(false); base.OnClosed(e); }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } else base.OnPreviewKeyDown(e); }
        protected override void Lay() { double s; var m = Native.PanelMonitor(out s); Surface.Width = W; Surface.Height = double.NaN; Surface.Measure(new Size(W, double.PositiveInfinity)); var h = Math.Min(Math.Ceiling(Surface.DesiredSize.Height), m.Height / s - 80); Fit(m.Left + (m.Width - W * s) / 2, m.Top + Math.Max(48 * s, (m.Height - h * s) / 3), W, h, s); }
        protected override UIElement Build()
        {
            var t = Theme.Current; var c = CultureInfo.CurrentCulture; var now = Now(); _all = new StackPanel { Margin = new Thickness(18, 0, 18, 18) };
            void Part(string name) { var x = Ui.Text(name, t.SubB, 12); x.Margin = new Thickness(0, _all.Children.Count == 0 ? 0 : 16, 0, 4); _all.Children.Add(x); }
            FrameworkElement Line(string left, string right, FrameworkElement end = null) { var r = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { WidgetParts.Digits(Ui.Text(right, t.SubB, 13)) } }; if (end != null) r.Children.Add(end); var l = Ui.Text(left, t.InkB, 14); l.VerticalAlignment = VerticalAlignment.Center; l.Margin = new Thickness(0, 0, 12, 0); var p = WidgetParts.Pair(l, r); p.MinHeight = 28; return p; }
            var w = WeatherService.Shared.Current; if (WeatherService.HasPlace)
            {
                if (w == null) _all.Children.Add(DailyParts.Quiet(WeatherService.Shared.Failed ? "The weather can't be loaded right now" : "Loading the weather\u2026"));
                else { var day = w.Days.FirstOrDefault(); var icon = WeatherLook.Icon(WeatherLook.Name(w.Code, w.Day), 40, t.InkB); icon.Margin = new Thickness(0, 0, 14, 0); DockPanel.SetDock(icon, Dock.Left); _all.Children.Add(new DockPanel { Children = { icon, new StackPanel { Children = { WidgetParts.Digits(Ui.Text(WeatherLook.Degrees(w.Temp) + ", " + WeatherLook.Words(w.Code).ToLower(c), t.InkB, 16, FontWeights.SemiBold)), DailyParts.Quiet(day == null ? Settings.Current.WeatherPlace : "Today " + WeatherLook.Degrees(day.Low) + " to " + WeatherLook.Degrees(day.High)) } } } }); }
            }
            Part("Reminders"); var due = Reminders.All.Where(r => r.Due.ToLocalTime().Date <= now.Date.AddDays(1)).Take(5).ToList(); if (due.Count == 0) _all.Children.Add(DailyParts.Quiet("Nothing for today. Type \u201Ccall mum at 6\u201D in the search to add one.")); foreach (var r in due) { var one = r; _all.Children.Add(Line(r.Text, ReminderText.When(r.Due, now), ToolButton.Make(DailyParts.Cross, "Remove " + r.Text, () => Reminders.Remove(one), 26))); }
            var coins = CoinService.Chosen; if (coins.Count > 0) { Part("Coins"); foreach (var x in coins) { var p = CoinService.Shared.Of(x); _all.Children.Add(Line(x.Symbol, p == null ? "\u2013" : p.Text + (p.Change == null ? "" : "   " + CoinService.Percent(p.Change.Value)))); } }
            if (Settings.Current.QuickNotes) { var n = new NotesStore().All.Where(x => x.Text.Trim().Length > 0).OrderByDescending(x => x.When).FirstOrDefault(); if (n != null) { Part("Latest note"); var x = Ui.Text(n.Text.Trim(), t.InkB, 14); x.TextWrapping = TextWrapping.Wrap; x.MaxHeight = 62; x.Cursor = Cursors.Hand; x.MouseLeftButtonUp += (s, e) => NotesRequested?.Invoke(); _all.Children.Add(x); } }
            var used = ScreenTime.Total(now.Date.AddDays(-1)); if (Settings.Current.ScreenTime && used > 60) { Part("Screen time"); _all.Children.Add(Line("Yesterday", ScreenTime.Text(used))); }
            var head = DailyParts.Head(char.ToUpper(now.ToString("dddd", c)[0], c) + now.ToString("dddd", c).Substring(1) + ", " + now.ToString("M", c), ToolButton.Make(DailyParts.Cross, "Close", Dismiss)); DockPanel.SetDock(head, Dock.Top); return new DockPanel { Children = { head, SlimScroll.Around(_all) } };
        }

        // ---- once a day
        static DispatcherTimer _timer; static Action _show;
        public static void Follow(Action show) { _show = show; var on = Settings.Current.TodayPanel; if (on == (_timer != null)) return; if (!on) { StopWatching(); return; } _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) }; _timer.Tick += (s, e) => Look(); _timer.Start(); }
        public static void StopWatching() { _timer?.Stop(); _timer = null; }
        /// The day starts at five: whoever is still up at night has not sat down again.
        internal static string DayOf(DateTime now) => now.AddHours(-5).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        static void Look() { var day = DayOf(Now()); if (Settings.Current.TodayShown == day || Idle.For > TimeSpan.FromSeconds(30) || GameMode.Active || WindowTracker.FullScreenOn(0) || WindowTracker.Foreground?.AppId?.IndexOf("LockApp", StringComparison.OrdinalIgnoreCase) >= 0) return; Settings.Current.TodayShown = day; Settings.Apply(); _show?.Invoke(); }
    }
}
