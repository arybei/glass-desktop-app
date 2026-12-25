using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Space on a file shows it; Space or Escape again closes. Explorer keeps the keyboard, so the arrow keys go on to the next file.
    public sealed class QuickLook : ToolWindow
    {
        const double Head = 48, Media = 48; readonly ExplorerSelection _chosen = new ExplorerSelection(); readonly DispatcherTimer _watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) }, _clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        LookFile _file; string _path; int _turn; bool _asking; IntPtr _front; Native.MONITORINFO _screen; double _scale = 1; MediaElement _player; bool _playing, _seeking; VolumeSlider _seek; TextBlock _time; ContentPresenter _playIcon; double _videoW, _videoH;
        internal override bool Stays => true; internal override bool Remembers => false;
        internal LookFile Now => _file; internal static Action<string> OpenPath = AppCatalog.Open;
        public QuickLook() : base(false, Elevation.Panel, 14, "Quick look")
        {
            _watch.Tick += (s, e) => Follow(); _clock.Tick += (s, e) => Clock(); Rebuild();
        }
        /// Space was pressed on the file list.
        public async void Toggle()
        {
            if (IsOpen) { Shut(); return; } var front = Native.GetForegroundWindow(); var p = await Ask(front); if (p == null || IsOpen) return; _front = front; Look(p);
        }
        async Task<string> Ask(IntPtr h) { if (_asking) return null; _asking = true; try { return await _chosen.Now(h); } finally { _asking = false; } }
        async void Follow()
        {
            if (!IsOpen) { _watch.Stop(); return; } var h = Native.GetForegroundWindow(); if (h != _front) return;
            var p = await Ask(h); if (p != null && IsOpen && !string.Equals(p, _path, StringComparison.OrdinalIgnoreCase)) Look(p);
        }
        internal async void Look(string path)
        {
            _path = path; var turn = ++_turn; var m = Native.MonitorFromWindow(_front == IntPtr.Zero ? Native.GetForegroundWindow() : _front, 2); Native.RECT r = Native.Area(m, out _scale); _screen = MonitorAt((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2, out _scale);
            var most = Math.Max(_screen.rcWork.Width, _screen.rcWork.Height); var f = await Task.Run(() => LookFile.Read(path, most)); if (turn != _turn) return;
            StopPlayer(); _file = f; Rebuild(); if (!Quiet) { Appear(); KeyTaps.LookOpen = true; _watch.Start(); } Say(f.Name + ", " + f.Info);
            if (f.Kind == LookKind.Card) Thumb(f, turn); else if (f.Kind == LookKind.Pdf) Pages(f, turn);
        }
        public void Shut() { _turn++; _watch.Stop(); KeyTaps.LookOpen = false; StopPlayer(); Vanish(false); }
        protected override void OnHidden() { _file = null; _path = null; _pdf = null; _card = null; Rebuild(); }
        protected override void OnClosed(EventArgs e) { _turn++; _watch.Stop(); KeyTaps.LookOpen = false; StopPlayer(); _chosen.Dispose(); base.OnClosed(e); }

        // ---- size
        protected override void Lay()
        {
            var s = _scale; var work = _screen.rcWork; double mw = work.Width / s * .72, mh = work.Height / s * .82 - Head, w = 420, h = 220; var f = _file; if (f == null || work.Width == 0) return;
            if (f.Kind == LookKind.Picture) Fit2(f.W / s, f.H / s, mw, mh, out w, out h);
            else if (f.Kind == LookKind.Media && _videoW > 0) { Fit2(_videoW, _videoH, mw, mh - Media, out w, out h); h += Media; }
            else if (f.Kind == LookKind.Media) { w = 420; h = 96 + Media; }
            else if (f.Kind == LookKind.Text) { w = Math.Min(mw, 820); h = Math.Min(mh, Math.Max(160, 32 + 15.5 * Lines(f.Text, 200))); }
            else if (f.Kind == LookKind.Pdf) { w = Math.Min(mw, 820); h = mh; }
            w = Math.Round(Math.Max(320, w)); h = Math.Round(Math.Max(96, h)); double W = w + 2, H = h + Head + 2; Fit(work.Left + (work.Width - W * s) / 2, work.Top + (work.Height - H * s) / 2, W, H, s);
        }
        static void Fit2(double w, double h, double mw, double mh, out double rw, out double rh) { var k = Math.Min(1, Math.Min(mw / w, mh / h)); rw = w * k; rh = h * k; }
        static int Lines(string t, int most) { var n = 1; foreach (var c in t) if (c == '\n' && ++n >= most) break; return n; }

        // ---- content
        StackPanel _pdf; Image _card;
        protected override UIElement Build()
        {
            var t = Theme.Current; var f = _file; if (f == null) return new Border();
            var close = ToolButton.Make("m6 6 12 12M18 6 6 18", "Close", Shut); var open = new PanelButton(6, "Open " + f.Name) { Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 4, 0), Background = t.HoverB, Content = Ui.Text("Open", t.InkB, 13) }; open.Click += (s, e) => { var p = f.Path; Shut(); OpenPath(p); };
            var info = Ui.Text(f.Info ?? "", t.SubB, 13); info.Margin = new Thickness(12, 0, 0, 0); var name = Ui.Text(f.Name, t.InkB, 14, FontWeights.SemiBold);
            var head = new DockPanel { Height = Head, Margin = new Thickness(16, 0, 8, 0) }; foreach (var b in new FrameworkElement[] { close, open, info }) { DockPanel.SetDock(b, Dock.Right); head.Children.Add(b); } head.Children.Add(name);
            var line = new Border { Height = 1, Background = t.LineB, VerticalAlignment = VerticalAlignment.Bottom }; var top = new Grid { Children = { head, line } }; DockPanel.SetDock(top, Dock.Top);
            return new DockPanel { Children = { top, Body(f, t) } };
        }
        UIElement Body(LookFile f, Theme t)
        {
            var under = new CornerRadius(0, 0, 13, 13);
            switch (f.Kind)
            {
                case LookKind.Picture:
                    var brush = new ImageBrush(f.Picture) { Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality); return new Border { CornerRadius = under, Background = brush, Margin = new Thickness(0) };
                case LookKind.Text:
                    var b = new TextBox { Text = f.Text + (f.Cut ? "\n\nOnly the beginning is shown" : ""), IsReadOnly = true, Focusable = false, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = t.InkB, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = Ui.Pt(13), Padding = new Thickness(16, 12, 16, 12), TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
                    AutomationProperties.SetName(b, "Text of the file"); return b;
                case LookKind.Pdf: _pdf = new StackPanel { Margin = new Thickness(16, 12, 16, 12) }; return new ScrollViewer { Content = _pdf, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
                case LookKind.Media: return Player(f, t);
                default:
                    _card = new Image { MaxWidth = 160, MaxHeight = 160, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; RenderOptions.SetBitmapScalingMode(_card, BitmapScalingMode.HighQuality); return _card;
            }
        }
        async void Thumb(LookFile f, int turn)
        {
            var px = (int)(160 * _scale); ImageSource i = null; try { i = await Task.Run(() => (f.Folder ? null : AppCatalog.OnIconThread(() => FolderPopup.Thumbnail(f.Path, px))) ?? AppCatalog.GetFileIcon(f.Path, (int)(96 * _scale))); } catch (Exception x) { Log.Write("quick look picture: " + x.GetType().Name); }
            if (turn == _turn && _card != null) { _card.Source = i; if (i != null) { _card.Width = Math.Min(160, i is BitmapSource b ? b.PixelWidth / _scale : 96); } }
        }
        async void Pages(LookFile f, int turn)
        {
            try
            {
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(f.Path); var doc = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file); if (turn != _turn) return; uint n = doc.PageCount;
                for (uint i = 0; i < Math.Min(n, 30u); i++)
                    using (var page = doc.GetPage(i)) using (var s = new Windows.Storage.Streams.InMemoryRandomAccessStream())
                    {
                        await page.RenderToStreamAsync(s, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)(786 * _scale) }); if (turn != _turn || _pdf == null) return;
                        var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = s.AsStream(); b.EndInit(); b.Freeze(); _pdf.Children.Add(new Border { Background = Brushes.White, Margin = new Thickness(0, 0, 0, 12), Child = new Image { Source = b } });
                    }
                if (n > 30) _pdf.Children.Add(Ui.Text("The first 30 of " + n.ToString("N0") + " pages", Theme.Current.SubB, 13));
            }
            catch (Exception x) { Log.Write("quick look pdf: " + x.GetType().Name); if (turn == _turn && _pdf != null && _pdf.Children.Count == 0) _pdf.Children.Add(Ui.Text("This PDF cannot be shown here", Theme.Current.SubB, 13)); }
        }

        // ---- sound and video
        UIElement Player(LookFile f, Theme t)
        {
            var keep = _player; if (keep == null)
            {
                keep = _player = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Stretch = Stretch.Uniform, ScrubbingEnabled = true, Source = new Uri(f.Path) }; var turn = _turn;
                keep.MediaOpened += (s, e) => { if (turn != _turn) return; _videoW = _player.NaturalVideoWidth; _videoH = _player.NaturalVideoHeight; if (IsOpen) Lay(); Clock(); }; keep.MediaEnded += (s, e) => { if (turn == _turn && _player != null) { _player.Pause(); _player.Position = TimeSpan.Zero; Playing(false); } };
                keep.MediaFailed += (s, e) => { if (turn == _turn && _time != null) { _clock.Stop(); _time.Width = double.NaN; _time.Text = "Cannot be played here"; } }; if (!Quiet) { _playing = true; _clock.Start(); keep.Play(); }
            }
            else (keep.Parent as Panel)?.Children.Remove(keep);
            _playIcon = new ContentPresenter(); var play = new PanelButton(6, "Play or pause") { Width = 32, Height = 32, HorizontalContentAlignment = HorizontalAlignment.Center, Content = _playIcon }; play.Click += (s, e) => { if (_player == null) return; if (_playing) _player.Pause(); else _player.Play(); Playing(!_playing); };
            _seek = new VolumeSlider { Margin = new Thickness(8, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Maximum = 100 }; AutomationProperties.SetName(_seek, "Position"); _seek.ValueChanged += (s, e) => { if (_seeking || _player == null || !_player.NaturalDuration.HasTimeSpan) return; _player.Position = TimeSpan.FromSeconds(_player.NaturalDuration.TimeSpan.TotalSeconds * _seek.Value / 100); };
            _time = Ui.Text("", t.SubB, 12); System.Windows.Documents.Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular); var bar = new DockPanel { Height = Media, Margin = new Thickness(8, 0, 16, 0) }; DockPanel.SetDock(play, Dock.Left); DockPanel.SetDock(_time, Dock.Right); bar.Children.Add(play); bar.Children.Add(_time); bar.Children.Add(_seek); DockPanel.SetDock(bar, Dock.Bottom);
            var pic = new Grid { ClipToBounds = true }; if (_videoW == 0) { var i = Ui.Icon("mus", 40, t.SubB); i.HorizontalAlignment = HorizontalAlignment.Center; i.VerticalAlignment = VerticalAlignment.Center; pic.Children.Add(i); } pic.Children.Add(keep); Playing(_playing); return new DockPanel { Children = { bar, pic } };
        }
        void Playing(bool on) { _playing = on; if (_playIcon != null) _playIcon.Content = Ui.Icon(on ? "pause" : "play", 16, Theme.Current.InkB, true); if (on) _clock.Start(); else _clock.Stop(); }
        void Clock()
        {
            if (_player == null || !_player.NaturalDuration.HasTimeSpan) return; var all = _player.NaturalDuration.TimeSpan; var at = _player.Position; string T(TimeSpan x) => x.TotalHours >= 1 ? x.ToString(@"h\:mm\:ss") : x.ToString(@"m\:ss"); _time.Text = T(at) + " / " + T(all);
            if (!_seek.IsMouseCaptureWithin && all.TotalSeconds > 0) { _seeking = true; _seek.Value = 100 * at.TotalSeconds / all.TotalSeconds; _seeking = false; }
        }
        void StopPlayer() { _clock.Stop(); _playing = false; _videoW = _videoH = 0; var p = _player; _player = null; if (p != null) { try { p.Stop(); p.Close(); } catch (InvalidOperationException) { } } }
    }
}
