using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace GlassDesktop
{
    /// The search field above the pages, and the page that shows everything at a glance.
    public partial class SettingsWindow
    {
        sealed class Known { public string Page, Icon, Label, Help, More; public FrameworkElement At; }
        readonly List<Known> _known = new List<Known>(); TextBox _seek; Border _hits; StackPanel _hitRows; TextBlock _none; internal TextBox SeekForTest => _seek; internal List<Button> HitsForTest => _hitRows.Children.OfType<Button>().ToList();
        internal static readonly string[] PageNames = { "Look", "Dock", "Top bar", "Coins", "Widgets", "Start and search", "Tools", "Zones", "Shortcuts", "Workspaces", "Hot corners", "Game mode", "System" };
        // Words people use that do not stand on the page.
        static readonly Dictionary<string, string> Words = new Dictionary<string, string>
        {
            { "Look", "theme appearance colour color dark mode light blur transparency font animation" }, { "Dock", "taskbar icons folders" }, { "Top bar", "island shelf like heart history menu bar clock music song spotify lyrics cpu gpu ram weather claude codex ai limits usage microphone mic camera" },
            { "Coins", "wallet balance contract address chart crypto bitcoin btc solana sol ethereum eth price token" }, { "Widgets", "desktop home screen clock calendar notes" }, { "Start and search", "windows key shortcut hotkey files steam games youtube github google" },
            { "Tools", "file explorer files folders win e trading mode axiom j7 discord mute alt tab clipboard notes volume notifications second monitor screen win d desktop claude done brightness" }, { "Zones", "snap stack tabs together link group windows layout side by side" }, { "Shortcuts", "hotkeys keys keyboard key bindings clipboard notes overview trading" }, { "Workspaces", "save windows apps layout" }, { "Hot corners", "edge lock overview" }, { "Game mode", "anti-cheat games off" }, { "System", "autostart startup taskbar reset quit export backup" },
        };

        static void Texts(object o, List<string> to)
        {
            if (o is TextBlock t) { if (!string.IsNullOrWhiteSpace(t.Text)) to.Add(t.Text); return; } if (o is ListBoxItem i && i.Content is string s) { to.Add(s); return; }
            if (o is DependencyObject d) foreach (var c in LogicalTreeHelper.GetChildren(d)) Texts(c, to);
        }
        void Remember(string page, string icon, UIElement row)
        {
            if (page == "Overview") return; if (_known.All(k => k.Page != page)) { string w; Words.TryGetValue(page, out w); _known.Add(new Known { Page = page, Icon = icon, Label = page, Help = "Page", More = w ?? "" }); }
            if (row is TextBlock) return; var l = new List<string>(); Texts(row, l); if (l.Count == 0) return; if (row is SettingSwitch b) { l[0] = AutomationProperties.GetName(b); }
            _known.Add(new Known { Page = page, Icon = icon, Label = l[0], Help = page, More = string.Join(" ", l.Skip(1)), At = (FrameworkElement)row });
        }
        static string Plain(string s) => s.ToLowerInvariant().Replace("-", " ").Replace("+", " ");
        IEnumerable<Known> Match(string text)
        {
            var w = Plain(text).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int Rank(Known k)
            {
                string l = Plain(k.Label), all = " " + l + " " + Plain(k.More) + " " + Plain(k.Page); var r = 0;
                foreach (var x in w) { if (l.StartsWith(x)) r += 4; else if ((" " + l).Contains(" " + x)) r += 3; else if (all.Contains(" " + x)) r += 2; else if (x.Length > 2 && all.Contains(x)) r += 1; else return 0; }
                return r * 2 + (k.At == null ? 1 : 0);
            }
            return _known.Select(k => new { k, r = Rank(k) }).Where(x => x.r > 0).OrderByDescending(x => x.r).Select(x => x.k).Take(12);
        }

        UIElement SearchBox()
        {
            _seek = new TextBox { Height = 32, FontSize = Ui.Pt(13), Padding = new Thickness(28, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), Background = Brushes.Transparent, MaxLength = 60 };
            _seek.SetResourceReference(Control.ForegroundProperty, "Ink"); _seek.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Ink"); AutomationProperties.SetName(_seek, "Search settings"); _controls["Search settings"] = _seek;
            var hint = SettingsLook.Text("Search", "Sub", 13); hint.Margin = new Thickness(30, 0, 0, 0); hint.IsHitTestVisible = false; var glass = SettingsLook.Icon("M4 11a7 7 0 1 0 14 0a7 7 0 1 0 -14 0z M20 20l-4-4", 14, "Sub"); glass.HorizontalAlignment = HorizontalAlignment.Left; glass.Margin = new Thickness(10, 0, 0, 0);
            _seek.TextChanged += (s, e) => { hint.Visibility = _seek.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; ShowHits(); };
            _seek.PreviewKeyDown += (s, e) =>
            {
                var first = HitsForTest.FirstOrDefault(); if (e.Key == Key.Enter && first != null) { e.Handled = true; Go((Known)first.Tag); } else if (e.Key == Key.Down) { e.Handled = true; if (first != null) first.Focus(); else (_nav.SelectedItem as ListBoxItem)?.Focus(); }
            };
            // Typing with the list of pages in hand searches too.
            _nav.PreviewTextInput += (s, e) => { if (string.IsNullOrWhiteSpace(e.Text) || e.Text[0] < ' ') return; e.Handled = true; _seek.Focus(); _seek.Text = e.Text; _seek.CaretIndex = _seek.Text.Length; };
            var f = new Border { CornerRadius = new CornerRadius(8), Margin = new Thickness(12, 0, 12, 10), Child = new Grid { Children = { glass, _seek, hint } } }; f.SetResourceReference(Border.BackgroundProperty, "Line"); return f;
        }
        Border Hits()
        {
            var h = SettingsLook.Text("Results", "Ink", 20, FontWeights.SemiBold); h.Margin = new Thickness(24, 16, 60, 12); _hitRows = new StackPanel { Margin = new Thickness(12, 0, 12, 16) }; _none = SettingsLook.Text("Nothing found", "Sub", 13); _none.Margin = new Thickness(12, 0, 12, 0);
            var d = new DockPanel(); DockPanel.SetDock(h, Dock.Top); d.Children.Add(h); d.Children.Add(SlimScroll.Around(_hitRows)); return new Border { Child = d, Visibility = Visibility.Collapsed };
        }
        void ShowHits()
        {
            var on = _seek.Text.Trim().Length > 0; _hits.Visibility = on ? Visibility.Visible : Visibility.Collapsed; _pages.Visibility = on ? Visibility.Collapsed : Visibility.Visible; _hitRows.Children.Clear(); if (!on) return;
            foreach (var k in Match(_seek.Text)) { var one = k; var b = Line_(k.Icon, k.Label, k.Help, () => Go(one)); b.Tag = one; b.PreviewKeyDown += HitKey; _hitRows.Children.Add(b); } if (_hitRows.Children.Count == 0) _hitRows.Children.Add(_none);
        }
        void HitKey(object s, KeyEventArgs e)
        {
            if (e.Key != Key.Down && e.Key != Key.Up) return; e.Handled = true; var i = _hitRows.Children.IndexOf((UIElement)s) + (e.Key == Key.Down ? 1 : -1); if (i < 0) _seek.Focus(); else if (i < _hitRows.Children.Count) _hitRows.Children[i].Focus();
        }
        void Go(Known k)
        {
            GoTo(k.Page); if (k.At == null) return; UpdateLayout(); k.At.BringIntoView(); var c = k.At as Control ?? _controls.Values.OfType<Control>().FirstOrDefault(x => x.Focusable && k.At.IsAncestorOf(x)); if (IsActive) c?.Focus();
            // A short fade shows which row it was.
            if (Ui.Motion) k.At.BeginAnimation(OpacityProperty, new DoubleAnimation(.15, 1, Ui.Time(600)) { EasingFunction = Ui.Ease, FillBehavior = FillBehavior.Stop });
        }
        /// Opens a page by its name.
        public void GoTo(string page) { if (_seek.Text.Length > 0) _seek.Text = ""; for (var i = 0; i < _nav.Items.Count; i++) if (AutomationProperties.GetName((ListBoxItem)_nav.Items[i]) == page) { _nav.SelectedIndex = i; ((ListBoxItem)_nav.Items[i]).BringIntoView(); } }

        /// A wide button: icon, name, a second text, and an arrow.
        Button Line_(string icon, string label, string more, Action click) => Line_(icon, label, more, click, out _);
        Button Line_(string icon, string label, string more, Action click, out TextBlock second)
        {
            var i = SettingsLook.Icon(icon, 18, "Sub"); i.Margin = new Thickness(0, 0, 14, 0); var go = SettingsLook.Icon("M9 6l6 6-6 6", 14, "Sub"); go.Margin = new Thickness(12, 0, 0, 0); second = SettingsLook.Text(more, "Sub", 13); var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { SettingsLook.Text(label, "Ink"), second } };
            var d = new DockPanel(); DockPanel.SetDock(i, Dock.Left); DockPanel.SetDock(go, Dock.Right); d.Children.Add(i); d.Children.Add(go); d.Children.Add(words);
            var b = new Button { Content = d, Height = 50 }; SettingsLook.Button(b, 8, label); b.Padding = new Thickness(12, 0, 12, 0); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Click += (s, e) => click(); return b;
        }

        // ---- everything at a glance
        internal string OverviewForTest(string page) => _sums[page].Text; readonly Dictionary<string, TextBlock> _sums = new Dictionary<string, TextBlock>();
        UIElement[] OverviewPage()
        {
            var icons = new Dictionary<string, string>
            {
                { "Look", "M12 3.500s6 6.200 6 10.500a6 6 0 0 1-12 0c0-4.300 6-10.500 6-10.500z" }, { "Dock", "M4 5h16v14H4zM8 16h8" }, { "Top bar", "M4 5h16v14H4zM4 9h16" }, { "Coins", "M4 12a8 8 0 1 0 16 0a8 8 0 1 0 -16 0z M8.500 14l2.500-3 2 2 2.500-3.500" }, { "Widgets", "M4 4h16v16H4zM12 7v5l3 2" }, { "Start and search", "M4 11a7 7 0 1 0 14 0a7 7 0 1 0 -14 0z M20 20l-4-4" },
                { "Tools", "M5 5h6v6H5zM13 5h6v6h-6zM5 13h6v6H5zM13 13h6v6h-6z" }, { "Zones", "M4 5h16v14H4zM9 5v14" }, { "Shortcuts", "M5 6h14a2 2 0 0 1 2 2v8a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-8a2 2 0 0 1 2 -2zM7 10h.01M10.500 10h.01M14 10h.01M17.500 10h.01M8 14h8" }, { "Workspaces", "M4 5h7v14H4zM14 5h6v6h-6zM14 14h6v5h-6z" }, { "Hot corners", "M4 10V5.500A1.500 1.500 0 0 1 5.500 4H10M14 4h4.500A1.500 1.500 0 0 1 20 5.500V10M20 14v4.500a1.500 1.500 0 0 1 -1.500 1.500H14M10 20H5.500A1.500 1.500 0 0 1 4 18.500V14" }, { "Game mode", "M8 9.500v3M6.500 11h3M15.500 11h.01M17.500 10h.01M7 7h10a5 5 0 0 1 5 5v2.500a2.800 2.800 0 0 1 -5 1.700L15.500 14h-7L7 16.200a2.800 2.800 0 0 1 -5 -1.700V12a5 5 0 0 1 5 -5z" }, { "System", "M4 8h9M17 8h3M4 16h3M11 16h9M13 8a2 2 0 1 0 4 0a2 2 0 1 0 -4 0zM7 16a2 2 0 1 0 4 0a2 2 0 1 0 -4 0z" },
            };
            var l = new List<UIElement>(); foreach (var p in PageNames) { var page = p; TextBlock sum; l.Add(Line_(icons[p], p, "", () => GoTo(page), out sum)); _sums[p] = sum; _sync.Add(() => { var t = Sum(page); if (sum.Text != t) sum.Text = t; }); } return l.ToArray();
        }
        static string List_(string none, params string[] on) { var l = on.Where(x => x != null).ToList(); if (l.Count == 0) return none; var s = string.Join(", ", l); return char.ToUpper(s[0]) + s.Substring(1); }
        static string Count(int n, string one, string many) => n + " " + (n == 1 ? one : many);
        static string Sum(string page)
        {
            var s = Settings.Current; switch (page)
            {
                case "Look": return (Theme.Mode == "light" ? "Light" : Theme.Mode == "dark" ? "Dark" : "Follows Windows") + ", " + (s.Accent == "wallpaper" ? "colour from the wallpaper" : s.Accent.StartsWith("#") ? "own colour" : s.Accent) + ", text " + s.TextSize + "%";
                case "Dock": return "Size " + s.DockSize + "%, " + (s.DockHidesForWindows ? "hides for windows" : "always there") + (s.DockShowsBin ? ", Recycle Bin" : "");
                case "Top bar": return List_("Clock only", s.TopBarSong ? "song" : null, s.TopBarSong && s.SongLyrics ? "lyrics" : null, s.TopBarStats ? "stats" : null, s.TopBarWeather && s.WeatherPlace.Length > 0 ? "weather in " + s.WeatherPlace : null, s.TopBarHides ? "hides itself" : null);
                case "Coins": var c = CoinService.Chosen; return c.Count == 0 ? "None chosen" : string.Join(", ", c.Select(x => x.Symbol)) + (s.CoinsLeft ? ", on the left" : ", on the right");
                case "Widgets": var w = DesktopWidget.Chosen; return w.Count == 0 ? "None on the desktop" : List_("", w.Select(x => DesktopWidget.NameOf(x.Kind).ToLowerInvariant()).ToArray());
                case "Start and search": return "Search with " + Shortcut.Show(s.SearchHotkey) + (s.WindowsKeyOpensStart ? ", Glass Start menu" : ", Windows Start menu");
                case "Tools": return List_("All off", s.GlassAltTab ? "Alt+Tab" : null, s.OwnShowDesktop ? "Win+D" : null, s.Files ? "files" : null, s.QuickLook ? "quick look" : null, s.ClipboardHistory ? "clipboard" : null, s.QuickNotes ? "notes" : null);
                case "Zones": return !s.ZonesOn ? "Off" : "Hold Shift while dragging" + (s.ZonesTogether ? ", windows open together" : "");
                case "Shortcuts": return Count(Keys.All.Count(k => k.On(s) && !string.IsNullOrWhiteSpace(k.Get(s))) + 1, "in use", "in use");
                case "Workspaces": return (s.Workspaces?.Count ?? 0) == 0 ? "None saved" : Count(s.Workspaces.Count, "saved", "saved");
                case "Hot corners": var n = Enumerable.Range(0, 4).Count(k => Settings.CornerAt(k).Length > 0); return n == 0 ? "Off" : Count(n, "corner in use", "corners in use");
                case "Game mode": return (s.GameApps?.Count ?? 0) == 0 ? "No games added" : Count(s.GameApps.Count, "game", "games");
                default: return (s.StartWithWindows ? "Starts with Windows" : "Does not start with Windows") + (s.HideWindowsTaskbar ? ", Windows taskbar hidden" : "");
            }
        }

        // ---- widgets
        UIElement[] WidgetsPage()
        {
            var about = SettingsLook.Text("They sit on the desktop, behind all windows. Drag them where you like.", "Sub", 13); about.TextWrapping = TextWrapping.Wrap; about.Margin = new Thickness(12, 0, 12, 4); var l = new List<UIElement> { about };
            foreach (var k in DesktopWidget.Kinds) { var kind = k; l.Add(Switch(DesktopWidget.NameOf(k) + " widget", null, () => DesktopWidget.Chosen.Any(x => x.Kind == kind), v => { var now = DesktopWidget.Chosen.Where(x => x.Kind != kind); Settings.Current.Widgets = (v ? now.Concat(new[] { new WidgetSpot { Kind = kind } }) : now).ToList(); })); }
            l.Add(Row("Line up", "Puts them in a column on the right of the main screen", ButtonFor("Line up", "Line up the widgets", () => { Settings.Current.Widgets = DesktopWidget.Chosen.Select(x => new WidgetSpot { Kind = x.Kind }).ToList(); Apply(false); }))); return l.ToArray();
        }
    }
}
