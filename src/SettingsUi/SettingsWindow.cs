using System.IO;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// Settings. An ordinary window: it stays open behind others, can be dragged, and is created anew after closing.
    /// Values with an event are not written here: the app does the work and changes the setting, this window shows what it finds.
    public partial class SettingsWindow : GlassWindow
    {
        internal const double Room = 28, Radius = 18;
        // Larger text gets more room. Fixed for the life of the window.
        double PanelWidth = Math.Round(780 * Math.Max(1, Ui.Pt(14) / 14)), PanelHeight = 620; readonly double LeastWidth = Math.Round(680 * Math.Max(1, Ui.Pt(14) / 14)), Sidebar = Math.Round(196 * Math.Max(1, Ui.Pt(14) / 14));
        internal const int CommitMs = 70;        // at most ~14 restyles a second while dragging

        readonly List<Action> _sync = new List<Action>(); readonly List<UIElement> _drawn = new List<UIElement>();
        readonly Dictionary<string, FrameworkElement> _controls = new Dictionary<string, FrameworkElement>();
        readonly DispatcherTimer _throttle; bool _pending, _pendingRestyle, _syncing;
        readonly Border _surface; readonly Grid _pages = new Grid(); readonly ListBox _nav; Button _recorder, _reset; TextBlock _recorderHelp;
        bool _recording; string _hotkey, _asked; int[] _before; string _beforeAccent; double _scale = 1;

        public event Action<bool> TaskbarHiddenRequested;
        public event Action<bool> AutostartRequested;
        public event Action<string> ThemeRequested;
        public event Action<string> HotkeyRequested;
        public event Action QuitRequested;

        public SettingsWindow() : base(true)
        {
            Shadow = Elevation.Window; Activated += (s, e) => SetShadowStrength(1); Deactivated += (s, e) => SetShadowStrength(.55); Kept.Add(this); Title = "Gloop settings"; AutomationProperties.SetName(this, Title);
            var was = Places.Of("Settings"); if (was != null && was.W > 0) { PanelWidth = Math.Max(LeastWidth, was.W); PanelHeight = Math.Max(420, was.H); }
            Width = PanelWidth + 2 * Room; Height = PanelHeight + 2 * Room;
            SettingsLook.Colours(Resources, Theme.Current); _hotkey = Settings.Current.SearchHotkey;
            _throttle = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(CommitMs) };
            _throttle.Tick += (s, e) => { if (_pending) Commit(); else _throttle.Stop(); };

            _nav = SettingsLook.List("Pages", false, SettingsLook.Item(6, "Hover", null, null, 0)); _nav.Margin = new Thickness(8, 0, 8, 0);
            Page("Overview", "M4 5h16v5H4zM4 14h7v5H4zM15 14h5v5h-5z", OverviewPage());
            Page("Look", "M12 3.500s6 6.200 6 10.500a6 6 0 0 1-12 0c0-4.300 6-10.500 6-10.500z", Look());
            const string screen = "M5 4h14a2 2 0 0 1 2 2v12a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-12a2 2 0 0 1 2 -2z ";
            Page("Dock", screen + "M8 16.500h8", DockPage());
            Page("Top bar", screen + "M3 8.500h18", TopBar());
            Page("Coins", "M4 12a8 8 0 1 0 16 0a8 8 0 1 0 -16 0z M8.500 14l2.500-3 2 2 2.500-3.500", CoinsPage());
            Page("Widgets", "M4 4h16v16H4zM12 7v5l3 2", WidgetsPage());
            Page("Start and search", "M4 11a7 7 0 1 0 14 0a7 7 0 1 0 -14 0z M20 20l-4-4", StartAndSearch());
            Page("Tools", "M5 5h6v6H5zM13 5h6v6h-6zM5 13h6v6H5zM13 13h6v6h-6z", Tools());
            Page("Zones", screen + "M9 4v16", Zones());
            Page("Shortcuts", "M5 6h14a2 2 0 0 1 2 2v8a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-8a2 2 0 0 1 2 -2zM7 10h.01M10.500 10h.01M14 10h.01M17.500 10h.01M8 14h8", KeysPage());
            Page("Workspaces", "M4 5h7v14H4zM14 5h6v6h-6zM14 14h6v5h-6z", WorkspacePage());
            Page("Hot corners", "M4 10V5.500A1.500 1.500 0 0 1 5.500 4H10M14 4h4.500A1.500 1.500 0 0 1 20 5.500V10M20 14v4.500a1.500 1.500 0 0 1 -1.500 1.500H14M10 20H5.500A1.500 1.500 0 0 1 4 18.500V14", Corners());
            Page("Game mode", "M7 7h10a5 5 0 0 1 5 5v2.500a2.800 2.800 0 0 1 -5 1.700L15.500 14h-7L7 16.200a2.800 2.800 0 0 1 -5 -1.700V12a5 5 0 0 1 5 -5zM8 9.500v3M6.500 11h3M15.500 11h.01M17.500 10h.01", Games());
            Page("System", "M4 8h9M17 8h3M4 16h3M11 16h9M13 8a2 2 0 1 0 4 0a2 2 0 1 0 -4 0zM7 16a2 2 0 1 0 4 0a2 2 0 1 0 -4 0z", SystemPage());
            _nav.SelectionChanged += (s, e) => ShowPage(); _nav.SelectedIndex = 0;

            var side = new DockPanel { Width = Sidebar }; var head = SettingsLook.Text("Settings", "Ink", 14, FontWeights.SemiBold); head.Margin = new Thickness(20, 20, 16, 12);
            DockPanel.SetDock(head, Dock.Top); side.Children.Add(head); var seek = SearchBox(); DockPanel.SetDock(seek, Dock.Top); side.Children.Add(seek); side.Children.Add(SlimScroll.Around(_nav)); _nav.VerticalAlignment = VerticalAlignment.Top;
            var line = new Border { Width = 1 }; line.SetResourceReference(Border.BackgroundProperty, "Line");
            var close = new Button { Width = 32, Height = 32, Content = SettingsLook.Icon("m6 6 12 12M18 6 6 18", 16, "Ink"), Margin = new Thickness(0, 12, 12, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            SettingsLook.Button(close, 6, "Close"); close.Click += (s, e) => Leave(); _controls["Close"] = close;
            var right = new Grid(); right.Children.Add(_pages); right.Children.Add(_hits = Hits()); right.Children.Add(close);
            var body = new DockPanel(); DockPanel.SetDock(side, Dock.Left); DockPanel.SetDock(line, Dock.Left); body.Children.Add(side); body.Children.Add(line); body.Children.Add(right);
            KeyboardNavigation.SetTabNavigation(body, KeyboardNavigationMode.Cycle);

            _surface = new Border { CornerRadius = new CornerRadius(Radius), BorderThickness = new Thickness(1), Width = PanelWidth, Height = PanelHeight, Margin = new Thickness(Room), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = Grips.Around(body, () => new Size(PanelWidth, PanelHeight), () => _scale, Resize, Remember) };
            _surface.SetResourceReference(Border.BorderBrushProperty, "Edge"); PaintGlass();
            _surface.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch (InvalidOperationException) { } Remember(); } };
            Content = _surface; Sync();
            Theme.Changed += OnTheme; Settings.Changed += Sync; SystemEvents.DisplaySettingsChanged += OnDisplay;
        }

        void Remember() { Native.RECT r; if (ShowActivated && IsVisible && Native.GetWindowRect(Hwnd, out r)) Places.Keep("Settings", r.Left, r.Top, PanelWidth, PanelHeight); }
        void Resize(double w, double h)
        {
            Native.RECT r; if (!Native.GetWindowRect(Hwnd, out r)) return; var a = Work(Native.MonitorFromWindow(Hwnd, 2)); PanelWidth = Math.Round(Math.Max(LeastWidth, Math.Min(w, (a.Right - r.Left) / _scale - Room))); PanelHeight = Math.Round(Math.Max(420, Math.Min(h, (a.Bottom - r.Top) / _scale - Room)));
            _surface.Width = PanelWidth; _surface.Height = PanelHeight; Place(r.Left, r.Top, (PanelWidth + 2 * Room) * _scale, (PanelHeight + 2 * Room) * _scale); Fit(_scale);
        }
        public event Action AddFolderRequested, LinkRequested, StackRequested;
        // ---- opening, closing, place
        /// Shows the window, or brings it to the front.
        public void Open()
        {
            bool first = !IsVisible; FocusReturn.Remember();
            if (first)
            {
                new WindowInteropHelper(this).EnsureHandle();
                double sc; Native.MonitorAt(MonitorForTest, out sc); var a = Work(Native.Monitors()[MonitorForTest]); double w = Width * sc, h = Height * sc;
                Place(a.Left + (a.Width - w) / 2, a.Top + (a.Height - h) / 2, w, h); Fit(sc); var was = Places.Of("Settings");
                if (was != null && ShowActivated)
                {
                    uint dx, dy; var m = Native.MonitorFromPoint(new Native.POINT { X = (int)(was.X + w / 2), Y = (int)(was.Y + 60) }, 2); if (Native.GetDpiForMonitor(m, 0, out dx, out dy) == 0) sc = dx / 96.0; a = Work(m);
                    PanelWidth = Math.Max(LeastWidth, Math.Min(PanelWidth, a.Width / sc)); PanelHeight = Math.Max(420, Math.Min(PanelHeight, a.Height / sc)); _surface.Width = PanelWidth; _surface.Height = PanelHeight; Place(was.X, was.Y, (PanelWidth + 2 * Room) * sc, (PanelHeight + 2 * Room) * sc); Fit(sc);
                }
                Show(); KeepOnScreen();
                if (Ui.Motion)
                {
                    var fade = new DoubleAnimation(0, 1, Ui.Time(160)) { EasingFunction = Ui.Ease };
                    BeginAnimation(ShownProperty, fade);
                }
            }
            else { Sync(); KeepInFront(true); if (_leaving) { _leaving = false; _surface.IsHitTestVisible = true; BeginAnimation(ShownProperty, new DoubleAnimation(1, Ui.Time(120)) { EasingFunction = Ui.Ease }); } }
            if (!ShowActivated) return;
            if (!FocusReturn.Take(Hwnd)) Log.Write("settings could not take the keyboard");
            Activate(); if (first) (_nav.SelectedItem as ListBoxItem)?.Focus();
        }
        static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(SettingsWindow), new PropertyMetadata(1.0, (d, e) => { var w = (SettingsWindow)d; w._surface.Opacity = (double)e.NewValue; w.SetGlassOpacity((double)e.NewValue); }));

        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); PaintGlass(); HwndSource.FromHwnd(Hwnd).AddHook(Hook); }
        [StructLayout(LayoutKind.Sequential)] struct WINDOWPOS { public IntPtr Hwnd, After; public int X, Y, W, H; public uint Flags; }
        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            // Dragging moves only this window: take the blur along.
            if (msg == 0x47) { Native.RECT r; if ((Marshal.PtrToStructure<WINDOWPOS>(l).Flags & (Native.SWP_NOMOVE | Native.SWP_NOSIZE)) != (Native.SWP_NOMOVE | Native.SWP_NOSIZE) && Native.GetWindowRect(h, out r)) PlaceBacking(r.Left, r.Top, r.Width, r.Height); }
            else if (msg == 0x21) FocusReturn.Remember();      // WM_MOUSEACTIVATE: the user is coming from another window
            return IntPtr.Zero;
        }
        void Fit(double scale) { _scale = scale; SetGlass(Math.Round(Room * scale), Math.Round(Room * scale), Math.Round(PanelWidth * scale), Math.Round(PanelHeight * scale), Radius * scale); }
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Fit(b.DpiScaleX); }
        static Native.RECT Work(IntPtr monitor) { var i = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(monitor, ref i); return i.rcWork; }
        void OnDisplay(object s, EventArgs e) => Dispatcher.BeginInvoke(new Action(KeepOnScreen));
        /// After a monitor went away or changed size.
        internal void KeepOnScreen()
        {
            if (!IsVisible) return;
            Native.RECT r; Native.GetWindowRect(Hwnd, out r); var a = Work(Native.MonitorFromWindow(Hwnd, 2)); int room = (int)(Room * _scale);
            int x = Math.Max(a.Left - room, Math.Min(a.Right + room - r.Width, r.Left)), y = Math.Max(a.Top - room, Math.Min(a.Bottom + room - r.Height, r.Top));
            if (x != r.Left || y != r.Top) Place(x, y, r.Width, r.Height);
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            var k = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key == Key.DeadCharProcessed ? e.DeadCharProcessedKey : e.Key;
            if (_keyNow != null)
            {
                var m = Keyboard.Modifiers; if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) m |= ModifierKeys.Windows;
                if (e.IsRepeat || TakeKey(k, m)) { e.Handled = true; return; }
            }
            else if (_recording)
            {
                var m = Keyboard.Modifiers; if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) m |= ModifierKeys.Windows;
                if (e.IsRepeat || Record(k, m)) { e.Handled = true; return; }
            }
            else if (k == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; if (_seek.Text.Length > 0) { _seek.Text = ""; _seek.Focus(); } else Leave(); return; }
            else if (k == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt) { e.Handled = true; Leave(); return; }
            else if (k == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _seek.Focus(); _seek.SelectAll(); return; }
            base.OnPreviewKeyDown(e);
        }
        protected override void OnDeactivated(EventArgs e) { base.OnDeactivated(e); StopRecording(); StopKey(); }
        internal static int MonitorForTest; bool _leaving;
        /// Fades out and then closes; opened again meanwhile, it comes back.
        void Leave()
        {
            if (_leaving) return; if (!Ui.Motion || !IsVisible) { Close(); return; }
            FocusReturn.Now(); _leaving = true; _surface.IsHitTestVisible = false; var fade = new DoubleAnimation(0, Ui.Time(Ui.Out)) { EasingFunction = Ui.Ease }; fade.Completed += (s, e) => { if (_leaving) Close(); }; BeginAnimation(ShownProperty, fade);
        }
        internal void LeaveForTest() => Leave();
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { base.OnClosing(e); if (!e.Cancel && IsVisible && !_leaving) FocusReturn.Now(); }
        protected override void OnClosed(EventArgs e)
        {
            Theme.Changed -= OnTheme; Settings.Changed -= Sync; SystemEvents.DisplaySettingsChanged -= OnDisplay;
            StopKey(); _throttle.Stop(); if (_pending) Commit();
            base.OnClosed(e);
        }

        // ---- applying
        /// Applies now, or with the next beat when something was applied just before.
        void Apply(bool restyle) { _pending = true; _pendingRestyle |= restyle; if (!_throttle.IsEnabled) Commit(); }
        void Commit()
        {
            bool restyle = _pendingRestyle; _pending = _pendingRestyle = false; _throttle.Stop(); _throttle.Start();
            if (restyle) Theme.Restyle();
            Settings.Apply();
        }
        void OnTheme() { SettingsLook.Colours(Resources, Theme.Current); PaintGlass(); foreach (var d in _drawn) d.InvalidateVisual(); Sync(); }
        void PaintGlass() => _surface.Background = HasBlur || Hwnd == IntPtr.Zero ? Theme.Current.GlassB : Theme.B(Theme.Current.Solid);
        /// Shows the current settings. Also undoes a switch the app refused.
        void Sync() { if (_syncing) return; _syncing = true; try { foreach (var s in _sync) s(); } finally { _syncing = false; } }
        void Ask(Action raise) { try { raise(); } finally { Sync(); } }

        // ---- pages
        UIElement[] Look()
        {
            var modes = new[] { "system", "light", "dark" }; var names = new[] { "Follow Windows", "Light", "Dark" };
            var theme = SettingsLook.List("Theme", true, SettingsLook.Item(6, "Accent", "Knob", null, 2));
            foreach (var n in names) theme.Items.Add(new ListBoxItem { Content = n, FontSize = Ui.Pt(13), Height = 28, Padding = new Thickness(12, 0, 12, 0) });
            theme.SelectionChanged += (s, e) => { if (!_syncing && theme.SelectedIndex >= 0) Ask(() => ThemeRequested?.Invoke(modes[theme.SelectedIndex])); };
            _sync.Add(() => theme.SelectedIndex = Array.IndexOf(modes, Theme.Mode)); _controls["Theme"] = theme;
            var box = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(2), Child = theme }; box.SetResourceReference(Border.BackgroundProperty, "Line");

            var accent = SettingsLook.List("Accent", true, SettingsLook.Item(15, null, null, "Ink", 2));
            foreach (var a in Theme.Accents)
            {
                var dot = new AccentDot(a[0]); _drawn.Add(dot); var item = new ListBoxItem { Content = dot, Width = 30, Height = 30, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(accent.Items.Count == 0 ? 0 : 4, 0, 0, 0) };
                AutomationProperties.SetName(item, char.ToUpperInvariant(a[0][0]) + a[0].Substring(1)); accent.Items.Add(item);
            }
            accent.SelectionChanged += (s, e) => { if (_syncing || accent.SelectedIndex < 0) return; Settings.Current.Accent = Theme.Accents[accent.SelectedIndex][0]; Apply(true); };
            _sync.Add(() => accent.SelectedIndex = Array.FindIndex(Theme.Accents, a => a[0] == Settings.Current.Accent)); _controls["Accent"] = accent;

            var no = GlassWindow.Filtered ? null : "Not available on this PC";
            var clear = Slider("Glass clearness", no ?? "How much shows through", 0, 100, true, () => Settings.Current.GlassClear, v => Settings.Current.GlassClear = v);
            var colour = Slider("Colour strength", no ?? "How vivid the colours behind it are", 0, 100, true, () => Settings.Current.GlassColor, v => Settings.Current.GlassColor = v);
            if (no != null) _controls["Glass clearness"].IsEnabled = _controls["Colour strength"].IsEnabled = false;
            var frost = Slider("Blur in the glass", "Liquid glass only. More makes text easier to read", 0, 100, true, () => Settings.Current.GlassFrost, v => Settings.Current.GlassFrost = v);
            var bend = Slider("Bend at the edges", "Liquid glass only", 0, 100, true, () => Settings.Current.GlassBend, v => Settings.Current.GlassBend = v);
            var liquid = Switch("Liquid glass", "Clear, and bends what is behind it. Off is the frosted glass", () => Settings.Current.GlassLiquid, v => { Settings.Current.GlassLiquid = v; Apply(true); });
            var field = new ColourField("Any colour"); _drawn.Add(field); _controls["Any colour"] = field; field.Chosen += c => { Settings.Current.Accent = Colours.Text(c); Apply(true); };
            _sync.Add(() => { Color c; field.Show(Colours.TryParse(Settings.Current.Accent, out c) ? c : (Color?)null); }); var any = Row("Any colour", "Drag to pick your own", field); any.Height = 76; var before = "teal";
            return new UIElement[]
            {
                Row("Theme", null, box), liquid, frost, bend, clear, colour, Row("Accent", null, accent), any,
                Switch("Colour from the wallpaper", "Follows when the wallpaper changes", () => Settings.Current.Accent == "wallpaper", v => { if (v) { before = Settings.Current.Accent; Settings.Current.Accent = "wallpaper"; } else Settings.Current.Accent = before; Apply(true); }),
                Slider("Shadows", null, 0, 100, true, () => Settings.Current.ShadowStrength, v => Settings.Current.ShadowStrength = v, true),
                Slider("Text size", "Reopen this window to see it here", 90, 120, true, () => Settings.Current.TextSize, v => Settings.Current.TextSize = v),
                Choice("Animations", null, new[] { "Off", "Slow", "Normal", "Fast" }, new[] { "off", "slow", "normal", "fast" }, () => Settings.Current.AnimationSpeed, v => Settings.Current.AnimationSpeed = v),
            };
        }
        UIElement[] DockPage() => new[]
        {
            Slider("Size", null, 50, 110, false, () => Settings.Current.DockSize, v => Settings.Current.DockSize = v),
            Slider("Magnification", "Icon growth under the pointer", 0, 100, false, () => Settings.Current.DockMagnify, v => Settings.Current.DockMagnify = v, true),
            Slider("Space between icons", null, 2, 24, false, () => Settings.Current.DockGap, v => Settings.Current.DockGap = v, false, " px"),
            Slider("Round corners", null, 0, 34, false, () => Settings.Current.DockCorners, v => Settings.Current.DockCorners = v, true, " px"),
            Choice("Click on an open app", null, new[] { "Automatic", "Minimize", "Switch", "Show windows" }, new[] { "auto", "minimize", "switch", "windows" }, () => Settings.Current.DockClick, v => Settings.Current.DockClick = v),
            Switch("Hide when a window is in the way", "Move the pointer to the bottom edge to bring it back", () => Settings.Current.DockHidesForWindows, v => Settings.Current.DockHidesForWindows = v),
            Switch("Show Recycle Bin", null, () => Settings.Current.DockShowsBin, v => Settings.Current.DockShowsBin = v),
            Switch("Show open windows on hover", null, () => Settings.Current.DockPreviews, v => Settings.Current.DockPreviews = v),
            Switch("Show unread numbers", "For chat apps such as Discord", () => Settings.Current.DockBadges, v => Settings.Current.DockBadges = v),
            Switch("Icons react", "They hop until the app is open, and get an amber line when it wants you", () => Settings.Current.DockReacts, v => Settings.Current.DockReacts = v),
            Switch("Show downloads", "A ring on the browser and on the Downloads folder while a file arrives", () => Settings.Current.DockDownloads, v => Settings.Current.DockDownloads = v),
            Switch("Scroll to change an app's volume", "Turn the wheel over its icon", () => Settings.Current.DockWheel, v => Settings.Current.DockWheel = v),
            Row("Folders in the dock", "Right-click one in the dock to remove it", ButtonFor("Add", "Add a folder to the dock", () => AddFolderRequested?.Invoke())),
        };
        UIElement[] TopBar() => new[]
        {
            Switch("Show window title", null, () => Settings.Current.TopBarShowsTitle, v => Settings.Current.TopBarShowsTitle = v),
            Switch("Show seconds in the clock", null, () => Settings.Current.ClockSeconds, v => Settings.Current.ClockSeconds = v),
            Switch("Keep maximized windows below the bar", "Not while the bar hides itself", () => Settings.Current.TopBarReservesSpace, v => Settings.Current.TopBarReservesSpace = v),
            Switch("Hide the top bar", "Move the pointer to the top edge to bring it back", () => Settings.Current.TopBarHides, v => Settings.Current.TopBarHides = v),
            OrderRow(),
            Switch("Show the current song", null, () => Settings.Current.TopBarSong, v => Settings.Current.TopBarSong = v),
            Switch("Show the line being sung", "In the bar, in place of the song title. Looks each song up on LRCLIB.net", () => Settings.Current.BarLyrics, v => Settings.Current.BarLyrics = v),
            Switch("Lyrics in the song panel", "From LRCLIB.net, by title and artist", () => Settings.Current.SongLyrics, v => Settings.Current.SongLyrics = v),
            Switch("Floating lyrics", "The line being sung in large text over the desktop. Drag it anywhere", () => Settings.Current.FloatLyrics, v => Settings.Current.FloatLyrics = v),
            Switch("Like button beside the song", "Saves it to Liked Songs in Spotify", () => Settings.Current.SongLike, v => Settings.Current.SongLike = v),
            Switch("Song history", "The last 50 songs, in the song panel. Saved on this PC only", () => Settings.Current.KeepSongs, v => { Settings.Current.KeepSongs = v; if (!v) SongHistory.Clear(); }),
            Switch("Album cover colours", "The song panel takes on the colours of the cover", () => Settings.Current.CoverColours, v => Settings.Current.CoverColours = v),
            Switch("Dynamic island", "A new song, a recording or a finished download shows under the middle of the bar", () => Settings.Current.Island, v => Settings.Current.Island = v),
            Switch("Drop shelf", "Drag files to the top bar to park them, drag them out again anywhere", () => Settings.Current.DropShelf, v => Settings.Current.DropShelf = v),
            Stat("Show CPU use", s => s.StatsCpu, (s, v) => s.StatsCpu = v), Stat("Show memory use", s => s.StatsMemory, (s, v) => s.StatsMemory = v),
            Stat("Show download speed", s => s.StatsDown, (s, v) => s.StatsDown = v), Stat("Show upload speed", s => s.StatsUp, (s, v) => s.StatsUp = v),
            Stat("Show graphics card use", s => s.StatsGpu, (s, v) => s.StatsGpu = v), Stat("Show graphics card temperature", s => s.StatsHeat, (s, v) => s.StatsHeat = v),
            Switch("Show AI limits", "What is left of your Claude and Codex plans. Asks Claude Code every five minutes, which uses none of the plan", () => Settings.Current.TopBarLimits, v => Settings.Current.TopBarLimits = v),
            Switch("Show microphone and camera in use", "And which app uses them", () => Settings.Current.TopBarSensors, v => Settings.Current.TopBarSensors = v),
            Switch("Show the weather", null, () => Settings.Current.TopBarWeather, v => Settings.Current.TopBarWeather = v),
            WeatherRow(),
            Switch("Fahrenheit", null, () => Settings.Current.WeatherFahrenheit, v => Settings.Current.WeatherFahrenheit = v),
        };
        const string RecorderIdle = "Opens search from any app";
        UIElement[] StartAndSearch()
        {
            _recorder = new Button { Content = SettingsLook.Text("", "Ink", 13) }; SettingsLook.Button(_recorder, 6, "Search shortcut"); SettingsLook.Raised(_recorder); _recorder.MinWidth = 136; _controls["Search shortcut"] = _recorder;
            _recorder.Click += (s, e) => { if (_recording) StopRecording(); else StartRecording(); };
            _recorder.LostKeyboardFocus += (s, e) => StopRecording();
            var row = Row("Search shortcut", RecorderIdle, _recorder, out _recorderHelp); AutomationProperties.SetLiveSetting(_recorderHelp, AutomationLiveSetting.Polite); ShowHotkey(_hotkey);
            return new[] { Switch("Windows key opens the Glass Start menu", "When off, it opens the Windows one", () => Settings.Current.WindowsKeyOpensStart, v => Settings.Current.WindowsKeyOpensStart = v),
                Switch("Start brings the bar and the dock", "Over a full-screen window too, for as long as you use them", () => Settings.Current.StartShowsBars, v => Settings.Current.StartShowsBars = v), row,
                Switch("Find every file on this PC", "Keeps all file names in memory, about 300 MB. When off, search covers your own folders", () => Settings.Current.FastFileSearch, v => Settings.Current.FastFileSearch = v),
                Switch("Steam games and quick words", "\u201Cyt lo-fi\u201D for YouTube, and gh, g, maps and wiki. They open in your browser", () => Settings.Current.SearchExtras, v => Settings.Current.SearchExtras = v) };
        }
        /// One switch for the whole item came first; whoever turned that off sees four switches that are off.
        FrameworkElement Stat(string label, Func<Settings, bool> get, Action<Settings, bool> set) => Switch(label, null, () => Settings.Current.TopBarStats && get(Settings.Current), v =>
        {
            var s = Settings.Current; if (!s.TopBarStats) { s.StatsCpu = s.StatsMemory = s.StatsDown = s.StatsUp = s.StatsGpu = s.StatsHeat = false; s.TopBarStats = true; } set(s, v);
        });
        UIElement OrderRow()
        {
            var strip = new OrderStrip("Order in the top bar", new Dictionary<string, string> { { "song", "Song" }, { "stats", "Stats" }, { "limits", "AI limits" }, { "coins", "Coins" }, { "wallet", "Wallet" }, { "weather", "Weather" }, { "search", "Search" }, { "shelf", "Shelf" }, { "sensors", "Mic" }, { "tray", "Apps" }, { "status", "Controls" }, { "clock", "Clock" } }); _controls["Order"] = strip.List; Strip = strip;
            strip.Moved += o => { Settings.Current.TopBarOrder = o; Apply(false); }; _sync.Add(() => { strip.Show(Settings.OrderOf(Settings.Current.TopBarOrder)); foreach (ListBoxItem i in strip.List.Items) if ((string)i.Tag == "coins") i.Visibility = Settings.Current.CoinsLeft ? Visibility.Collapsed : Visibility.Visible; });
            var label = SettingsLook.Text("Order", "Ink"); var help = SettingsLook.Text("Drag them into the order you like", "Sub", 13); strip.List.Margin = new Thickness(0, 8, 0, 8);
            return new StackPanel { Margin = new Thickness(12, 8, 12, 0), Children = { label, help, strip.List } };
        }
        internal OrderStrip Strip;
        FrameworkElement Choice(string label, string helper, string[] names, string[] values, Func<string> get, Action<string> set)
        {
            var l = SettingsLook.List(label, true, SettingsLook.Item(6, "Accent", "Knob", null, 2)); foreach (var n in names) l.Items.Add(new ListBoxItem { Content = n, FontSize = Ui.Pt(13), Height = 28, Padding = new Thickness(10, 0, 10, 0) });
            l.SelectionChanged += (s, e) => { if (_syncing || l.SelectedIndex < 0) return; set(values[l.SelectedIndex]); Apply(false); }; _sync.Add(() => l.SelectedIndex = Math.Max(0, Array.IndexOf(values, get()))); _controls[label] = l;
            var box = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(2), Child = l }; box.SetResourceReference(Border.BackgroundProperty, "Line"); return Row(label, helper, box);
        }
        FrameworkElement Corner(int k, string label) => Choice(label, null, new[] { "Off", "Overview", "Desktop", "Lock" }, new[] { "", "overview", "desktop", "lock" }, () => Settings.CornerAt(k), v =>
        {
            var c = Enumerable.Range(0, 4).Select(Settings.CornerAt).ToList(); c[k] = v; Settings.Current.Corners = c;
        });
        UIElement[] Corners()
        {
            var about = SettingsLook.Text("Rest the pointer in a corner of the screen for a moment. Overview spreads out all open windows, Desktop shows the desktop.", "Sub", 13); about.TextWrapping = TextWrapping.Wrap; about.Margin = new Thickness(12, 0, 12, 12);
            return new UIElement[] { about, Corner(0, "Top left"), Corner(1, "Top right"), Corner(2, "Bottom left"), Corner(3, "Bottom right") };
        }

        // ---- zones
        UIElement[] Zones()
        {
            var l = new List<UIElement>
            {
                Switch("Snap with Shift", "Hold Shift while dragging a window, then let go over a zone", () => Settings.Current.ZonesOn, v => Settings.Current.ZonesOn = v),
                Switch("Keep windows in their zones", "Each window returns to its own screen and zone", () => Settings.Current.ZonesKeep, v => Settings.Current.ZonesKeep = v),
                Switch("Open windows side by side together", "Coming back to one brings the windows in the zones beside it", () => Settings.Current.ZonesTogether, v => Settings.Current.ZonesTogether = v),
                Row("Stack windows", "Several windows in one place, with tabs above them", ButtonFor("Choose", "Choose windows to stack", () => StackRequested?.Invoke())),
                Row("Link windows", "Any open windows, with or without zones", ButtonFor("Choose", "Choose windows to link", () => LinkRequested?.Invoke())),
            };
            var n = Math.Max(1, Native.Monitors().Count); for (var k = 0; k < n; k++) l.Add(ZoneRow(k, n == 1 ? "Your screen" : k == 0 ? "Main screen" : n == 2 ? "Second screen" : "Screen " + (k + 1)));
            var about = SettingsLook.Text("Near the line between two zones, a window fills both.", "Sub", 13); about.Margin = new Thickness(12, 4, 12, 0); l.Add(about); return l.ToArray();
        }
        UIElement ZoneRow(int k, string label)
        {
            var strip = new ZoneStrip(label + " zones"); _drawn.Add(strip); _controls[label] = strip; void Use(double[] w) { ZoneMath.Save(k, w); Apply(false); } strip.Changed += Use; _sync.Add(() => strip.Show(ZoneMath.Parse(ZoneMath.Of(k))));
            var less = ButtonFor("Remove zone", "Remove a zone, " + label, () => Use(ZoneMath.Remove(ZoneMath.Parse(ZoneMath.Of(k))))); var more = ButtonFor("Add zone", "Add a zone, " + label, () => Use(ZoneMath.Add(ZoneMath.Parse(ZoneMath.Of(k))))); more.Margin = new Thickness(8, 0, 0, 0);
            _sync.Add(() => { var c = ZoneMath.Parse(ZoneMath.Of(k)).Length; less.IsEnabled = c > 1; more.IsEnabled = c < ZoneMath.Most; less.Opacity = less.IsEnabled ? 1 : .5; more.Opacity = more.IsEnabled ? 1 : .5; });
            var name = Row(label, "Drag a line to change the widths", new StackPanel { Orientation = Orientation.Horizontal, Children = { less, more } }); name.Margin = new Thickness(0);
            return new StackPanel { Margin = new Thickness(12, 4, 12, 12), Children = { name, strip } };
        }

        // ---- game mode
        internal static Func<IEnumerable<WinInfo>> OpenApps = () => WindowTracker.Windows;
        StackPanel _games; string _gamesShown;
        UIElement[] Games()
        {
            var about = SettingsLook.Text("While one of these is in front, the bar, the dock, all shortcuts and the listening for keys are off. For games with a strict anti-cheat it is safer to quit Gloop first.", "Sub", 13); about.TextWrapping = TextWrapping.Wrap; about.Margin = new Thickness(12, 0, 12, 12);
            _games = new StackPanel(); _sync.Add(ShowGames); return new UIElement[] { about, _games };
        }
        void ShowGames()
        {
            var mine = Settings.Current.GameApps ?? new List<string>(); var open = OpenApps().Where(w => !string.IsNullOrEmpty(w.ExePath) && !w.ExePath.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase) && !FilesApp.Is(w.AppId)).GroupBy(w => w.ExePath, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).Where(w => !mine.Contains(w.ExePath, StringComparer.OrdinalIgnoreCase)).ToList();
            var key = string.Join("|", mine) + "||" + string.Join("|", open.Select(w => w.ExePath)); if (key == _gamesShown) return; _gamesShown = key; _games.Children.Clear();
            void Head(string t) { var h = SettingsLook.Text(t, "Ink", 14, FontWeights.SemiBold); h.Margin = new Thickness(12, 12, 12, 4); _games.Children.Add(h); }
            Head("Your games"); if (mine.Count == 0) { var none = SettingsLook.Text("None yet", "Sub", 13); none.Margin = new Thickness(12, 8, 12, 8); _games.Children.Add(none); }
            foreach (var p in mine) { var path = p; var name = Path.GetFileNameWithoutExtension(p); _games.Children.Add(Row(name, null, ButtonFor("Remove", "Remove " + name, () => SetGames(mine.Where(x => x != path))))); }
            _games.Children.Add(Row("Another program", null, ButtonFor("Browse", "Choose a program file", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = "Programs|*.exe", Title = "Choose a game" }; if (d.ShowDialog(this) == true) SetGames(mine.Concat(new[] { d.FileName }));
            })));
            if (open.Count > 0) Head("Open now"); foreach (var w in open) { var path = w.ExePath; var name = string.IsNullOrEmpty(w.AppName) ? Path.GetFileNameWithoutExtension(path) : w.AppName; _games.Children.Add(Row(name, null, ButtonFor("Add", "Add " + name, () => SetGames(mine.Concat(new[] { path }))))); }
        }
        void SetGames(IEnumerable<string> to) { Settings.Current.GameApps = to.Distinct(StringComparer.OrdinalIgnoreCase).ToList(); Apply(false); ShowGames(); }

        // ---- the whole setup as a file
        /// Takes over a file; false when it is not one of ours.
        public event Func<string, bool> LoadRequested; TextBlock _fileHelp;
        UIElement FileRow()
        {
            var save = ButtonFor("Save", "Save your setup to a file", () =>
            {
                var d = new Microsoft.Win32.SaveFileDialog { Filter = "Gloop setup|*.json", FileName = "Gloop setup.json", Title = "Save your setup" }; if (d.ShowDialog(this) != true) return;
                if (_pending) Commit(); try { Settings.Export(d.FileName); _fileHelp.Text = "Saved"; } catch (Exception x) { Log.Write("setup not saved: " + x.GetType().Name); _fileHelp.Text = "Could not be saved there"; }
            });
            var load = ButtonFor("Load", "Load a setup from a file", () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Gloop setup|*.json", Title = "Load a setup" }; if (d.ShowDialog(this) == true) _fileHelp.Text = LoadRequested != null && LoadRequested(d.FileName) ? "Loaded" : "That is not a Gloop setup"; });
            load.Margin = new Thickness(8, 0, 0, 0); return Row("Your setup", "All settings and pins, in one file", new StackPanel { Orientation = Orientation.Horizontal, Children = { save, load } }, out _fileHelp);
        }

        /// Replaced by tests, which must not go online.
        internal static Func<string, System.Threading.Tasks.Task<System.Collections.Generic.IList<Place>>> FindPlace = WeatherService.Find;
        StackPanel _placeHits; TextBox _place; int _placeAsk;
        UIElement WeatherRow()
        {
            _place = new TextBox { Width = 168, Height = 30, FontSize = Ui.Pt(13), Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), Background = Brushes.Transparent, MaxLength = 80 };
            _place.SetResourceReference(Control.ForegroundProperty, "Ink"); _place.SetResourceReference(TextBox.CaretBrushProperty, "Ink"); AutomationProperties.SetName(_place, "Town for the weather"); _controls["Town"] = _place;
            _place.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; LookUp(); } };
            _sync.Add(() => { if (!_place.IsKeyboardFocused) _place.Text = Settings.Current.WeatherPlace; }); _placeHits = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };
            var frame = new Border { CornerRadius = new CornerRadius(6), Child = _place }; frame.SetResourceReference(Border.BackgroundProperty, "Line");
            var find = ButtonFor("Find", "Find the town", LookUp); find.Margin = new Thickness(8, 0, 0, 0);
            return new StackPanel { Children = { Row("Town", "Looked up at Open-Meteo.com", new StackPanel { Orientation = Orientation.Horizontal, Children = { frame, find } }), _placeHits } };
        }
        async void LookUp()
        {
            var name = _place.Text.Trim(); var ask = ++_placeAsk; _placeHits.Children.Clear();
            if (name.Length == 0) { SetPlace("", 0, 0); return; }
            void Say(string t) { _placeHits.Children.Clear(); var x = SettingsLook.Text(t, "Sub", 13); x.Margin = new Thickness(0, 0, 0, 12); _placeHits.Children.Add(x); }
            Say("Searching");
            System.Collections.Generic.IList<Place> found; try { found = await FindPlace(name); } catch (Exception x) { if (ask == _placeAsk) Say("Could not reach Open-Meteo.com"); Log.Write("weather search: " + x.GetType().Name); return; }
            if (ask != _placeAsk) return; if (found.Count == 0) { Say("No town found"); return; }
            _placeHits.Children.Clear();
            foreach (var p in found) { var b = ButtonFor(p.Label, "Use " + p.Label, () => SetPlace(p.Name, p.Lat, p.Lon)); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 0, 0, 8); _placeHits.Children.Add(b); }
        }
        void SetPlace(string name, double lat, double lon)
        {
            _placeHits.Children.Clear(); var s = Settings.Current; s.WeatherPlace = name; s.WeatherLat = lat; s.WeatherLon = lon; _place.Text = name; Apply(false);
        }
        UIElement[] Tools() => new[]
        {
            Switch("Bar and dock on every monitor", null, () => Settings.Current.SecondMonitor, v => Settings.Current.SecondMonitor = v),
            Switch("Glass volume pop-up", "For the volume keys", () => Settings.Current.OwnVolumePopup, v => Settings.Current.OwnVolumePopup = v),
            Switch("File explorer", "Opens folders from the dock, search and Win+E", () => Settings.Current.Files, v => Settings.Current.Files = v),
            Choice("Explorer layout", null, new[] { "Columns with preview", "Sidebar and tabs" }, new[] { "columns", "sidebar" }, () => Settings.Current.FilesLayout, v => Settings.Current.FilesLayout = v),
            Switch("Quick look", "Press Space on a file in File Explorer or on the desktop", () => Settings.Current.QuickLook, v => Settings.Current.QuickLook = v),
            Switch("Glass Alt+Tab", "Live pictures of your windows", () => Settings.Current.GlassAltTab, v => Settings.Current.GlassAltTab = v),
            Switch("Win+D brings windows back", "Press once for the desktop, again for all your windows", () => Settings.Current.OwnShowDesktop, v => Settings.Current.OwnShowDesktop = v),
            Switch("Trading mode", "J7, Axiom and Discord in their places, other apps silent", () => Settings.Current.TradingKey, v => Settings.Current.TradingKey = v),
            Switch("Clipboard history", "Forgotten when Gloop quits", () => Settings.Current.ClipboardHistory, v => Settings.Current.ClipboardHistory = v),
            Switch("Quick notes", "Saved on this PC only", () => Settings.Current.QuickNotes, v => Settings.Current.QuickNotes = v),
            Switch("Messages as a glass pill", "Top right, not seen in shared screens. Turn on Do not disturb under the clock, or Windows shows its own as well", () => Settings.Current.MessagePill, v => Settings.Current.MessagePill = v),
            Switch("Hide repeated messages", "Shows a message once when a second app or your phone sends it too", () => Settings.Current.HideRepeats, v => Settings.Current.HideRepeats = v),
            Switch("Notifications under the clock", "Together with the calendar", () => Settings.Current.NotificationPanel, v => Settings.Current.NotificationPanel = v),
            Switch("Clips", "Keeps the last moments of your screen ready in memory. " + Shortcut.Show(Settings.Current.ClipHotkey) + " saves them, in games too", () => Settings.Current.Clips, v => Settings.Current.Clips = v),
            Choice("Length of a clip", "Longer ones need more memory, two minutes about 400 MB", new[] { "15 s", "30 s", "1 min", "2 min" }, new[] { "15", "30", "60", "120" }, () => Settings.Current.ClipSeconds.ToString(), v => Settings.Current.ClipSeconds = int.Parse(v)),
            Native.Monitors().Count < 2 ? null : Choice("Screen for clips", "Always all of it, never just a game. With every screen, a clip shows the one your pointer is on", Native.Monitors().Select((m, i) => i == 0 ? "Main" : "Screen " + (i + 1)).Concat(new[] { "Every" }).ToArray(), Native.Monitors().Select((m, i) => i.ToString()).Concat(new[] { "all" }).ToArray(), () => Settings.Current.ClipScreen, v => Settings.Current.ClipScreen = v),
            Choice("Pictures per second in clips", null, new[] { "30", "60" }, new[] { "30", "60" }, () => Settings.Current.ClipFps.ToString(), v => Settings.Current.ClipFps = int.Parse(v)),
            Switch("Your microphone in clips", "Together with what the PC plays", () => Settings.Current.ClipMic, v => Settings.Current.ClipMic = v),
            Switch("Today", "Weather, reminders, coins and your last note, once a day when you sit down", () => Settings.Current.TodayPanel, v => Settings.Current.TodayPanel = v),
            Switch("Screen time", "Counts the time per app, on this PC only", () => Settings.Current.ScreenTime, v => Settings.Current.ScreenTime = v),
            DiscordStatus.Available ? Switch("Status in Discord", "Your friends see \u201CPlaying Gloop\u201D for how long, and a GitHub button", () => Settings.Current.DiscordStatus, v => Settings.Current.DiscordStatus = v) : null,
            Switch("Say when Claude is done", "Or has a question, while another window is in front. Reads the session files of Claude Code on this PC", () => Settings.Current.ClaudeDone, v => Settings.Current.ClaudeDone = v),
            Switch("Screen brightness", "In the quick panel, for monitors that allow it", () => Settings.Current.ScreenLights, v => Settings.Current.ScreenLights = v),
            Switch("Battery levels", "Bluetooth devices in the quick panel, with a warning at 15%", () => Settings.Current.Batteries, v => Settings.Current.Batteries = v),
            Switch("Glass menus for background apps", "Apps that draw their own menu keep it", () => Settings.Current.GlassTrayMenus, v => Settings.Current.GlassTrayMenus = v),
            Switch("iPhone app", "Files, text and music keys in your home network. Search for \u201CiPhone\u201D to connect", () => Settings.Current.PhoneLink, v => Settings.Current.PhoneLink = v),
            Switch("iPhone screen on this PC", "You start it in the iPhone app, under \u201CShow my screen\u201D", () => Settings.Current.PhoneScreen, v => Settings.Current.PhoneScreen = v),
            Switch("iPhone sound on this PC", "Over Wi-Fi, without Bluetooth. You start it in the iPhone app, under \u201CPlay my sound\u201D", () => Settings.Current.PhoneSound, v => Settings.Current.PhoneSound = v),
            Switch("Sound with the iPhone screen", "Takes over from Bluetooth while you share", () => Settings.Current.PhoneScreenSound, v => Settings.Current.PhoneScreenSound = v),
            Choice("Login codes", "From notifications, SMS and email. Search for \u201CLogin codes\u201D to set it up", new[] { "Off", "Click to copy", "Copy at once" }, new[] { "off", "ask", "copy" }, () => Settings.Current.LoginCodes, v => Settings.Current.LoginCodes = v),
            Row("Window overview", "Spreads out all open windows", ButtonFor("Shortcut", "Change the shortcut of the window overview", () => GoTo("Shortcuts"))),
        }.Where(x => x != null).ToArray();
        FrameworkElement UpdateRow()
        {
            var b = ButtonFor("Check", "Look for an update", () => { if (Updates.Ready != null) Updates.Install(); else Updates.Check(true); }); TextBlock help; var row = Row("Version " + Updates.Text(Updates.Mine), "", b, out help);
            void Show() { help.Text = Updates.State.Length > 0 ? Updates.State : "Updates come from GitHub"; b.IsEnabled = !Updates.Busy; ((TextBlock)b.Content).Text = Updates.Ready != null ? "Update" : "Check"; AutomationProperties.SetName(b, Updates.Ready != null ? "Update Gloop" : "Look for an update"); }
            Show(); Updates.Changed += Show; Closed += (s, e) => Updates.Changed -= Show; return row;
        }
        UIElement[] SystemPage()
        {
            _reset = ButtonFor("Reset", "Reset looks to defaults", ResetLooks); var quit = ButtonFor("Quit", "Quit Gloop", () => QuitRequested?.Invoke());
            _sync.Add(() => { if (_before != null && !LooksAreDefault()) Undoable(false); });
            return new[]
            {
                Switch("Hide the Windows taskbar", "It comes back when Gloop quits", () => Settings.Current.HideWindowsTaskbar, v => TaskbarHiddenRequested?.Invoke(v), true),
                Switch("Start with Windows", null, () => Settings.Current.StartWithWindows, v => AutostartRequested?.Invoke(v), true),
                UpdateRow(),
                Switch("Look for updates", "Asks GitHub once a day, nothing about you is sent", () => Settings.Current.LookForUpdates, v => Settings.Current.LookForUpdates = v),
                FileRow(),
                Row("Reset looks to defaults", "Glass, accent, sizes, shadows and dock shape", _reset),
                Row("Quit Gloop", null, quit),
            };
        }

        // ---- reset, with a way back
        static int[] Looks(Settings s) => new[] { s.GlassClear, s.GlassColor, s.DockSize, s.DockMagnify, s.ShadowStrength, s.TextSize, s.DockGap, s.DockCorners };
        static bool LooksAreDefault() { var d = new Settings(); return Looks(d).SequenceEqual(Looks(Settings.Current)) && d.Accent == Settings.Current.Accent; }
        void ResetLooks()
        {
            var s = Settings.Current; var d = new Settings(); int[] to = _before ?? Looks(d); var accent = _before != null ? _beforeAccent : d.Accent;
            if (_before != null) Undoable(false); else { if (LooksAreDefault()) return; _before = Looks(s); _beforeAccent = s.Accent; Undoable(true); }
            s.GlassClear = to[0]; s.GlassColor = to[1]; s.DockSize = to[2]; s.DockMagnify = to[3]; s.ShadowStrength = to[4]; s.TextSize = to[5]; s.DockGap = to[6]; s.DockCorners = to[7]; s.Accent = accent;
            Sync(); Apply(true);
        }
        void Undoable(bool on)
        {
            if (!on) _before = null;
            ((TextBlock)_reset.Content).Text = on ? "Undo" : "Reset"; AutomationProperties.SetName(_reset, on ? "Undo reset of looks" : "Reset looks to defaults");
        }

        // ---- search shortcut
        /// The app's answer to HotkeyRequested. active = the combination that works now.
        public void SetHotkeyResult(bool ok, string active) { _recording = false; _hotkey = active; ShowHotkey(active); Help(ok ? RecorderIdle : _asked == null ? "Already used by another app" : Shortcut.Show(_asked) + " is already used by another app", !ok); _asked = null; }
        internal void StartRecording() { _recording = true; ((TextBlock)_recorder.Content).Text = "Press the keys"; Help("Esc cancels", false); }
        void StopRecording() { if (!_recording) return; _recording = false; ShowHotkey(_hotkey); Help(RecorderIdle, false); }
        /// False lets the key do its normal job.
        internal bool Record(Key k, ModifierKeys m)
        {
            if (m == ModifierKeys.None && k == Key.Escape) { StopRecording(); return true; }
            if ((m & ~ModifierKeys.Shift) == 0 && k == Key.Tab) { StopRecording(); return false; }
            string combo, why;
            switch (Shortcut.Read(k, m, out combo, out why))
            {
                case Shortcut.Result.Refused: Help(why, true); break;
                case Shortcut.Result.Done:
                    if (combo == _hotkey) { StopRecording(); break; }
                    _recording = false; _asked = combo; ShowHotkey(combo); Help(RecorderIdle, false); HotkeyRequested?.Invoke(combo); break;
            }
            return true;
        }
        void ShowHotkey(string combo) { var s = Shortcut.Show(combo); ((TextBlock)_recorder.Content).Text = s; AutomationProperties.SetItemStatus(_recorder, s); }
        void Help(string s, bool important)
        {
            if (_recorderHelp.Text == s) return;
            _recorderHelp.Text = s; _recorderHelp.SetResourceReference(TextBlock.ForegroundProperty, important ? "Ink" : "Sub");
            UIElementAutomationPeer.FromElement(_recorderHelp)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        // ---- building blocks
        void Page(string name, string icon, UIElement[] rows)
        {
            var i = SettingsLook.Icon(icon, 18, "Sub"); i.Margin = new Thickness(0, 0, 12, 0); var t = SettingsLook.Text(name, "Ink");
            var item = new StackPanel { Orientation = Orientation.Horizontal }; item.Children.Add(i); item.Children.Add(t);
            var li = new ListBoxItem { Content = item, Height = 34, Margin = new Thickness(0, 0, 0, 2), Padding = new Thickness(12, 0, 8, 0) }; AutomationProperties.SetName(li, name); _nav.Items.Add(li);
            var page = new StackPanel { Margin = new Thickness(12, 0, 12, 16) };
            var h = SettingsLook.Text(name, "Ink", 20, FontWeights.SemiBold); h.Margin = new Thickness(24, 16, 60, 12); h.HorizontalAlignment = HorizontalAlignment.Left; AutomationProperties.SetHeadingLevel(h, AutomationHeadingLevel.Level1);
            foreach (var r in rows) { page.Children.Add(r); Remember(name, icon, r); }
            // The heading stays, so rows never slide under the close button.
            var whole = new DockPanel { Visibility = Visibility.Collapsed }; DockPanel.SetDock(h, Dock.Top); whole.Children.Add(h); whole.Children.Add(SlimScroll.Around(page)); _pages.Children.Add(whole);
        }
        void ShowPage() { StopRecording(); StopKey(); if (_seek != null && _seek.Text.Length > 0) _seek.Text = ""; for (int i = 0; i < _pages.Children.Count; i++) _pages.Children[i].Visibility = i == _nav.SelectedIndex ? Visibility.Visible : Visibility.Collapsed; }

        static FrameworkElement Row(string label, string helper, FrameworkElement control) => Row(label, helper, control, out _);
        static FrameworkElement Row(string label, string helper, FrameworkElement control, out TextBlock help)
        {
            var g = Layout(label, helper, control, out help); g.Margin = new Thickness(12, 0, 12, 0);
            if (helper != null) AutomationProperties.SetHelpText(control, helper);
            return g;
        }
        static Grid Layout(string label, string helper, FrameworkElement control, out TextBlock help)
        {
            var g = new Grid { Height = helper == null ? 52 : 60 }; g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) }; text.Children.Add(SettingsLook.Text(label, "Ink")); help = null;
            if (helper != null) { help = SettingsLook.Text(helper, "Sub", 13); text.Children.Add(help); }
            control.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(control, 1); g.Children.Add(text); g.Children.Add(control); return g;
        }
        FrameworkElement Slider(string label, string helper, int min, int max, bool restyle, Func<int> get, Action<int> set, bool zeroIsOff = false, string unit = "%")
        {
            var s = new SettingSlider(label, min, max); _drawn.Add(s); _controls[label] = s;
            var v = SettingsLook.Text("", "Ink", 13); v.Width = 48; v.TextAlignment = TextAlignment.Right; v.TextTrimming = TextTrimming.None; System.Windows.Documents.Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
            void Show() { v.Text = zeroIsOff && s.Value == 0 ? "Off" : (int)s.Value + unit; AutomationProperties.SetItemStatus(s, v.Text); }
            s.ValueChanged += (o, e) => { Show(); if (_syncing) return; set((int)s.Value); Apply(restyle); };
            _sync.Add(() => { s.Go(get()); Show(); });
            var box = new StackPanel { Orientation = Orientation.Horizontal }; box.Children.Add(s); box.Children.Add(v);
            if (helper != null) AutomationProperties.SetHelpText(s, helper);
            return Row(label, helper, box);
        }
        /// asks = the app does the work and changes the setting itself.
        FrameworkElement Switch(string label, string helper, Func<bool> get, Action<bool> set, bool asks = false)
        {
            var b = new SettingSwitch(label, helper); _drawn.Add(b.Mark); _controls[label] = b;
            b.Content = Layout(label, helper, b.Mark, out _);
            b.Flipped += on => { if (asks) Ask(() => set(on)); else { set(on); Apply(false); } };
            _sync.Add(() => b.Apply(get())); return b;
        }
        Button ButtonFor(string text, string name, Action click)
        {
            var b = new Button { Content = SettingsLook.Text(text, "Ink", 13) }; SettingsLook.Button(b, 6, name); SettingsLook.Raised(b); b.Click += (s, e) => click(); _controls[name] = b; return b;
        }

        // ---- for tests
        internal T ControlForTest<T>(string name) where T : FrameworkElement => (T)_controls[name];
        internal ListBox NavForTest => _nav; internal int PageForTest { get => _nav.SelectedIndex; set => _nav.SelectedIndex = value; }
        internal string RecorderTextForTest => ((TextBlock)_recorder.Content).Text; internal string RecorderHelpForTest => _recorderHelp.Text;
        internal string ResetTextForTest => ((TextBlock)_reset.Content).Text; internal bool RecordingForTest => _recording;
        internal IntPtr BackingForTest => Backing; internal IntPtr HwndForTest => Hwnd;
        internal double ContentHeightForTest => _pages.Children.Cast<FrameworkElement>().Max(p => { p.Measure(new Size(PanelWidth - Sidebar - 1, double.PositiveInfinity)); return p.DesiredSize.Height; });
    }
}
