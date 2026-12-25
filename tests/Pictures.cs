// Draws every picture of the README: tests/pictures.sh. The real windows open with made-up data, hidden by Windows ("cloaked"), and are drawn into
// files; the glass is the app's own colour filter over a background drawn here. Nothing of the PC it runs on gets into a picture.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Reflection; using System.Threading.Tasks; using System.Windows; using System.Windows.Controls; using System.Windows.Documents; using System.Windows.Interop; using System.Windows.Media; using System.Windows.Media.Effects; using System.Windows.Media.Imaging; using System.Windows.Threading;

namespace GlassDesktop
{
    static class Pictures
    {
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public; const double K = 2;
        static string _to, _dir = AppDomain.CurrentDomain.BaseDirectory; static int _bad; static bool _dark = true;

        // ---- reaching into windows
        static FieldInfo Field(object o, string f) { for (var t = o as Type ?? o.GetType(); t != null; t = t.BaseType) { var x = t.GetField(f, All | BindingFlags.DeclaredOnly); if (x != null) return x; } throw new Exception("no field " + f); }
        static object Get(object o, string f) => Field(o, f).GetValue(o is Type ? null : o); static void Set(object o, string f, object v) => Field(o, f).SetValue(o is Type ? null : o, v);
        static object Call(object o, string m, params object[] a) { for (var t = o.GetType(); t != null; t = t.BaseType) { var x = t.GetMethods(All | BindingFlags.DeclaredOnly).FirstOrDefault(y => y.Name == m && y.GetParameters().Length == a.Length); if (x != null) return x.Invoke(o, a); } throw new Exception("no method " + m); }
        static void Prop(object o, string p, object v) { for (var t = o.GetType(); t != null; t = t.BaseType) { var x = t.GetProperty(p, All | BindingFlags.DeclaredOnly); if (x != null) { x.SetValue(o, v); return; } } throw new Exception("no property " + p); }
        static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
        static IEnumerable<T> Find<T>(DependencyObject o) where T : DependencyObject { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T t) yield return t; foreach (var x in Find<T>(c)) yield return x; } }
        static T Hide<T>(T w) where T : Window
        {
            w.ShowActivated = false; var h = new WindowInteropHelper(w).EnsureHandle(); int on = 1; Native.DwmSetWindowAttribute(h, 13, ref on, 4);
            var g = w as GlassWindow; if (g != null) { var b = (IntPtr)typeof(GlassWindow).GetProperty("Backing", All).GetValue(g); Native.DwmSetWindowAttribute(b, 13, ref on, 4); } return w;
        }

        // ---- drawing
        sealed class Piece { public BitmapSource Pic; public Rect Glass; public double Radius; public bool Icons; }
        static BitmapSource Bake(Visual v, double w, double h) { var b = new RenderTargetBitmap((int)Math.Ceiling(w * K), (int)Math.Ceiling(h * K), 96 * K, 96 * K, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b; }
        /// A window as it stands, with the place and shape of its glass.
        static Piece Grab(GlassWindow w)
        {
            Wait(60); w.UpdateLayout(); double d = VisualTreeHelper.GetDpi(w).DpiScaleX; double G(string f) => (double)Get(w, f) / d;
            var r = new Rect(G("_gx"), G("_gy"), G("_gw"), G("_gh")); return new Piece { Pic = Bake(w, w.ActualWidth, w.ActualHeight), Glass = r.Width > 2 ? r : new Rect(0, 0, w.ActualWidth, w.ActualHeight), Radius = r.Width > 2 ? G("_gr") : 0, Icons = w is DockWindow };
        }
        /// Content drawn outside its window, for parts that would take the whole width of a screen.
        static Piece Lift(FrameworkElement e, double w, double h, double radius, ResourceDictionary res = null)
        {
            if (e.Parent is Window p) p.Content = null; var host = new Border { Child = e, Width = double.IsNaN(w) ? double.NaN : w, Height = double.IsNaN(h) ? double.NaN : h, UseLayoutRounding = true }; if (res != null) host.Resources = res;
            TextElement.SetFontFamily(host, new FontFamily("Segoe UI Variable Text, Segoe UI")); TextElement.SetForeground(host, Theme.Current.InkB); TextElement.SetFontSize(host, Ui.Pt(14)); TextOptions.SetTextRenderingMode(host, TextRenderingMode.Grayscale);
            for (var i = 0; i < 2; i++) { host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout(); Wait(120); }
            var pic = Bake(host, host.ActualWidth, host.ActualHeight); return new Piece { Pic = pic, Glass = new Rect(0, 0, host.ActualWidth, host.ActualHeight), Radius = radius };
        }
        /// Hills over a lake, four flat layers.
        static DrawingVisual Background(double w, double h, double shift)
        {
            var v = new DrawingVisual(); Color C(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); var c = _dark ? new[] { 0x31495A, 0x5B7480, 0x2E4654, 0x22384A, 0x1A2D3B, 0x12212C } : new[] { 0x9CC3D6, 0xE6E4D6, 0x9DB8BE, 0x7A9EA6, 0x5B8488, 0x3F696C };
            using (var d = v.RenderOpen())
            {
                d.DrawRectangle(new LinearGradientBrush(C(c[0]), C(c[1]), 90), null, new Rect(0, 0, w, h)); d.DrawEllipse(Theme.B(_dark ? Color.FromRgb(148, 166, 176) : Color.FromArgb(190, 246, 240, 222)), null, new Point(w * .74, h * .24), h * .05, h * .05);
                for (var i = 0; i < 4; i++)
                {
                    var g = new StreamGeometry(); using (var s = g.Open()) { s.BeginFigure(new Point(0, h), true, true); for (double x = 0; x <= w + 8; x += 8) { double q = (x + shift + i * 517) / 1000; s.LineTo(new Point(x, h * (.46 + i * .135) - h * (.10 - i * .012) * (Math.Sin(q * 5.1 + i) * .6 + Math.Sin(q * 11.3 + i * 2) * .27 + Math.Sin(q * 23) * .08)), true, false); } s.LineTo(new Point(w, h), true, false); }
                    d.DrawGeometry(Theme.B(C(c[2 + i])), null, g);
                }
            }
            return v;
        }
        /// What the compositor does behind a pane: blur, then the app's colour filter.
        static BitmapSource Behind(BitmapSource scene)
        {
            var small = new FormatConvertedBitmap(new TransformedBitmap(scene, new ScaleTransform(.125, .125)), PixelFormats.Bgr32, null, 0); int w = small.PixelWidth, h = small.PixelHeight; var p = new byte[w * h * 4]; small.CopyPixels(p, w * 4, 0); var a = p.Select(x => (float)x).ToArray(); var b = new float[a.Length]; const int R = 4;
            for (var pass = 0; pass < 6; pass++) { var across = pass % 2 == 0; for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) for (var c = 0; c < 3; c++) { float sum = 0; for (var k = -R; k <= R; k++) { int X = across ? Math.Max(0, Math.Min(w - 1, x + k)) : x, Y = across ? y : Math.Max(0, Math.Min(h - 1, y + k)); sum += a[(Y * w + X) * 4 + c]; } b[(y * w + x) * 4 + c] = sum / (2 * R + 1); } var t = a; a = b; b = t; }
            var m = GlassFilter.Matrix(Theme.Current.IsDark, Settings.Current.GlassClear / 100.0, Settings.Current.GlassColor / 100.0);
            for (var i = 0; i < p.Length; i += 4) { float r = a[i + 2] / 255, g = a[i + 1] / 255, l = a[i] / 255; for (var o = 0; o < 3; o++) p[i + 2 - o] = (byte)Math.Max(0, Math.Min(255, 255 * (r * m[o] + g * m[4 + o] + l * m[8 + o] + m[16 + o]) + .5)); }
            var res = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, p, w * 4); res.Freeze(); return res;
        }
        /// The app's liquid glass over a part of the scene: the same bend, blur, colours and light, worked out here because the app leaves the drawing to the compositor.
        static BitmapSource Clear(BitmapSource scene, Rect at, double radius, bool icons)
        {
            int x0 = (int)Math.Round(at.X * K), y0 = (int)Math.Round(at.Y * K), w = Math.Min(scene.PixelWidth - x0, (int)Math.Round(at.Width * K)), h = Math.Min(scene.PixelHeight - y0, (int)Math.Round(at.Height * K)); var set = Settings.Current;
            var part = new FormatConvertedBitmap(new CroppedBitmap(scene, new Int32Rect(x0, y0, w, h)), PixelFormats.Bgr32, null, 0); var p = new byte[w * h * 4]; part.CopyPixels(p, w * 4, 0); var a = p.Select(v => (float)v).ToArray(); var b = new float[a.Length];
            var look = new Liquid.Look { Dark = Theme.Current.IsDark, Clear = set.GlassClear / 100.0, Vivid = set.GlassColor / 100.0, Frost = set.GlassFrost / 100.0 * 12, Bend = set.GlassBend / 50.0 };
            var n = (int)Math.Round((Math.Sqrt(4 * Math.Pow(Liquid.Blur(look, icons, K), 2) + 1) - 1) / 2); if (n > 0) for (var pass = 0; pass < 6; pass++)       // three box blurs each way
            {
                bool across = pass % 2 == 0; int len = across ? w : h, lines = across ? h : w, step = across ? 4 : w * 4, next = across ? w * 4 : 4;
                for (var j = 0; j < lines; j++) for (var c = 0; c < 3; c++) { int o = j * next + c; float sum = 0; for (var k = -n; k <= n; k++) sum += a[o + Math.Max(0, Math.Min(len - 1, k)) * step]; for (var i = 0; i < len; i++) { b[o + i * step] = sum / (2 * n + 1); sum += a[o + Math.Min(len - 1, i + n + 1) * step] - a[o + Math.Max(0, i - n) * step]; } } var t = a; a = b; b = t;
            }
            bool bar = radius <= 0; double least = Math.Min(w, h), bezel = Math.Max(3, Math.Min(Liquid.Bezel * K, least * .42)), thick = Liquid.Thickness * look.Bend * bezel / Liquid.Bezel;
            int[] Map(int len, bool near, bool far) => Enumerable.Range(0, len).Select(i => { double d = i + .5, e = len - d; if (near && d < bezel) return (int)(d + Math.Min(least * .4, Liquid.Shift(d / bezel, thick, bezel))); if (far && e < bezel) return (int)(len - e - Math.Min(least * .4, Liquid.Shift(e / bezel, thick, bezel))); return i; }).Select(i => Math.Max(0, Math.Min(len - 1, i))).ToArray();
            var mx = Map(w, !bar, !bar); var my = Map(h, !bar, true); var m = Liquid.Tone(look, icons); double r = Math.Min(radius * K, least / 2);
            for (var y = 0; y < h; y++) for (var x = 0; x < w; x++)
            {
                int s = (my[y] * w + mx[x]) * 4, o = (y * w + x) * 4; float cr = a[s + 2] / 255, cg = a[s + 1] / 255, cb = a[s] / 255; double d = h - y - .5, lit = .8;
                if (!bar) { double px = x + .5 - w / 2.0, py = y + .5 - h / 2.0, qx = Math.Abs(px) - w / 2.0 + r, qy = Math.Abs(py) - h / 2.0 + r; d = r - Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2)) - Math.Min(Math.Max(qx, qy), 0); var g = ((x + .5) / w + (y + .5) / h) / 2; lit = g < .5 ? 1 - 1.3 * g : .35 + .74 * (g - .5); }
                var light = 255 * Liquid.Specular * lit * (d < K ? .5 : d < 6 * K ? .16 * Math.Pow(1 - d / (6 * K), 2) : 0);
                for (var c = 0; c < 3; c++) p[o + 2 - c] = (byte)Math.Max(0, Math.Min(255, 255 * (cr * m[c] + cg * m[4 + c] + cb * m[8 + c] + m[16 + c]) + light));
            }
            var res = BitmapSource.Create(w, h, 96 * K, 96 * K, PixelFormats.Bgr32, null, p, w * 4); res.Freeze(); return res;
        }
        sealed class Scene
        {
            readonly double _w, _h; BitmapSource _now;
            public Scene(double w, double h, double shift = 0) { _w = w = Math.Ceiling(w); _h = h = Math.Ceiling(h); _now = Bake(Background(w, h, shift), w, h); }
            void Over(Action<DrawingContext> draw) { var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); using (var d = v.RenderOpen()) { d.DrawImage(_now, new Rect(0, 0, _w, _h)); draw(d); } _now = Bake(v, _w, _h); }
            public Scene Raw(Action<DrawingContext> draw) { Over(draw); return this; }
            public Scene Put(Piece p, double x, double y, bool shadow = true, bool glass = true)
            {
                var at = new Rect(x, y, p.Glass.Width, p.Glass.Height); var shape = new RectangleGeometry(at, p.Radius, p.Radius);
                if (shadow) { var s = new DrawingVisual { Effect = new BlurEffect { Radius = 34, KernelType = KernelType.Gaussian } }; using (var d = s.RenderOpen()) d.DrawRoundedRectangle(Theme.B(Color.FromArgb(_dark ? (byte)120 : (byte)70, 0, 0, 0)), null, new Rect(at.X, at.Y + 12, at.Width, at.Height), p.Radius, p.Radius); var all = new ContainerVisual(); all.Children.Add(s); var pic = Bake(all, _w, _h); Over(d => d.DrawImage(pic, new Rect(0, 0, _w, _h))); }
                if (glass && Settings.Current.GlassLiquid) { var b = Clear(_now, at, p.Radius, p.Icons); Over(d => { d.PushClip(shape); d.DrawImage(b, new Rect(Math.Round(at.X * K) / K, Math.Round(at.Y * K) / K, b.PixelWidth / K, b.PixelHeight / K)); d.Pop(); }); }
                else if (glass) { var b = Behind(_now); Over(d => { d.PushClip(shape); d.DrawImage(b, new Rect(0, 0, _w, _h)); d.Pop(); }); }
                Over(d => d.DrawImage(p.Pic, new Rect(x - p.Glass.X, y - p.Glass.Y, p.Pic.PixelWidth / K, p.Pic.PixelHeight / K))); return this;
            }
            public void Save(string name) { var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(_now, PixelFormats.Bgr24, null, 0))); using (var s = File.Create(Path.Combine(_to, name + ".png"))) p.Save(s); Console.WriteLine("drawn " + name + " " + _w + "x" + _h); }
        }
        /// One or more pieces side by side.
        static void Show(string name, params Piece[] p) { const double m = 40; double w = m + p.Sum(x => x.Glass.Width + m), h = 2 * m + p.Max(x => x.Glass.Height), at = m; var s = new Scene(Math.Max(w, 460), h, name.Length * 137); at += (Math.Max(w, 460) - w) / 2; foreach (var x in p) { s.Put(x, at, m); at += x.Glass.Width + m; } s.Save(name); }

        // ---- made-up data
        const string Explorer = "Microsoft.Windows.Explorer", Calc = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", Photos = "Microsoft.Windows.Photos_8wekyb3d8bbwe!App", Sets = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel", Notepad = "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", Paint = "Microsoft.Paint_8wekyb3d8bbwe!App", Term = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", Clock = "Microsoft.WindowsAlarms_8wekyb3d8bbwe!App", Cam = "Microsoft.WindowsCamera_8wekyb3d8bbwe!App", Store = "Microsoft.WindowsStore_8wekyb3d8bbwe!App", Edge = "MSEdge", Snip = "Microsoft.ScreenSketch_8wekyb3d8bbwe!App", Music = "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", Sticky = "Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe!App", Rec = "Microsoft.WindowsSoundRecorder_8wekyb3d8bbwe!App", Weather = "Microsoft.BingWeather_8wekyb3d8bbwe!App";
        static readonly Dictionary<string, string> Names = new Dictionary<string, string> { { Explorer, "File Explorer" }, { Edge, "Microsoft Edge" }, { Photos, "Photos" }, { Music, "Media Player" }, { Notepad, "Notepad" }, { Paint, "Paint" }, { Term, "Terminal" }, { Calc, "Calculator" }, { Clock, "Clock" }, { Cam, "Camera" }, { Store, "Microsoft Store" }, { Snip, "Snipping Tool" }, { Sticky, "Sticky Notes" }, { Rec, "Sound Recorder" }, { Weather, "Weather" }, { Sets, "Settings" } };
        static List<AppEntry> Apps => Names.Select(n => new AppEntry { Id = n.Key, Name = n.Value }).ToList();
        static ImageSource Icon(string id, int px = 64) => AppCatalog.GetIcon(id, px);
        static readonly DateTime Day = new DateTime(2026, 5, 14, 17, 8, 0);
        static BitmapSource Photo(int w, int h, double shift, bool dark) { var was = _dark; _dark = dark; var v = Background(w, h, shift); _dark = was; var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b; }
        static string PhotoFile(string name, int w, int h, double shift, bool dark = false) { var f = Path.Combine(_dir, name); Directory.CreateDirectory(Path.GetDirectoryName(f)); var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(Photo(w, h, shift, dark))); using (var s = File.Create(f)) p.Save(s); return f; }
        static string Text(string name, string text = "") { var f = Path.Combine(_dir, name); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); return f; }

        class Songs : ISongService
        {
            public event Action Changed; public SongState S = new SongState { Active = true, Playing = true, CanPlayPause = true, CanNext = true, CanPrevious = true, CanSeek = true, Title = "Paper boats", Artist = "The Sample Band", Source = "Spotify.exe", Length = TimeSpan.FromSeconds(208), Cover = Photo(300, 300, 900, false) };
            public SongState Current => S; public void Start(bool t) => Changed?.Invoke(); public void Stop(bool t) { } public void PlayPause() { } public void Next() { } public void Previous() { } public void Seek(TimeSpan to) { }
            public Songs() { S.Clock = new SongClock().Report(TimeSpan.FromSeconds(62), DateTime.UtcNow, true, 1, DateTime.UtcNow); }
        }
        static readonly string[] Words = { "We folded up the morning", "and set it on the lake", "a little fleet of paper", "a little trail of wake", "You said the wind would keep them", "I said the wind won't mind", "they're halfway to the harbour", "with all of us behind", "So let the evening find us", "with ink still on our hands" };
        class Far : IRemoteService { public event Action<RemoteState> Changed; public void SetSpotify(int p) { } public void SetDiscordMuted(bool on) { } public void SetDiscordDeafened(bool on) { } public void Start() => Changed?.Invoke(new RemoteState { SpotifyRuns = true, SpotifyReady = true, SpotifyLevel = 55, DiscordRuns = true, DiscordReady = true }); public void Stop() { } public void Refresh() => Start(); public void Dispose() { } }
        class Vol : IVolumeService { public event Action<VolumeState> Changed; public void SetLevel(int p) { } public void SetMuted(bool m) { } public void Start() => Changed?.Invoke(new VolumeState { Available = true, Level = 42, Device = "Headphones", DeviceFull = "Headphones" }); public void Stop() { } public void Refresh() => Start(); }
        class Radios : IRadioService { public event Action<RadioId, RadioInfo> Changed; public void Set(RadioId i, bool on) { } public void Start() { Changed?.Invoke(RadioId.WiFi, new RadioInfo { Available = true, On = true, Detail = "Connected" }); Changed?.Invoke(RadioId.Bluetooth, new RadioInfo { Available = true, On = true }); } public void Stop() { } public void Refresh() => Start(); }
        class Media : IMediaService { public event Action<MediaInfo> Changed; public void PlayPause() { } public void Next() { } public void Previous() { } public void Start() => Changed?.Invoke(new MediaInfo { Active = true, Playing = true, CanPlayPause = true, CanNext = true, CanPrevious = true, Title = "Paper boats", Source = "The Sample Band", Cover = Photo(200, 200, 900, false) }); public void Stop() { } public void Refresh() => Start(); }
        class Mix : IMixService { public event Action<MixState> Changed; public void SetAppLevel(string k, int p) { } public void SetAppMuted(string k, bool m) { } public void SetMicMuted(bool m) { } public void SetDiscordMuted(bool m) { } public void SetOutput(string id) { } public void Start() => Changed?.Invoke(new MixState { MicAvailable = true, DiscordRuns = true, DiscordListens = true, Apps = new List<AppSound> { new AppSound { Key = "a", Name = "Media Player", Level = 70, Icon = Icon(Music) }, new AppSound { Key = "b", Name = "Microsoft Edge", Level = 35, Icon = Icon(Edge) } }, Outputs = new List<OutputDevice> { new OutputDevice { Id = "a", Name = "Headphones", Current = true } } }); public void Stop() { } public void Refresh() => Start(); }
        class StartData : StartHost
        {
            public override IReadOnlyList<AppEntry> Apps => Pictures.Apps; public override AppEntry Find(string id) => Pictures.Apps.FirstOrDefault(a => StartLists.Same(a.Id, id)); public override List<string> TaskbarPins() => Names.Keys.Take(12).ToList(); public override string UserName() => "Sam"; public override void Launch(string id) { } public override void Open(string t) { } public override void Power(PowerChoice w) { } public override void ApplySettings() { }
        }
        class DockData : DockHost
        {
            public override IReadOnlyList<WinInfo> Windows => new List<WinInfo> { W(Explorer, 1), W(Edge, 2), W(Music, 3) }; public override WinInfo Foreground => null; public override bool FullScreen => false; public override bool Covered => false; public override void SetZone(Native.RECT r) { } public override bool ReplacesTaskbar => true; public override void OpenStart(bool t) { }
            public override bool CatalogReady => true; public override AppEntry Find(string id) => Pictures.Apps.FirstOrDefault(a => a.Id == id); public override IReadOnlyList<string> LoadPins() => new[] { Explorer, Edge, Photos, Music, "group:work", Term, Calc, Sets }; public override IReadOnlyList<string> TaskbarPins() => LoadPins(); public override void SavePins(List<string> ids) { } public override void SaveGroups(List<DockGroup> g) { }
            public override void Activate(IntPtr h) { } public override void Minimize(IntPtr h) { } public override void Close(IntPtr h) { } public override void Launch(string id) { } public override void OpenBin() { } public override void Open(string p) { } public override void Listen(Action c) { } public override void Unlisten(Action c) { } public override List<string> Folders() => new List<string>(); public override void SaveFolders(List<string> f) { } public override bool ShowsBadges => false;
            static WinInfo W(string app, int h) => new WinInfo { AppId = app, Handle = new IntPtr(h), Title = Names[app], AppName = Names[app] };
        }
        sealed class NoClipboard : IClipboard { public event Action Updated { add { } remove { } } public bool Ours => false; public void Listen(bool on) { } public bool Open() => true; public void Close() { } public uint Format(string n) => 0xC001; public bool Has(uint f) => false; public byte[] Get(uint f, long max) => null; public bool Put(IList<KeyValuePair<uint, byte[]>> d) => true; }
        sealed class Shots : IShotSource { public List<ShotScreen> Grab() => new List<ShotScreen>(); public List<Int32Rect> Windows() => new List<Int32Rect>(); public Native.POINT Pointer() => new Native.POINT(); }

        static WeatherService Forecast()
        {
            var d = new WeatherData { At = DateTime.UtcNow, Offset = TimeSpan.FromHours(1), Temp = 18, Feels = 17, Wind = 14, WindFrom = 225, Code = 2, Day = true }; var h = DateTime.UtcNow + d.Offset; h = h.Date.AddHours(h.Hour); var codes = new[] { 2, 2, 1, 0, 0, 3, 61, 61 }; for (var i = 0; i < 24; i++) d.Hours.Add(new HourCast { Time = h.AddHours(i), Temp = 18 + 3 * Math.Sin(i / 4.0), Code = codes[i % 8], Day = true });
            var days = new[] { 2, 0, 1, 61, 63, 3, 0 }; for (var i = 0; i < 7; i++) d.Days.Add(new DayCast { Date = h.Date.AddDays(i), Low = 8 + i % 3, High = 19 + i % 4, Code = days[i] }); Settings.Current.WeatherPlace = "Lakeside";
            var w = new WeatherService((a, b) => Task.FromResult(d), () => DateTime.UtcNow); typeof(WeatherService).GetProperty("Current", All).SetValue(w, d); return w;
        }
        static readonly Coin Btc = new Coin { Id = "bitcoin", Symbol = "BTC", Name = "Bitcoin" }, Sol = new Coin { Id = "solana", Symbol = "SOL", Name = "Solana" }, Own = new Coin { Id = "SampLeCoin1111111111111111111111111111111111", Chain = "solana", Symbol = "SAMPLE", Name = "Sample coin" };
        static void Prices() { Settings.Current.Coins = new List<Coin> { Btc, Sol, Own }; var now = (Dictionary<string, CoinPrice>)Get(CoinService.Shared, "_now"); now[Btc.Key] = new CoinPrice { Usd = 98240, Change = 1.8, At = DateTime.UtcNow }; now[Sol.Key] = new CoinPrice { Usd = 187.4, Change = -.9, At = DateTime.UtcNow }; now[Own.Key] = new CoinPrice { Usd = .0042, Change = 12.6, Cap = 4200000, At = DateTime.UtcNow }; Set(CoinService.Shared, "_last", DateTime.UtcNow.AddYears(1)); }
        static List<Candle> Candles(double from, int n = 60) { var r = new Random(7); var l = new List<Candle>(); var p = from; for (var i = 0; i < n; i++) { double o = p, c = o * (1 + (r.NextDouble() - .46) * .03); l.Add(new Candle { T = 1767222000 + i * 5, O = o, C = c, H = Math.Max(o, c) * (1 + r.NextDouble() * .008), L = Math.Min(o, c) * (1 - r.NextDouble() * .008) }); p = c; } return l; }
        static readonly StatsSample Load = new StatsSample { Cpu = 12, Memory = 41, Gpu = 8, Heat = 46, Down = 2400000, Up = 180000 };

        // ---- parts used in several pictures
        static Piece Bar(double width, string app = "Photos", string title = "Lakeside, May", bool extras = true)
        {
            Prices(); var s = Settings.Current; s.TopBarReservesSpace = false; var w = new TopBarWindow { ForegroundSource = () => new WinInfo { AppId = Photos, AppName = app, Title = title }, FullScreenSource = () => false, MenuActivates = false };
            if (Settings.Current.Coins?.Count > 2) Settings.Current.Coins.RemoveAt(2); var stats = new StatsItem(new StatsSampler()) { Tag = "stats" }; Set(stats, "_last", Load); Call(stats, "Build"); Call(stats, "Update"); var song = new SongItem(new Songs()) { Tag = "song" }; var coins = new CoinItem { Tag = "coins" }; var weather = new WeatherItem(Forecast()) { Tag = "weather" }; s.BarLyrics = false;
            if (extras) w.SetExtras(new List<FrameworkElement> { song, stats, coins, weather }); w.SetTray(true, false); w.Refresh(); Set(stats, "_last", Load); Call(stats, "Update"); Call(coins, "Update"); Call(w, "ShowTime", Day); return Lift((FrameworkElement)w.Content, width, 28, 0);
        }
        static Piece Dock() { Settings.Current.DockGroups = new List<DockGroup> { new DockGroup { Id = "work", Name = "Work", Apps = new List<string> { Notepad, Paint, Snip, Sticky } } }; var w = Hide(new DockWindow(new DockData())); w.Show(); Wait(1500); return Grab(w); }
        static Piece Panel(BarPanel p, int wait = 700) { double s; var m = Native.PrimaryMonitor(out s); Hide(p); p.Toggle(m.Right, m.Top + 40); Wait(wait); return Grab(p); }
        static Piece Tool(ToolWindow w, int wait = 400) { Hide(w); if (!w.IsOpen) { w.LayForTest(); w.Show(); w.LayForTest(); } ((Border)typeof(ToolWindow).GetProperty("Surface", All).GetValue(w)).Opacity = 1; Set(w, "_fade", Get(w, "_fade")); Wait(wait); return Grab(w); }
        static Piece QuickPanel()
        {
            Set(typeof(PhoneAudio), "_busy", true); Set(typeof(PhoneAudio), "_all", new List<Phone> { new Phone { Id = "x", Name = "Phone", State = PhoneState.On } }); double s; var m = Native.PrimaryMonitor(out s);
            Set(typeof(Batteries), "All", new List<Battery> { new Battery { Id = "1", Name = "Headphones", Level = 80 }, new Battery { Id = "2", Name = "Phone", Level = 14 } }); var w = Hide(new QuickPanelWindow(new Vol(), new Radios(), new Media(), new Mix(), new Far(), u => { })); w.Toggle(m.Right, m.Top + 40); Wait(700); return Grab(w);
        }
        static Piece Page(string page, double h = 676, Action<SettingsWindow> then = null) { var w = Hide(new SettingsWindow()); w.Open(); w.GoTo(page); Wait(500); then?.Invoke(w); Wait(200); return Grab(w); }

        // ---- the pictures
        static void T_hero() { foreach (var dark in new[] { true, false }) { _dark = dark; Theme.SetMode(dark ? "dark" : "light"); var s = new Scene(1440, 860, 300); s.Put(Bar(1440), 0, 0, false); s.Put(NotesPiece(), 150, 190); var q = QuickPanel(); s.Put(q, 1440 - 12 - q.Glass.Width, 36); var d = Dock(); s.Put(d, (1440 - d.Glass.Width) / 2, 860 - 12 - d.Glass.Height); s.Save(dark ? "desktop-dark" : "desktop-light"); } _dark = true; Theme.SetMode("dark"); }
        static void T_topbar() { new Scene(1440, 108, 500).Put(Bar(1440), 0, 0, false).Save("top-bar"); }
        static void T_dock() { var d = Dock(); new Scene(d.Glass.Width + 160, d.Glass.Height + 60, 500).Put(d, 80, 30).Save("dock"); }
        /// Glass over something busy: a page of text and a photo.
        static void T_liquid()
        {
            var q = QuickPanel(); var d = Dock(); double h = q.Glass.Height + 170, w = Math.Max(d.Glass.Width + 260, 1100); var photo = Photo(900, 420, 900, false);
            new Scene(w, h, 300).Raw(c =>
            {
                c.DrawRoundedRectangle(Theme.B(Color.FromRgb(250, 251, 251)), null, new Rect(60, 70, w - 260, h - 110), 12, 12); c.DrawImage(photo, new Rect(90, 100, w - 320, 300));
                for (var y = 430; y < h - 60; y += 22) { var t = new FormattedText("The first one is a short walk from the station. Go early: by ten the boats are out and the shore on the north side is taken.", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 15, Theme.B(Color.FromRgb(27, 34, 38)), 2); c.DrawText(t, new Point(90, y)); }
            }).Put(Bar(w), 0, 0, false).Put(q, w - q.Glass.Width - 60, 50).Put(d, (w - d.Glass.Width) / 2, h - d.Glass.Height - 16).Save("liquid-glass");
        }
        static void T_quick() { Show("quick-panel", QuickPanel()); }
        static Piece NotesPiece() { var f = Path.Combine(_dir, "n" + Guid.NewGuid().ToString("N") + ".json"); var w = new NotesWindow(new NotesStore(f)); w.New(); w.Box.Text = "Shopping\nMilk, bread, coffee"; w.New(); w.Box.Text = "Books to read\nThe one about lighthouses"; w.New(); w.Box.Text = "Trip to the lake\n\nTrain at 9:40, platform 3\nBring the tent and the small stove\nAsk Mia about the boat"; w.Flush(); return Tool(w); }
        static void T_notes() { Show("quick-notes", NotesPiece()); }
        static void T_start() { var w = Hide(new StartWindow(new StartData())); Hide(w); w.Open(false); Wait(1500); Show("start-menu", Grab(w)); }
        static FileHit F(string n, string where, string q) { var t = new MatchText(n); return new FileHit { Name = n, Path = @"C:\sample\" + n, Where = where, Text = t, Score = Matcher.Score(new MatchText(q), t), Modified = Day }; }
        static Piece Search(string query)
        {
            var w = Hide(new SearchWindow(Path.Combine(_dir, "u.json")) { SampleApps = Apps, SampleIcon = (h, px) => h.Kind == HitKind.Emoji ? Emoji.Picture(h.Target, Colors.White) : h.Kind == HitKind.App ? Icon(h.Target, px) : h.Kind == HitKind.Setting ? Icon(Sets, px) : h.Kind == HitKind.File && h.Name.EndsWith(".png") ? Icon(Photos, px) : Icon(Notepad, px) });
            w.SampleFiles = q => FileIndex.Order(new[] { F("lake house plan.txt", "Documents, House", q), F("lake at dawn.png", "Pictures, May", q), F("lake trip costs.txt", "Documents", q) }.Where(f => f.Score >= 400)); w.IndexApps(); Wait(300); w.Open(false); w.Query = query; Wait(900); return Grab(w);
        }
        static void T_search() { Show("search", Search("lake")); }
        static void T_search2() { Show("search-converter", Search("5 km in miles")); }
        static void T_search3() { Show("search-emoji", Search(":heart")); }
        static void T_song() { var l = new Lyrics { Timed = true, Lines = Words.Select((x, i) => new LyricLine { At = 44 + 5 * i, Text = x }).ToList() }; SongPanel.FindWords = (t, a, d) => Task.FromResult(l); Show("song-and-lyrics", Panel(new SongPanel(new Songs(), new Far()), 1200)); }
        static void T_floating() { Prop(LineNow.Shared, "Text", "they're halfway to the harbour"); var w = new FloatingLyrics(); Show("floating-lyrics", Tool(w)); }
        static void T_calendar()
        {
            NoticeService.Read = () => Task.FromResult(new List<Notice> { new Notice { Id = 1, App = "Clock", AppId = Clock, Title = "Tea is ready", Body = "Timer finished", When = DateTimeOffset.Now.AddMinutes(-4) }, new Notice { Id = 2, App = "Microsoft Store", AppId = Store, Title = "Updates installed", Body = "Three apps were updated", When = DateTimeOffset.Now.AddHours(-2) } }); NoticeService.GetQuiet = () => false; NoticeService.SetQuiet = v => true;
            Show("calendar-and-notifications", Panel(new CalendarPanel { Now = () => Day }, 1200));
        }
        static void T_weather() { Show("weather", Panel(new WeatherPanel(Forecast(), u => { }))); }
        static void T_tray() { var icons = new[] { Music, Snip, Weather, Store, Clock, Cam, Rec, Sticky }.Select((id, i) => { var t = new TrayIcon { Image = Icon(id, 32) }; Prop(t, "Tip", Names[id]); t.Id = (uint)i; return t; }).ToList(); double s; var m = Native.PrimaryMonitor(out s); var w = Hide(new TrayPanel(() => icons, (x, c) => { })); w.Toggle(m.Right, m.Top + 40); Wait(500); Show("background-apps", Grab(w)); }
        static Piece Cap(BitmapSource b, double w, double h) => new Piece { Pic = b, Glass = new Rect(0, 0, w, h), Radius = 8 };
        /// Windows of our own with something in them, for Alt+Tab, previews and the overview.
        static List<KeyValuePair<WinInfo, BitmapSource>> Sample()
        {
            var l = new List<KeyValuePair<WinInfo, BitmapSource>>(); void Add(string app, string title, int w, int h, FrameworkElement body)
            {
                var t = Theme.Current; var head = new DockPanel { Height = 40, Background = Theme.B(t.Solid), Children = { new Image { Source = Icon(app), Width = 18, Height = 18, Margin = new Thickness(14, 0, 10, 0) }, Ui.Text(title, t.InkB, 13) } }; DockPanel.SetDock(head, System.Windows.Controls.Dock.Top); var all = new DockPanel { Width = w, Height = h, Children = { head, body } }; var pic = Lift(all, w, h, 0).Pic;
                var win = new Window { Title = title, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = 100, Top = 100, Width = w, Height = h }; Hide(win); win.Show(); l.Add(new KeyValuePair<WinInfo, BitmapSource>(new WinInfo { Handle = new WindowInteropHelper(win).Handle, AppId = app, AppName = Names[app], Title = title }, pic));
            }
            FrameworkElement Page_(string s) => new Border { Background = Theme.B(Color.FromRgb(246, 246, 244)), Padding = new Thickness(40, 30, 40, 0), Child = new TextBlock { Text = s, FontSize = 19, LineHeight = 32, TextWrapping = TextWrapping.Wrap, Foreground = Theme.B(Color.FromRgb(40, 44, 48)) } };
            Add(Photos, "Lakeside, May", 960, 600, new Image { Source = Photo(960, 560, 300, false), Stretch = Stretch.UniformToFill }); Add(Notepad, "Trip to the lake", 620, 600, Page_("Trip to the lake\n\nTrain at 9:40, platform 3\nBring the tent and the small stove\nAsk Mia about the boat\n\nBack on Sunday evening"));
            Add(Term, "Terminal", 860, 520, new Border { Background = Theme.B(Color.FromRgb(16, 18, 20)), Padding = new Thickness(24), Child = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 18, LineHeight = 28, Foreground = Theme.B(Color.FromRgb(200, 206, 210)), Text = "PS C:\\projects> .\\build.ps1 -Out GlassDesktop\nbuilt bin\\GlassDesktop.exe\nPS C:\\projects> _" } }); Add(Paint, "Night over the hills", 760, 560, new Image { Source = Photo(760, 520, 1300, true), Stretch = Stretch.UniformToFill }); return l;
        }
        static void T_switcher()
        {
            var l = Sample(); var w = Hide(new AppSwitcher { Source = () => l.Select(x => x.Key) }); w.Step(1); Wait(300); w.Move_(0, 0); Wait(500); var p = Grab(w); var k = (double)Get(w, "_s"); var s = new Scene(p.Glass.Width + 80, p.Glass.Height + 80, 40); s.Put(p, 40, 40); var cards = ((System.Collections.IEnumerable)Get(w, "_list")).Cast<object>().ToList();
            s.Raw(d => { for (var i = 0; i < cards.Count; i++) { var r = (Native.RECT)Get(cards[i], "Thumb"); var at = new Rect(40 + r.Left / k, 40 + r.Top / k, r.Width / k, r.Height / k); d.PushClip(new RectangleGeometry(at, 6, 6)); d.DrawImage(l[i].Value, at); d.Pop(); } }); s.Save("alt-tab"); w.End(false);
        }
        static void T_previews()
        {
            var l = Sample().Take(2).ToList(); foreach (var x in l) x.Key.AppId = Photos; l[1].Key.Title = "Harbour, June"; var pics = new[] { l[0].Value, Lift(new Image { Source = Photo(620, 600, 2100, false), Width = 620, Height = 600 }, 620, 600, 0).Pic }; double z; var m = Native.PrimaryMonitor(out z); var w = Hide(new WindowPreviews()); w.ShowFor(l.Select(x => x.Key).ToList(), m.Left + m.Width / 2, m.Bottom - 200); Wait(700); var p = Grab(w); var g = w.GlassNow;
            var s = new Scene(Math.Max(520, p.Glass.Width + 80), p.Glass.Height + 80, 700); double x0 = (Math.Max(520, p.Glass.Width + 80) - p.Glass.Width) / 2; s.Put(p, x0, 40); s.Raw(d => { for (var i = 0; i < 2; i++) { var r = w.Thumbs[i]; var at = new Rect(x0 + (r.Left - g.Left) / z, 40 + (r.Top - g.Top) / z, r.Width / z, r.Height / z); d.PushClip(new RectangleGeometry(at, 6, 6)); d.DrawImage(pics[i], at); d.Pop(); } }); s.Save("window-previews");
        }
        static void T_overview()
        {
            // The overview draws on the whole screen, so here its own arrangement and look are drawn into a smaller one.
            var l = Sample(); const double W = 1200, H = 720; var rects = new[] { new Native.RECT { Left = 40, Top = 60, Right = 1000, Bottom = 660 }, new Native.RECT { Left = 500, Top = 80, Right = 1120, Bottom = 680 }, new Native.RECT { Left = 100, Top = 200, Right = 960, Bottom = 720 }, new Native.RECT { Left = 300, Top = 100, Right = 1060, Bottom = 660 } };
            var cells = Layouts.Spread(rects.ToList(), new Native.RECT { Left = 0, Top = 24, Right = (int)W, Bottom = (int)H - 12 }, 24, 36, 130); var s = new Scene(W, H, 300); var t = Theme.Current;
            s.Raw(d => { var c = t.Solid; c.A = 120; d.DrawRectangle(Theme.B(c), null, new Rect(0, 0, W, H)); for (var i = 0; i < 4; i++) { var r = cells[i].Thumb; var at = new Rect(r.Left, r.Top, r.Width, r.Height); d.PushClip(new RectangleGeometry(at, 8, 8)); d.DrawImage(l[i].Value, at); d.Pop(); if (i == 1) d.DrawRoundedRectangle(null, new Pen(t.AccentB, 3), new Rect(at.X - 4, at.Y - 4, at.Width + 8, at.Height + 8), 11, 11); var x = new FormattedText(l[i].Key.Title, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Text"), 13, t.InkB, 2); var b = cells[i].Box; var left = at.X + (at.Width - x.Width - 27) / 2; d.DrawImage(Icon(l[i].Key.AppId), new Rect(left, b.Bottom - 22, 20, 20)); d.DrawText(x, new Point(left + 27, b.Bottom - 21)); } }); s.Save("window-overview");
        }
        static void T_zones()
        {
            const double W = 1200, H = 700; var s = new Scene(W, H, 300); s.Put(Bar(W, "Notepad", "Trip to the lake", false), 0, 0, false); var z = Activator.CreateInstance(typeof(ZoneOverlay).GetNestedType("Sheet", All), true); int[] x = { 0, 400, 800, 1200 }; Set(z, "Zones", Enumerable.Range(0, 3).Select(i => new Native.RECT { Left = x[i], Top = 28, Right = x[i + 1], Bottom = 700 }).ToArray()); Set(z, "Area", new Native.RECT { Left = 0, Top = 28, Right = 1200, Bottom = 700 }); Set(z, "First", 1); Set(z, "Last", 1);
            var sheet = (FrameworkElement)z; sheet.Width = W; sheet.Height = H - 28; var p = Lift(sheet, W, H - 28, 0); s.Put(p, 0, 28, false, false); var win = Sample()[1].Value; s.Raw(d => { d.PushOpacity(.94); d.PushClip(new RectangleGeometry(new Rect(450, 150, 380, 368), 8, 8)); d.DrawImage(win, new Rect(450, 150, 380, 368)); d.Pop(); d.Pop(); }); s.Save("zones");
        }
        static void T_stack()
        {
            var l = Sample().Take(3).ToList(); typeof(WindowTracker).GetProperty("Windows", All).SetValue(null, l.Select(x => x.Key).ToList()); var st = new WindowStacks.Stack { Of = l.Select(x => new KeyValuePair<IntPtr, uint>(x.Key.Handle, 0)).ToList(), Front = l[0].Key.Handle }; var bar = Lift((FrameworkElement)Call(new StackBar(st), "Build"), 760, 34, 0); Wait(400);
            var s = new Scene(840, 480, 900); s.Put(bar, 40, 30); s.Raw(d => d.DrawImage(l[0].Value, new Rect(40, 64, 760, 475))); s.Save("window-stack");
        }
        static void T_arrange() { var l = Sample(); double s; var m = Native.PrimaryMonitor(out s); var w = Hide(new ArrangeMenu()); w.ShowFor(l[0].Key.Handle, m.Left + 900, m.Top + 200); Wait(500); w.Opacity = 1; Show("arrange-window", Grab(w)); }
        static void T_links() { var l = Sample().Take(3).Select(x => x.Key).ToList(); var q = Hide(new LinkMenu { Source = () => l }); q.Open(l[0].Handle); Wait(500); Show("link-windows", Tool(q)); }
        static void T_widgets()
        {
            Prices(); var all = new DesktopWidget[] { new ClockWidget { Now = () => Day }, new WeatherWidget(Forecast()), new SongWidget(new Songs()), new StatsWidget(new StatsSampler()) { Last = Load }, new CalendarWidget { Now = () => Day }, new CoinsWidget(), new NoteWidget(new List<QuickNote> { new QuickNote { Text = "Trip to the lake\nTrain at 9:40, platform 3", When = Day } }) }; double[] y = { 32, 32, 32, 32 }; var s = new Scene(4 * 260 + 52, 470, 200); var col = new[] { 0, 0, 1, 1, 2, 3, 3 };
            for (var i = 0; i < all.Length; i++) { var w = all[i]; Call(w, "Rebuild"); var c = (FrameworkElement)w.Content; w.Content = null; if (w is StatsWidget st) st.Last = Load; var p = Lift(c, double.NaN, double.NaN, DesktopWidget.Radius); s.Put(p, 32 + col[i] * 260, y[col[i]]); y[col[i]] += p.Glass.Height + 12; } s.Save("desktop-widgets");
        }
        static void T_group() { Dock(); var w = Hide(new GroupPopup()); Set(w, "_pin", "group:work"); Call(w, "Rebuild"); Show("dock-group", Tool(w, 900)); }
        static void T_folder() { var d = Path.Combine(_dir, "Lake trip"); Directory.CreateDirectory(d + "\\Tickets"); for (var i = 0; i < 5; i++) PhotoFile("Lake trip\\Photo " + (i + 1) + ".png", 320, 240, i * 730, i == 3); Text("Lake trip\\Packing list.txt", "x"); Text("Lake trip\\Route.txt", "x"); double s; var m = Native.PrimaryMonitor(out s); var w = Hide(new FolderPopup()); w.ShowFor(d, m.Left + m.Width / 2, m.Bottom - 200); Wait(2200); Show("dock-folder", Grab(w)); }
        static void T_look() { var q = Hide(new QuickLook()); q.Look(PhotoFile("Lake at dawn.png", 1500, 940, 300)); Wait(1200); Show("quick-look", Tool(q)); }
        static void T_clipboard()
        {
            var c = new ClipboardWorker(() => new NoClipboard()); var h = new ClipboardHistory(c, 100L << 20); Wait(300); Settings.Current.ClipboardHistory = true; var pic = File.ReadAllBytes(PhotoFile("c.png", 480, 300, 300)); h.Add(ClipData.OfFiles(new[] { @"X:\Route.pdf", @"X:\Tickets.pdf" })); h.Add(ClipData.OfText("https://example.com/boats/rent-for-a-day")); h.Add(ClipData.OfPng(pic)); h.Add(ClipData.OfText("Train at 9:40, platform 3")); h.Pin(h.Entries[2], true); var w = Hide(new ClipboardWindow(h)); w.Toggle(); w.Step(1); Wait(600); Show("clipboard-history", Grab(w));
        }
        static void T_shots() { var c = new ClipboardWorker(() => new NoClipboard()); var tool = new ScreenshotTool(new Shots(), c); var rec = new RecordTool(); var menu = Tool(new ScreenshotMenu(tool, rec)); var card = Hide(new ShotCard(tool)); card.Show(Photo(1280, 800, 300, false), Path.Combine(_dir, "x.png"), true); Wait(600); var pill = Tool(new RecordPill(rec)); Show("screenshot-and-recording", menu, Grab(card), pill); }
        static void T_volume() { Settings.Current.OwnVolumePopup = true; var v = Hide(new VolumePopup()); v.Show(62, false); Wait(500); Show("volume", Grab(v)); }
        static void T_island()
        {
            var s = new Scene(900, 200, 500); s.Put(Bar(900, extras: false), 0, 0, false); Island.MonitorForTest = 0; Settings.Current.Island = true; var i = Hide(new Island()); i.Tell(Island.Cover(Photo(200, 200, 900, false)), "Paper boats", "The Sample Band", null, 60000); Wait(1600); var g = Grab(i); s.Put(g, (900 - g.Glass.Width) / 2, TopBarWindow.BarHeight + 8).Save("messages-in-the-bar");
        }
        static void T_shelf() { Shelf.Files.AddRange(new[] { PhotoFile("Harbour.png", 320, 240, 100), Text("Route.txt", "x"), Text("Packing list.txt", "x") }); Show("shelf", Tool(new ShelfWindow(), 900)); }
        static Piece Chart() { var c = Candles(4200000); var w = new CoinChart(); Set(w, "_coin", Own); Prop(w, "IsOpen", true); Call(w, "Steps"); Call(w, "Live", c); var s = (Border)typeof(ToolWindow).GetProperty("Surface", All).GetValue(w); s.Opacity = 1; ((TextBlock)Get(w, "_name")).Text = Own.Name; ((TextBlock)Get(w, "_span")).Text = ChartStep.Words(5); s.Width = s.Height = double.NaN; s.HorizontalAlignment = HorizontalAlignment.Stretch; s.VerticalAlignment = VerticalAlignment.Stretch; w.Content = null; return Lift(s, 324, 182, 14); }
        static Piece Card() { var w = new CoinCard(); Set(w, "_t", new TokenInfo { Coin = Own, Usd = .0042, Change = 12.6, Cap = 4200000, Liquidity = 380000, Volume = 910000, Holders = 5210, Top = 14, Made = 0, Known = true, Born = DateTime.UtcNow.AddDays(-40), Page = "https://example.com" }); Call(w, "Rebuild"); ((CandleView)Get(w, "_candles")).Show(Candles(4200000)); var s = (Border)typeof(ToolWindow).GetProperty("Surface", All).GetValue(w); s.Opacity = 1; s.Width = s.Height = double.NaN; s.HorizontalAlignment = HorizontalAlignment.Stretch; s.VerticalAlignment = VerticalAlignment.Stretch; w.Content = null; return Lift(s, 340, 340, 14); }
        static void T_coins() { Prices(); Show("coin-chart-and-card", Chart(), Card()); }
        static void T_recent()
        {
            Prices(); CoinHistory.File_ = Path.Combine(_dir, "coins-sample.json"); var l = new[] { "Sample coin", "Paper boat", "Lighthouse", "Small stove" }.Select((n, i) => new Coin { Id = "SampLeCoin" + i + "111111111111111111111111111111111", Chain = "solana", Symbol = n.Split(' ')[0].ToUpper(), Name = n }).ToList(); CoinHistory.Clear(); for (var i = 3; i >= 0; i--) { CoinHistory.Note(new TokenInfo { Coin = l[i], Cap = 100000 * (i + 1) }); CoinHistory.All[0].At = DateTime.UtcNow.AddMinutes(-12 * i * i - 3); }
            var w = new RecentCoins(); double[] now = { 420000, 180000, 1260000, 390000 }; Set(w, "_now", l.Select((c, i) => new { c, i }).ToDictionary(x => x.c.Key, x => now[x.i])); Set(w, "_busy", true); Call(w, "Rebuild"); var s = (Border)typeof(ToolWindow).GetProperty("Surface", All).GetValue(w); s.Opacity = 1; s.Width = s.Height = double.NaN; s.HorizontalAlignment = HorizontalAlignment.Stretch; s.VerticalAlignment = VerticalAlignment.Stretch; w.Content = null; Show("recent-coins", Lift(s, 420, 300, 14)); CoinHistory.Clear();
        }
        static void T_wallet()
        {
            const string a = "So11111111111111111111111111111111111111112", b = "11111111111111111111111111111111"; Settings.Current.Wallets = new List<WalletSpot> { new WalletSpot { Name = "Main", Address = a }, new WalletSpot { Name = "Savings", Address = b } }; Wallet.Sols = new Dictionary<string, double> { { a, 12.4 }, { b, 80 } }; Wallet.Usd = 187.4; Wallet.At = DateTime.UtcNow;
            var p = new WalletPanel(); var held = (Dictionary<string, List<Holding>>)Get(p, "_held"); held[a] = new List<Holding> { new Holding { Mint = "x", Symbol = "SAMPLE", Name = "Sample coin", Amount = 125000, Usd = 525 }, new Holding { Mint = "y", Symbol = "BOAT", Name = "Paper boat", Amount = 9000, Usd = 61 } }; held[b] = new List<Holding>(); var body = (FrameworkElement)Call(p, "Build", Theme.Current); Show("wallets", Lift(Ui.Surface(14, body), 336, double.NaN, 14)); Settings.Current.Wallets = null;
        }
        static Border Bare(ToolWindow w) { var s = (Border)typeof(ToolWindow).GetProperty("Surface", All).GetValue(w); s.Opacity = 1; s.Width = s.Height = double.NaN; s.HorizontalAlignment = HorizontalAlignment.Stretch; s.VerticalAlignment = VerticalAlignment.Stretch; w.Content = null; return s; }
        static void Remindings() { Reminders.File_ = Path.Combine(_dir, "reminders-sample.json"); var n = DateTime.Now; foreach (var r in new[] { Tuple.Create("Call the dentist", n.AddMinutes(25)), Tuple.Create("Water the plants", n.Date.AddDays(1).AddHours(18)) }) if (Reminders.All.Count < 2) Reminders.Add(new Reminder { Text = r.Item1, Due = r.Item2.ToUniversalTime() }); }
        static void T_today()
        {
            Prices(); Remindings(); Settings.Current.QuickNotes = false; var w = new TodayWindow(); Call(w, "Rebuild"); Show("today", Lift(Bare(w), 380, double.NaN, 16)); Settings.Current.QuickNotes = true;
        }
        static void T_alarm()
        {
            var one = Activator.CreateInstance(typeof(Alarm).GetNestedType("One", All)); Set(one, "Icon", Alarm.Bell); Set(one, "Head", "Pizza"); Set(one, "Sub", "18:12"); Set(one, "Buttons", new[] { new AlarmButton("Done", null), new AlarmButton("In 10 min", null) }); var w = (Alarm)Activator.CreateInstance(typeof(Alarm), true); Set(w, "_one", one); Call(w, "Rebuild"); Show("reminder", Lift(Bare(w), 380, double.NaN, 16));
        }
        static void T_alert()
        {
            var c = new Coin { Id = "SampLeCoin1111111111111111111111111111111111", Chain = "solana", Symbol = "SAMPLE", Name = "Sample coin" }; Settings.Current.CoinAlerts = new List<CoinAlert> { new CoinAlert { Coin = c, Above = true, At = 5e6 } }; var w = new AlertWindow(); Set(w, "_coin", c); Set(w, "_now", (double?)3.4e6); Call(w, "Rebuild"); ((TextBox)Get(w, "_box")).Text = "2.5M"; Show("coin-alert", Lift(Bare(w), 340, double.NaN, 14)); Settings.Current.CoinAlerts = null;
        }
        static void T_time()
        {
            Settings.Current.ScreenTime = true; ScreenTime.File_ = Path.Combine(_dir, "time-sample.json"); var n = DateTime.Now.Date; double[] day = { 5.2, 3.1, 6.4, 2.2, 4.8, 7.1, 3.9 }; for (var i = 0; i < 7; i++) ScreenTime.Days[n.AddDays(-i).ToString("yyyy-MM-dd")] = new Dictionary<string, double> { { Music + "\n" + Names[Music], day[i] * 1500 }, { Store + "\n" + Names[Store], day[i] * 1100 }, { Clock + "\n" + Names[Clock], day[i] * 600 }, { Snip + "\n" + Names[Snip], day[i] * 400 } };
            var w = new ScreenTimeWindow(); w.ShowWeek(true); Show("screen-time", Lift(Bare(w), 380, 470, 14));
        }
        static void T_iphone()
        {
            Settings.Current.PhoneLink = true; PhoneServer.Sample = new List<string> { "192.168.1.5" }; PhoneKey.File_ = Path.Combine(_dir, "sample.key"); Set(typeof(PhoneLink), "_server", new PhoneServer(new byte[32], _dir, 0, true)); Set(typeof(PhoneLink), "_key", new byte[32]); var w = new PhoneWindow(); Call(w, "Rebuild"); Show("iphone-pairing", Lift(Bare(w), 360, double.NaN, 16));
            Settings.Current.PhoneName = "iPhone"; PhoneLink.SeenAt = DateTime.UtcNow; var f = PhotoFile("Lake at dawn.png", 300, 200, 300); PhoneLink.SendFiles(new[] { f }); w = new PhoneWindow(); Call(w, "Rebuild"); Show("iphone", Lift(Bare(w), 360, double.NaN, 16)); ((IDisposable)Get(typeof(PhoneLink), "_server")).Dispose(); Set(typeof(PhoneLink), "_server", null); Settings.Current.PhoneName = ""; Settings.Current.PhoneLink = false;
        }
        static void T_codes() { var w = new CodesWindow(); Call(w, "Rebuild"); Show("login-codes", Lift(Bare(w), 400, double.NaN, 16)); }
        static void T_appmenu()
        {
            var l = new List<MenuEntry> { new MenuEntry { Text = "Open" }, new MenuEntry { Text = "Start with Windows", Ticked = true }, new MenuEntry { Text = "Check for updates", Off = true }, new MenuEntry { Text = "Language", Sub = true }, new MenuEntry(), new MenuEntry { Text = "Quit" } }; var m = Hide(new DockMenu(l, 600, 600, false)); m.Show(); Wait(400); Show("app-menu", Grab(m));
        }
        static void T_keys() { Show("shortcuts", Tool(new KeySheet())); }
        static void T_settings()
        {
            Prices(); Settings.Current.Widgets = new List<WidgetSpot> { new WidgetSpot { Kind = "clock" }, new WidgetSpot { Kind = "weather" } }; Settings.Current.Workspaces = new List<Workspace> { new Workspace { Name = "Writing", Windows = { new WorkspaceWindow { App = Notepad, Name = "Notepad" }, new WorkspaceWindow { App = Edge, Name = "Microsoft Edge" } } }, new Workspace { Name = "Photos", Windows = { new WorkspaceWindow { App = Photos, Name = "Photos" } } } }; Settings.Current.WeatherPlace = "Lakeside"; Settings.Current.AnimationSpeed = "normal"; Settings.Current.ZonesOn = true;
            var w = Hide(new SettingsWindow()); w.Open(); Wait(300); foreach (var i in w.NavForTest.Items.Cast<ListBoxItem>().Select(System.Windows.Automation.AutomationProperties.GetName).ToList()) { w.GoTo(i); Wait(450); Show("settings-" + i.ToLower().Replace(" and ", "-").Replace(' ', '-'), Grab(w)); }
            w.GoTo("Overview"); w.SeekForTest.Text = "lyrics"; Wait(400); Show("settings-search", Grab(w));
        }

        [STAThread] static int Main(string[] a)
        {
            if (File.Exists(Path.Combine(_dir, "settings.json"))) { Console.WriteLine("refused: run a copy in an empty folder"); return 2; }
            _to = a[0]; Directory.CreateDirectory(_to); var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher)); new System.Threading.Thread(() => { System.Threading.Thread.Sleep(80000); Console.WriteLine("timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
            System.Threading.Thread.CurrentThread.CurrentCulture = System.Threading.Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo("en-GB"); System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Threading.Thread.CurrentThread.CurrentCulture; GroupPopup.NameOf = id => Names.ContainsKey(id) ? Names[id] : id; NoticeService.Read = () => Task.FromResult(new List<Notice>()); ClickAway.DeafForTest = true; ToolWindow.Quiet = true; Settings.Current.AnimationSpeed = "off"; Theme.Start(app.Dispatcher, "dark");
            foreach (var m in typeof(Pictures).GetMethods(All).Where(m => m.Name.StartsWith("T_") && (a.Length == 1 || a.Skip(1).Contains(m.Name.Substring(2))))) try { m.Invoke(null, null); } catch (Exception x) { _bad++; Console.WriteLine("FAIL " + m.Name + " " + string.Join(" | ", (x.InnerException ?? x).ToString().Split('\n').Take(4).Select(s => s.Trim()))); }
            Console.WriteLine(_bad + " failed"); Environment.Exit(_bad); return _bad;
        }
    }
}
