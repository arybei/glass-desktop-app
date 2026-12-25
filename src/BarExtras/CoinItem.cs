using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;

namespace GlassDesktop
{
    /// The chosen coins with price and change over a day.
    internal sealed class CoinItem : BarItem
    {
        public event Action Clicked; public static CoinChart Chart; readonly CoinService _source; readonly List<TextBlock[]> _cells = new List<TextBlock[]>(); string _built; bool _running;
        public CoinItem() : this(CoinService.Shared) { }
        internal CoinItem(CoinService s) { _source = s; _source.Changed += Update; IsVisibleChanged += (o, e) => Run(); Begin(); }
        static string Which() => string.Join(",", CoinService.Chosen.Select(c => c.Key));
        protected override void Build()
        {
            _built = Which(); _cells.Clear(); var t = Theme.Current; var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var c in CoinService.Chosen) { var name = Ui.Text(c.Symbol, t.SubB, 12); name.Margin = new Thickness(row.Children.Count == 0 ? 0 : 14, 0, 5, 0); name.MaxWidth = 90; var price = Digits(Ui.Text("", t.InkB, 13)); var change = Digits(Ui.Text("", t.SubB, 12)); change.Margin = new Thickness(5, 0, 0, 0); _cells.Add(new[] { price, change }); var one = c; name.Margin = new Thickness(0, 0, 5, 0); var cell = new StackPanel { Orientation = Orientation.Horizontal, Background = System.Windows.Media.Brushes.Transparent, Margin = new Thickness(row.Children.Count == 0 ? 0 : 14, 0, 0, 0), Children = { name, price, change } }; row.Children.Add(cell);
                cell.MouseEnter += (s, e) => { var w = PresentationSource.FromVisual(cell) as System.Windows.Interop.HwndSource; if (w == null || Chart == null) return; Native.RECT r; Native.GetWindowRect(w.Handle, out r); Chart.Over(one, cell.PointToScreen(new Point(cell.ActualWidth / 2, 0)).X, r.Bottom); }; cell.MouseLeave += (s, e) => Chart?.Away(); cell.MouseWheel += (s, e) => { if (!Settings.Current.CoinHover || !SolTicks.Live(one)) return; e.Handled = true; ChartStep.Move(e.Delta); }; cell.MouseRightButtonUp += (s, e) => { e.Handled = true; Chart?.Away(); Menu(cell, Alert(one), Remove(one)); }; }
            Child = Button = new BarButton(row, 24, new Thickness(8, 0, 8, 0), false, () => Clicked?.Invoke()); _drag = null; Movable(row);
        }
        // ---- dragging a coin to another place in the row
        sealed class Drag { public FrameworkElement[] Cells; public double[] Left, Wide; public int From, To; public double At; public bool Moving; } Drag _drag; const double Gap = 14;
        void Movable(StackPanel row)
        {
            Button.PreviewMouseLeftButtonDown += (s, e) =>
            {
                _drag = null; if (row.Children.Count < 2) return; var d = new Drag { Cells = row.Children.Cast<FrameworkElement>().ToArray(), At = e.GetPosition(row).X }; d.Wide = d.Cells.Select(c => c.ActualWidth).ToArray(); d.Left = new double[d.Cells.Length]; for (var i = 1; i < d.Left.Length; i++) d.Left[i] = d.Left[i - 1] + d.Wide[i - 1] + Gap;
                d.From = d.To = Array.FindIndex(d.Cells, c => c.IsMouseOver); if (d.From >= 0) _drag = d;
            };
            Button.PreviewMouseMove += (s, e) =>
            {
                var d = _drag; if (d == null || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return; var by = e.GetPosition(row).X - d.At; if (!d.Moving) { if (Math.Abs(by) < 6) return; d.Moving = true; Chart?.Away(); Panel.SetZIndex(d.Cells[d.From], 1); Shift(d.Cells[d.From], 0, false); }
                by = Math.Max(-d.Left[d.From], Math.Min(d.Left[d.Left.Length - 1] + d.Wide[d.Wide.Length - 1] - d.Wide[d.From] - d.Left[d.From], by)); Shift(d.Cells[d.From], by, false); var middle = d.Left[d.From] + by + d.Wide[d.From] / 2; var to = Enumerable.Range(0, d.Cells.Length).Count(i => i != d.From && d.Left[i] + d.Wide[i] / 2 < middle); if (to == d.To) return; d.To = to;
                var x = 0.0; foreach (var i in Order(d)) { if (i != d.From) Shift(d.Cells[i], x - d.Left[i], true); x += d.Wide[i] + Gap; }
            };
            Button.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var d = _drag; _drag = null; if (d == null || !d.Moving) return; e.Handled = true; Button.ReleaseMouseCapture(); if (d.To == d.From) { foreach (var c in d.Cells) Shift(c, 0, true); return; }
                var all = CoinService.Chosen; if (all.Count != d.Cells.Length) return; Settings.Current.Coins = Order(d).Select(i => all[i]).ToList(); Settings.Apply();
            };
            Button.LostMouseCapture += (s, e) => { var d = _drag; if (d == null || !d.Moving) return; _drag = null; foreach (var c in d.Cells) Shift(c, 0, true); };
        }
        static List<int> Order(Drag d) { var l = Enumerable.Range(0, d.Cells.Length).Where(i => i != d.From).ToList(); l.Insert(d.To, d.From); return l; }
        static void Shift(FrameworkElement c, double x, bool slide)
        {
            var m = c.RenderTransform as System.Windows.Media.TranslateTransform; if (m == null || m.IsFrozen) c.RenderTransform = m = new System.Windows.Media.TranslateTransform(); var p = System.Windows.Media.TranslateTransform.XProperty;
            if (slide && Ui.Motion) m.BeginAnimation(p, new System.Windows.Media.Animation.DoubleAnimation(x, Ui.Time(160)) { EasingFunction = Ui.Ease }); else { m.BeginAnimation(p, null); m.X = x; }
        }
        internal static Action<Coin> AlertRequested; internal static MenuEntry Alert(Coin c) => new MenuEntry { Text = "Set an alert", Leaves = true, Run = () => AlertRequested?.Invoke(c) };
        internal static MenuEntry Remove(Coin c) => new MenuEntry { Text = "Remove " + c.Symbol, Run = () => { Settings.Current.Coins = (Settings.Current.Coins ?? new List<Coin>()).Where(x => x.Key != c.Key).ToList(); Settings.Apply(); } };
        /// Under the bar, below the pointer.
        internal static void Menu(FrameworkElement at, params MenuEntry[] entries)
        {
            var w = PresentationSource.FromVisual(at) as System.Windows.Interop.HwndSource; if (w == null) return; Native.RECT r; Native.GetWindowRect(w.Handle, out r); Native.POINT p; Native.GetCursorPos(out p);
            var m = new DockMenu(entries, p.X, r.Bottom + 4 * w.CompositionTarget.TransformToDevice.M22) { Below = true }; m.Show(); m.Activate();
        }
        internal static TextBlock Digits(TextBlock b) { b.FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"); Typography.SetNumeralAlignment(b, FontNumeralAlignment.Tabular); return b; }
        protected override void Configure() { if (Which() != _built) Build(); Visibility = _built.Length > 0 ? Visibility.Visible : Visibility.Collapsed; Run(); }
        void Run() { var on = IsVisible && _built.Length > 0 && !Disposed; if (on == _running) return; _running = on; if (on) _source.Start(); else _source.Stop(); }
        protected override void Update()
        {
            var all = CoinService.Chosen; if (all.Count != _cells.Count) return; var words = new List<string>();
            for (var i = 0; i < all.Count; i++)
            {
                var p = _source.Of(all[i]); var old = p == null || DateTime.UtcNow - p.At > CoinService.StaleAfter; string price = p == null ? "\u2013" : p.Text, change = p?.Change == null ? "" : CoinService.Percent(p.Change.Value);
                Put(_cells[i][0], price); Put(_cells[i][1], change); _cells[i][0].Opacity = _cells[i][1].Opacity = old ? .5 : 1; words.Add(all[i].Name + " " + price + " " + change + (old && p != null ? ", old" : ""));
            }
            AutomationProperties.SetName(Button, string.Join(", ", words));
        }
        static void Put(TextBlock b, string s) { if (b.Text != s) b.Text = s; }
        protected override void Release() { Run(); _source.Changed -= Update; }
    }
}
