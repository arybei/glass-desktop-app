using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace GlassDesktop
{
    internal sealed class KeyDef { public string Id, Name, Help; public Func<Settings, string> Get; public Action<Settings, string> Set; public Func<Settings, bool> On = s => true; /* in games and over full-screen windows too */ public bool Always; }
    /// Every shortcut of ours that the user can change. The search shortcut has a fallback of its own and stays apart.
    internal static class Keys
    {
        public static readonly List<KeyDef> All = new List<KeyDef>
        {
            new KeyDef { Id = "clip", Name = "Save a clip", Always = true, Get = s => s.ClipHotkey, Set = (s, v) => s.ClipHotkey = v, On = s => s.Clips },
            new KeyDef { Id = "clipboard", Name = "Clipboard history", Get = s => s.ClipboardHotkey, Set = (s, v) => s.ClipboardHotkey = v, On = s => s.ClipboardHistory },
            new KeyDef { Id = "notes", Name = "Quick notes", Get = s => s.NotesHotkey, Set = (s, v) => s.NotesHotkey = v, On = s => s.QuickNotes },
            new KeyDef { Id = "overview", Name = "Window overview", Get = s => s.OverviewHotkey, Set = (s, v) => s.OverviewHotkey = v },
            new KeyDef { Id = "trading", Name = "Trading mode", Get = s => s.TradingHotkey, Set = (s, v) => s.TradingHotkey = v, On = s => s.TradingKey },
            new KeyDef { Id = "stack", Name = "Stack windows", Get = s => s.StackHotkey, Set = (s, v) => s.StackHotkey = v },
            new KeyDef { Id = "lyrics", Name = "Floating lyrics on or off", Get = s => s.LyricsHotkey, Set = (s, v) => s.LyricsHotkey = v },
            new KeyDef { Id = "recent", Name = "Recent coins", Get = s => s.RecentHotkey, Set = (s, v) => s.RecentHotkey = v },
            new KeyDef { Id = "text", Name = "Copy text from the screen", Get = s => s.TextHotkey, Set = (s, v) => s.TextHotkey = v },
            new KeyDef { Id = "today", Name = "Today", Get = s => s.TodayHotkey, Set = (s, v) => s.TodayHotkey = v },
            new KeyDef { Id = "keys", Name = "List of shortcuts", Get = s => s.ShortcutsHotkey, Set = (s, v) => s.ShortcutsHotkey = v },
        };
        /// While new keys are being pressed none of the old ones may act.
        public static bool Paused { get => _paused; set { if (_paused == value) return; _paused = value; PausedChanged?.Invoke(); } } static bool _paused; public static event Action PausedChanged;
        public static string Active(KeyDef k) { var s = Settings.Current; return _paused || GameMode.Active && !k.Always || !k.On(s) ? null : k.Get(s); }
        /// What else of ours has these keys.
        public static string UsedBy(string combo, KeyDef except) => string.Equals(Settings.Current.SearchHotkey, combo, StringComparison.OrdinalIgnoreCase) ? "Search" : All.FirstOrDefault(k => k != except && string.Equals(k.Get(Settings.Current), combo, StringComparison.OrdinalIgnoreCase))?.Name;
    }

    /// All shortcuts and mouse tricks on one sheet.
    internal sealed class KeySheet : ToolWindow
    {
        const double W = 760, RowH = 32, Head = 64, Foot = 20; int _rows = 1; public event Action ChangeRequested;
        public KeySheet() : base(true, Elevation.Window, 16, "Shortcuts") { Rebuild(); }
        internal override bool Stays => true; public void Toggle() { if (Returned()) return; if (IsOpen) { Dismiss(); return; } Rebuild(); Appear(); }
        protected override void Lay() { double s; Native.POINT p; Native.GetCursorPos(out p); var m = MonitorAt(p.X, p.Y, out s).rcWork; double h = Head + _rows * RowH + Foot + 2; Fit(m.Left + (m.Width - W * s) / 2, m.Top + Math.Max(12 * s, (m.Height - h * s) / 3), W, h, s); }
        protected override UIElement Build()
        {
            var t = Theme.Current; var s = Settings.Current; StackPanel left = new StackPanel(), right = new StackPanel();
            void Title_(StackPanel to, string text) { var x = Ui.Text(text, t.SubB, 12); to.Children.Add(new Border { Height = RowH, Child = x, Padding = new Thickness(0, 8, 0, 0) }); }
            void Row(StackPanel to, string keys, string what) { var cap = new Border { Height = 22, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(4), Background = t.KeyB, BorderBrush = t.LineB, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Child = Ui.Text(keys, t.InkB, 12) }; DockPanel.SetDock(cap, Dock.Right); var name = Ui.Text(what, t.InkB, 13); name.Margin = new Thickness(0, 0, 10, 0); to.Children.Add(new DockPanel { Height = RowH, Children = { cap, name } }); }
            Title_(left, "Your shortcuts"); Row(left, Shortcut.Show(s.SearchHotkey), "Search"); foreach (var k in Keys.All) if (k.On(s) && !string.IsNullOrWhiteSpace(k.Get(s))) Row(left, Shortcut.Show(k.Get(s)), k.Name);
            Title_(left, "In the search"); Row(left, ": and a word", "Only emoji"); Row(left, "Tab", "Look inside a folder"); Row(left, "Pizza in 12 min", "Set a reminder"); Row(left, "Ctrl + Enter", "Run as administrator, or show the file");
            Title_(right, "Windows"); if (s.WindowsKeyOpensStart) Row(right, "Win", "Start menu"); if (s.OwnShowDesktop) Row(right, "Win + D", "Desktop, and back again"); if (s.Files) Row(right, "Win + E", "Files"); if (s.GlassAltTab) { Row(right, "Alt + Tab", "Switch windows"); Row(right, "Alt + Tab, Delete", "Close the chosen window"); } if (s.ZonesOn) Row(right, "Shift + drag", "Snap a window into a zone"); if (s.QuickLook) Row(right, "Space", "Quick look at a file");
            Title_(right, "Mouse"); if (s.DockWheel) Row(right, "Scroll on a dock icon", "Volume of that app"); Row(right, "Middle click in the dock", "Another window"); if (CoinService.Chosen.Any(SolTicks.Live)) Row(right, "Scroll on a coin", "Time per candle"); if (CoinService.Chosen.Count > 1) Row(right, "Drag a coin", "Change the order"); Row(right, "Right-click in the dock", "Link, stack and arrange"); if (s.DropShelf) Row(right, "Drag files to the top", "Drop shelf");
            _rows = Math.Max(left.Children.Count, right.Children.Count); var title = Ui.Text("Shortcuts", t.InkB, 16, FontWeights.SemiBold); var close = ToolButton.Make("m6 6 12 12M18 6 6 18", "Close", Dismiss);
            var change = new PanelButton(8, "Change") { Height = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Center, Background = t.HoverB, Content = Ui.Text("Change", t.InkB, 13) }; change.Click += (o, e) => { Vanish(false); ChangeRequested?.Invoke(); };
            var ends = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { change, close } }; var head = new Grid { Height = Head, Margin = new Thickness(24, 0, 16, 0), Children = { title, ends } }; foreach (var x in new FrameworkElement[] { title, change, close }) x.VerticalAlignment = VerticalAlignment.Center;
            left.Margin = new Thickness(24, 0, 20, 0); right.Margin = new Thickness(20, 0, 24, 0); var two = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, VerticalAlignment = VerticalAlignment.Top, Children = { left, right } }; var all = new DockPanel(); DockPanel.SetDock(head, Dock.Top); all.Children.Add(head); all.Children.Add(two); return all;
        }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } else base.OnPreviewKeyDown(e); }
    }
}
