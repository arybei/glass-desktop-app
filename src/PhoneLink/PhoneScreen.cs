using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The screen of the iPhone, while the user shares it there. Pictures come one by one on a pool thread and are only shown, never kept.
    internal sealed class PhoneScreen : IDisposable
    {
        internal const int Largest = 4096; readonly object _lock = new object(); object _guest; string _id = "", _refused; VideoDecoder _d; byte[] _pixels; int _w, _h, _turn; bool _needKey = true, _drawing, _only; long _shown;
        readonly PhoneSound _sound = new PhoneSound(); internal int SoundWaiting { get { lock (_lock) return _sound.Waiting; } }
        /// True once sound of this sharing plays here, false when it ends or is muted: then the same sound over Bluetooth may be heard again.
        internal Action<bool> Playing = on => { }; bool _plays; void Plays(bool on) { if (_plays == on) return; _plays = on; Playing(on); }
        readonly Dispatcher _ui; public event Action Began, Ended, Drawn, SoundBegan; /// Sound without a picture.
        public bool OnlySound { get { lock (_lock) return _guest != null && _only; } } public WriteableBitmap Picture { get; private set; } public int Turn { get; private set; } internal long Shown => _shown; public bool On { get { lock (_lock) return _guest != null; } }
        public PhoneScreen(Dispatcher ui) { _ui = ui; }

        /// One message of a phone. guest: its connection. The answer may ask for a whole picture, or say why there is nothing more to send.
        public WireMessage Take(object guest, WireMessage m)
        {
            lock (_lock)
            {
                var id = m.Text("id"); int w = (int)m.Number("w"), h = (int)m.Number("h"); if (id.Length == 0 || id.Length > 64) return No("Not possible"); if (id == _refused) return No("Stopped on the PC");
                // The sound comes over a connection of its own and only counts together with the picture.
                if (m.Text("op") == "sound") { if (_guest != null && id == _id) { if ((_only || Settings.Current.PhoneScreenSound)) { if (!_plays && m.Body.Any(b => b != 0)) Plays(true); _sound.Play(m.Body, (int)m.Number("rate"), (int)m.Number("channels")); } else { _sound.Dispose(); Plays(false); } } return Yes(false); }
                if (m.Number("end") != 0) { if (guest == _guest) Finish(); return Yes(false); }
                var only = m.Number("sound") != 0; if (only ? !Settings.Current.PhoneSound : !Settings.Current.PhoneScreen) return No(only ? "Sound from the phone is switched off on the PC" : "Screen sharing is switched off on the PC");
                if (guest != _guest || id != _id) { var fresh = id != _id; if (fresh && _guest != null) Finish(); _guest = guest; _id = id; _only = only; _needKey = true; if (fresh) { Log.Write(only ? "phone sound: on" : "phone screen: on"); _ui.BeginInvoke(new Action(() => (only ? SoundBegan : Began)?.Invoke())); } }
                if (_only) return Yes(false); if (m.Body.Length == 0) return Yes(_needKey); if (w < 16 || h < 16 || w > Largest || h > Largest || (w & 1) != 0 || (h & 1) != 0) return No("Not possible"); var key = m.Number("key") != 0; if (_needKey && !key) return Yes(true);
                try
                {
                    if (_d == null || w != _w || h != _h) { if (!key) return Yes(true); _d?.Dispose(); _d = null; _d = new VideoDecoder(w, h); _w = w; _h = h; } if (_pixels == null || _pixels.Length != w * h * 4) _pixels = new byte[w * h * 4];
                    // While the window still draws the last one, this one is decoded all the same: the next ones build on it.
                    var into = _drawing ? new byte[_pixels.Length] : _pixels; _needKey = false; if (!_d.Take(m.Body, into)) return Yes(false); _turn = (int)m.Number("turn"); _pixels = into; _drawing = true; var turn = _turn; _ui.BeginInvoke(DispatcherPriority.Render, new Action(() => Draw(into, w, h, turn)));
                }
                catch (Exception x) { Log.Write("phone screen: " + x.GetType().Name + " " + x.HResult.ToString("X")); _d?.Dispose(); _d = null; _needKey = true; }
                return Yes(_needKey);
            }
        }
        static WireMessage Yes(bool key) { var m = new WireMessage(); m.Head["ok"] = true; m.Head["key"] = key; return m; } static WireMessage No(string why) { var m = new WireMessage(); m.Head["ok"] = false; m.Head["why"] = why; return m; }
        void Draw(byte[] p, int w, int h, int turn)
        {
            lock (_lock) { if (_pixels == p) _drawing = false; if (_guest == null) return; var fresh = Picture == null || Picture.PixelWidth != w || Picture.PixelHeight != h; if (fresh) Picture = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null); Picture.WritePixels(new Int32Rect(0, 0, w, h), p, w * 4, 0); Turn = turn; _shown++; } Drawn?.Invoke();
        }
        void Finish() { _guest = null; _sound.Dispose(); Plays(false); _d?.Dispose(); _d = null; _pixels = null; _drawing = false; _needKey = true; Log.Write(_only ? "phone sound: off" : "phone screen: off"); _ui.BeginInvoke(new Action(() => { lock (_lock) if (_guest != null) return; Picture = null; Ended?.Invoke(); })); }
        /// The connection is gone. A phone that lost it for a moment comes back with the same id; until then the last picture stays.
        public void Gone(object guest)
        {
            lock (_lock) if (guest != _guest) return; System.Threading.Tasks.Task.Delay(4000).ContinueWith(_ => { lock (_lock) if (guest == _guest) Finish(); });
        }
        /// The user closed the window or pressed Stop: the phone is told with its next picture and ends the sharing.
        public void Refuse() { lock (_lock) { if (_guest == null) return; _refused = _id; Finish(); } }
        public void Dispose() { lock (_lock) if (_guest != null) Finish(); }
    }

    internal sealed class PhoneScreenWindow : ToolWindow
    {
        readonly PhoneScreen _from; readonly Image _image = new Image { Stretch = Stretch.Uniform }; readonly RotateTransform _turn = new RotateTransform(); double _wide = .46; internal override bool Stays => true; internal override bool Resizes => true; internal override bool Shareable => true; internal override Size Least => new Size(180, 220);
        public PhoneScreenWindow(PhoneScreen from) : base(true, Elevation.Window, 16, "iPhone screen")
        {
            _from = from; RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality); _image.LayoutTransform = _turn; AutomationProperties.SetName(_image, "Screen of the iPhone"); _image.SizeChanged += (s, e) => _image.Clip = new RectangleGeometry(new Rect(e.NewSize), 12, 12);
            from.Began += Open; from.Ended += Shut; from.SoundBegan += Shut; from.Drawn += Drawn; Rebuild();
        }
        /// The volume of the phone on this PC, the same in both windows.
        internal static VolumeSlider Volume(Action moved = null)
        {
            var s = new VolumeSlider { Minimum = 0, Maximum = 100, Value = Settings.Current.PhoneVolume, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(s, "Volume of the iPhone"); s.ToolTip = "Volume of the iPhone"; s.ValueChanged += (x, e) => { Settings.Current.PhoneVolume = (int)Math.Round(e.NewValue); Settings.SaveSoon(); moved?.Invoke(); }; return s;
        }
        const string Speaker = "M4 9.500h3.500L12 5.500v13L7.500 14.500H4z", Loud = Speaker + "M15.500 9a4.200 4.200 0 0 1 0 6M18 6.500a7.800 7.800 0 0 1 0 11", Silent = Speaker + "M16 9.500l5 5M21 9.500l-5 5";
        void Open() { _image.Source = null; Rebuild(); if (!IsOpen) Appear(); }
        void Shut() { if (IsOpen) Vanish(false); _image.Source = null; }
        void Drawn()
        {
            var p = _from.Picture; if (p == null) return; var angle = _from.Turn == 3 ? 180 : _from.Turn == 6 ? 90 : _from.Turn == 8 ? 270 : 0; var wide = angle % 180 == 0 ? (double)p.PixelWidth / p.PixelHeight : (double)p.PixelHeight / p.PixelWidth; if (_turn.Angle != angle) _turn.Angle = angle; var first = _image.Source == null; if (_image.Source != p) _image.Source = p;
            if (Math.Abs(wide - _wide) > .01) { _wide = wide; if (IsOpen) Lay(); } if (first) Rebuild();
        }
        void Close_() { _from.Refuse(); Dismiss(); }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Close_(); } else base.OnPreviewKeyDown(e); }
        protected override void OnClosed(EventArgs e) { _from.Began -= Open; _from.Ended -= Shut; _from.SoundBegan -= Shut; _from.Drawn -= Drawn; base.OnClosed(e); }
        protected override void Lay()
        {
            // As high as the screen allows for a phone held upright, as wide for one held sideways.
            double s; var m = Native.PanelMonitor(out s); double most = m.Height / s * .74, h = _wide < 1 ? most : m.Width / s * .5 / _wide, w = h * _wide; Fit(m.Right - (w + 40) * s, m.Top + 60 * s, w + 16, h + 60, s);
        }
        protected override UIElement Build()
        {
            (_image.Parent as Panel)?.Children.Remove(_image); var volume = Volume(() => { if (!Settings.Current.PhoneScreenSound) { Settings.Current.PhoneScreenSound = true; Settings.Apply(); Dispatcher.BeginInvoke(new Action(Rebuild), DispatcherPriority.Background); } }); volume.Width = 96; volume.Margin = new Thickness(4, 0, 8, 0); volume.Dimmed = !Settings.Current.PhoneScreenSound; var head = DailyParts.Head(Settings.Current.PhoneName.Length > 0 ? Settings.Current.PhoneName : "iPhone", ToolButton.Make(Settings.Current.PhoneScreenSound ? Loud : Silent, Settings.Current.PhoneScreenSound ? "Mute" : "Unmute", () => { Settings.Current.PhoneScreenSound = !Settings.Current.PhoneScreenSound; Settings.Apply(); Rebuild(); }), volume, ToolButton.Make(DailyParts.Cross, "Stop sharing", Close_)); DockPanel.SetDock(head, Dock.Top); var body = new Grid { Margin = new Thickness(8, 0, 8, 8), Children = { _image } };
            if (_image.Source == null) { var wait = DailyParts.Quiet("Waiting for the picture"); wait.HorizontalAlignment = HorizontalAlignment.Center; wait.VerticalAlignment = VerticalAlignment.Center; body.Children.Add(wait); } return new Border { Background = Brushes.Transparent, Child = new DockPanel { Children = { head, body } } };
        }
    }
}
