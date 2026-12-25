using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The current song in the bar. The mark in front plays and pauses; the text opens the panel.
    public sealed class SongItem : BarItem
    {
        const double TextWidth = 220, LineWidth = 280; readonly LineNow _line; bool _sings;
        /// Right edge and top for SongPanel.Toggle, physical pixels.
        public event Action<double, double> Clicked;
        readonly ISongService _songs; bool _running; TextBlock _text; BarButton _mark; string _icon;
        internal BarButton MarkForTest => _mark; internal TextBlock TextForTest => _text;

        public SongItem() : this(SongService.Shared, LineNow.Shared) { }
        internal SongItem(ISongService songs, LineNow line = null) { _songs = songs; _line = line; if (line != null) line.Changed += Update; _songs.Changed += OnSong; SpotifyLike.Shared.Changed += OnSong; Begin(); }
        const string Heart = "M12 20C7 16 3.500 12.800 3.500 9A4.500 4.500 0 0 1 12 6.800A4.500 4.500 0 0 1 20.500 9C20.500 12.800 17 16 12 20z"; BarButton _like; bool? _liked;

        protected override void Build()
        {
            _liked = null; _icon = _said = null; _text = Ui.Text("", Theme.Current.InkB, 13); _text.MaxWidth = TextWidth;
            _mark = new BarButton(null, 24, new Thickness(6, 0, 6, 0), false, () => _songs.PlayPause()) { Margin = new Thickness(2, 0, 0, 0) };
            Button = new BarButton(_text, 24, new Thickness(4, 0, 8, 0), false, () => Anchor(Clicked));
            _like = new BarButton(null, 24, new Thickness(5, 0, 5, 0), false, () => SpotifyLike.Shared.Press()) { Visibility = Visibility.Collapsed };
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _mark, Button, _like } };
        }
        protected override void Configure()
        {
            var sings = _line != null && Settings.Current.TopBarSong && Settings.Current.BarLyrics && !Disposed; if (sings != _sings) { _sings = sings; if (sings) _line.Start(); else _line.Stop(); }
            var on = Settings.Current.TopBarSong && !Disposed; if (on == _running) return; _running = on;
            if (on) _songs.Start(false); else _songs.Stop(false);
        }
        void OnSong() => Post(Update);
        protected override void Update()
        {
            var s = _songs.Current; var show = _running && s.Active; Visibility = show ? Visibility.Visible : Visibility.Collapsed; if (!show) return;
            var text = s.Artist.Length > 0 ? s.Title + ", " + s.Artist : s.Title;
            var line = _sings ? _line.Text : "";
            // One width for all lines, so the rest of the bar stays where it is.
            _text.Width = line.Length > 0 ? LineWidth : double.NaN; _text.MaxWidth = line.Length > 0 ? LineWidth : TextWidth; var show_ = line.Length > 0 ? line : text;
            if (_text.Text != show_) { var first = _text.Text.Length == 0; _text.Text = show_; if (!first && _sings) Appear(); }
            if (_said != text) { _said = text; AutomationProperties.SetName(Button, "Now playing: " + text + ". Open player"); }
            var liked = SpotifyLike.Shared.Liked; _like.Visibility = !Settings.Current.SongLike || !SongPanel.FromSpotify(s) ? Visibility.Collapsed : liked != null ? Visibility.Visible : Visibility.Hidden;      // its place stays, so the bar does not jump with every song
            if (liked != null && liked != _liked)
            {
                _liked = liked; var ink = liked.Value ? Theme.Current.AccentB : Theme.Current.InkB; var art = (Canvas)((Viewbox)StartIcons.Draw(Heart, 14, ink)).Child; var shape = (System.Windows.Shapes.Path)art.Children[0]; if (liked.Value) shape.Fill = ink; ((Viewbox)art.Parent).Child = null;
                _like.Chip.Child = new Viewbox { Width = 14, Height = 14, Child = art, IsHitTestVisible = false }; var n = liked.Value ? "In your Liked Songs" : "Save to Liked Songs"; AutomationProperties.SetName(_like, n); _like.ToolTip = n;
            }
            _mark.IsEnabled = s.CanPlayPause; var icon = s.Playing ? "pause" : "play"; if (icon + s.CanPlayPause == _icon) return; _icon = icon + s.CanPlayPause;
            _mark.Chip.Child = Ui.Icon(icon, 12, s.CanPlayPause ? Theme.Current.InkB : Theme.Current.MuteB, true); AutomationProperties.SetName(_mark, s.Playing ? "Pause" : "Play");
        }
        string _said;
        /// The new line fades in and comes up a little.
        void Appear()
        {
            _text.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, Ui.Time(180)) { EasingFunction = Ui.Ease }); if (!Ui.Motion) return;
            var up = new TranslateTransform(); _text.RenderTransform = up; up.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(5, 0, Ui.Time(220)) { EasingFunction = Ui.Ease });
        }
        protected override void Release() { _songs.Changed -= OnSong; SpotifyLike.Shared.Changed -= OnSong; if (_line != null) _line.Changed -= Update; Configure(); }
    }

    /// Cover, title, artist, position and the three buttons.
    public sealed class SongPanel : BarPanel
    {
        readonly ISongService _songs; readonly DispatcherTimer _second, _keys; Border _cover; TextBlock _title, _artist, _at, _length; SeekBar _line; Grid _progress; PanelButton _previous, _play, _next; ImageSource _shown; bool _following;
        internal SeekBar LineForTest => _line; internal Button PlayForTest => _play; internal bool TicksForTest => _second.IsEnabled; internal FrameworkElement ProgressForTest => _progress; internal TextBlock TitleForTest => _title;

        const string Looking = "Looking for lyrics"; const double WordsHeight = 236; readonly IRemoteService _remote; RemoteState _far = new RemoteState(); AppSoundRow _volume; LyricsView _words; PanelButton _wordsButton; Border _wordsLine; string _wordsFor; Lyrics _lyrics; string _wordsNote; int _wordsAsk, _loud = 50; readonly DispatcherTimer _beat;
        const string Missing = "LRCLIB.net doesn't have this song's lyrics yet"; readonly SpotifyWords _spot = SpotifyWords.Shared; bool _spotify; string _offered;
        /// Where the free site has none, what Spotify shows itself, as long as its lyrics view is open there.
        void FollowSpotify(bool on) { if (on == _spotify) return; _spotify = on; if (on) { _spot.Changed += OnSpotify; _spot.Start(); } else { _spot.Changed -= OnSpotify; _spot.Stop(); } }
        void OnSpotify() => Post(() => { if (IsOpen && _spotify) ShowNote(); });
        void ShowNote()
        {
            if (_spotify && _spot.Lines != null) { _offered = null; _words.Show(_spot.Lines, _spot.Now); return; }
            if (_wordsNote == null && _lyrics != null) { var live = _spotify && _spot.CanOpen; _words.Show(_lyrics, 0, live ? "Use Spotify's live lyrics" : null, _spot.Open); return; }
            if (_spotify && _spot.CanOpen) { if (_offered != _wordsFor || _words.NoteForTest != Missing) { _offered = _wordsFor; _words.Say(Missing, "Use Spotify's lyrics", _spot.Open); } return; }
            _offered = null; if (_words.NoteForTest != _wordsNote) _words.Say(_wordsNote);
        }
        internal AppSoundRow VolumeForTest => _volume; internal LyricsView WordsForTest => _words; internal Button WordsButtonForTest => _wordsButton; internal static Func<string, string, double, System.Threading.Tasks.Task<Lyrics>> FindWords = LyricsService.Find;

        public SongPanel() : this(SongService.Shared, new RemoteService(true, false)) { }
        internal SongPanel(ISongService songs, IRemoteService remote = null) : base("Now playing", 336, 560)
        {
            _songs = songs; _remote = remote; if (remote != null) remote.Changed += s => Post(() => { _far = s; ShowVolume(); });
            _beat = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(120) }; _beat.Tick += (s, e) => { if (_spotify) { } else if (_lyrics != null && _lyrics.Timed) _words.Show(_lyrics, _songs.Current.PositionAt(DateTime.UtcNow).TotalSeconds + .15); };
            _second = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; _second.Tick += (s, e) => ShowPosition();
            // Held arrow keys become one jump when they rest, not dozens.
            _keys = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; _keys.Tick += (s, e) => { _keys.Stop(); _songs.Seek(TimeSpan.FromSeconds(_line.Value)); };
        }
        Border _tint, _pastBox; PanelButton _pastButton; bool _pastOpen; ImageSource _tinted; Brush _own;
        protected override UIElement Build(Theme t)
        {
            _shown = _tinted = null; _own = null; _cover = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 12, 0) };
            _title = Ui.Text("", t.InkB, 14, FontWeights.SemiBold); _title.TextWrapping = TextWrapping.Wrap; _title.MaxHeight = 40; _artist = Ui.Text("", t.SubB, 13);
            foreach (var b in new[] { _title, _artist }) { b.LineHeight = 20; b.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; }
            var head = new DockPanel { Margin = new Thickness(16, 16, 16, 8) }; DockPanel.SetDock(_cover, Dock.Left);
            head.Children.Add(_cover); head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } });

            _line = new SeekBar(); _line.Dragged += ShowTimes; _line.Chosen += v => { _keys.Stop(); _songs.Seek(TimeSpan.FromSeconds(v)); }; _line.Stepped += () => { _keys.Stop(); _keys.Start(); ShowTimes(); };
            _at = Digits(Ui.Text("", t.SubB, 12)); _length = Digits(Ui.Text("", t.SubB, 12)); _length.HorizontalAlignment = HorizontalAlignment.Right;
            _progress = new Grid { Margin = new Thickness(16, 0, 16, 0), RowDefinitions = { new RowDefinition { Height = new GridLength(24) }, new RowDefinition { Height = new GridLength(16) } }, Children = { _line, _at, _length } };
            Grid.SetRow(_at, 1); Grid.SetRow(_length, 1);

            _previous = Key_("Previous track", _songs.Previous); _play = Key_("Play", _songs.PlayPause); _next = Key_("Next track", _songs.Next); _play.Margin = new Thickness(12, 0, 12, 0);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _previous, _play, _next } };
            _wordsButton = new PanelButton(8, "Lyrics") { Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Right, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), ToolTip = "Lyrics" }; _wordsButton.Click += (s, e) => { Settings.Current.SongLyrics = _pastOpen || !Settings.Current.SongLyrics; _pastOpen = false; Settings.Apply(); ShowPast(); ShowWords(); };
            _pastButton = new PanelButton(8, "Song history") { Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), ToolTip = "Song history" }; _pastButton.Click += (s, e) => { _pastOpen = !_pastOpen; ShowPast(); ShowWords(); };
            var keys = new Grid { Margin = new Thickness(0, 4, 0, 8), Children = { buttons, _wordsButton, _pastButton } }; _pastBox = new Border { Height = WordsHeight, Visibility = Visibility.Collapsed };
            _volume = new AppSoundRow(new AppSound { Key = "spotify", Name = "Spotify" }, "vol") { Margin = new Thickness(16, 0, 16, 8), Visibility = Visibility.Collapsed }; _volume.LevelChosen += (k, v) => SetVolume(v); _volume.MuteChosen += (k, off) => SetVolume(off ? 0 : _loud);
            _wordsLine = Line(t, 0, 0); _words = new LyricsView { Height = WordsHeight }; _words.Chosen += v => _songs.Seek(TimeSpan.FromSeconds(v));
            var all = new StackPanel { Children = { head, _progress, keys, _volume, _wordsLine, _pastBox, _words } }; _tint = new Border { CornerRadius = new CornerRadius(Radius - 1), Child = all }; Fill(); ShowVolume(); ShowPast(); ShowWords(); return _tint;
        }
        void ShowPast()
        {
            var t = Theme.Current; if (!Settings.Current.KeepSongs) _pastOpen = false; _pastButton.Visibility = Settings.Current.KeepSongs ? Visibility.Visible : Visibility.Collapsed; _pastButton.Content = StartIcons.Draw("M12 7v5l3.500 2M4 12a8 8 0 1 0 2.500-5.800L4 8.500M4 4v4.500h4.500", 18, _pastOpen ? _own ?? t.AccentB : t.SubB);
            _pastBox.Visibility = _pastOpen ? Visibility.Visible : Visibility.Collapsed; if (!_pastOpen) { _pastBox.Child = null; return; } var list = new StackPanel { Margin = new Thickness(8, 6, 8, 8) };
            foreach (var x in SongHistory.All)
            {
                var one = x; var title = Ui.Text(x.Title, t.InkB, 13); var by = Ui.Text(x.Artist, t.SubB, 12); var at = x.At.ToLocalTime(); var when = Ui.Text(at.Date == DateTime.Today ? at.ToString("t") : at.ToString("ddd"), t.SubB, 12); when.Margin = new Thickness(8, 0, 0, 0); var row = new DockPanel { Children = { when, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, by } } } }; DockPanel.SetDock(when, Dock.Right);
                var b = new PanelButton(8, x.Title + ", " + x.Artist) { Height = 44, Padding = new Thickness(8, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = row, ToolTip = "Find in Spotify" }; b.Click += (s, e) => { Dismiss(); AppCatalog.Open("spotify:search:" + Uri.EscapeDataString(one.Title + " " + one.Artist)); }; list.Children.Add(b);
            }
            if (list.Children.Count == 0) { var none = Ui.Text("Songs you play show up here", t.SubB, 13); none.Margin = new Thickness(8, 6, 8, 0); list.Children.Add(none); } _pastBox.Child = SlimScroll.Around(list);
        }
        /// The cover's own colour behind everything, quiet enough for the text to stay readable, and a stronger one for the line and the marks.
        void Colour(ImageSource cover)
        {
            var want = Settings.Current.CoverColours ? cover : null; if (want == _tinted && (want != null || _own == null)) return; _tinted = want; var t = Theme.Current; double h = 0, s = 0; var on = false; try { on = want != null && CoverColour.Of(want, out h, out s); } catch (Exception x) { Log.Write("cover colour: " + x.GetType().Name); }
            var to = Colours.FromHsl(h, Math.Min(.55, s), t.IsDark ? .2 : .82); to.A = (byte)(on ? 165 : 0); _own = on ? Theme.B(Colours.FromHsl(h, Math.Max(.35, Math.Min(.8, s)), t.IsDark ? .72 : .33)) : null; _line.Paint = _own;
            var b = _tint.Background as SolidColorBrush; if (b == null || b.IsFrozen) _tint.Background = b = new SolidColorBrush(Color.FromArgb(0, to.R, to.G, to.B)); b.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(to, Ui.Time(Ui.Motion ? 350 : 0)) { EasingFunction = Ui.Ease });
        }
        static PanelButton Key_(string name, Action click) { var b = new PanelButton(8, name) { Width = 48, Height = 44, HorizontalContentAlignment = HorizontalAlignment.Center }; b.Click += (s, e) => click(); return b; }
        protected override void Opening() { _songs.Changed += OnSong; _following = true; _songs.Start(true); _remote?.Start(); Fill(); ShowPast(); ShowWords(); }
        protected override void Closing_() { _following = false; _songs.Changed -= OnSong; _songs.Stop(true); _remote?.Stop(); FollowSpotify(false); _beat.Stop(); if (_wordsNote == Looking) { _wordsAsk++; _wordsFor = null; } _second.Stop(); _keys.Stop(); _line.Cancel(); }
        protected override void FocusFirst() => (_play.IsEnabled ? _play : (IInputElement)this).Focus();
        void OnSong() => Post(() => { if (IsOpen) { Fill(); ShowVolume(); ShowWords(); } });

        void Fill()
        {
            var t = Theme.Current; var s = _songs.Current;
            _title.Text = s.Active ? s.Title : "Nothing is playing"; _artist.Text = s.Active ? s.Artist : ""; _artist.Visibility = _artist.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var cover = s.Active ? s.Cover : null;
            if (cover == null) { _cover.Background = t.HoverB; if (_cover.Child == null) { var i = Ui.Icon("mus", 24, t.SubB); i.HorizontalAlignment = HorizontalAlignment.Center; _cover.Child = i; } }
            else if (cover != _shown) { _cover.Child = null; _cover.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill }; }
            _shown = cover; Colour(cover);
            Set(_previous, "prev", s.Active && s.CanPrevious, t); Set(_play, s.Playing ? "pause" : "play", s.Active && s.CanPlayPause, t); Set(_next, "next", s.Active && s.CanNext, t); AutomationProperties.SetName(_play, s.Playing ? "Pause" : "Play");
            var timed = s.Active && s.Length > TimeSpan.Zero; _progress.Visibility = timed ? Visibility.Visible : Visibility.Collapsed;      // live streams have no length
            if (timed) { _line.Show(s.Length.TotalSeconds, s.CanSeek); ShowPosition(); }
            var tick = _following && timed && s.Playing; if (tick != _second.IsEnabled) _second.IsEnabled = tick;
        }
        internal static bool FromSpotify(SongState s) => s.Source.IndexOf("spotify", StringComparison.OrdinalIgnoreCase) >= 0;
        /// The slider inside Spotify. For a song from another player it would do nothing, so it is not there then.
        void ShowVolume()
        {
            var on = _far.SpotifyReady && FromSpotify(_songs.Current); _volume.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (!on) return;
            if (_far.SpotifyLevel > 0) _loud = _far.SpotifyLevel; _volume.Show(new AppSound { Level = _far.SpotifyLevel, Muted = _far.SpotifyLevel == 0 });
        }
        void SetVolume(int to) { _far.SpotifyLevel = RemoteService.Snap(to); if (_far.SpotifyLevel > 0) _loud = _far.SpotifyLevel; _remote.SetSpotify(to); if (to == 0 || to == _loud) ShowVolume(); }

        async void ShowWords()
        {
            var t = Theme.Current; var s = _songs.Current; var on = Settings.Current.SongLyrics && s.Active && !_pastOpen; _wordsButton.IsEnabled = s.Active; _wordsButton.Content = StartIcons.Draw("M5 6h14M5 10.500h9M5 15h14M5 19.500h7", 18, !s.Active ? t.MuteB : on ? t.AccentB : t.SubB); AutomationProperties.SetName(_wordsButton, on ? "Hide lyrics" : "Show lyrics");
            _words.Visibility = on ? Visibility.Visible : Visibility.Collapsed; _wordsLine.Visibility = on || _pastOpen ? Visibility.Visible : Visibility.Collapsed; _beat.IsEnabled = on && _following && s.Playing; if (!on || !_following) { FollowSpotify(false); return; }
            var key = LyricsService.Key(s); if (key != _wordsFor)
            {
                _wordsFor = key; FollowSpotify(false); _offered = null; _lyrics = null; _wordsNote = Looking; var ask = ++_wordsAsk; _words.Say(_wordsNote); Lyrics l = null; string note = null;
                // Players tell the title first and the length a moment later.
                await System.Threading.Tasks.Task.Delay(300); if (ask != _wordsAsk) return;
                try { l = await FindWords(s.Title, s.Artist, _songs.Current.Length.TotalSeconds); } catch (Exception x) { Log.Write("lyrics: " + x.GetType().Name); note = "LRCLIB.net can't be reached right now"; }
                if (ask != _wordsAsk) return;
                _lyrics = l; _wordsNote = note ?? (l == null ? Missing : l.Instrumental ? "Instrumental" : null); if (note != null) _wordsFor = null;
            }
            FollowSpotify(_remote != null && (_wordsNote == Missing || _wordsNote == null && _lyrics != null && !_lyrics.Timed) && FromSpotify(_songs.Current));
            if (_wordsNote != null || _lyrics != null && !_lyrics.Timed) ShowNote(); else if (_lyrics != null) _words.Show(_lyrics, _songs.Current.PositionAt(DateTime.UtcNow).TotalSeconds);
        }
        static void Set(PanelButton b, string icon, bool on, Theme t) { b.IsEnabled = on; b.Content = Ui.Icon(icon, 20, on ? t.InkB : t.MuteB, true); }
        void ShowPosition()
        {
            if (!_line.Busy && !_keys.IsEnabled) _line.Value = _songs.Current.PositionAt(DateTime.UtcNow).TotalSeconds;
            ShowTimes();
        }
        void ShowTimes() { _at.Text = Time(_line.Value); _length.Text = Time(_line.Maximum); AutomationProperties.SetItemStatus(_line, _at.Text + " of " + _length.Text); }
        internal static string Time(double seconds) { var s = (long)Math.Max(0, seconds); return s >= 3600 ? s / 3600 + ":" + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00") : s / 60 + ":" + (s % 60).ToString("00"); }
    }

    /// Position in seconds. A drag is reported once, when the button is let go.
    internal sealed class SeekBar : RangeBase
    {
        const double Thumb = 12, Track = 6; bool _drag;
        public event Action<double> Chosen; public event Action Dragged, Stepped;
        /// In the user's hand: do not move it.
        public bool Busy => _drag; Brush _paint; public Brush Paint { get => _paint; set { _paint = value; InvalidateVisual(); } }
        public SeekBar()
        {
            Minimum = 0; SmallChange = 5; LargeChange = 30; Template = null; FocusVisualStyle = PanelChrome.Ring(new Thickness(-4, 2, -4, 2), 6); AutomationProperties.SetName(this, "Position");
            ValueChanged += (s, e) => InvalidateVisual(); IsEnabledChanged += (s, e) => InvalidateVisual();
        }
        public void Show(double length, bool canSeek) { Maximum = length; if (!canSeek) Cancel(); IsEnabled = Focusable = canSeek; InvalidateVisual(); }
        public void Cancel() { _drag = false; if (IsMouseCaptured) ReleaseMouseCapture(); }
        internal void Step(double by) { Value = Math.Max(Minimum, Math.Min(Maximum, Value + by)); Stepped?.Invoke(); }
        internal static double ValueAt(double x, double width, double max) => width <= Thumb ? 0 : Math.Max(0, Math.Min(1, (x - Thumb / 2) / (width - Thumb))) * max;

        protected override void OnRender(DrawingContext d)
        {
            var t = Theme.Current; double w = ActualWidth, y = Math.Round(ActualHeight / 2), part = Maximum > 0 ? Value / Maximum : 0, x = IsEnabled ? Thumb / 2 + Math.Max(0, w - Thumb) * part : w * part;
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            d.DrawRoundedRectangle(t.LineB, new Pen(t.OffB, 1), new Rect(.5, y - Track / 2 + .5, Math.Max(0, w - 1), Track - 1), (Track - 1) / 2, (Track - 1) / 2);
            if (x > 0) d.DrawRoundedRectangle(_paint ?? t.AccentB, null, new Rect(0, y - Track / 2, x, Track), Track / 2, Track / 2);
            if (IsEnabled) d.DrawEllipse(_paint ?? t.AccentB, null, new Point(x, y), Thumb / 2, Thumb / 2);
        }
        internal void DragTo(double x) { _drag = true; Value = ValueAt(x, ActualWidth, Maximum); Dragged?.Invoke(); }
        internal void LetGo() { if (!_drag) return; _drag = false; Chosen?.Invoke(Value); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); if (CaptureMouse()) DragTo(e.GetPosition(this).X); e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (_drag) DragTo(e.GetPosition(this).X); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { LetGo(); if (IsMouseCaptured) ReleaseMouseCapture(); e.Handled = true; }
        protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); _drag = false; }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None) e.Handled = Press(e.Key); }
        internal bool Press(Key k)
        {
            switch (k)
            {
                case Key.Left: case Key.Down: Step(-SmallChange); return true;
                case Key.Right: case Key.Up: Step(SmallChange); return true;
                case Key.PageDown: Step(-LargeChange); return true;
                case Key.PageUp: Step(LargeChange); return true;
                case Key.Home: Step(-Maximum); return true;
                default: return false;
            }
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        sealed class Peer : RangeBaseAutomationPeer, System.Windows.Automation.Provider.IRangeValueProvider
        {
            public Peer(SeekBar s) : base(s) { }
            public override object GetPattern(PatternInterface p) => p == PatternInterface.RangeValue ? this : base.GetPattern(p);
            void System.Windows.Automation.Provider.IRangeValueProvider.SetValue(double v) { if (!IsEnabled()) throw new ElementNotEnabledException(); var s = (SeekBar)Owner; s.Step(v - s.Value); }
            bool System.Windows.Automation.Provider.IRangeValueProvider.IsReadOnly => !IsEnabled(); double System.Windows.Automation.Provider.IRangeValueProvider.Value => ((SeekBar)Owner).Value;
            double System.Windows.Automation.Provider.IRangeValueProvider.Minimum => 0; double System.Windows.Automation.Provider.IRangeValueProvider.Maximum => ((SeekBar)Owner).Maximum;
            double System.Windows.Automation.Provider.IRangeValueProvider.SmallChange => 5; double System.Windows.Automation.Provider.IRangeValueProvider.LargeChange => 30;
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider; protected override string GetClassNameCore() => "Slider";
        }
    }
}
