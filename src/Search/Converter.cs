using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// "10 miles in km", "5 sol in usd", "$20 to eur". Money uses CoinGecko's rates, asked for only when somebody types a sum of money; the
    /// sum itself stays here. UI thread.
    internal static class Converter
    {
        static readonly Dictionary<string, KeyValuePair<string, double>> Units = new Dictionary<string, KeyValuePair<string, double>>(); static readonly Dictionary<string, string> Short = new Dictionary<string, string>();
        static void U(string kind, string shown, double size, string names) { foreach (var n in names.Split(',')) { Units[n] = new KeyValuePair<string, double>(kind, size); Short[n] = shown; } }
        static Converter()
        {
            U("length", "mm", .001, "mm,millimeter,millimeters,millimetre,millimetres"); U("length", "cm", .01, "cm,centimeter,centimeters,centimetre,centimetres"); U("length", "m", 1, "m,meter,meters,metre,metres"); U("length", "km", 1000, "km,kilometer,kilometers,kilometre,kilometres"); U("length", "in", .0254, "in,inch,inches,\""); U("length", "ft", .3048, "ft,foot,feet"); U("length", "yd", .9144, "yd,yard,yards"); U("length", "miles", 1609.344, "mi,mile,miles");
            U("weight", "mg", 1e-6, "mg,milligram,milligrams"); U("weight", "g", .001, "g,gram,grams"); U("weight", "kg", 1, "kg,kilo,kilos,kilogram,kilograms"); U("weight", "t", 1000, "t,ton,tons,tonne,tonnes"); U("weight", "oz", .028349523125, "oz,ounce,ounces"); U("weight", "lb", .45359237, "lb,lbs,pound,pounds"); U("weight", "st", 6.35029318, "st,stone");
            U("volume", "ml", .001, "ml,milliliter,milliliters"); U("volume", "cl", .01, "cl"); U("volume", "dl", .1, "dl"); U("volume", "l", 1, "l,liter,liters,litre,litres"); U("volume", "gal", 3.785411784, "gal,gallon,gallons"); U("volume", "fl oz", .0295735295625, "fl oz,floz,fluid ounce,fluid ounces"); U("volume", "cups", .2365882365, "cup,cups"); U("volume", "tbsp", .01478676478125, "tbsp,tablespoon,tablespoons"); U("volume", "tsp", .00492892159375, "tsp,teaspoon,teaspoons"); U("volume", "pints", .473176473, "pint,pints");
            U("speed", "km/h", 1 / 3.6, "km/h,kmh,kph"); U("speed", "mph", .44704, "mph,mi/h"); U("speed", "m/s", 1, "m/s"); U("speed", "knots", .514444444444, "knot,knots,kn");
            U("time", "ms", .001, "ms,millisecond,milliseconds"); U("time", "s", 1, "s,sec,second,seconds"); U("time", "min", 60, "min,mins,minute,minutes"); U("time", "h", 3600, "h,hr,hrs,hour,hours"); U("time", "days", 86400, "d,day,days"); U("time", "weeks", 604800, "week,weeks"); U("time", "years", 31557600, "year,years");
            U("data", "B", 1, "b,byte,bytes"); U("data", "KB", 1e3, "kb"); U("data", "MB", 1e6, "mb"); U("data", "GB", 1e9, "gb"); U("data", "TB", 1e12, "tb"); U("data", "KiB", 1024, "kib"); U("data", "MiB", 1048576, "mib"); U("data", "GiB", 1073741824, "gib"); U("data", "TiB", 1099511627776, "tib"); U("data", "Mbit", 125e3, "mbit,mbits"); U("data", "Gbit", 125e6, "gbit,gbits");
            U("area", "m\u00B2", 1, "m2,m\u00B2,sqm,square meters,square metres"); U("area", "km\u00B2", 1e6, "km2,km\u00B2"); U("area", "ft\u00B2", .09290304, "ft2,ft\u00B2,sqft,square feet"); U("area", "ha", 1e4, "ha,hectare,hectares"); U("area", "acres", 4046.8564224, "acre,acres");
            U("angle", "\u00B0", Math.PI / 180, "deg,degree,degrees"); U("angle", "rad", 1, "rad,radians");
        }
        static readonly Dictionary<string, string> Heat = new Dictionary<string, string> { { "c", "C" }, { "\u00B0c", "C" }, { "celsius", "C" }, { "f", "F" }, { "\u00B0f", "F" }, { "fahrenheit", "F" }, { "k", "K" }, { "kelvin", "K" } };
        static readonly Dictionary<string, string> Money = new Dictionary<string, string> { { "$", "usd" }, { "dollar", "usd" }, { "dollars", "usd" }, { "\u20AC", "eur" }, { "euro", "eur" }, { "euros", "eur" }, { "\u00A3", "gbp" }, { "\u00A5", "jpy" }, { "yen", "jpy" }, { "bitcoin", "btc" }, { "ethereum", "eth" }, { "solana", "sol" } };
        // Coins the table of rates does not have. Their ids at CoinGecko.
        static readonly Dictionary<string, string> More = new Dictionary<string, string> { { "doge", "dogecoin" }, { "usdt", "tether" }, { "usdc", "usd-coin" }, { "ada", "cardano" }, { "trx", "tron" }, { "avax", "avalanche-2" }, { "sui", "sui" }, { "hype", "hyperliquid" }, { "pepe", "pepe" }, { "bonk", "bonk" }, { "wif", "dogwifcoin" }, { "jup", "jupiter-exchange-solana" }, { "ton", "the-open-network" }, { "shib", "shiba-inu" }, { "pump", "pump-fun" } };
        // Known before the first answer, so that ordinary words are never taken for money.
        static readonly HashSet<string> Codes = new HashSet<string>("btc eth ltc bch bnb xrp xlm link dot sol usd aed ars aud bdt bhd brl cad chf clp cny czk dkk eur gbp gel hkd huf idr ils inr jpy krw kwd lkr mxn myr ngn nok nzd php pkr pln rub sar sek sgd thb try twd uah vnd zar sats cop kes ron egp mad isk bgn".Split(' '));
        static Dictionary<string, double> _usd; static DateTime _at; static bool _busy, _bad; public static event Action Arrived;
        static readonly Regex Shape = new Regex(@"^(?<cur>[$\u20AC\u00A3\u00A5])?\s*(?<n>[-+]?[0-9(][0-9.,+\-*/() ]*?)\s*(?:(?<big>[kmb])(?:\s+|$|(?=\s+(?:in|to|as|=)\s)))?(?<from>[a-z\u00B0$\u20AC\u00A3\u00A5""][a-z0-9\u00B0\u00B2/ ]*?|)(?:\s+(?:in|to|as)\s+|\s*=\s*)(?<to>[a-z\u00B0$\u20AC\u00A3\u00A5""][a-z0-9\u00B0\u00B2/ ]*)$", RegexOptions.CultureInvariant);

        /// shown: the whole line; copied: only the number. Copied is null while the rates are on their way.
        public static bool Try(string text, out string shown, out string info, out string copied)
        {
            shown = info = copied = null; if (text.Length > 80 || !text.Any(char.IsDigit)) return false; var m = Shape.Match(text.Trim().ToLowerInvariant()); if (!m.Success) return false;
            string from = m.Groups["from"].Value.Trim(), to = m.Groups["to"].Value.Trim(), sign = m.Groups["cur"].Value; if (sign.Length > 0) { if (from.Length > 0) return false; from = sign; } if (from.Length == 0) { if (m.Groups["big"].Length == 0) return false; from = m.Groups["big"].Value; }
            string sum; double x; if (!Calculator.TryEvaluate("(" + m.Groups["n"].Value.Trim() + ")*1", out sum) || !double.TryParse(sum.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out x)) return false;
            var big = m.Groups["big"].Value; if (big.Length > 0 && from != big) x *= big == "k" ? 1e3 : big == "m" ? 1e6 : 1e9;
            KeyValuePair<string, double> a, b; if (Units.TryGetValue(from, out a) && Units.TryGetValue(to, out b) && a.Key == b.Key) { Say(x, Short[from], x * a.Value / b.Value, Short[to], out shown, out info, out copied); return true; }
            string h, i; if (Heat.TryGetValue(from, out h) && Heat.TryGetValue(to, out i)) { var c = h == "C" ? x : h == "F" ? (x - 32) / 1.8 : x - 273.15; Say(x, h == "K" ? "K" : "\u00B0" + h, i == "C" ? c : i == "F" ? c * 1.8 + 32 : c + 273.15, i == "K" ? "K" : "\u00B0" + i, out shown, out info, out copied); return true; }
            string p; if (Money.TryGetValue(from, out p)) from = p; if (Money.TryGetValue(to, out p)) to = p; if (!IsMoney(from) || !IsMoney(to)) return false;
            if (DateTime.UtcNow - _at > TimeSpan.FromMinutes(5)) Load(); double va, vb; if (!Worth(from, out va) || !Worth(to, out vb)) { shown = _bad && !_busy ? "Rates could not be reached" : _busy ? "Getting the rates" : "No rate for that"; info = "CoinGecko"; return true; }
            Say(x, from.ToUpperInvariant(), x * va / vb, to.ToUpperInvariant(), out shown, out info, out copied); return true;
        }
        static Coin Mine(string s) => CoinService.Chosen.FirstOrDefault(c => string.Equals(c.Symbol, s, StringComparison.OrdinalIgnoreCase));
        static bool IsMoney(string s) => Codes.Contains(s) || More.ContainsKey(s) || Mine(s) != null;
        static bool Worth(string s, out double usd) { if (_usd != null && _usd.TryGetValue(s, out usd) && usd > 0) return true; var c = Mine(s); var p = c == null ? null : CoinService.Shared.Of(c); usd = p?.Usd ?? 0; return usd > 0; }
        static void Say(double x, string a, double y, string b, out string shown, out string info, out string copied)
        {
            var c = CultureInfo.CurrentCulture; string F(double v) { var n = Math.Abs(v); return n == 0 ? "0" : n >= 1e15 || n < 1e-9 ? v.ToString("G6", c) : Math.Round(v, Math.Max(0, Math.Min(15, 6 - (int)Math.Ceiling(Math.Log10(n)))) is var d && n >= 100 ? Math.Max(2, d) : d).ToString("#,0.###############", c); }
            shown = F(y) + " " + b; info = F(x) + " " + a + ", copy"; copied = F(y).Replace(c.NumberFormat.NumberGroupSeparator, "");
        }
        static async void Load()
        {
            if (_busy || _bad && DateTime.UtcNow - _tried < TimeSpan.FromSeconds(20)) return; _busy = true; _tried = DateTime.UtcNow; var ui = Dispatcher.CurrentDispatcher; Dictionary<string, double> r = null;
            try
            {
                r = await Task.Run(() =>
                {
                    var more = Task.Run(() => { var q = new Dictionary<string, CoinPrice>(); try { CoinService.ParseGecko(CoinService.Get("https://api.coingecko.com/api/v3/simple/price?vs_currencies=usd&ids=" + Uri.EscapeDataString(string.Join(",", More.Values))), q); } catch (Exception x) { Log.Write("rates of coins: " + x.GetType().Name); } return q; });
                    var all = (Dictionary<string, object>)CoinService.At(CoinService.Json(CoinService.Get("https://api.coingecko.com/api/v3/exchange_rates")), "rates"); var usd = CoinService.Num(CoinService.At(all["usd"], "value")).Value; var d = new Dictionary<string, double>();
                    foreach (var k in all) { var v = CoinService.Num(CoinService.At(k.Value, "value")); if (v > 0) d[k.Key] = usd / v.Value; } foreach (var k in More) { CoinPrice v; if (more.Result.TryGetValue("|" + k.Value, out v)) d[k.Key] = v.Usd; } return d;
                });
            }
            catch (Exception x) { Log.Write("rates: " + x.GetType().Name); }
            _busy = false; _bad = r == null; if (r != null) { _usd = r; _at = DateTime.UtcNow; } Arrived?.Invoke();
        }
        static DateTime _tried;
    }
}
