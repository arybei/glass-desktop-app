using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GlassDesktop
{
    public sealed class WalletSpot { public string Name { get; set; } = ""; public string Address { get; set; } = ""; }
    internal sealed class Holding { public string Mint; public double Amount, Usd; public string Symbol, Name; }

    /// The SOL in the user's wallets, by their public addresses. It only reads. UI thread; one source for the bars of all screens.
    internal static class Wallet
    {
        public const int Most = 8; static readonly TimeSpan Every = TimeSpan.FromSeconds(30); static DispatcherTimer _timer; static int _users, _failed; static bool _busy; static string _of;
        public static Dictionary<string, double> Sols = new Dictionary<string, double>(); public static double? Usd; public static DateTime At; public static event Action Changed;
        public static List<WalletSpot> All => (Settings.Current.Wallets ?? new List<WalletSpot>()).Where(w => w != null && Fits(w.Address ?? "")).Take(Most).ToList();
        static string Which => string.Join(",", All.Select(w => w.Address)); public static double? Sol { get { var l = All; return l.Count > 0 && l.All(w => Sols.ContainsKey(w.Address)) ? l.Sum(w => Sols[w.Address]) : (double?)null; } }
        /// A Solana address has 32 bytes. A private key has 64, so it is never taken, kept or sent.
        public static bool Fits(string s) => !s.StartsWith("0x", StringComparison.Ordinal) && CoinData.IsAddress(s);
        public static bool Old => Sol == null || DateTime.UtcNow - At > CoinService.StaleAfter;

        public static void Start() { if (_users++ == 0) { if (_timer == null) { _timer = new DispatcherTimer(DispatcherPriority.Background); _timer.Tick += (s, e) => Load(); } _timer.Interval = Every; _timer.Start(); Settings.Changed += Look; if (_of != Which || DateTime.UtcNow - At > Every) Load(); } }
        public static void Stop() { if (--_users > 0) return; Settings.Changed -= Look; _timer.Stop(); }
        static void Look() { if (_of != Which) Load(); }
        static async void Load()
        {
            var a = _of = Which; if (_busy || a.Length == 0) return; _busy = true; Dictionary<string, double> sol = null; double? usd = null; var l = All.Select(w => w.Address).ToList();
            try
            {
                var price = Task.Run(() => { try { TokenInfo t; return Jupiter.Of(new[] { SolTicks.Sol }).TryGetValue(SolTicks.Sol, out t) && t.Usd > 0 ? t.Usd : (double?)null; } catch (Exception x) { Log.Write("wallet price: " + x.GetType().Name); return null; } });
                sol = await Task.Run(() => Read(l)); usd = await price;
            }
            catch (Exception x) { Log.Write("wallet: " + x.GetType().Name); }
            _busy = false; if (sol != null) { Sols = sol; At = DateTime.UtcNow; if (usd != null) Usd = usd; _failed = 0; } else _failed = Math.Min(4, _failed + 1); _timer.Interval = TimeSpan.FromSeconds(Every.TotalSeconds * (1 << _failed)); Changed?.Invoke(); if (_of != a && _users > 0) Load();
        }
        internal static Dictionary<string, double> Read(List<string> all)
        {
            var v = CoinService.At(Ask("getMultipleAccounts", "[" + string.Join(",", all.Select(a => "\"" + a + "\"")) + "],{\"encoding\":\"base64\",\"dataSlice\":{\"offset\":0,\"length\":0}}"), "value") as object[]; if (v == null || v.Length != all.Count) throw new IOException("no balances"); var r = new Dictionary<string, double>(); for (var i = 0; i < all.Count; i++) r[all[i]] = (CoinService.Num(CoinService.At(v[i], "lamports")) ?? 0) / 1e9; return r;
        }
        /// Everything else in one wallet, the most valuable first. Pool thread.
        internal static List<Holding> Tokens(string address)
        {
            var parts = new[] { "TokenkegQfeZyiNwAJbNbGKPFXCWuBvf9Ss623VQ5DA", "TokenzQdBNbLqP5VEhdkAS6EPFLC1PHnBqCXEpPxuEb" }.Select(p => Task.Run(() => CoinService.At(Ask("getTokenAccountsByOwner", "\"" + address + "\",{\"programId\":\"" + p + "\"},{\"encoding\":\"jsonParsed\"}"), "value") as object[] ?? new object[0])).ToArray(); Task.WaitAll(parts);
            var l = parts.SelectMany(p => p.Result).Select(o => { var i = CoinService.At(CoinService.At(CoinService.At(CoinService.At(o, "account"), "data"), "parsed"), "info"); return new Holding { Mint = CoinService.At(i, "mint") as string, Amount = CoinService.Num(CoinService.At(CoinService.At(i, "tokenAmount"), "uiAmount")) ?? 0 }; })
                .Where(h => h.Mint != null && h.Amount > 0).GroupBy(h => h.Mint).Select(g => new Holding { Mint = g.Key, Amount = g.Sum(h => h.Amount) }).Take(400).ToList(); if (l.Count == 0) return l;
            var known = Jupiter.Of(l.Select(h => h.Mint)); foreach (var h in l) { TokenInfo t; if (!known.TryGetValue(h.Mint, out t)) continue; h.Symbol = t.Coin.Symbol; h.Name = t.Coin.Name; h.Usd = t.Usd * h.Amount; if ((t.Liquidity ?? 0) < 100 && !t.Known) h.Usd = 0; } return l.OrderByDescending(h => h.Usd).ToList();
        }
        static object Ask(string method, string with)
        {
            var r = (HttpWebRequest)WebRequest.Create("https://api.mainnet-beta.solana.com"); r.Method = "POST"; r.ContentType = "application/json"; r.Timeout = r.ReadWriteTimeout = 15000; r.UserAgent = "GlassDesktop/1.0"; r.AutomaticDecompression = DecompressionMethods.GZip; r.AllowAutoRedirect = false;
            using (new Timer(_ => { try { r.Abort(); } catch (Exception) { } }, null, 15000, Timeout.Infinite))
            {
                var b = Encoding.ASCII.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":[" + with + "]}"); using (var s = r.GetRequestStream()) s.Write(b, 0, b.Length);
                using (var a = (HttpWebResponse)r.GetResponse()) using (var s = new StreamReader(a.GetResponseStream())) { var j = CoinService.Json(s.ReadToEnd()); if (CoinService.At(j, "error") != null) throw new IOException("refused"); return CoinService.At(j, "result"); }
            }
        }
        public static string Text(double v) => v.ToString(v >= 1000 ? "N0" : v >= 100 ? "0.0" : v >= 1 || v == 0 ? "0.00" : "0.000", CultureInfo.CurrentCulture) + " SOL";
        public static string Money(double v) => v >= 1000 ? CoinData.Big(v) : "$" + v.ToString("0.00", CultureInfo.CurrentCulture);
        public static string Amount(double v) { var c = CultureInfo.CurrentCulture; return v >= 1e9 ? (v / 1e9).ToString("0.0", c) + "B" : v >= 1e6 ? (v / 1e6).ToString("0.0", c) + "M" : v >= 1e4 ? (v / 1e3).ToString("0.0", c) + "K" : v.ToString(v >= 100 ? "N0" : v >= 1 ? "0.##" : "0.####", c); }
    }

    internal sealed class WalletItem : BarItem
    {
        public event Action<double, double> Clicked; TextBlock _sol, _usd; bool _running;
        public WalletItem() { Wallet.Changed += Update; IsVisibleChanged += (s, e) => Run(); Begin(); }
        protected override void Build()
        {
            var t = Theme.Current; var name = Ui.Text("Wallet", t.SubB, 12); name.Margin = new Thickness(0, 0, 5, 0); _sol = CoinItem.Digits(Ui.Text("", t.InkB, 13)); _usd = CoinItem.Digits(Ui.Text("", t.SubB, 12)); _usd.Margin = new Thickness(5, 0, 0, 0);
            Child = Button = new BarButton(new StackPanel { Orientation = Orientation.Horizontal, Children = { name, _sol, _usd } }, 24, new Thickness(8, 0, 8, 0), false, () => Anchor((x, y) => Clicked?.Invoke(x, y)));
            Button.MouseRightButtonUp += (s, e) => { e.Handled = true; CoinItem.Menu(this, Wallet.All.Select(w => new MenuEntry { Text = "Copy address of " + w.Name, Run = () => { try { Clipboard.SetDataObject(w.Address, true); } catch (System.Runtime.InteropServices.ExternalException) { Log.Write("wallet could not copy"); } } }).Concat(new[] { new MenuEntry(), new MenuEntry { Text = "Wallet settings", Leaves = true, Run = () => SettingsRequested?.Invoke() } }).ToArray()); };
        }
        public event Action SettingsRequested;
        protected override void Configure() => Run();
        void Run() { var on = IsVisible && Wallet.All.Count > 0 && !Disposed; if (on == _running) return; _running = on; if (on) Wallet.Start(); else Wallet.Stop(); }
        protected override void Update()
        {
            var sol = Wallet.Sol; string a = sol == null ? "\u2013" : Wallet.Text(sol.Value), b = sol == null || Wallet.Usd == null ? "" : Wallet.Money(sol.Value * Wallet.Usd.Value); if (_sol.Text != a) _sol.Text = a; if (_usd.Text != b) _usd.Text = b;
            _sol.Opacity = _usd.Opacity = Wallet.Old ? .5 : 1; AutomationProperties.SetName(Button, (Wallet.All.Count > 1 ? "All wallets " : "Wallet ") + a + " " + b);
        }
        protected override void Release() { Run(); Wallet.Changed -= Update; }
    }

    /// The wallets one by one, with the tokens in them. Read when it opens.
    internal sealed class WalletPanel : BarPanel
    {
        const int Rows = 8; StackPanel _all; readonly Dictionary<string, List<Holding>> _held = new Dictionary<string, List<Holding>>(); readonly HashSet<string> _failed = new HashSet<string>(); DateTime _at; int _ask; bool _running; public event Action<string> Chosen; public event Action SettingsRequested;
        public WalletPanel() : base("Wallets", 340, 640) { Wallet.Changed += () => { if (IsOpen) Fill(); }; }
        protected override UIElement Build(Theme t) { _all = new StackPanel { Margin = new Thickness(8, 12, 8, 8) }; Fill(); return _all; }
        protected override void Closing_() { _ask++; if (_running) { _running = false; Wallet.Stop(); } }
        protected override async void Opening()
        {
            if (!_running) { _running = true; Wallet.Start(); } var ask = ++_ask; Fill(); var want = Wallet.All.Select(w => w.Address).Where(a => !_held.ContainsKey(a) || DateTime.UtcNow - _at > TimeSpan.FromSeconds(20)).ToList(); _failed.Clear();
            // One after the other: the public server allows only so many questions at once.
            foreach (var a in want) { List<Holding> l = null; try { l = await Task.Run(() => Wallet.Tokens(a)); } catch (Exception x) { Log.Write("wallet tokens: " + (x.InnerException ?? x).GetType().Name); } if (l != null) _held[a] = l; else _failed.Add(a); if (ask != _ask) return; Fill(); } if (want.Count > 0) _at = DateTime.UtcNow;
        }
        double? Worth(string a) { double s; List<Holding> l; return Wallet.Usd == null || !Wallet.Sols.TryGetValue(a, out s) ? (double?)null : s * Wallet.Usd.Value + (_held.TryGetValue(a, out l) ? l.Sum(h => h.Usd) : 0); }
        void Fill()
        {
            if (_all == null) return; var t = Theme.Current; _all.Children.Clear(); var wallets = Wallet.All;
            FrameworkElement Pair(FrameworkElement l, string r, double size, FontWeight w) { var x = CoinItem.Digits(Ui.Text(r, t.InkB, size, w)); x.Margin = new Thickness(12, 0, 0, 0); x.VerticalAlignment = l.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(x, Dock.Right); return new DockPanel { Children = { x, l } }; }
            if (wallets.Count > 1) { var sum = wallets.All(w => Worth(w.Address) != null) ? Wallet.Money(wallets.Sum(w => Worth(w.Address).Value)) : "\u2013"; var p = Pair(Ui.Text("All wallets", t.InkB, 14, FontWeights.SemiBold), sum, 14, FontWeights.SemiBold); p.Margin = new Thickness(12, 0, 12, 0); p.Height = 28; _all.Children.Add(p); _all.Children.Add(new Border { Height = 1, Background = t.LineB, Margin = new Thickness(12, 8, 12, 8) }); }
            foreach (var w in wallets)
            {
                var worth = Worth(w.Address); var head = Pair(Ui.Text(w.Name, t.InkB, 14, FontWeights.SemiBold), worth == null ? "\u2013" : Wallet.Money(worth.Value), 14, FontWeights.SemiBold); head.Margin = new Thickness(12, 4, 12, 0); head.Height = 28; _all.Children.Add(head);
                double sol; if (Wallet.Sols.TryGetValue(w.Address, out sol)) { var s = Pair(Ui.Text(Wallet.Text(sol), t.SubB, 13), Wallet.Usd == null ? "" : Wallet.Money(sol * Wallet.Usd.Value), 13, FontWeights.Normal); s.Margin = new Thickness(12, 0, 12, 4); s.Height = 24; _all.Children.Add(s); }
                List<Holding> l; if (!_held.TryGetValue(w.Address, out l)) { Note(_failed.Contains(w.Address) ? "Tokens could not be read" : "Reading the tokens"); continue; }
                var big = l.Where(h => h.Usd >= 1).Take(Rows).ToList(); foreach (var h in big)
                {
                    var one = h; var b = new PanelButton(8, h.Symbol + ", " + Wallet.Money(h.Usd)) { Height = 32, Padding = new Thickness(12, 0, 12, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch }; var name = Ui.Text(h.Symbol, t.InkB, 13); name.MaxWidth = 130; var many = Ui.Text(Wallet.Amount(h.Amount), t.SubB, 12); many.Margin = new Thickness(8, 0, 0, 0); many.VerticalAlignment = VerticalAlignment.Center; b.Content = Pair(new StackPanel { Orientation = Orientation.Horizontal, Children = { name, many } }, Wallet.Money(h.Usd), 13, FontWeights.Normal); b.Click += (s, e) => { Dismiss(); Chosen?.Invoke(one.Mint); }; _all.Children.Add(b);
                }
                var rest = l.Count - big.Count; if (rest > 0) Note(big.Count == 0 ? rest + " tokens worth under $1" : rest + " more, worth " + Wallet.Money(l.Skip(big.Count).Sum(h => h.Usd))); else if (l.Count == 0) Note("No tokens");
            }
            var set = new PanelButton(8, "Wallet settings") { Height = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 8, 0, 0), Content = Ui.Text("Wallet settings", t.InkB, 13) }; set.Click += (s, e) => { Dismiss(); SettingsRequested?.Invoke(); }; _all.Children.Add(set);
            void Note(string s) { var x = Ui.Text(s, t.SubB, 12); x.Margin = new Thickness(12, 4, 12, 8); _all.Children.Add(x); }
        }
    }
}
