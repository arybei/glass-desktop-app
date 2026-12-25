using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace GlassDesktop
{
    public sealed class SeenCoin { public Coin Coin { get; set; } public double Cap { get; set; } public DateTime At { get; set; } }
    /// The last fifty coins whose address was copied, with the market cap at that moment. In a small file beside the settings. UI thread.
    internal static class CoinHistory
    {
        internal const int Most = 50; internal static string File_ = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "coins.json"); static List<SeenCoin> _all; public static event Action Changed;
        public static List<SeenCoin> All { get { if (_all == null) { _all = new List<SeenCoin>(); try { if (File.Exists(File_)) _all = (new JavaScriptSerializer().Deserialize<List<SeenCoin>>(File.ReadAllText(File_)) ?? _all).Where(c => c?.Coin?.Id != null).ToList(); } catch (Exception x) { Log.Write("recent coins: " + x.GetType().Name); } } return _all; } }
        /// Copied again it moves up, but keeps what it was worth the first time.
        public static void Note(TokenInfo t) { var was = All.FirstOrDefault(c => c.Coin.Key == t.Coin.Key); if (was != null) All.Remove(was); All.Insert(0, was ?? new SeenCoin { Coin = t.Coin, Cap = t.Cap ?? 0, At = DateTime.UtcNow }); if (All.Count > Most) All.RemoveRange(Most, All.Count - Most); Save(); }
        public static void Remove(SeenCoin c) { All.Remove(c); Save(); } public static void Clear() { All.Clear(); Save(); }
        static void Save() { try { if (All.Count == 0) File.Delete(File_); else File.WriteAllText(File_, new JavaScriptSerializer().Serialize(All)); } catch (Exception x) { Log.Write("recent coins not saved: " + x.GetType().Name); } Changed?.Invoke(); }
        public static string Ago(DateTime at) { var d = DateTime.UtcNow - at.ToUniversalTime(); return d.TotalSeconds < 60 ? "just now" : d.TotalMinutes < 60 ? (int)d.TotalMinutes + " min ago" : d.TotalHours < 24 ? (int)d.TotalHours + " h ago" : (int)d.TotalDays == 1 ? "yesterday" : (int)d.TotalDays + " days ago"; }
        /// 3.2× once it doubled, else a percentage.
        public static string Moved(double then, double now) => then <= 0 || now <= 0 ? "" : now / then >= 2 ? (now / then).ToString(now / then >= 10 ? "0" : "0.0") + "\u00D7" : CoinService.Percent((now / then - 1) * 100);
    }

    internal sealed class RecentCoins : ToolWindow
    {
        readonly DispatcherTimer _again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) }; Dictionary<string, double> _now = new Dictionary<string, double>(); StackPanel _list; bool _busy; public event Action<string> Chosen;
        internal override bool Stays => true; internal override bool Resizes => true; internal override Size Least => new Size(320, 220);
        public RecentCoins() : base(true, Elevation.Window, 14, "Recent coins") { _again.Tick += (s, e) => Load(); CoinHistory.Changed += () => { if (IsOpen) { Fill(); Load(); } }; Rebuild(); }
        public void Toggle() { if (Returned()) return; if (IsOpen) { Dismiss(); return; } Fill(); Appear(); _again.Start(); Load(); }
        protected override void OnHidden() => _again.Stop();
        protected override void OnClosed(EventArgs e) { _again.Stop(); base.OnClosed(e); }
        protected override void Lay() { double s; var m = Native.PanelMonitor(out s); Fit(m.Right - 432 * s, m.Top + 60 * s, 420, 460, s); }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } else base.OnPreviewKeyDown(e); }
        async void Load()
        {
            if (_busy || CoinHistory.All.Count == 0) return; _busy = true; var want = CoinHistory.All.Select(c => c.Coin).ToList(); try { var got = await Task.Run(() => CoinService.Caps(want)); foreach (var g in got) _now[g.Key] = g.Value; } catch (Exception x) { Log.Write("recent coins: " + x.GetType().Name); } _busy = false; if (IsOpen) Fill();
        }
        protected override UIElement Build()
        {
            var t = Theme.Current; var title = Ui.Text("Recent coins", t.InkB, 14, FontWeights.SemiBold); title.Margin = new Thickness(18, 0, 0, 0); var close = ToolButton.Make("m6 6 12 12M18 6 6 18", "Close", Dismiss); var clear = ToolButton.Make(ToolIcons.Trash, "Clear the list", CoinHistory.Clear); close.Margin = new Thickness(0, 0, 8, 0);
            var head = new DockPanel { Height = 48, Children = { close, clear, title } }; DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(clear, Dock.Right); DockPanel.SetDock(head, Dock.Top); _list = new StackPanel { Margin = new Thickness(8, 0, 8, 8) }; Fill(); return new DockPanel { Children = { head, SlimScroll.Around(_list) } };
        }
        void Fill()
        {
            var t = Theme.Current; if (_list == null) return; _list.Children.Clear(); if (CoinHistory.All.Count == 0) { var none = Ui.Text(Settings.Current.CoinPaste ? "Copy the address of a coin and it shows up here" : "Turn on \u201CShow coins you copy\u201D in settings first", t.SubB, 13); none.Margin = new Thickness(10, 8, 10, 0); none.TextWrapping = TextWrapping.Wrap; _list.Children.Add(none); return; }
            foreach (var c in CoinHistory.All)
            {
                var one = c; double now; var has = _now.TryGetValue(c.Coin.Key, out now); var moved = has ? CoinHistory.Moved(c.Cap, now) : ""; var name = Ui.Text(c.Coin.Symbol + "  " + c.Coin.Name, t.InkB, 13); var when = Ui.Text(CoinHistory.Ago(c.At) + ", " + SolTicks.Text(c.Cap > 0 ? c.Cap : (double?)null), t.SubB, 12);
                var cap = CoinItem.Digits(Ui.Text(SolTicks.Text(has ? now : (double?)null), t.InkB, 13)); var by = CoinItem.Digits(Ui.Text(moved, t.SubB, 12)); cap.HorizontalAlignment = by.HorizontalAlignment = HorizontalAlignment.Right; var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Children = { cap, by } }; DockPanel.SetDock(right, Dock.Right);
                var b = new PanelButton(8, c.Coin.Name + ", " + when.Text + ", now " + cap.Text + " " + moved) { Height = 48, Padding = new Thickness(10, 0, 10, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = new DockPanel { Children = { right, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, when } } } } };
                b.Click += (s, e) => Chosen?.Invoke(one.Coin.Id); b.MouseRightButtonUp += (s, e) =>
                {
                    e.Handled = true; Native.POINT p; Native.GetCursorPos(out p); var l = new List<MenuEntry> { new MenuEntry { Text = "Copy address", Run = () => { try { Clipboard.SetDataObject(one.Coin.Id, true); } catch (System.Runtime.InteropServices.ExternalException) { Log.Write("recent coins could not copy"); } } } };
                    if (CoinService.Chosen.All(x => x.Key != one.Coin.Key) && CoinService.Chosen.Count < CoinService.Most) l.Add(new MenuEntry { Text = "Add to the bar", Run = () => { Settings.Current.Coins = CoinService.Chosen.Concat(new[] { one.Coin }).ToList(); Settings.Apply(); } }); l.Add(CoinItem.Alert(one.Coin)); l.Add(new MenuEntry { Text = "Remove from the list", Run = () => CoinHistory.Remove(one) }); new DockMenu(l, p.X, p.Y).Show();
                }; _list.Children.Add(b);
            }
        }
    }
}
