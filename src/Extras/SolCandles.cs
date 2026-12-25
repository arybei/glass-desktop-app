using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    internal struct Candle { public long T; public double O, H, L, C; }

    /// Market cap of a Solana token in dollars, or the price of a large coin from Binance's public data, in the steps of ChartStep, live while it runs. Jupiter has some of them; the others are put together from smaller ones. UI thread.
    internal sealed class SolTicks
    {
        const int Shown = 72; readonly DispatcherTimer _again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; readonly SortedDictionary<long, Candle> _all = new SortedDictionary<long, Candle>(); Coin _coin; int _ask, _step = 5; bool _busy;
        /// Null when there is nothing to show.
        public event Action<List<Candle>> Came;
        public SolTicks() { _again.Tick += (s, e) => { if (!_busy) Load(false); }; }
        public const string Sol = "So11111111111111111111111111111111111111112";
        public static bool Has(Coin c) => c != null && c.Chain == "solana" && c.Id != Sol;
        static readonly Dictionary<string, string> Large = new Dictionary<string, string> { { "bitcoin", "BTC" }, { "ethereum", "ETH" }, { "solana", "SOL" }, { "ripple", "XRP" }, { "binancecoin", "BNB" }, { "dogecoin", "DOGE" }, { "hyperliquid", "HYPE" } };
        static string Pair(Coin c) { string s; return c == null ? null : c.Id == Sol ? "SOLUSDT" : string.IsNullOrEmpty(c.Chain) && Large.TryGetValue(c.Id ?? "", out s) ? s + "USDT" : null; }
        /// True when there are live candles, by market cap (Has) or by price.
        public static bool Live(Coin c) => Has(c) || Pair(c) != null;
        public void Start(Coin c) { Stop(); _coin = c; _step = ChartStep.Now; Load(true); _again.Start(); }
        public void Stop() { _again.Stop(); _ask++; _busy = false; _all.Clear(); }
        async void Load(bool all)
        {
            var ask = _ask; _busy = true; List<Candle> got = null; var coin = _coin; var pair = Has(coin) ? null : Pair(coin); var from = ChartStep.Base(_step); if (pair != null && from.Key < 60) from = ChartStep.Base(1); var each = _step / from.Key; var n = all ? Math.Min(pair != null ? 3000 : 2000, (Shown + 1) * each) : from.Key == 1 ? 30 : 3; try { got = await Task.Run(() => pair != null ? Prices(pair, n, from) : Read(coin.Id, n, from.Value)); } catch (Exception x) { Log.Write("candles: " + x.GetType().Name); } if (ask != _ask) return; _busy = false;
            if (got != null) foreach (var c in got) _all[c.T] = c; else if (_all.Count > 0) return; while (_all.Count > 3000) _all.Remove(_all.Keys.First()); var five = Join(_all.Values, _step); Came?.Invoke(five.Count > 1 ? five : null);
        }
        /// At most a thousand at a time, so more are asked for side by side.
        static List<Candle> Prices(string pair, int n, KeyValuePair<int, string> from)
        {
            var name = from.Value.Split('_')[0] + char.ToLowerInvariant(from.Value.Split('_')[1][0]); var now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; double N(object o) => double.Parse(Convert.ToString(o, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            var parts = Enumerable.Range(0, (n + 999) / 1000).Select(i => Task.Run(() => CoinService.Json(CoinService.Get("https://data-api.binance.vision/api/v3/klines?symbol=" + pair + "&interval=" + name + "&limit=" + Math.Min(1000, n - i * 1000) + (i == 0 ? "" : "&endTime=" + (now - i * 1000000L * from.Key)))) as object[] ?? new object[0])).ToArray();
            Task.WaitAll(parts); return parts.SelectMany(p => p.Result).OfType<object[]>().Select(c => new Candle { T = (long)N(c[0]) / 1000, O = N(c[1]), H = N(c[2]), L = N(c[3]), C = N(c[4]) }).ToList();
        }
        static List<Candle> Read(string mint, int n, string step)
        {
            var now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; var l = CoinService.At(CoinService.Json(CoinService.Get("https://datapi.jup.ag/v2/charts/" + Uri.EscapeDataString(mint) + "?interval=" + step + "&type=mcap&quote=usd&candles=" + n + "&to=" + now)), "candles") as object[] ?? new object[0]; double N(object c, string k) => CoinService.Num(CoinService.At(c, k)) ?? 0;
            return l.Select(c => new Candle { T = (long)N(c, "time"), O = N(c, "open"), H = N(c, "high"), L = N(c, "low"), C = N(c, "close") }).Where(c => c.T > 0 && c.C > 0).ToList();
        }
        internal static List<Candle> Join(IEnumerable<Candle> one, int step) { var l = one.GroupBy(c => c.T / step).Select(g => new Candle { T = g.Key * step, O = g.First().O, C = g.Last().C, H = g.Max(c => c.H), L = g.Min(c => c.L) }).ToList(); return l.Skip(Math.Max(0, l.Count - Shown)).ToList(); }
        /// $890.7K
        public static string Text(double? v) { if (v == null) return "\u2013"; var c = CultureInfo.CurrentCulture; var x = v.Value; return "$" + (x >= 1e9 ? (x / 1e9).ToString("0.00", c) + "B" : x >= 1e6 ? (x / 1e6).ToString("0.00", c) + "M" : x >= 1e3 ? (x / 1e3).ToString("0.0", c) + "K" : x.ToString("0", c)); }
    }

    internal sealed class CandleView : FrameworkElement
    {
        static readonly Brush Up = Theme.B(Color.FromRgb(38, 160, 105)), Down = Theme.B(Color.FromRgb(214, 72, 68)); List<Candle> _c;
        public void Show(List<Candle> c) { _c = c; InvalidateVisual(); }
        protected override void OnRender(DrawingContext d)
        {
            if (_c == null || _c.Count < 2) return; double w = ActualWidth, h = ActualHeight, lo = _c.Min(c => c.L), hi = _c.Max(c => c.H), span = hi - lo; double Y(double v) => span <= 0 ? h / 2 : 1 + (h - 2) * (1 - (v - lo) / span);
            var step = w / Math.Max(24, _c.Count); var body = Math.Max(1, step * .68); var from = w - step * _c.Count;
            for (var i = 0; i < _c.Count; i++) { var c = _c[i]; var b = c.C >= c.O ? Up : Down; var x = from + step * (i + .5); double top = Y(Math.Max(c.O, c.C)), low = Y(Math.Min(c.O, c.C)); d.DrawRectangle(b, null, new Rect(x - .5, Y(c.H), 1, Math.Max(1, Y(c.L) - Y(c.H)))); d.DrawRectangle(b, null, new Rect(x - body / 2, top, body, Math.Max(1, low - top))); }
            var last = Math.Round(Y(_c[_c.Count - 1].C)) + .5; d.DrawLine(new Pen(Theme.Current.EdgeB, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) }, new Point(0, last), new Point(w, last));
        }
    }
}
