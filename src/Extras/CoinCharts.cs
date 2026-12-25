using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    internal sealed class TokenInfo { public Coin Coin; public string Pair, Page; public double Usd; public double? Change, Cap, Liquidity, Volume, Holders, Top, Made; public bool Known; public DateTime? Born; }

    /// Everything shown about one token. Network runs on pool threads.
    internal static class CoinData
    {
        static readonly Dictionary<string, KeyValuePair<DateTime, List<double>>> Kept = new Dictionary<string, KeyValuePair<DateTime, List<double>>>();
        const string Letters = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";
        /// Exactly a Solana or an 0x address, nothing else: what is copied may be a key or a password, and only this is ever looked up.
        public static bool IsAddress(string s)
        {
            if (s.Length == 42 && s.StartsWith("0x", StringComparison.Ordinal)) return s.Skip(2).All(Uri.IsHexDigit); if (s.Length < 32 || s.Length > 44) return false;
            return Bytes(s) != null;
        }
        /// The 32 bytes of a Solana address, or null.
        internal static byte[] Bytes(string s)
        {
            var n = BigInteger.Zero; foreach (var c in s) { var k = Letters.IndexOf(c); if (k < 0) return null; n = n * 58 + k; } var b = new List<byte>(); while (n > 0) { b.Add((byte)(n & 255)); n >>= 8; } b.AddRange(s.TakeWhile(c => c == '1').Select(c => (byte)0)); b.Reverse(); return b.Count == 32 ? b.ToArray() : null;
        }
        internal static string Text(byte[] b) { var n = new BigInteger(b.Reverse().Concat(new byte[] { 0 }).ToArray()); var s = ""; while (n > 0) { s = Letters[(int)(n % 58)] + s; n /= 58; } return new string('1', b.TakeWhile(x => x == 0).Count()) + s; }
        /// Null when no coin has that address.
        public static Task<TokenInfo> Token(string address) => Task.Run(() =>
        {
            var p = CoinService.Pairs(CoinService.Json(CoinService.Get("https://api.dexscreener.com/latest/dex/tokens/" + Uri.EscapeDataString(address)))).Where(x => CoinService.Is(x, address) && CoinService.Num(CoinService.At(x, "priceUsd")) != null).OrderByDescending(x => N(x, "liquidity", "usd") ?? 0).FirstOrDefault(); if (p == null) return null;
            var b = CoinService.At(p, "baseToken"); var born = CoinService.Num(CoinService.At(p, "pairCreatedAt")); return new TokenInfo
            {
                Coin = new Coin { Id = CoinService.At(b, "address") as string, Chain = CoinService.At(p, "chainId") as string ?? "", Symbol = CoinService.Cut(CoinService.At(b, "symbol")), Name = CoinService.Cut(CoinService.At(b, "name")) }, Pair = CoinService.At(p, "pairAddress") as string, Page = CoinService.At(p, "url") as string,
                Usd = CoinService.Num(CoinService.At(p, "priceUsd")).Value, Change = N(p, "priceChange", "h24"), Cap = CoinService.Num(CoinService.At(p, "marketCap")) ?? CoinService.Num(CoinService.At(p, "fdv")), Liquidity = N(p, "liquidity", "usd"), Volume = N(p, "volume", "h24"), Born = born == null ? (DateTime?)null : new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(born.Value)
            };
        });
        static double? N(object o, string a, string b) => CoinService.Num(CoinService.At(CoinService.At(o, a), b));
        /// Prices of the last day, oldest first. Kept for three minutes.
        public static async Task<List<double>> Day(Coin c, TokenInfo known = null)
        {
            KeyValuePair<DateTime, List<double>> k; if (Kept.TryGetValue(c.Key, out k) && DateTime.UtcNow - k.Key < TimeSpan.FromMinutes(3)) return k.Value;
            var l = string.IsNullOrEmpty(c.Chain) ? await Task.Run(() => Gecko(c.Id)) : await Pool(known ?? await Token(c.Id)); if (Kept.Count > 60) Kept.Clear(); Kept[c.Key] = new KeyValuePair<DateTime, List<double>>(DateTime.UtcNow, l); return l;
        }
        static List<double> Gecko(string id) => ((CoinService.At(CoinService.Json(CoinService.Get("https://api.coingecko.com/api/v3/coins/" + Uri.EscapeDataString(id) + "/market_chart?vs_currency=usd&days=1")), "prices") as object[]) ?? new object[0]).Select(x => CoinService.Num(((object[])x)[1]) ?? 0).ToList();
        static Task<List<double>> Pool(TokenInfo t) => Task.Run(() =>
        {
            if (t?.Pair == null) return new List<double>(); string net; switch (t.Coin.Chain) { case "ethereum": net = "eth"; break; case "polygon": net = "polygon_pos"; break; case "avalanche": net = "avax"; break; default: net = t.Coin.Chain; break; }
            var young = t.Born != null && DateTime.UtcNow - t.Born.Value < TimeSpan.FromHours(4); var json = CoinService.Json(CoinService.Get("https://api.geckoterminal.com/api/v2/networks/" + Uri.EscapeDataString(net) + "/pools/" + Uri.EscapeDataString(t.Pair) + "/ohlcv/minute?aggregate=" + (young ? "1&limit=240" : "15&limit=96")));
            return ((CoinService.At(CoinService.At(CoinService.At(json, "data"), "attributes"), "ohlcv_list") as object[]) ?? new object[0]).Select(x => CoinService.Num(((object[])x)[4]) ?? 0).Reverse().ToList();
        });
        public static string Big(double? v) { if (v == null) return "\u2013"; var c = CultureInfo.CurrentCulture; var x = v.Value; return "$" + (x >= 1e9 ? (x / 1e9).ToString("0.0", c) + "B" : x >= 1e6 ? (x / 1e6).ToString("0.0", c) + "M" : x >= 1e3 ? (x / 1e3).ToString("0.0", c) + "K" : x.ToString("0", c)); }
        /// Axiom for the chains it has, else the page at DexScreener. Only opens the page.
        public static string PageOf(TokenInfo t) { var on = t.Coin.Chain == "solana" ? "sol" : t.Coin.Chain == "bsc" ? "bnb" : null; return on != null && t.Pair != null ? "https://axiom.trade/meme/" + Uri.EscapeDataString(t.Pair) + "?chain=" + on : "https://dexscreener.com/" + Uri.EscapeDataString(t.Coin.Chain) + "/" + Uri.EscapeDataString(t.Pair ?? t.Coin.Id); }
    }

    internal sealed class PriceLine : FrameworkElement
    {
        List<double> _p = new List<double>(); public void Show(List<double> p) { _p = p ?? new List<double>(); InvalidateVisual(); }
        protected override void OnRender(DrawingContext d)
        {
            var t = Theme.Current; double w = ActualWidth, h = ActualHeight; if (_p.Count < 2) return; double lo = _p.Min(), hi = _p.Max(), span = hi - lo; double Y(double v) => span <= 0 ? h / 2 : 2 + (h - 4) * (1 - (v - lo) / span);
            var start = Math.Round(Y(_p[0])) + .5; d.DrawLine(new Pen(t.EdgeB, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) }, new Point(0, start), new Point(w, start));
            var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new Point(0, Y(_p[0])), false, false); for (var i = 1; i < _p.Count; i++) c.LineTo(new Point(w * i / (_p.Count - 1), Y(_p[i])), true, true); } g.Freeze(); d.DrawGeometry(null, new Pen(t.AccentB, 1.75) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
    }

    /// The last day of the coin under the pointer.
    internal sealed class CoinChart : ToolWindow
    {
        const double W = 324, H = 148; Border _steps; readonly DispatcherTimer _rest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) }, _leave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) }; Coin _coin; double _x, _y; int _ask; PriceLine _line; CandleView _candles; TextBlock _span, _name, _low, _high, _note; readonly SolTicks _ticks = new SolTicks();
        public CoinChart() : base(false, Elevation.Panel, 14, "Coin chart") { _rest.Tick += (s, e) => { _rest.Stop(); Open(); }; _leave.Tick += (s, e) => { _leave.Stop(); _ticks.Stop(); Vanish(false); }; _ticks.Came += Live; ChartStep.Changed += () => { if (IsOpen && SolTicks.Live(_coin)) Open(); }; MouseEnter += (s, e) => _leave.Stop(); MouseLeave += (s, e) => Away(); MouseWheel += (s, e) => { if (SolTicks.Live(_coin)) ChartStep.Move(e.Delta); }; Rebuild(); }
        /// The times to choose from, for coins with live candles.
        void Steps() { _steps.Child = _coin != null && SolTicks.Live(_coin) ? CoinCard.Steps(Theme.Current) : null; }
        /// Physical pixels: middle of the coin and the lower edge of the bar.
        public void Over(Coin c, double x, double y) { if (!Settings.Current.CoinHover) return; _leave.Stop(); _coin = c; _x = x; _y = y; if (IsOpen) Open(); else { _rest.Stop(); _rest.Start(); } }
        public void Away() { _rest.Stop(); _leave.Stop(); _leave.Start(); }
        protected override void Lay() { double s; var m = MonitorAt(_x, _y - 4, out s).rcMonitor; Fit(Clamp(_x - W * s / 2, m.Left + 8 * s, m.Right - (W + 8) * s), _y + 8 * s, W, SolTicks.Live(_coin) ? H + 34 : H, s); }
        protected override UIElement Build()
        {
            var t = Theme.Current; _name = Ui.Text("", t.InkB, 13, FontWeights.SemiBold); _span = Ui.Text("", t.SubB, 12); _span.HorizontalAlignment = HorizontalAlignment.Right; _candles = new CandleView { Height = 68, Margin = new Thickness(0, 10, 0, 10) }; _line = new PriceLine { Height = 68, Margin = new Thickness(0, 10, 0, 10) }; _note = Ui.Text("", t.SubB, 13); _note.HorizontalAlignment = HorizontalAlignment.Center;
            _steps = new Border { Margin = new Thickness(0, 8, 0, 0) }; Steps(); _low = Ui.Text("", t.SubB, 12); _high = Ui.Text("", t.SubB, 12); _high.HorizontalAlignment = HorizontalAlignment.Right; _name.MaxWidth = 140; _name.HorizontalAlignment = HorizontalAlignment.Left;
            return new Border { Background = t.GlassB, CornerRadius = new CornerRadius(13), Padding = new Thickness(16, 12, 16, 12), Child = new StackPanel { Children = { new Grid { Children = { _name, _span } }, new Grid { Children = { _line, _candles, _note } }, new Grid { Children = { _low, _high } }, _steps } } };
        }
        async void Open()
        {
            var c = _coin; var ask = ++_ask; _name.Text = c.Name.Length > 0 ? c.Name : c.Symbol; _low.Text = _high.Text = ""; _line.Show(null); _candles.Show(null); _note.Text = "Loading"; var live = SolTicks.Live(c); _span.Text = live ? ChartStep.Words(ChartStep.Now) : "Last 24 hours"; _ticks.Stop(); Steps(); Appear(); if (live) { _ticks.Start(c); return; } Day(c, ask);
        }
        async void Day(Coin c, int ask)
        {
            List<double> p = null; try { p = await CoinData.Day(c); } catch (Exception x) { Log.Write("coin chart: " + x.GetType().Name); }
            if (ask != _ask) return; var ok = p != null && p.Count > 1; _note.Text = ok ? "" : p == null ? "Could not be reached" : "No chart yet"; if (!ok) return; _line.Show(p); _span.Text = "Last 24 hours"; _low.Text = "Low " + CoinService.Price(p.Min()); _high.Text = "High " + CoinService.Price(p.Max());
        }
        void Live(List<Candle> c)
        {
            if (!IsOpen) { _ticks.Stop(); return; } var cap = SolTicks.Has(_coin); if (c == null && !cap) { _ticks.Stop(); Day(_coin, _ask); return; } string Say(double v) => cap ? SolTicks.Text(v) : CoinService.Price(v); _candles.Show(c); _note.Text = c == null ? "No chart right now" : ""; _span.Text = ChartStep.Words(ChartStep.Now); _name.Text = _coin.Name.Length > 0 ? _coin.Name : _coin.Symbol;
            _low.Text = c == null ? "" : "Low " + Say(c.Min(x => x.L)); _high.Text = c == null ? "" : "High " + Say(c.Max(x => x.H));
        }
        protected override void OnClosed(EventArgs e) { _ticks.Stop(); _rest.Stop(); _leave.Stop(); base.OnClosed(e); }
    }

    /// Comes when a coin's address was copied, and leaves by itself.
    internal sealed class CoinCard : ToolWindow
    {
        const double W = 340; static readonly int[] Waits = { 700, 1000, 1500, 2000, 3000, 4000, 5000 }; readonly ClipboardWorker _clip = new ClipboardWorker(() => new WindowsClipboard()); readonly DispatcherTimer _stay = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) }; readonly SolTicks _ticks = new SolTicks();
        bool _on; int _ask; TokenInfo _t; PriceLine _line; CandleView _candles; TextBlock _none, _price; Native.POINT _at; public event Action RecentRequested;
        public CoinCard() : base(false, Elevation.Panel, 16, "Copied coin")
        {
            _stay.Tick += (s, e) => { if (!IsMouseOver) { _stay.Stop(); Vanish(false); } }; _ticks.Came += Live; ChartStep.Changed += () => { if (IsOpen && _t != null && SolTicks.Has(_t.Coin)) { Rebuild(); _ticks.Start(_t.Coin); } }; Rebuild();
        }
        bool ByCap => _t != null && SolTicks.Has(_t.Coin);
        void Live(List<Candle> c) { if (!IsOpen || _t == null) { _ticks.Stop(); return; } _candles.Show(c); _none.Text = c == null ? "No trades yet" : ""; if (c != null) _price.Text = SolTicks.Text(c[c.Count - 1].C); }
        public void Follow() { var on = Settings.Current.CoinPaste && !GameMode.Active; if (on == _on) return; _on = on; if (on) _clip.Listen(d => { if (d.Kind != ClipKind.Text) return; var s = d.Text.Trim(); if (s.Length <= 44 && CoinData.IsAddress(s)) Dispatcher.BeginInvoke(new Action(() => { if (_on && !WindowTracker.FullScreenOn(0)) LookUp(s, true); })); }); else { _clip.Listen(null); _ask++; Vanish(false); } }
        /// From a list of ours.
        public void Show(string address) => LookUp(address, false);
        /// Both sources are asked at once and the first that knows the coin is shown. A coin made seconds ago may be unknown to both, so it asks again for a while.
        async void LookUp(string address, bool copied)
        {
            var ask = ++_ask; TokenInfo t = null; Task<TokenInfo> dex = null; var sol = !address.StartsWith("0x", StringComparison.Ordinal);
            for (var n = 0; ; n++)
            {
                dex = Quiet_(CoinData.Token(address)); var first = sol ? Quiet_(Jupiter.Token(address)) : dex; var one = await Task.WhenAny(first, dex); t = one.Result ?? await (one == first ? dex : first); if (ask != _ask) return; if (t != null) break;
                if (n == Waits.Length) return; await Task.Delay(Waits[n]); if (ask != _ask) return;
            }
            if (copied) CoinHistory.Note(t); _t = t; Native.GetCursorPos(out _at); _ticks.Stop(); Rebuild(); Appear(); _stay.Stop(); _stay.Start(); if (ByCap) _ticks.Start(t.Coin);
            if (t.Pair == null) { var more = await dex; if (ask != _ask) return; t.Pair = more?.Pair; } if (ByCap) return;
            List<double> p = null; try { p = await CoinData.Day(t.Coin, t); } catch (Exception x) { Log.Write("coin card chart: " + x.GetType().Name); } if (ask != _ask) return; _line.Show(p); _none.Text = p != null && p.Count > 1 ? "" : "No chart yet";
        }
        static async Task<TokenInfo> Quiet_(Task<TokenInfo> t) { try { return await t; } catch (Exception x) { Log.Write("coin card: " + x.GetType().Name); return null; } }
        protected override void Lay() { double s; var m = MonitorAt(_at.X, _at.Y, out s).rcWork; Fit(m.Right - (W + 12) * s, m.Top + 12 * s, W, ByCap ? 340 : 256, s); }
        protected override UIElement Build()
        {
            var t = Theme.Current; var i = _t; _candles = new CandleView { Height = 72, Margin = new Thickness(0, 12, 0, 12) }; _line = new PriceLine { Height = 56, Margin = new Thickness(0, 12, 0, 12) }; _none = Ui.Text("", t.SubB, 13); _none.HorizontalAlignment = HorizontalAlignment.Center; if (i == null) return new Grid();
            var name = Ui.Text(i.Coin.Name, t.InkB, 14, FontWeights.SemiBold); name.MaxWidth = 160; var sym = Ui.Text(i.Coin.Symbol, t.SubB, 13); sym.Margin = new Thickness(6, 0, 0, 0); sym.MaxWidth = 70;
            var close = ToolButton.Make("m6 6 12 12M18 6 6 18", "Close", () => Vanish(false), 28); var recent = ToolButton.Make("M4 12a8 8 0 1 0 16 0a8 8 0 1 0 -16 0zM12 8v4.500l3 1.500", "Recent coins", () => RecentRequested?.Invoke(), 28); var ends = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, -4, -8, 0), Children = { recent, close } };
            var head = new Grid { Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { name, sym } }, ends } }; var price = _price = CoinItem.Digits(Ui.Text(ByCap ? SolTicks.Text(i.Cap) : CoinService.Price(i.Usd), t.InkB, 20, FontWeights.SemiBold)); var change = Ui.Text((ByCap ? "market cap  " : "") + (i.Change == null ? "" : CoinService.Percent(i.Change.Value) + " in 24 h"), t.SubB, 13); change.Margin = new Thickness(8, 0, 0, 2); change.VerticalAlignment = VerticalAlignment.Bottom;
            var facts = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 }; void Fact(string a, string v) { facts.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 0, 8), Children = { Ui.Text(a, t.SubB, 12), Ui.Text(v, t.InkB, 13) } }); }
            if (!ByCap) Fact("Market cap", CoinData.Big(i.Cap)); Fact("Liquidity", CoinData.Big(i.Liquidity)); Fact("Volume 24 h", CoinData.Big(i.Volume)); if (ByCap) { Fact("Age", i.Born == null ? "\u2013" : Age(DateTime.UtcNow - i.Born.Value)); Fact("Holders", i.Holders == null ? "\u2013" : i.Holders.Value.ToString("N0")); Fact("Top 10 hold", i.Top == null ? "\u2013" : i.Top.Value.ToString("0") + "%"); Fact("Coins by dev", i.Made == null ? "\u2013" : i.Made.Value.ToString("N0")); }
            PanelButton B(string s, Action a) { var b = new PanelButton(8, s) { Height = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Center, Background = t.HoverB, Content = Ui.Text(s, t.InkB, 13) }; b.Click += (x, e) => a(); return b; }
            var foot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) }; foot.Children.Add(B(i.Coin.Chain == "solana" || i.Coin.Chain == "bsc" ? "Open in Axiom" : "Open in DexScreener", () => { Vanish(false); AppCatalog.Open(CoinData.PageOf(i)); }));
            foot.Children.Add(B("Alert", () => { Vanish(false); CoinItem.AlertRequested?.Invoke(i.Coin); }));
            if (CoinService.Chosen.All(c => c.Key != i.Coin.Key) && CoinService.Chosen.Count < CoinService.Most) foot.Children.Add(B("Add to the bar", () => { Settings.Current.Coins = CoinService.Chosen.Concat(new[] { i.Coin }).ToList(); Settings.Apply(); Vanish(false); }));
            var all = new StackPanel { Children = { head, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Children = { price, change } }, new Grid { Children = { ByCap ? (UIElement)_candles : _line, _none } } } }; if (ByCap) all.Children.Add(Steps(t)); all.Children.Add(facts); all.Children.Add(foot);
            AutomationProperties.SetName(this, i.Coin.Name + " " + price.Text); return new Border { Background = t.GlassB, CornerRadius = new CornerRadius(15), Padding = new Thickness(16, 14, 16, 14), Child = all };
        }
        internal static UIElement Steps(Theme t)
        {
            var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(-6, 0, -6, 12) }; var now = ChartStep.Now; var all = ChartStep.Usual.ToList(); if (!all.Contains(now)) { all.Add(now); all.Sort(); }
            foreach (var x in all) { var one = x; var b = new PanelButton(6, ChartStep.Words(x)) { Height = 26, HorizontalContentAlignment = HorizontalAlignment.Center, Content = Ui.Text(ChartStep.Text(x), x == now ? t.InkB : t.SubB, 12, x == now ? FontWeights.SemiBold : FontWeights.Normal) }; if (x == now) { b.Background = t.HoverB; b.MouseLeave += (s, e) => b.Background = t.HoverB; AutomationProperties.SetItemStatus(b, "Chosen"); } b.Click += (s, e) => ChartStep.Set(one); g.Children.Add(b); } return g;
        }
        static string Age(TimeSpan a) => a.TotalMinutes < 1 ? Math.Max(0, (int)a.TotalSeconds) + " s" : a.TotalHours < 1 ? (int)a.TotalMinutes + " min" : a.TotalDays < 1 ? (int)a.TotalHours + " h" : a.TotalDays < 60 ? (int)a.TotalDays + " days" : a.TotalDays < 730 ? (int)(a.TotalDays / 30.4) + " months" : (int)(a.TotalDays / 365) + " years";
        protected override void OnClosed(EventArgs e) { _ticks.Stop(); _stay.Stop(); _ask++; _on = false; _clip.Listen(null); _clip.Dispose(); base.OnClosed(e); }
    }
}
