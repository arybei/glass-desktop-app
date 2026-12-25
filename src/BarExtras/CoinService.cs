using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// A coin the user chose. With a chain it is a token looked up by its address at DexScreener, else a coin at CoinGecko.
    public sealed class Coin { public string Id { get; set; } = ""; public string Chain { get; set; } = ""; public string Symbol { get; set; } = ""; public string Name { get; set; } = ""; internal string Key => Chain + "|" + Id; }
    internal sealed class CoinPrice { public double Usd; public double? Change, Cap; public DateTime At; public string Text => Cap != null ? SolTicks.Text(Cap) : CoinService.Price(Usd); }

    /// Prices for the top bar, only to look at. No timer and no traffic unless somebody watches and a coin is chosen. UI thread.
    internal sealed class CoinService
    {
        internal const int Most = 6; internal static readonly TimeSpan Every = TimeSpan.FromSeconds(30), StaleAfter = TimeSpan.FromMinutes(5);
        internal static readonly CoinService Shared = new CoinService(); internal static Func<string, string> Get = WeatherService.Get;
        internal event Action Changed; readonly Dictionary<string, CoinPrice> _now = new Dictionary<string, CoinPrice>(); DispatcherTimer _timer; int _users, _failed; bool _busy; string _key; DateTime _last;
        public static List<Coin> Chosen => (Settings.Current.Coins ?? new List<Coin>()).Where(c => c != null && !string.IsNullOrEmpty(c.Id)).Take(Most).ToList();
        public CoinPrice Of(Coin c) { CoinPrice p; return _now.TryGetValue(c.Key, out p) ? p : null; } internal bool RunningForTest => _timer != null && _timer.IsEnabled;

        public void Start() { if (_users++ == 0) { if (_timer == null) { _timer = new DispatcherTimer(DispatcherPriority.Background); _timer.Tick += (s, e) => Load(); } Settings.Changed += Look; _key = null; } Look(); }
        public void Stop() { if (--_users > 0) return; Settings.Changed -= Look; _timer.Stop(); }
        void Look()
        {
            var key = string.Join(",", Chosen.Select(c => c.Key)); if (key == _key) return; _key = key; _timer.Stop(); if (key.Length == 0) return; _timer.Interval = Every; _timer.Start();
            if (Chosen.Any(c => Of(c) == null) || DateTime.UtcNow - _last > Every) Load();
        }
        async void Load()
        {
            if (_busy) return; _busy = true; var want = Chosen; var asked = _key; Dictionary<string, CoinPrice> got = null; try { got = await Task.Run(() => Fetch(want)); } catch (Exception x) { Log.Write("coins: " + x.GetType().Name); } finally { _busy = false; }
            _last = DateTime.UtcNow; if (got != null) foreach (var p in got) _now[p.Key] = p.Value; _failed = got == null || got.Count == 0 ? Math.Min(4, _failed + 1) : 0;
            if (_users == 0) return; _timer.Interval = TimeSpan.FromSeconds(Every.TotalSeconds * (1 << _failed)); Changed?.Invoke(); if (asked != _key) Load();
        }

        // ---- network, on pool threads
        internal static void Coinbase(Coin c, Dictionary<string, CoinPrice> r)
        {
            var s = c.Id == "bitcoin" ? "BTC" : c.Id == "ethereum" ? "ETH" : c.Id == "ripple" ? "XRP" : c.Id == "dogecoin" ? "DOGE" : null; if (s == null) return;
            try { var j = Json(Get("https://api.exchange.coinbase.com/products/" + s + "-USD/stats")); var last = Num(At(j, "last")); var open = Num(At(j, "open")); if (last > 0) r[c.Key] = new CoinPrice { Usd = last.Value, Change = open > 0 ? (last - open) / open * 100 : null, At = DateTime.UtcNow }; } catch (Exception x) { Log.Write("coins, second source: " + x.GetType().Name); }
        }
        internal static Dictionary<string, CoinPrice> Fetch(List<Coin> want)
        {
            var r = new Dictionary<string, CoinPrice>(); var plain = want.Where(c => string.IsNullOrEmpty(c.Chain)).ToList(); Exception bad = null;
            // CoinGecko refuses often. SOL is at Jupiter anyway, the large ones are at Coinbase too.
            var own = plain.FirstOrDefault(c => c.Id == "solana"); if (own != null) try { TokenInfo t; if (Jupiter.Of(new[] { SolTicks.Sol }).TryGetValue(SolTicks.Sol, out t) && t.Usd > 0) { r[own.Key] = new CoinPrice { Usd = t.Usd, Change = t.Change, At = DateTime.UtcNow }; plain.Remove(own); } } catch (Exception) { }
            if (plain.Count > 0) try { ParseGecko(Get("https://api.coingecko.com/api/v3/simple/price?vs_currencies=usd&include_24hr_change=true&ids=" + Uri.EscapeDataString(string.Join(",", plain.Select(c => c.Id)))), r); } catch (Exception x) { bad = x; foreach (var c in plain) Coinbase(c, r); }
            var sol = want.Where(SolTicks.Has).ToList(); if (sol.Count > 0) try { var got = Jupiter.Of(sol.Select(c => c.Id)); foreach (var c in sol) { TokenInfo t; if (got.TryGetValue(c.Id, out t) && t.Usd > 0) r[c.Key] = new CoinPrice { Usd = t.Usd, Change = t.Change, Cap = t.Cap, At = DateTime.UtcNow }; } } catch (Exception x) { bad = x; }
            foreach (var g in want.Where(c => !string.IsNullOrEmpty(c.Chain) && !r.ContainsKey(c.Key)).GroupBy(c => c.Chain)) try { ParseDex(Get("https://api.dexscreener.com/tokens/v1/" + Uri.EscapeDataString(g.Key) + "/" + string.Join(",", g.Select(c => Uri.EscapeDataString(c.Id)))), g.ToList(), r); } catch (Exception x) { bad = x; }
            if (r.Count == 0 && bad != null) throw bad; return r;
        }
        /// Market caps by Coin.Key. Pool thread.
        internal static Dictionary<string, double> Caps(List<Coin> want)
        {
            var r = new Dictionary<string, double>(); var sol = want.Where(c => c.Chain == "solana").Select(c => c.Id).ToList(); if (sol.Count > 0) foreach (var t in Jupiter.Of(sol).Values) if (t.Cap > 0) r[t.Coin.Key] = t.Cap.Value;
            foreach (var g in want.Where(c => c.Chain != "solana").GroupBy(c => c.Chain)) { var l = g.ToList(); for (var i = 0; i < l.Count; i += 30) { var part = l.Skip(i).Take(30).ToList(); var all = Pairs(Json(Get("https://api.dexscreener.com/tokens/v1/" + Uri.EscapeDataString(g.Key) + "/" + string.Join(",", part.Select(c => Uri.EscapeDataString(c.Id)))))); foreach (var c in part) { var best = all.Where(p => Is(p, c.Id)).OrderByDescending(p => Num(At(At(p, "liquidity"), "usd")) ?? 0).FirstOrDefault(); var cap = Num(At(best, "marketCap")) ?? Num(At(best, "fdv")); if (cap > 0) r[c.Key] = cap.Value; } } } return r;
        }
        internal static object Json(string s) => new JavaScriptSerializer { MaxJsonLength = 20000000 }.DeserializeObject(s);
        internal static object At(object o, string k) { object v; return o is Dictionary<string, object> d && d.TryGetValue(k, out v) ? v : null; }
        internal static double? Num(object o) { if (o == null) return null; double v; return o is string s ? double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : (double?)null : Convert.ToDouble(o, CultureInfo.InvariantCulture); }
        internal static void ParseGecko(string json, Dictionary<string, CoinPrice> to) { foreach (var c in (Dictionary<string, object>)Json(json)) { var p = Num(At(c.Value, "usd")); if (p != null) to["|" + c.Key] = new CoinPrice { Usd = p.Value, Change = Num(At(c.Value, "usd_24h_change")), At = DateTime.UtcNow }; } }
        /// A token trades in many places; the one with the most money in it has the price that counts.
        internal static void ParseDex(string json, List<Coin> want, Dictionary<string, CoinPrice> to)
        {
            var all = Pairs(Json(json)); foreach (var c in want) { var best = all.Where(p => Is(p, c.Id) && Num(At(p, "priceUsd")) != null).OrderByDescending(p => Num(At(At(p, "liquidity"), "usd")) ?? 0).FirstOrDefault(); if (best != null) to[c.Key] = new CoinPrice { Usd = Num(At(best, "priceUsd")).Value, Change = Num(At(At(best, "priceChange"), "h24")), Cap = SolTicks.Has(c) ? Num(At(best, "marketCap")) ?? Num(At(best, "fdv")) : null, At = DateTime.UtcNow }; }
        }
        internal static bool Is(object pair, string address) { var a = At(At(pair, "baseToken"), "address") as string; return string.Equals(a, address, address.StartsWith("0x") ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal); }
        internal static List<object> Pairs(object o) => ((o as object[]) ?? At(o, "pairs") as object[] ?? new object[0]).ToList();
        internal static bool IsAddress(string s) => s.Length >= 32 && s.Length <= 90 && s.All(c => c < 128 && char.IsLetterOrDigit(c) || c == ':' || c == '_');

        /// By name at CoinGecko; a token of its own only by its address, since anybody can take a name.
        public static Task<List<Coin>> Find(string text) => Task.Run(() =>
        {
            text = (text ?? "").Trim(); if (text.Length == 0 || text.Length > 100) return new List<Coin>();
            if (!IsAddress(text))
            {
                // The Solana tokens Jupiter has checked come with their address, so that they get market cap and candles.
                var checkd = Task.Run(() => { try { return Jupiter.Search(text).Where(t => t.Known && t.Coin.Id != SolTicks.Sol).Take(3).Select(t => t.Coin).ToList(); } catch (Exception x) { Log.Write("coin search: " + x.GetType().Name); return new List<Coin>(); } });
                List<Coin> named; try { named = ParseSearch(Get("https://api.coingecko.com/api/v3/search?query=" + Uri.EscapeDataString(text))); } catch (Exception) { if (checkd.Result.Count == 0) throw; named = new List<Coin>(); }
                return named.Where(c => Majors.Contains(c.Id) || checkd.Result.All(k => !string.Equals(k.Symbol, c.Symbol, StringComparison.OrdinalIgnoreCase))).Concat(checkd.Result).Take(6).ToList();
            }
            if (CoinData.IsAddress(text) && !text.StartsWith("0x")) { var t = Jupiter.Token(text).Result; if (t != null) return new List<Coin> { t.Coin }; }
            return Pairs(Json(Get("https://api.dexscreener.com/latest/dex/tokens/" + Uri.EscapeDataString(text)))).Where(p => Is(p, text)).OrderByDescending(p => Num(At(At(p, "liquidity"), "usd")) ?? 0).GroupBy(p => At(p, "chainId") as string).Take(3).Select(g => new Coin { Id = At(At(g.First(), "baseToken"), "address") as string, Chain = g.Key, Symbol = Cut(At(At(g.First(), "baseToken"), "symbol")), Name = Cut(At(At(g.First(), "baseToken"), "name")) }).ToList();
        });
        static readonly HashSet<string> Majors = new HashSet<string> { "bitcoin", "ethereum", "solana", "ripple", "binancecoin", "dogecoin", "hyperliquid", "cardano", "tron", "avalanche-2", "sui", "litecoin", "chainlink" };
        internal static string Cut(object o) { var s = (o as string ?? "").Trim(); return s.Length > 24 ? s.Substring(0, 24) : s; }
        internal static List<Coin> ParseSearch(string json) => ((At(Json(json), "coins") as object[]) ?? new object[0]).Take(5).Select(c => new Coin { Id = At(c, "id") as string, Symbol = Cut(At(c, "symbol")), Name = Cut(At(c, "name")) }).Where(c => c.Id != null).ToList();

        // ---- text
        /// Four digits that matter; many zeros are counted, as traders write them: 0.0₅1974.
        internal static string Price(double v)
        {
            var c = CultureInfo.CurrentCulture; if (v >= 1000) return "$" + v.ToString("N0", c); if (v >= 1) return "$" + v.ToString("0.00", c); if (v >= .001) return "$" + v.ToString("0.0000", c); if (v <= 0) return "$0";
            var zeros = (int)Math.Floor(-Math.Log10(v)); var digits = (long)Math.Round(v * Math.Pow(10, zeros + 4)); if (digits >= 10000) { digits /= 10; zeros--; } return "$0" + c.NumberFormat.NumberDecimalSeparator + "0" + string.Concat(zeros.ToString().Select(d => (char)('\u2080' + d - '0'))) + digits;
        }
        internal static string Percent(double v) => (v < 0 ? "\u2212" : "+") + Math.Abs(v).ToString(Math.Abs(v) >= 100 ? "N0" : "0.0", CultureInfo.CurrentCulture) + "%";
    }
}
