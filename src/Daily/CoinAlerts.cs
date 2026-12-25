using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Tells once when a coin passes a value: the market cap of a Solana token, the price of any other. Saved with the settings.
    public sealed class CoinAlert { public Coin Coin { get; set; } public bool Above { get; set; } public double At { get; set; } }

    /// Looks every 30 seconds, and only while there is an alert. UI thread.
    internal static class CoinAlerts
    {
        internal const int Most = 20; static DispatcherTimer _timer; static bool _busy; static int _failed; internal static Action<Coin> Open; internal static Func<List<Coin>, Dictionary<string, CoinPrice>> Fetch = CoinService.Fetch;
        public static List<CoinAlert> All => (Settings.Current.CoinAlerts ?? new List<CoinAlert>()).Where(a => a?.Coin?.Id != null && a.At > 0).ToList();
        public static double? Value(Coin c, CoinPrice p) => p == null ? null : SolTicks.Has(c) ? p.Cap : p.Usd;
        public static string Text(Coin c, double v) => SolTicks.Has(c) ? SolTicks.Text(v) : CoinService.Price(v);
        public static void Start() { if (_timer != null) return; _timer = new DispatcherTimer(DispatcherPriority.Background); _timer.Tick += (s, e) => Look(); Settings.Changed += Follow; Follow(); }
        public static void Stop() { if (_timer == null) return; Settings.Changed -= Follow; _timer.Stop(); _timer = null; }
        static void Follow() { if (_timer == null) return; var on = All.Count > 0; if (on == _timer.IsEnabled) return; if (on) { _timer.Interval = TimeSpan.FromSeconds(5); _timer.Start(); } else _timer.Stop(); }
        public static void Add(CoinAlert a) { Settings.Current.CoinAlerts = All.Concat(new[] { a }).Take(Most).ToList(); Settings.Apply(); }
        public static void Remove(CoinAlert a) { Settings.Current.CoinAlerts = All.Where(x => !(x.Coin.Key == a.Coin.Key && x.Above == a.Above && x.At == a.At)).ToList(); Settings.Apply(); }
        internal static async void Look()
        {
            if (_busy) return; _busy = true; var want = All.GroupBy(a => a.Coin.Key).Select(g => g.First().Coin).ToList(); Dictionary<string, CoinPrice> got = null;
            try { got = await Task.Run(() => Fetch(want)); _failed = 0; } catch (Exception x) { Log.Write("coin alerts: " + x.GetType().Name); _failed = Math.Min(4, _failed + 1); } finally { _busy = false; }
            if (_timer != null) _timer.Interval = TimeSpan.FromSeconds(30 * (1 << _failed)); if (got == null) return;
            foreach (var a in All)
            {
                CoinPrice p; if (!got.TryGetValue(a.Coin.Key, out p)) continue; var v = Value(a.Coin, p); if (v == null || !(v > 0) || (a.Above ? v < a.At : v > a.At)) continue; var one = a; Remove(a);
                Alarm.Tell(Alarm.Chart, a.Coin.Symbol + (a.Above ? " is above " : " is below ") + Text(a.Coin, a.At), (SolTicks.Has(a.Coin) ? "Market cap now " : "Price now ") + Text(a.Coin, v.Value), new AlarmButton("OK", null), new AlarmButton("Show coin", () => Open?.Invoke(one.Coin)));
            }
        }
        /// "5M", "500k", "$1.2b", "98,000". Null when it is not a number.
        public static double? Number(string s)
        {
            var m = Regex.Match((s ?? "").Trim().Replace(" ", "").TrimStart('$'), @"^(\d[\d.,']*)([kmb])?$", RegexOptions.IgnoreCase); if (!m.Success) return null; var n = m.Groups[1].Value.Replace("'", ""); int dot = n.LastIndexOf('.'), comma = n.LastIndexOf(',');
            // The last mark is the decimal one, unless exactly three digits follow it or it comes more than once.
            var last = Math.Max(dot, comma); if (last >= 0) { var mark = n[last]; var thousands = n.Count(c => c == mark) > 1 || dot < 0 && n.Length - last - 1 == 3 && n[0] != '0' && !m.Groups[2].Success; n = thousands ? n.Replace(".", "").Replace(",", "") : n.Substring(0, last).Replace(".", "").Replace(",", "") + "." + n.Substring(last + 1); }
            double v; if (!double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || v <= 0) return null; var u = m.Groups[2].Value.ToLowerInvariant(); return v * (u == "k" ? 1e3 : u == "m" ? 1e6 : u == "b" ? 1e9 : 1);
        }
    }

    /// One number is enough: above or below follows from where the coin is now.
    internal sealed class AlertWindow : ToolWindow
    {
        Coin _coin; double? _now; TextBox _box; TextBlock _say, _value; int _ask; const double W = 340; internal override bool Stays => true; internal override bool Remembers => false;
        public AlertWindow() : base(true, Elevation.Window, 14, "Coin alert") { Settings.Changed += Again; Rebuild(); }
        void Again() { if (IsOpen) { var had = _box?.Text; Rebuild(); if (_box != null) _box.Text = had ?? ""; } }
        public async void Open(Coin c)
        {
            var ask = ++_ask; _coin = c; _now = CoinAlerts.Value(c, CoinService.Shared.Of(c)); Rebuild(); Appear(); FocusOn(_box); if (_now != null) return;
            try { var got = await Task.Run(() => CoinAlerts.Fetch(new List<Coin> { c })); CoinPrice p; if (ask == _ask && got.TryGetValue(c.Key, out p)) { _now = CoinAlerts.Value(c, p); _value.Text = Now(); Hint(); } } catch (Exception x) { Log.Write("coin alert: " + x.GetType().Name); }
        }
        string Now() => (SolTicks.Has(_coin) ? "Market cap now " : "Price now ") + (_now == null ? "\u2013" : CoinAlerts.Text(_coin, _now.Value));
        void Hint() { var v = CoinAlerts.Number(_box.Text); _say.Text = _box.Text.Trim().Length == 0 ? "For example 5M or 500k" : v == null ? "Type a number such as 5M" : _now == null ? "Waiting for the current value" : v == _now ? "That is where it is now" : (v > _now ? "Tells you once it is above " : "Tells you once it is below ") + CoinAlerts.Text(_coin, v.Value); }
        void Take() { var v = CoinAlerts.Number(_box.Text); if (v == null || _now == null || v == _now) { Hint(); return; } if (CoinAlerts.All.Count >= CoinAlerts.Most) { _say.Text = "That is the most, remove one first"; return; } _box.Text = ""; CoinAlerts.Add(new CoinAlert { Coin = _coin, At = v.Value, Above = v > _now }); }
        protected override void Lay() { double s; Native.POINT p; Native.GetCursorPos(out p); var m = MonitorAt(p.X, p.Y, out s).rcWork; Surface.Width = W; Surface.Height = double.NaN; Surface.Measure(new Size(W, double.PositiveInfinity)); var h = Math.Ceiling(Surface.DesiredSize.Height); Fit(m.Left + (m.Width - W * s) / 2, m.Top + (m.Height - h * s) / 3, W, h, s); }
        protected override UIElement Build()
        {
            var t = Theme.Current; if (_coin == null) return new Grid(); _value = DailyParts.Quiet(Now()); _say = DailyParts.Quiet(""); _say.Margin = new Thickness(0, 6, 0, 0); _say.FontSize = Ui.Pt(12);
            _box = new TextBox { Height = 32, FontSize = Ui.Pt(14), MaxLength = 20, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = t.InkB, CaretBrush = t.InkB, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) }; AutomationProperties.SetName(_box, "Value"); _box.TextChanged += (s, e) => Hint(); _box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Take(); } };
            var set = DailyParts.Button("Set alert", Take); set.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(set, Dock.Right); var line = new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { set, new Border { CornerRadius = new CornerRadius(8), Background = t.HoverB, Child = _box } } }; var all = new StackPanel { Margin = new Thickness(18, 0, 18, 16), Children = { _value, line, _say } };
            var mine = CoinAlerts.All; if (mine.Count > 0) { all.Children.Add(new Border { Height = 1, Background = t.LineB, Margin = new Thickness(0, 14, 0, 8) }); foreach (var a in mine) { var one = a; var x = ToolButton.Make(DailyParts.Cross, "Remove the alert for " + a.Coin.Symbol, () => CoinAlerts.Remove(one), 26); DockPanel.SetDock(x, Dock.Right); var n = Ui.Text(a.Coin.Symbol + (a.Above ? " above " : " below ") + CoinAlerts.Text(a.Coin, a.At), t.InkB, 13); n.VerticalAlignment = VerticalAlignment.Center; all.Children.Add(new DockPanel { Height = 30, Children = { x, n } }); } }
            Hint(); return new Border { Background = t.GlassB, CornerRadius = new CornerRadius(13), Child = new StackPanel { Children = { DailyParts.Head("Alert for " + _coin.Symbol, ToolButton.Make(DailyParts.Cross, "Close", Dismiss)), all } } };
        }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } else base.OnPreviewKeyDown(e); }
        protected override void OnClosed(EventArgs e) { Settings.Changed -= Again; base.OnClosed(e); }
    }
}
