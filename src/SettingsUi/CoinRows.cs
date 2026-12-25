using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace GlassDesktop
{
    public partial class SettingsWindow
    {
        internal static Func<string, System.Threading.Tasks.Task<List<Coin>>> FindCoins = CoinService.Find; StackPanel _coins, _coinHits; Border _coinBox; string _coinsShown; int _coinAsk;
        static readonly Coin[] Known_ =
        {
            new Coin { Id = "bitcoin", Symbol = "BTC", Name = "Bitcoin" }, new Coin { Id = "ethereum", Symbol = "ETH", Name = "Ethereum" }, new Coin { Id = "solana", Symbol = "SOL", Name = "Solana" }, new Coin { Id = "ripple", Symbol = "XRP", Name = "XRP" },
            new Coin { Id = "binancecoin", Symbol = "BNB", Name = "BNB" }, new Coin { Id = "dogecoin", Symbol = "DOGE", Name = "Dogecoin" }, new Coin { Id = "hyperliquid", Symbol = "HYPE", Name = "Hyperliquid" }, new Coin { Id = "pumpCmXqMfrsAkQ5r49WcJnRayYRqmXz6ae8H7H9Dfn", Chain = "solana", Symbol = "PUMP", Name = "Pump.fun" },
        };
        TextBlock _coinNote;
        UIElement[] CoinsPage()
        {
            _coinNote = SettingsLook.Text("Up to " + CoinService.Most + ", with the change over 24 hours", "Sub", 13); _coinNote.Margin = new Thickness(12, 0, 12, 4); AutomationProperties.SetLiveSetting(_coinNote, AutomationLiveSetting.Polite);
            var l = new List<UIElement> { _coinNote, Choice("Place in the top bar", null, new[] { "Left", "Right" }, new[] { "left", "right" }, () => Settings.Current.CoinsLeft ? "left" : "right", v => Settings.Current.CoinsLeft = v == "left"),
                Switch("Show a chart on hover", "Live candles, or the last 24 hours for coins without them", () => Settings.Current.CoinHover, v => Settings.Current.CoinHover = v),
                Switch("Show coins you copy", "Looked up on DexScreener and Jupiter. Nothing else you copy is sent", () => Settings.Current.CoinPaste, v => Settings.Current.CoinPaste = v) };
            foreach (var k in Known_)
            {
                var one = k; l.Add(Switch(k.Name, null, () => CoinService.Chosen.Any(c => c.Key == one.Key), v =>
                {
                    var now = CoinService.Chosen.Where(c => c.Key != one.Key).ToList(); var full = v && now.Count >= CoinService.Most; _coinNote.Text = full ? "That would be more than " + CoinService.Most + ". Turn one off first" : "Up to " + CoinService.Most + ", with the change over 24 hours"; if (!full) { if (v) now.Add(one); Settings.Current.Coins = now; }
                }));
            }
            l.Add(CoinRow()); l.Add(WalletRow()); return l.ToArray();
        }
        StackPanel _wallets; string _walletsShown;
        UIElement WalletRow()
        {
            const string idle = "Address only, sent to Solana's server"; TextBlock help = null; _wallets = new StackPanel(); _sync.Add(ShowWallets); var box = Box("Wallet to add", 168, "", t => { }, "Address"); var b = (TextBox)_controls["Wallet to add"];
            void Add()
            {
                var t = b.Text.Trim(); if (t.Length == 0) return; var now = Wallet.All; if (!Wallet.Fits(t)) { help.Text = "That is not a Solana address"; return; } if (now.Any(w => w.Address == t)) { help.Text = "That wallet is there already"; return; } if (now.Count >= Wallet.Most) { help.Text = "At most " + Wallet.Most + " wallets"; return; }
                help.Text = idle; b.Text = ""; var n = 1; while (now.Any(w => w.Name == "Wallet " + n)) n++; Settings.Current.Wallets = now.Concat(new[] { new WalletSpot { Name = "Wallet " + n, Address = t } }).ToList(); Apply(false); ShowWallets();
            }
            b.PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) Add(); }; var add = Next(ButtonFor("Add", "Add the wallet", Add)); add.VerticalAlignment = VerticalAlignment.Center; return new StackPanel { Children = { Row("Solana wallet", idle, new StackPanel { Orientation = Orientation.Horizontal, Children = { box, add } }, out help), _wallets } };
        }
        void ShowWallets()
        {
            var all = Wallet.All; var key = string.Join(",", all.Select(w => w.Address + w.Name)); if (key == _walletsShown) return; _walletsShown = key; _wallets.Children.Clear();
            foreach (var w in all)
            {
                var one = w; var name = Box("Name of " + w.Name, 140, w.Name, t => { if (t.Length == 0) { _walletsShown = null; ShowWallets(); return; } if (t.Length > 24) t = t.Substring(0, 24); Settings.Current.Wallets = Wallet.All.Select(x => x.Address == one.Address ? new WalletSpot { Name = t, Address = x.Address } : x).ToList(); Apply(false); }, "Name");
                var gone = Next(ButtonFor("Remove", "Remove " + w.Name, () => { Settings.Current.Wallets = Wallet.All.Where(x => x.Address != one.Address).ToList(); Apply(false); ShowWallets(); })); gone.VerticalAlignment = VerticalAlignment.Center; _wallets.Children.Add(Row(w.Address.Substring(0, 4) + "\u2026" + w.Address.Substring(w.Address.Length - 4), null, new StackPanel { Orientation = Orientation.Horizontal, Children = { name, gone } }));
            }
        }
        UIElement CoinRow()
        {
            _coins = new StackPanel(); _coinHits = new StackPanel { Margin = new Thickness(12, 0, 12, 0) }; _coinBox = Box("Coin to add", 168, "", t => { }, "Name or address"); var b = (TextBox)_controls["Coin to add"]; b.PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) LookUpCoin(b); };
            var find = Next(ButtonFor("Find", "Find the coin", () => LookUpCoin(b))); find.VerticalAlignment = VerticalAlignment.Center; _sync.Add(ShowCoins); return new StackPanel { Children = { Row("Another coin", "From Jupiter, CoinGecko and DexScreener", new StackPanel { Orientation = Orientation.Horizontal, Children = { _coinBox, find } }), _coinHits, _coins } };
        }
        async void LookUpCoin(TextBox b)
        {
            var name = b.Text.Trim(); var ask = ++_coinAsk; _coinHits.Children.Clear(); if (name.Length == 0) return; void Say(string t) { _coinHits.Children.Clear(); var x = SettingsLook.Text(t, "Sub", 13); x.Margin = new Thickness(0, 0, 0, 12); _coinHits.Children.Add(x); }
            Say("Searching"); List<Coin> found; try { found = await FindCoins(name); } catch (Exception x) { Log.Write("coin search: " + x.GetType().Name); if (ask == _coinAsk) Say("Could not be reached"); return; } if (ask != _coinAsk) return; if (found.Count == 0) { Say("No coin found. For a new token, use its address"); return; } _coinHits.Children.Clear();
            foreach (var c in found) { var one = c; var label = c.Name + ", " + c.Symbol + (c.Chain.Length > 0 ? ", " + c.Chain : ""); var a = ButtonFor(label, "Add " + label, () => { _coinHits.Children.Clear(); b.Text = ""; var now = Settings.Current.Coins ?? new List<Coin>(); if (now.Count >= CoinService.Most) { Say("At most " + CoinService.Most + " coins"); return; } if (now.Any(x => x.Key == one.Key)) return; Settings.Current.Coins = now.Concat(new[] { one }).ToList(); Apply(false); ShowCoins(); }); a.HorizontalAlignment = HorizontalAlignment.Left; a.Margin = new Thickness(0, 0, 0, 8); _coinHits.Children.Add(a); }
        }
        void ShowCoins()
        {
            var all = (Settings.Current.Coins ?? new List<Coin>()).Where(c => Known_.All(k => k.Key != c.Key)).ToList(); var key = string.Join(",", all.Select(c => c.Key)); if (key == _coinsShown) return; _coinsShown = key; _coins.Children.Clear();
            foreach (var c in all) { var one = c; _coins.Children.Add(Row(c.Symbol, c.Name + (string.IsNullOrEmpty(c.Chain) ? "" : ", " + c.Chain), ButtonFor("Remove", "Remove " + c.Symbol, () => { Settings.Current.Coins = Settings.Current.Coins.Where(x => x.Key != one.Key).ToList(); Apply(false); ShowCoins(); }))); }
        }
    }
}
