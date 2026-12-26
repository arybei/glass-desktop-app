using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// Volume, radios, settings links and what is playing. Create it once and keep it: opening only shows it.
    public class QuickPanelWindow : GlassWindow
    {
        // The window is larger than the panel: room for the 8 DIP rise and for the tallest content.
        internal const double PanelWidth = 336, Radius = 22, Inset = 10, Gap = 8, PadLeft = 8, PadTop = 8, PadRight = 12, PadBottom = 12, MaxPanel = 900, Rise = 8, AppRowHeight = 34, MaxApps = 5;
        const int ReopenGuardMs = 300;

        static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(QuickPanelWindow), new PropertyMetadata(0.0, (d, e) => ((QuickPanelWindow)d).ApplyShown()));
        readonly IVolumeService _volume; readonly IRadioService _radios; readonly IMediaService _media; readonly IMixService _mix; readonly IRemoteService _remote; readonly Action<string> _launch;
        readonly TranslateTransform _move = new TranslateTransform(); readonly Grid _root = new Grid();
        VolumeState _v = new VolumeState(); RadioInfo _wifi = new RadioInfo(), _bt = new RadioInfo(); MediaInfo _m = new MediaInfo();
        Border _surface, _cover; VolumeSlider _slider; TextBlock _value, _device, _title, _source; PanelButton _speaker, _deviceButton, _play, _next; SwitchRow _wifiRow, _btRow; FrameworkElement _playing;
        double _scale = 1, _right, _top; bool _applying, _closing; int _wheel, _guardUntil; bool _guarded;

        public bool IsOpen { get; private set; }
        public event Action<bool> OpenChanged;
        /// Top right corner of the panel, physical pixels.
        public event Action<double, double> ScreenshotRequested;

        public QuickPanelWindow() : this(new AudioService(), new RadioService(), new MediaService(), new MixService(), new RemoteService(false), OpenSettings) { }
        internal QuickPanelWindow(IVolumeService volume, IRadioService radios, IMediaService media, IMixService mix, IRemoteService remote, Action<string> launch) : base(true)
        {
            _volume = volume; _radios = radios; _media = media; _mix = mix; _remote = remote; _launch = launch; Shadow = Elevation.Panel;
            Title = "Quick panel"; AutomationProperties.SetName(this, "Quick panel");
            _root.RenderTransform = _move; _root.Opacity = 0; Content = _root;
            Build();
            _volume.Changed += OnVolume; _radios.Changed += OnRadio; _media.Changed += OnMedia; _mix.Changed += OnMix; _remote.Changed += OnRemote; PhoneAudio.Changed += ShowPhones; Batteries.Changed += ShowBatteries; ClickAway.Watch(this, LostFocusTo);
            Theme.Changed += Rebuild; SystemEvents.DisplaySettingsChanged += OnDisplay;
            // Read once now so the first opening already shows real values. Nothing stays subscribed.
            _volume.Refresh(); _radios.Refresh(); _media.Refresh(); _mix.Refresh(); _remote.Refresh();
        }

        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); if (!HasBlur) Build(); }

        /// Opens or closes. Physical pixels: the panel ends 12 DIP left of rightPx and starts 8 DIP below topPx.
        public void Toggle(double rightPx, double topPx)
        {
            if (IsOpen) { Dismiss(); return; }
            // Pressing the status button took the focus away, which already closed the panel: that same click must not reopen it.
            if (_guarded && unchecked(Environment.TickCount - _guardUntil) < 0) { _guarded = false; return; }
            _guarded = false; _right = rightPx; _top = topPx; FocusReturn.Remember();
            new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            IsOpen = true; _root.IsHitTestVisible = true; ShowOutputs(false);
            Position(); Show(); Position();
            _volume.Start(); _radios.Start(); _media.Start(); _mix.Start(); _remote.Start(); ReadLights(); PhoneAudio.Refresh(); Batteries.Refresh();
            if (ShowActivated) { if (!FocusReturn.Take(Hwnd)) Log.Write("quick panel could not take the keyboard"); Activate(); _slider.Focus(); }
            Animate(1, 160);
            OpenChanged?.Invoke(true);
        }
        public void Dismiss() => Close(true);

        void Close(bool restoreFocus)
        {
            if (!IsOpen) return;
            IsOpen = false; _root.IsHitTestVisible = false;
            if (_slider.IsMouseCaptured) _slider.ReleaseMouseCapture();
            _volume.Stop(); _radios.Stop(); _media.Stop(); _mix.Stop(); _remote.Stop();
            if (restoreFocus) FocusReturn.Now();
            Animate(0, Ui.Out);
            OpenChanged?.Invoke(false);
        }
        protected override void OnDeactivated(EventArgs e) { base.OnDeactivated(e); if (!StayInFront.Active) LostFocusTo(); }     // while we press something in Spotify or Discord, ClickAway decides
        internal void LostFocusTo()
        {
            if (!IsOpen) return;
            _guarded = true; _guardUntil = unchecked(Environment.TickCount + ReopenGuardMs); Close(false);
        }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } base.OnPreviewKeyDown(e); }
        protected override void OnMouseDown(MouseButtonEventArgs e) { base.OnMouseDown(e); if (!_surface.IsMouseOver) Dismiss(); }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { if (IsOpen) { e.Cancel = true; Dismiss(); } base.OnClosing(e); }
        protected override void OnClosed(EventArgs e)
        {
            _closing = true; Theme.Changed -= Rebuild; SystemEvents.DisplaySettingsChanged -= OnDisplay;
            _volume.Changed -= OnVolume; _radios.Changed -= OnRadio; _media.Changed -= OnMedia; _mix.Changed -= OnMix; _remote.Changed -= OnRemote; PhoneAudio.Changed -= ShowPhones; Batteries.Changed -= ShowBatteries;
            _volume.Stop(); _radios.Stop(); _media.Stop(); _mix.Stop(); _remote.Stop();
            base.OnClosed(e);
        }
        void OnDisplay(object s, EventArgs e) => Post(Dismiss);     // the button it hangs from has moved
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); if (IsOpen) Post(Position); }

        // ---- geometry and motion
        void Position()
        {
            var m = Native.MonitorFromPoint(new Native.POINT { X = (int)_right - 1, Y = (int)_top }, 2); uint x, y;
            _scale = Native.GetDpiForMonitor(m, 0, out x, out y) == 0 ? x / 96.0 : 1;
            Place(_right - (PadLeft + PanelWidth + PadRight) * _scale, _top, (PadLeft + PanelWidth + PadRight) * _scale, (PadTop + MaxPanel + PadBottom) * _scale);
            // On a small screen the panel scrolls instead of running off the bottom.
            var i = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(m, ref i);
            _limit = Math.Max(200, Math.Min(MaxPanel, (i.rcMonitor.Bottom - _top) / _scale - PadTop - PadBottom)); _surface.MaxHeight = _limit; _surface.UpdateLayout();
            ApplyShown();
        }
        void Animate(double to, int ms)
        {
            if (!Ui.Motion) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, to); ApplyShown(); if (!IsOpen) Hide(); return; }
            var a = new DoubleAnimation(to, Ui.Time(ms)) { EasingFunction = Ui.Ease };
            a.Completed += (s, e) => { if (!IsOpen && !_closing) Hide(); };
            BeginAnimation(ShownProperty, a);
        }
        void ApplyShown()
        {
            double p = (double)GetValue(ShownProperty);
            _root.Opacity = p; _move.Y = Rise * (1 - p); SetGlassOpacity(p);
            SetGlass(PadLeft * _scale, (PadTop + _move.Y) * _scale, PanelWidth * _scale, _surface.ActualHeight * _scale, Radius * _scale);
        }

        // ---- content
        void Rebuild() { bool focused = IsOpen && IsKeyboardFocusWithin; Build(); if (focused) _slider.Focus(); }
        void Build()
        {
            var t = Theme.Current; _applying = true;
            // What is on or off as fields at the top, then sound, light, three ways out and what is playing.
            var stack = new StackPanel { Margin = new Thickness(Inset - 1) }; UIElement Under(FrameworkElement e) { e.Margin = new Thickness(0, Gap, 0, 0); return e; }
            _wifiRow = new SwitchRow("wifi", "Wi-Fi", true); _wifiRow.Flipped += on => _radios.Set(RadioId.WiFi, on);
            _btRow = new SwitchRow("bt", "Bluetooth", true); _btRow.Flipped += on => _radios.Set(RadioId.Bluetooth, on);
            _micRow = new SwitchRow("mic", "Microphone", true); _micRow.Flipped += on => _mix.SetMicMuted(!on);
            _discordRow = new CallRow(); _discordRow.MuteChosen += on => { if (!on && _mixed.DiscordMuted) _mix.SetDiscordMuted(false); _remote.SetDiscordMuted(on); }; _discordRow.DeafenChosen += _remote.SetDiscordDeafened;
            _tiles = new Grid(); foreach (var x in new[] { new GridLength(1, GridUnitType.Star), new GridLength(Gap), new GridLength(1, GridUnitType.Star) }) _tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = x }); _phoneRows.Clear(); _batteryRows.Clear(); _phonesShown = null; stack.Children.Add(_tiles); ShowPhones(); ShowBatteries();
            stack.Children.Add(Under(PanelTile.Card(new StackPanel { Margin = new Thickness(0, 0, 0, 8), Children = { VolumeBlock(t), Outputs(), Mixer(t) } })));
            _lightBox = new Grid(); _lightsShown = null; stack.Children.Add(_lightBox); ShowLights();
            // Windows has no supported way for apps to switch these two, so they lead to the page that does.
            var ways = new Grid(); var shot = Way("shot", "Capture", "Screenshot and recording"); shot.Click += (s, e) => { Dismiss(); ScreenshotRequested?.Invoke(_right - PadRight * _scale, _top + PadTop * _scale); };
            var way = new[] { Link("night", "Night light", "ms-settings:nightlight"), Link("bell", "Do not disturb", "ms-settings:notifications"), shot }; for (var i = 0; i < way.Length; i++) { ways.ColumnDefinitions.Add(new ColumnDefinition()); if (i < way.Length - 1) ways.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) }); Grid.SetColumn(way[i], 2 * i); ways.Children.Add(way[i]); } stack.Children.Add(Under(ways));
            _playing = Playing(t); stack.Children.Add(Under(_playing));

            _surface = Ui.Surface(Radius, new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }); _surface.MaxHeight = _limit;
            if (!HasBlur && Hwnd != IntPtr.Zero) { var c = t.Glass; c.A = 245; _surface.Background = Theme.B(c); }
            var focusLayer = new AdornerDecorator { Child = _surface, Width = PanelWidth, Margin = new Thickness(PadLeft, PadTop, PadRight, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            KeyboardNavigation.SetTabNavigation(stack, KeyboardNavigationMode.Cycle);

            _surface.SizeChanged += (s, e) => ApplyShown();
            _root.Children.Clear(); _root.Children.Add(focusLayer);
            _applying = false;
            ShowVolume(); ShowRadios(); ShowMedia(); ShowMix();
        }
        PanelButton Link(string icon, string label, string uri) { var b = Way(icon, label, label + ", opens Windows settings"); b.Click += (s, e) => Launch(uri); return b; }
        static PanelButton Way(string icon, string label, string name)
        {
            var i = Ui.Icon(icon, 18, Theme.Current.InkB); i.HorizontalAlignment = HorizontalAlignment.Center; i.Margin = new Thickness(0, 0, 0, 4); var text = Ui.Text(label, Theme.Current.SubB, 12); text.HorizontalAlignment = HorizontalAlignment.Center;
            return new PanelButton(name) { Height = PanelTile.High, HorizontalContentAlignment = HorizontalAlignment.Center, Content = new StackPanel { Children = { i, text } }, ToolTip = name };
        }
        // ---- the fields at the top, two beside each other; the last of an odd number takes the whole width
        Grid _tiles; readonly List<FrameworkElement> _phoneRows = new List<FrameworkElement>(), _batteryRows = new List<FrameworkElement>(); bool _tiling;
        void Tile()
        {
            if (_tiles == null || _tiling) return; _tiling = true; var all = new List<FrameworkElement>(); if (_wifi.Available) all.Add(_wifiRow); all.Add(_btRow); all.Add(_micRow); if (_far.DiscordRuns) all.Add(_discordRow); all.AddRange(_phoneRows); all.AddRange(_batteryRows);
            if (!_tiles.Children.Cast<FrameworkElement>().SequenceEqual(all))
            {
                _tiles.Children.Clear(); _tiles.RowDefinitions.Clear(); for (var i = 0; i < all.Count; i++) { if (i % 2 == 0) _tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); var e = all[i]; e.Margin = new Thickness(0, i > 1 ? Gap : 0, 0, 0); Grid.SetRow(e, i / 2); Grid.SetColumn(e, i % 2 * 2); Grid.SetColumnSpan(e, i == all.Count - 1 && i % 2 == 0 ? 3 : 1); _tiles.Children.Add(e); }
                if (IsOpen) Post(Position);
            }
            _tiling = false;
        }

        UIElement VolumeBlock(Theme t)
        {
            var head = new DockPanel { Height = 20, LastChildFill = true };
            var label = Ui.Text("Sound", t.InkB, 13, FontWeights.SemiBold); DockPanel.SetDock(label, Dock.Left); head.Children.Add(label);
            _device = Ui.Text("", t.SubB, 12);
            _deviceButton = new PanelButton(4, "Sound settings") { Content = _device, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(16, -4, -8, -4), HorizontalAlignment = HorizontalAlignment.Right };
            _deviceButton.Click += (s, e) => ShowOutputs(!_outputsOpen); head.Children.Add(_deviceButton);

            _speaker = new PanelButton(8, "Mute") { Width = 34, Height = 32, Margin = new Thickness(2, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Center };
            _speaker.Click += (s, e) => { _v = Copy(_v.Level, !_v.Muted); _volume.SetMuted(_v.Muted); ShowVolume(); };
            _value = Ui.Text("", t.InkB, 13); _value.IsHitTestVisible = false; _value.HorizontalAlignment = HorizontalAlignment.Right; _value.TextTrimming = TextTrimming.None; _value.Margin = new Thickness(0, 0, 12, 0); Typography.SetNumeralAlignment(_value, FontNumeralAlignment.Tabular);
            _slider = new VolumeSlider { Tall = true, FocusVisualStyle = PanelChrome.Ring(new Thickness(-3, 1, -3, 1), 12) }; _slider.ValueChanged += (s, e) => { if (!_applying) UserLevel((int)Math.Round(e.NewValue)); }; _slider.SizeChanged += (s, e) => InkVolume();
            var row = new Grid { Height = 44, Children = { _slider, _speaker, _value } };

            var box = new StackPanel { Margin = new Thickness(12, 10, 12, 0), Background = Brushes.Transparent }; box.Children.Add(head); box.Children.Add(row);
            box.MouseWheel += (s, e) => { e.Handled = true; Wheel(e.Delta); };
            return box;
        }
        internal void Wheel(int delta)
        {
            _wheel += delta; int notches = _wheel / 120; _wheel -= notches * 120;      // touchpads send fractions of a notch
            if (notches != 0 && _v.Available) _slider.Step(2 * notches);
        }
        void UserLevel(int level)
        {
            if (_v.Muted) _volume.SetMuted(false);
            _v = Copy(level, false); _volume.SetLevel(level); ShowVolume();
        }
        VolumeState Copy(int level, bool muted) => new VolumeState { Available = _v.Available, Device = _v.Device, DeviceFull = _v.DeviceFull, Level = level, Muted = muted };

        FrameworkElement Playing(Theme t)
        {
            _cover = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 12, 0) };
            _title = Ui.Text("", t.InkB, 13, FontWeights.SemiBold); _source = Ui.Text("", t.SubB, 12);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; text.Children.Add(_title); text.Children.Add(_source);
            _previous = new PanelButton(8, "Previous track") { Width = 34, Height = 44, HorizontalContentAlignment = HorizontalAlignment.Center }; _previous.Click += (s, e) => _media.Previous();
            foreach (var b in new[] { _title, _source }) { b.LineHeight = 20; b.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; }
            _play = new PanelButton(8, "Pause") { Width = 34, Height = 44, HorizontalContentAlignment = HorizontalAlignment.Center }; _play.Click += (s, e) => _media.PlayPause();
            _next = new PanelButton(8, "Next track") { Width = 34, Height = 44, HorizontalContentAlignment = HorizontalAlignment.Center }; _next.Click += (s, e) => _media.Next();
            var row = new DockPanel { Margin = new Thickness(8, 8, 4, 8) };
            DockPanel.SetDock(_cover, Dock.Left); DockPanel.SetDock(_next, Dock.Right); DockPanel.SetDock(_play, Dock.Right); DockPanel.SetDock(_previous, Dock.Right);
            row.Children.Add(_cover); row.Children.Add(_next); row.Children.Add(_play); row.Children.Add(_previous); row.Children.Add(text);
            return PanelTile.Card(row);
        }

        void ShowVolume()
        {
            var t = Theme.Current; _applying = true;
            _slider.IsEnabled = _speaker.IsEnabled = _v.Available; _slider.Dimmed = _v.Muted; _slider.Value = _v.Level; _applying = false;
            _value.Text = _v.Available ? _v.Level.ToString() : "";
            _device.Text = _v.Available ? _v.Device.Length > 0 ? _v.Device : "Sound settings" : "No output device"; _deviceButton.ToolTip = _v.DeviceFull.Length > 0 ? _v.DeviceFull : null;
            AutomationProperties.SetName(_deviceButton, "Output: " + _device.Text + ". Choose another");
            InkVolume(); AutomationProperties.SetName(_speaker, _v.Muted ? "Unmute" : "Mute");
        }
        /// Icon and number lie on the slider: on the fill they need the other colour.
        void InkVolume()
        {
            var t = Theme.Current; var full = _v.Available && !_v.Muted; var on = full && _slider.Edge > 28 ? t.KnobB : t.InkB; _speaker.Content = _v.Muted ? PanelChrome.MutedIcon(18, on) : Ui.Icon("vol", 18, on); _value.Foreground = full && _slider.Edge > _slider.ActualWidth - 24 && _slider.ActualWidth > 0 ? t.KnobB : _v.Muted ? t.MuteB : t.InkB;
        }
        // ---- brightness, one slider for each monitor that allows it
        internal static Func<ILightService> MakeLights = () => new LightService(); ILightService _light; System.Collections.Generic.List<ScreenLight> _lights = new System.Collections.Generic.List<ScreenLight>(); Grid _lightBox; string _lightsShown; internal Panel LightsForTest => _lightBox;
        void ReadLights() { if (!Settings.Current.ScreenLights) { _lights.Clear(); ShowLights(); return; } if (_light == null) { _light = MakeLights(); _light.Changed += l => Post(() => { foreach (var x in l) { var old = _lights.FirstOrDefault(o => o.Screen == x.Screen); if (old == null) _lights.Add(x); else old.Level = x.Level; } _lights.RemoveAll(o => l.Count > 0 && l.All(x => x.Screen != o.Screen) && o.Screen >= Native.Monitors().Count); ShowLights(); }); } _light.Refresh(); }
        void ShowLights()
        {
            if (_lightBox == null) return; var all = _lights.OrderBy(l => l.Screen).ToList(); var key = string.Join(",", all.Select(l => l.Screen)) + Native.Monitors().Count; var t = Theme.Current;
            if (key != _lightsShown)
            {
                _lightsShown = key; _lightBox.Children.Clear(); _lightBox.ColumnDefinitions.Clear(); _lightBox.RowDefinitions.Clear(); _lightBox.Margin = new Thickness(0, all.Count > 0 ? Gap : 0, 0, 0); if (all.Count > 1) foreach (var x in new[] { new GridLength(1, GridUnitType.Star), new GridLength(Gap), new GridLength(1, GridUnitType.Star) }) _lightBox.ColumnDefinitions.Add(new ColumnDefinition { Width = x });
                for (var k = 0; k < all.Count; k++)
                {
                    var one = all[k]; var many = Native.Monitors().Count > 1; var name = !many ? "Brightness" : one.Screen == 0 ? "Brightness, main screen" : "Brightness, screen " + (one.Screen + 1); var slider = new VolumeSlider { Tall = true, Quiet = true, FocusVisualStyle = PanelChrome.Ring(new Thickness(-3, 1, -3, 1), 12) }; AutomationProperties.SetName(slider, name);
                    var icon = new Border { Width = 18, Height = 18, Margin = new Thickness(10, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false }; var which = Ui.Text(!many ? "Brightness" : one.Screen == 0 ? "Main" : "Screen " + (one.Screen + 1), t.InkB, 13); which.Margin = new Thickness(36, 0, 0, 0); which.HorizontalAlignment = HorizontalAlignment.Left; which.IsHitTestVisible = false; var value = Ui.Text("", t.InkB, 13); value.Margin = new Thickness(0, 0, 10, 0); value.HorizontalAlignment = HorizontalAlignment.Right; value.IsHitTestVisible = false; Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
                    var row = new Grid { Height = 44, Background = Brushes.Transparent, ToolTip = name, Tag = one, Children = { slider, icon, which, value } };
                    void Ink() { Brush Of(double x) => slider.Edge > x ? Theme.B(t.Solid) : t.InkB; icon.Child = StartIcons.Draw("M12 8a4 4 0 1 0 0 8a4 4 0 0 0 0 -8zM12 3v1.500M12 19.500v1.500M3 12h1.500M19.500 12h1.500M5.600 5.600l1.100 1.100M17.300 17.300l1.100 1.100M5.600 18.400l1.100 -1.100M17.300 6.700l1.100 -1.100", 18, Of(20)); which.Foreground = Of(36 + which.ActualWidth * .6); value.Foreground = Of(slider.ActualWidth - 20); value.Text = Math.Round(slider.Value).ToString(); }
                    slider.SizeChanged += (s, e) => Ink(); slider.ValueChanged += (s, e) => { Ink(); if (_applying) return; one.Level = (int)Math.Round(e.NewValue); _light.Set(one.Screen, one.Level); }; row.MouseWheel += (s, e) => { e.Handled = true; if (Math.Abs(e.Delta) >= 120) slider.Step(e.Delta / 120 * 5); };
                    if (k % 2 == 0) _lightBox.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Grid.SetRow(row, k / 2); Grid.SetColumn(row, all.Count > 1 ? k % 2 * 2 : 0); if (all.Count > 1 && k == all.Count - 1 && k % 2 == 0) Grid.SetColumnSpan(row, 3); Ink(); _lightBox.Children.Add(row);
                }
                if (IsOpen) Post(Position);
            }
            var was = _applying; _applying = true; for (var i = 0; i < all.Count; i++) { var s = ((Grid)_lightBox.Children[i]).Children.OfType<VolumeSlider>().First(); if (!s.IsMouseCaptured) s.Value = all[i].Level; } _applying = was;
        }
        void ShowBatteries()
        {
            if (_tiles == null) return; var t = Theme.Current; _batteryRows.Clear();
            foreach (var b in Batteries.Shown)
            {
                var low = b.Level <= Batteries.Low; var chip = PanelTile.Chip(StartIcons.Draw("M5 8h11a2 2 0 0 1 2 2v4a2 2 0 0 1 -2 2h-11a2 2 0 0 1 -2 -2v-4a2 2 0 0 1 2 -2zM21 11v2" + (b.Level > 15 ? "M6.500 11v2" : "") + (b.Level > 45 ? "M10.500 11v2" : "") + (b.Level > 75 ? "M14.500 11v2" : ""), 20, t.InkB)); chip.Background = t.LineB;
                var level = WidgetParts.Digits(Ui.Text(b.Level + "%" + (low ? ", low" : ""), low ? t.InkB : t.SubB, 12)); var row = PanelTile.Card(PanelTile.Fill(chip, Ui.Text(b.Name, t.InkB, 13, FontWeights.SemiBold), level)); row.Height = PanelTile.High; row.Padding = new Thickness(12, 0, 8, 0); AutomationProperties.SetName(row, b.Name + ", battery " + level.Text); _batteryRows.Add(row);
            }
            Tile();
        }
        string _phonesShown;
        void ShowPhones()
        {
            if (_tiles == null) return; var all = PhoneAudio.All; var key = all.Count + string.Join("|", all.Select(p => p.Id + p.Name));
            if (key != _phonesShown)
            {
                _phonesShown = key; _phoneRows.Clear(); if (all.Count == 0) { var chip = PanelTile.Chip(Ui.Icon("phone", 18, Theme.Current.InkB)); chip.Background = Theme.Current.LineB; var pair = new PanelButton("Pair a phone for its audio, opens Windows settings") { Height = PanelTile.High, Padding = new Thickness(12, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = PanelTile.Fill(chip, Ui.Text("Phone audio", Theme.Current.InkB, 13, FontWeights.SemiBold), Ui.Text("Pair a phone", Theme.Current.SubB, 12)) }; pair.Click += (s, e) => Launch("ms-settings:bluetooth"); _phoneRows.Add(pair); }
                foreach (var p in all) { var id = p.Id; var row = new SwitchRow("phone", all.Count == 1 ? "Phone audio" : p.Name, true); row.Flipped += on => { var now = PhoneAudio.All.FirstOrDefault(x => x.Id == id); if (now != null) PhoneAudio.Set(now, on); }; _phoneRows.Add(row); }
            }
            for (var i = 0; i < all.Count; i++) { var r = (SwitchRow)_phoneRows[i]; r.ToolTip = PhoneAudio.Help(all[i]); r.Apply(true, PhoneAudio.IsOn(all[i]), PhoneAudio.Text(all[i])); } Tile();
        }
        void ShowRadios() { ShowRadio(_wifiRow, _wifi); ShowRadio(_btRow, _bt); Tile(); }
        static void ShowRadio(SwitchRow row, RadioInfo s) => row.Apply(s.Available, s.On, !s.Available ? "Not available" : !s.On ? "Off" : string.IsNullOrEmpty(s.Detail) ? "On" : s.Detail);
        void ShowMedia()
        {
            var t = Theme.Current; bool hadFocus = _playing.IsKeyboardFocusWithin;
            _playing.Visibility = _m.Active ? Visibility.Visible : Visibility.Collapsed;
            if (!_m.Active) { if (hadFocus) _slider.Focus(); return; }
            _title.Text = _m.Title; _source.Text = _m.Source; _source.Visibility = _m.Source.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_m.Cover != null) { _cover.Background = new ImageBrush(_m.Cover) { Stretch = Stretch.UniformToFill }; _cover.Child = null; }
            else { _cover.Background = t.HoverB; var i = Ui.Icon("mus", 20, t.SubB); i.HorizontalAlignment = HorizontalAlignment.Center; _cover.Child = i; }
            _play.IsEnabled = _m.CanPlayPause; _next.IsEnabled = _m.CanNext; _previous.IsEnabled = _m.CanPrevious; _previous.Content = Ui.Icon("prev", 20, _m.CanPrevious ? t.InkB : t.MuteB, true);
            _play.Content = Ui.Icon(_m.Playing ? "pause" : "play", 20, _m.CanPlayPause ? t.InkB : t.MuteB, true); _next.Content = Ui.Icon("next", 20, _m.CanNext ? t.InkB : t.MuteB, true);
            AutomationProperties.SetName(_play, _m.Playing ? "Pause" : "Play");
        }

        // ---- output device, volume per app, microphone
        MixState _mixed = new MixState(); StackPanel _outputs, _apps; Border _appsLine; SwitchRow _micRow; CallRow _discordRow; RemoteState _far = new RemoteState(); PanelButton _previous; bool _outputsOpen; string _outputKey; double _limit = MaxPanel;
        /// Discord's microphone went off or on again; the top bar shows it, because Discord does not.
        public event Action<bool> DiscordMutedChanged; bool _toldMuted;

        StackPanel Outputs() { _outputKey = null; return _outputs = new StackPanel { Visibility = _outputsOpen ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 4) }; }
        void ShowOutputs(bool open) { _outputsOpen = open; _outputs.Visibility = open ? Visibility.Visible : Visibility.Collapsed; }
        void FillOutputs()
        {
            var key = string.Join("|", _mixed.Outputs.Select(o => o.Id + o.Name + o.Current)); if (key == _outputKey) return; _outputKey = key;
            var t = Theme.Current; var focused = _outputs.IsKeyboardFocusWithin; _outputs.Children.Clear();
            foreach (var o in _mixed.Outputs)
            {
                var mark = Ui.Icon("check", 16, t.AccentB); mark.Visibility = o.Current ? Visibility.Visible : Visibility.Hidden;
                var b = new PanelButton(6, o.Name + (o.Current ? ", in use" : "")) { HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = PanelRow.Layout("vol", Ui.Text(o.Name, t.InkB, 13), null, mark) };
                PanelRow.Size(b); b.Height = 36; b.Click += (s, e) => { if (!o.Current) _mix.SetOutput(o.Id); ShowOutputs(false); _deviceButton.Focus(); }; _outputs.Children.Add(b);
            }
            var more = PanelRow.Link("sort", "Sound settings"); more.Height = 36; more.Click += (s, e) => Launch("ms-settings:sound"); _outputs.Children.Add(more);
            if (focused) more.Focus();
        }
        UIElement Mixer(Theme t)
        {
            _appsLine = new Border { Height = 4 }; _apps = new StackPanel();
            return new StackPanel { Children = { _appsLine, new ScrollViewer { Content = _apps, MaxHeight = AppRowHeight * MaxApps, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false } } };
        }
        void ShowMix()
        {
            FillOutputs();
            // Rows stay the same objects while their app is there, so a slider can be dragged through an update.
            var apps = _mixed.Apps;
            var rows = _apps.Children.Cast<AppSoundRow>().ToList(); foreach (var r in rows.Where(r => apps.All(a => a.Key != r.Key))) _apps.Children.Remove(r);
            foreach (var a in apps)
            {
                var r = rows.FirstOrDefault(x => x.Key == a.Key);
                if (r == null) { r = new AppSoundRow(a).Slim(); r.LevelChosen += ChooseLevel; r.MuteChosen += ChooseMute; _apps.Children.Add(r); }
                r.Show(a);
            }
            _appsLine.Visibility = _apps.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _micRow.Apply(_mixed.MicAvailable, !_mixed.MicMuted, !_mixed.MicAvailable ? "Not available" : _mixed.MicMuted ? "Muted" : "On");
            _discordRow.Visibility = _far.DiscordRuns ? Visibility.Visible : Visibility.Collapsed; Tile(); _discordRow.Apply(_far.DiscordReady, _far.Muted || _mixed.DiscordMuted, _far.Deafened);
            if (_mixed.DiscordMuted != _toldMuted) { _toldMuted = _mixed.DiscordMuted; DiscordMutedChanged?.Invoke(_toldMuted); }
        }
        // Every app has its Windows level here, Spotify too; Spotify's own slider sits in the song panel.
        void ChooseLevel(string key, int level) => _mix.SetAppLevel(key, level);
        void ChooseMute(string key, bool muted) => _mix.SetAppMuted(key, muted);
        void OnRemote(RemoteState s) => Post(() => { _far = s; ShowMix(); });
        void OnMix(MixState s) => Post(() => { _mixed = s; ShowMix(); });
        internal Panel AppsForTest => _apps; internal Panel OutputsForTest => _outputs; internal SwitchRow MicForTest => _micRow; internal CallRow DiscordForTest => _discordRow; internal Button PreviousForTest => _previous;

        // ---- news from the services, on any thread
        void Post(Action a) { if (!_closing && !Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => { if (!_closing) a(); })); }
        void OnVolume(VolumeState s) => Post(() => { if (_slider.IsMouseCaptured) s.Level = _v.Level; _v = s; ShowVolume(); });   // never pull the thumb out of the hand
        void OnRadio(RadioId id, RadioInfo s) => Post(() => { if (id == RadioId.WiFi) _wifi = s; else _bt = s; ShowRadios(); });
        void OnMedia(MediaInfo s) => Post(() => { _m = s; ShowMedia(); });

        void Launch(string uri) { _launch(uri); Close(false); }
        static void OpenSettings(string uri) => Task.Run(() =>
        {
            try { using (Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })) { } } catch (Exception x) { Log.Write("quick panel, settings: 0x" + x.HResult.ToString("X8")); }
        });

        // For tests.
        internal VolumeSlider SliderForTest => _slider; internal SwitchRow WifiForTest => _wifiRow; internal SwitchRow BtForTest => _btRow; internal FrameworkElement PlayingForTest => _playing;
        internal Button PlayForTest => _play; internal Button SpeakerForTest => _speaker; internal Button DeviceForTest => _deviceButton; internal double PanelHeightForTest => _surface.ActualHeight; internal Panel RootForTest => _root;
        internal void ExpireGuardForTest() => _guarded = false;
    }
}
