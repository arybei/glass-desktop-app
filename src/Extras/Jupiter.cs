using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace GlassDesktop
{
    /// Solana tokens at Jupiter. It knows a coin seconds after it was made; DexScreener needs much longer. Network on pool threads.
    internal static class Jupiter
    {
        /// By address, up to a hundred at once, or by name. What it does not know is missing.
        public static List<TokenInfo> Search(string query) => ((CoinService.Json(CoinService.Get("https://datapi.jup.ag/v1/assets/search?query=" + Uri.EscapeDataString(query))) as object[]) ?? new object[0]).Select(Read).Where(t => t != null).ToList();
        public static Dictionary<string, TokenInfo> Of(IEnumerable<string> mints)
        {
            var r = new Dictionary<string, TokenInfo>(); var all = mints.Distinct().ToList(); for (var i = 0; i < all.Count; i += 100) { var part = all.Skip(i).Take(100).ToList(); foreach (var t in Search(string.Join(",", part))) if (part.Contains(t.Coin.Id)) r[t.Coin.Id] = t; } return r;
        }
        public static Task<TokenInfo> Token(string mint) => Task.Run(() => { TokenInfo t; return Of(new[] { mint }).TryGetValue(mint, out t) ? t : null; });
        static TokenInfo Read(object o)
        {
            object A(string k) => CoinService.At(o, k); double? N(object x, string k) => CoinService.Num(CoinService.At(x, k)); var id = A("id") as string; var usd = N(o, "usdPrice"); if (id == null) return null; var day = A("stats24h"); var audit = A("audit"); DateTime born; var pump = A("launchpad") as string == "pump.fun";
            return new TokenInfo { Coin = new Coin { Id = id, Chain = "solana", Symbol = CoinService.Cut(A("symbol")), Name = CoinService.Cut(A("name")) }, Usd = usd ?? 0, Cap = N(o, "mcap") ?? N(o, "fdv"), Liquidity = N(o, "liquidity"), Change = N(day, "priceChange"), Volume = day == null ? null : (N(day, "buyVolume") ?? 0) + (N(day, "sellVolume") ?? 0), Holders = N(o, "holderCount"), Top = N(audit, "topHoldersPercentage"), Made = N(audit, "devMints"), Known = A("isVerified") as bool? == true,
                Born = DateTime.TryParse(CoinService.At(A("firstPool"), "createdAt") as string ?? A("createdAt") as string, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out born) ? born : (DateTime?)null, Pair = A("graduatedPool") as string ?? (pump ? Curve(id) : null) };
        }

        // ---- where a pump.fun coin trades before it graduates: an address worked out from its own, which must not lie on the curve ed25519
        const string Pump = "6EF8rrecthR5Dkzon8Nwu78hRvfCKubJ14M5uBEwF6P"; static readonly BigInteger P = BigInteger.Pow(2, 255) - 19, D = Mod(-121665 * BigInteger.ModPow(121666, P - 2, P));
        static BigInteger Mod(BigInteger v) { v %= P; return v.Sign < 0 ? v + P : v; }
        static bool OnCurve(byte[] b) { var c = (byte[])b.Clone(); c[31] &= 0x7F; var y = new BigInteger(c.Concat(new byte[] { 0 }).ToArray()); if (y >= P) return false; var y2 = Mod(y * y); var x2 = Mod(Mod(y2 - 1) * BigInteger.ModPow(Mod(D * y2 + 1), P - 2, P)); return x2.IsZero ? b[31] < 0x80 : BigInteger.ModPow(x2, (P - 1) / 2, P).IsOne; }
        internal static string Curve(string mint)
        {
            var m = CoinData.Bytes(mint); if (m == null) return null; using (var sha = SHA256.Create()) for (var bump = 255; bump >= 0; bump--) { var h = sha.ComputeHash(Encoding.ASCII.GetBytes("bonding-curve").Concat(m).Concat(new[] { (byte)bump }).Concat(CoinData.Bytes(Pump)).Concat(Encoding.ASCII.GetBytes("ProgramDerivedAddress")).ToArray()); if (!OnCurve(h)) return CoinData.Text(h); } return null;
        }
    }

    /// How much time one candle covers. Anything from a second to a day; Jupiter's own steps are put together where it has none.
    internal static class ChartStep
    {
        static readonly KeyValuePair<int, string>[] Theirs = { P(86400, "1_DAY"), P(14400, "4_HOUR"), P(3600, "1_HOUR"), P(1800, "30_MINUTE"), P(900, "15_MINUTE"), P(300, "5_MINUTE"), P(60, "1_MINUTE"), P(30, "30_SECOND"), P(15, "15_SECOND"), P(1, "1_SECOND") }; static KeyValuePair<int, string> P(int s, string n) => new KeyValuePair<int, string>(s, n);
        public static readonly int[] Usual = { 1, 5, 15, 30, 60, 300, 900, 3600, 14400, 86400 }; public static event Action Changed;
        public static int Now => Math.Max(1, Math.Min(86400, Settings.Current.ChartSeconds));
        public static void Set(int s) { if (s == Now) return; Settings.Current.ChartSeconds = s; Settings.Apply(); Changed?.Invoke(); }
        /// To the next usual one, up or down.
        public static void Move(int by) { var now = Now; Set(by > 0 ? Usual.FirstOrDefault(x => x > now) is var up && up > 0 ? up : now : Usual.LastOrDefault(x => x < now) is var down && down > 0 ? down : now); }
        public static KeyValuePair<int, string> Base(int step) => Theirs.First(t => step % t.Key == 0);
        public static string Text(int s) => s % 86400 == 0 ? s / 86400 + "d" : s % 3600 == 0 ? s / 3600 + "h" : s % 60 == 0 ? s / 60 + "m" : s + "s";
        public static string Words(int s) => (s % 86400 == 0 ? s / 86400 + " day" : s % 3600 == 0 ? s / 3600 + " hour" : s % 60 == 0 ? s / 60 + " minute" : s + " second") + " chart";
        /// "5s", "2 min", "1h"; a bare number is seconds. 0 = not understood.
        public static int Read(string t)
        {
            var m = Regex.Match((t ?? "").Trim().ToLowerInvariant(), @"^(\d{1,5})\s*(|s|sec|second|seconds|m|min|minute|minutes|h|hour|hours|d|day)$"); if (!m.Success) return 0; var u = m.Groups[2].Value; var n = long.Parse(m.Groups[1].Value) * (u.StartsWith("m") ? 60 : u.StartsWith("h") ? 3600 : u.StartsWith("d") ? 86400 : 1); return n < 1 || n > 86400 ? 0 : (int)n;
        }
    }
}
