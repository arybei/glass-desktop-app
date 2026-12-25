using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The iPhone app and this PC. Nothing listens until the user opens "iPhone" once. UI thread.
    internal static class PhoneLink
    {
        static PhoneServer _server; static byte[] _key; static readonly AudioService Sound = new AudioService(); static volatile VolumeState _level = new VolumeState(); static bool _listening; static Dispatcher _ui; static PhoneScreen _screen; static PhoneScreenWindow _screenWindow;
        public static event Action Changed; internal static Action<string, string, string, Action> Tell; public static string Problem = ""; public static DateTime SeenAt; public static bool Running => _server != null; public static List<Outgoing> Waiting => _server?.Waiting ?? new List<Outgoing>();
        internal const string Icon = "M8 3h8a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-8a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2zM11 18h2";
        public static bool Paired => Running && Settings.Current.PhoneName.Length > 0; public static bool Near => (DateTime.UtcNow - SeenAt).TotalSeconds < 15;
        public static string Code => _key == null ? null : PhoneKey.Link(_key, PhoneServer.Addresses(), _server.At);

        /// What the user started on the phone goes on during a game.
        static bool Sharing => _screen != null && _screen.On; public static bool PlaysSound => _screen != null && _screen.OnlySound; public static void StopSound() => _screen?.Refuse();

        public static void Follow()
        {
            var on = Settings.Current.PhoneLink && (!GameMode.Active || Sharing); if (on == Running) return; if (!on) { Stop(); Changed?.Invoke(); return; } _ui = Dispatcher.CurrentDispatcher; _key = PhoneKey.Get();
            try { if (_key == null) { _key = PhoneKey.New(); Settings.Current.PhoneName = ""; } _server = new PhoneServer(_key, Downloads.Folder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)) { State = State }; if (_screen == null) { _screen = new PhoneScreen(_ui); _screenWindow = new PhoneScreenWindow(_screen); BluetoothSound.SaveNote = () => Ui_(Settings.SaveSoon); _screen.Playing = BluetoothSound.Quiet; BluetoothSound.Restore(); _screen.SoundBegan += () => { Tell?.Invoke(Icon, Settings.Current.PhoneName.Length > 0 ? Settings.Current.PhoneName : "iPhone", "Plays its sound here", null); Changed?.Invoke(); }; _screen.Ended += () => { Follow(); Changed?.Invoke(); }; } _server.Screen = _screen.Take; _server.ScreenGone = _screen.Gone; Problem = ""; } catch (Exception x) when (x is SocketException || x is IOException || x is UnauthorizedAccessException) { Log.Write("phone link: " + x.GetType().Name); Problem = "Another program uses this connection. Restart the PC and try again."; Changed?.Invoke(); return; }
            _server.Seen += (n, b, c) => Ui_(() => Seen(n, b)); _server.TextCame += t => Ui_(() => { if (!Copy(t)) return; Tell?.Invoke(ToolIcons.Text, "Text from iPhone", "Copied", null); }); _server.CodeCame += t => Ui_(() => LoginCodes.Came("SMS", true, t)); _server.LinkCame += u => Ui_(() => { AppCatalog.Open(u); Tell?.Invoke(Icon, "Link from iPhone", new Uri(u).Host, null); });
            _server.FileCame += f => Ui_(() => Tell?.Invoke("M12 4v11M7.500 11l4.500 4.500 4.500-4.500M5 19.500h14", "From iPhone", Path.GetFileName(f), () => ShotFiles.Reveal(f))); _server.Pressed += (k, v) => Ui_(() => Press(k, v)); _server.Fetched += () => Ui_(() => Changed?.Invoke());
            if (!_listening) { _listening = true; Sound.Changed += v => _level = v; } Sound.Start(); SongService.Shared.Start(false); Changed?.Invoke();
        }
        public static void Stop() { if (_server == null) return; _server.Dispose(); _server = null; _screen?.Dispose(); _key = null; Sound.Stop(); SongService.Shared.Stop(false); Batteries.FromApp = null; }
        static void Ui_(Action a) => _ui.BeginInvoke(a);
        static bool Copy(string t) { try { Clipboard.SetDataObject(t, true); return true; } catch (System.Runtime.InteropServices.ExternalException) { Tell?.Invoke(ToolIcons.Text, "Text from iPhone", "Clipboard is busy, send it again", null); return false; } }
        static void Seen(string name, int battery)
        {
            var was = Near; SeenAt = DateTime.UtcNow; if (name.Length == 0) name = "iPhone"; if (Settings.Current.PhoneName != name) { Settings.Current.PhoneName = name; Settings.Apply(); Tell?.Invoke(Icon, name, "Connected", null); }
            if (battery >= 0) { var b = Batteries.FromApp; if (b == null || b.Level != battery || b.Name != name) Batteries.Report(new Battery { Id = "app", Name = name, Level = battery }); else Batteries.FromAppAt = DateTime.UtcNow; } if (!was) Changed?.Invoke();
        }
        static Dictionary<string, object> State() { var s = SongService.Shared.Current; var v = _level; return new Dictionary<string, object> { { "song", s.Active ? s.Title ?? "" : "" }, { "artist", s.Active ? s.Artist ?? "" : "" }, { "playing", s.Playing }, { "volume", v.Available ? v.Level : -1 }, { "muted", v.Muted } }; }
        static void Press(string k, int v)
        {
            var s = SongService.Shared; if (k == "play") s.PlayPause(); else if (k == "next") s.Next(); else if (k == "previous") s.Previous(); else if (k == "mute") Sound.SetMuted(v != 0); else { if (_level.Muted) Sound.SetMuted(false); Sound.SetLevel(v); }
        }
        public static void SendFiles(IEnumerable<string> files) { if (_server == null) return; foreach (var f in files.Where(File.Exists)) try { _server.Offer(new Outgoing { File = f, Name = Path.GetFileName(f), Size = new FileInfo(f).Length }); } catch (IOException x) { Log.Write("phone link: " + x.GetType().Name); } Changed?.Invoke(); }
        public static bool SendText(string t) { t = t.Trim(); if (_server == null || t.Length == 0) return false; _server.Offer(new Outgoing { Text = t, Name = "Text" }); Changed?.Invoke(); return true; }
        public static bool SendClipboard()
        {
            if (_server == null) return false; try { if (Clipboard.ContainsFileDropList()) { SendFiles(Clipboard.GetFileDropList().Cast<string>()); return true; } var t = Clipboard.ContainsText() ? Clipboard.GetText() : ""; if (t.Length == 0 || t.Length > 1000000) return false; _server.Offer(new Outgoing { Text = t, Name = "Text" }); Changed?.Invoke(); return true; } catch (System.Runtime.InteropServices.ExternalException) { return false; }
        }
        public static void Remove(Outgoing o) { _server?.Drop(o.Id); Changed?.Invoke(); }
        /// A new key: the phone that had the old one can no longer connect.
        public static void PairAgain() { Stop(); PhoneKey.Forget(); Settings.Current.PhoneName = ""; Settings.Current.PhoneLink = true; SeenAt = default(DateTime); Settings.Apply(); Follow(); }
        public static void TurnOff() { Stop(); PhoneKey.Forget(); Settings.Current.PhoneName = ""; Settings.Current.PhoneLink = false; Settings.Apply(); Changed?.Invoke(); }
    }

    internal sealed class PhoneWindow : ToolWindow
    {
        const double W = 360; string _say = ""; readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) }; internal override bool Stays => true; internal override bool Shareable => true;
        public PhoneWindow() : base(true, Elevation.Window, 16, "iPhone")
        {
            _box.TextChanged += (s, e) => { if (_hint != null) _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; }; _box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; SendTyped(); } }; AutomationProperties.SetName(_box, "Text for the phone");
            PhoneLink.Changed += Again; _tick.Tick += (s, e) => { if (Look() != _look) Again(); }; AllowDrop = true; DragOver += (s, e) => { e.Effects = PhoneLink.Paired && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }; Drop += (s, e) => { var f = Shelf.From(e); if (f != null && PhoneLink.Paired) { _say = ""; PhoneLink.SendFiles(f); } }; Rebuild();
        }
        /// One field for as long as the window lives, so that nothing typed is lost when the rest is drawn again.
        readonly TextBox _box = new TextBox { MinHeight = 34, MaxHeight = 110, MaxLength = 100000, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, AllowDrop = false, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 6, 8, 6) }; TextBlock _hint; string _look; internal TextBox BoxForTest => _box;
        internal void SendTyped() { if (PhoneLink.SendText(_box.Text)) { _say = ""; _box.Clear(); } }
        static string Look() => PhoneLink.Near + "|" + PhoneLink.Paired + "|" + PhoneLink.PlaysSound + "|" + PhoneLink.Problem + "|" + (PhoneLink.Near ? "" : CoinHistory.Ago(PhoneLink.SeenAt));
        void Again() { if (!IsOpen) return; var typing = _box.IsKeyboardFocused; Rebuild(); if (typing) { UpdateLayout(); _box.Focus(); } }
        public void Toggle() { if (Returned()) return; if (IsOpen) { Dismiss(); return; } _say = ""; if (!Settings.Current.PhoneLink) { Settings.Current.PhoneLink = true; Settings.Apply(); } PhoneLink.Follow(); Rebuild(); Appear(); if (PhoneLink.Paired) FocusOn(_box); _tick.Start(); }
        protected override void OnHidden() => _tick.Stop();
        protected override void OnClosed(EventArgs e) { _tick.Stop(); PhoneLink.Changed -= Again; base.OnClosed(e); }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } else base.OnPreviewKeyDown(e); }
        protected override void Lay() { double s; var m = Native.PanelMonitor(out s); Surface.Width = W; Surface.Height = double.NaN; Surface.Measure(new Size(W, double.PositiveInfinity)); var h = Math.Min(Math.Ceiling(Surface.DesiredSize.Height), m.Height / s - 80); Fit(m.Left + (m.Width - W * s) / 2, m.Top + (m.Height - h * s) / 3, W, h, s); }
        internal static FrameworkElement Picture(string code, double size)
        {
            var m = QrCode.Make(code); var n = m.GetLength(0); var g = new StreamGeometry(); using (var c = g.Open()) for (var y = 0; y < n; y++) for (var x = 0; x < n; x++) { if (!m[y, x]) continue; var from = x; while (x + 1 < n && m[y, x + 1]) x++; c.BeginFigure(new Point(from, y), true, true); c.PolyLineTo(new[] { new Point(x + 1, y), new Point(x + 1, y + 1), new Point(from, y + 1) }, false, false); } g.Freeze();
            var k = Math.Floor(size / (n + 8)); var p = new System.Windows.Shapes.Path { Data = g, Fill = Brushes.Black, LayoutTransform = new ScaleTransform(k, k), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true }; RenderOptions.SetEdgeMode(p, EdgeMode.Aliased); return new Border { Background = Brushes.White, CornerRadius = new CornerRadius(12), Width = size, Height = size, Child = p };
        }
        protected override UIElement Build()
        {
            _look = Look(); (_box.Parent as Panel)?.Children.Remove(_box); var t = Theme.Current; var all = new StackPanel { Margin = new Thickness(18, 0, 18, 18) }; var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            if (PhoneLink.Problem.Length > 0) all.Children.Add(DailyParts.Quiet(PhoneLink.Problem));
            else if (!PhoneLink.Running) all.Children.Add(DailyParts.Quiet("Off while a game is running."));
            else if (!PhoneLink.Paired)
            {
                var code = PhoneLink.Code; var pic = Picture(code, 264); AutomationProperties.SetName(pic, "Pairing code"); pic.HorizontalAlignment = HorizontalAlignment.Center; all.Children.Add(pic); var how = DailyParts.Quiet("Install the Glass Desktop app on your iPhone, then point its camera at this code. Both have to be in the same network."); how.Margin = new Thickness(0, 14, 0, 0); all.Children.Add(how); row.Children.Add(DailyParts.Button("Turn off", () => { PhoneLink.TurnOff(); Dismiss(); })); all.Children.Add(row);
            }
            else
            {
                var ago = DateTime.UtcNow - PhoneLink.SeenAt; all.Children.Add(DailyParts.Quiet(PhoneLink.Near ? "Connected" : PhoneLink.SeenAt == default(DateTime) ? "Open the app on the phone to connect" : "Last seen " + CoinHistory.Ago(PhoneLink.SeenAt)));
                if (PhoneLink.PlaysSound) { var stop = DailyParts.Button("Stop", PhoneLink.StopSound); DockPanel.SetDock(stop, Dock.Right); var plays = Ui.Text("Playing the sound of the phone", t.InkB, 14); plays.VerticalAlignment = VerticalAlignment.Center; all.Children.Add(new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { stop, plays } }); var volume = PhoneScreenWindow.Volume(); volume.Margin = new Thickness(0, 10, 0, 0); all.Children.Add(volume); }
                var hint = Ui.Text("Drop files here", t.InkB, 14); hint.HorizontalAlignment = HorizontalAlignment.Center; all.Children.Add(new Border { Height = 96, Margin = new Thickness(0, 12, 0, 0), CornerRadius = new CornerRadius(10), Background = t.HoverB, Child = hint });
                _box.Foreground = _box.CaretBrush = t.InkB; _box.FontSize = Ui.Pt(14); _hint = Ui.Text("Type a text or link", t.SubB, 14); _hint.Margin = new Thickness(11, 0, 0, 0); _hint.VerticalAlignment = VerticalAlignment.Center; _hint.IsHitTestVisible = false; _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                var send = DailyParts.Button("Send", SendTyped); send.Margin = new Thickness(8, 0, 0, 0); send.VerticalAlignment = VerticalAlignment.Bottom; send.Height = 34; DockPanel.SetDock(send, Dock.Right); all.Children.Add(new DockPanel { Margin = new Thickness(0, 10, 0, 0), Children = { send, new Border { CornerRadius = new CornerRadius(8), Background = t.HoverB, Child = new Grid { Children = { _hint, _box } } } } });
                foreach (var o in PhoneLink.Waiting) { var one = o; var x = ToolButton.Make(DailyParts.Cross, "Remove " + o.Name, () => PhoneLink.Remove(one), 26); DockPanel.SetDock(x, Dock.Right); var name = Ui.Text(o.Text != null ? string.Join(" ", o.Text.Split((char[])null, 12, StringSplitOptions.RemoveEmptyEntries)) : o.Name, t.InkB, 13); name.VerticalAlignment = VerticalAlignment.Center; all.Children.Add(new DockPanel { Height = 32, Margin = new Thickness(0, 6, 0, 0), Children = { x, name } }); }
                if (PhoneLink.Waiting.Count > 0) all.Children.Add(DailyParts.Quiet("The phone gets this when the app is open.")); if (_say.Length > 0) { var s = DailyParts.Quiet(_say); s.Margin = new Thickness(0, 10, 0, 0); all.Children.Add(s); }
                row.Children.Add(DailyParts.Button("Send clipboard", () => { _say = PhoneLink.SendClipboard() ? "" : "Copy some text or a file first"; Rebuild(); })); row.Children.Add(DailyParts.Button("Pair again", PhoneLink.PairAgain)); row.Children.Add(DailyParts.Button("Turn off", () => { PhoneLink.TurnOff(); Dismiss(); })); all.Children.Add(row);
            }
            var head = DailyParts.Head(PhoneLink.Paired ? Settings.Current.PhoneName : "Connect your iPhone", ToolButton.Make(DailyParts.Cross, "Close", Dismiss)); DockPanel.SetDock(head, Dock.Top); return new Border { Background = Brushes.Transparent, Child = new DockPanel { Children = { head, SlimScroll.Around(all) } } };
        }
    }
}
