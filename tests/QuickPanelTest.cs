// Usage: QuickPanelTest ui | shot light|dark [nomedia|ring|muted] | real
// ui and shot use fakes only. real only reads: it never sets volume, radios or media, and prints no names.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlassDesktop;

static class QuickPanelTest
{
    class Fake { public int Refreshes, Starts, Stops; public void Refresh() { Refreshes++; Push(); } public void Start() { Starts++; Push(); } public void Stop() => Stops++; public virtual void Push() { } }
    class FakeVolume : Fake, IVolumeService
    {
        public event Action<VolumeState> Changed; public VolumeState S = new VolumeState { Available = true, Level = 38, Device = "Headphones", DeviceFull = "Headphones (test)" }; public List<int> Levels = new List<int>(); public List<bool> Mutes = new List<bool>();
        public void SetLevel(int p) { Levels.Add(p); S.Level = p; } public void SetMuted(bool m) { Mutes.Add(m); S.Muted = m; }
        public override void Push() => Changed?.Invoke(new VolumeState { Available = S.Available, Level = S.Level, Muted = S.Muted, Device = S.Device, DeviceFull = S.DeviceFull });
    }
    class FakeRadios : Fake, IRadioService
    {
        public event Action<RadioId, RadioInfo> Changed; public bool Refuse, HasBt = true; public bool Wifi = true, Bt = true; public List<string> Sets = new List<string>();
        public void Set(RadioId id, bool on) { Sets.Add(id + ":" + on); if (!Refuse) { if (id == RadioId.WiFi) Wifi = on; else Bt = on; } Push(); }
        public override void Push() { Changed?.Invoke(RadioId.WiFi, new RadioInfo { Available = true, On = Wifi, Detail = Wifi ? "Connected" : null }); Changed?.Invoke(RadioId.Bluetooth, new RadioInfo { Available = HasBt, On = HasBt && Bt }); }
    }
    class FakeMedia : Fake, IMediaService
    {
        public event Action<MediaInfo> Changed; public MediaInfo S = new MediaInfo { Active = true, Playing = true, CanPlayPause = true, CanNext = true, Title = "low tide v4 bounce", Source = "Spotify, local files" }; public int Plays, Nexts;
        public void PlayPause() { Plays++; S.Playing = !S.Playing; Push(); } public void Next() => Nexts++; public void Previous() { }
        public override void Push() => Changed?.Invoke(new MediaInfo { Active = S.Active, Playing = S.Playing, CanPlayPause = S.CanPlayPause, CanNext = S.CanNext, CanPrevious = S.CanNext, Title = S.Title, Source = S.Source, Cover = S.Cover });
    }

    class FakeMix : Fake, IMixService
    {
        public event Action<MixState> Changed; public List<string> Calls = new List<string>(); public bool Mic, Dis, Listens = true, Runs = true; public string Out = "a"; public List<AppSound> Apps = new List<AppSound> { new AppSound { Key = "d", Name = "Discord", Level = 80 }, new AppSound { Key = "s", Name = "Spotify", Level = 45 } };
        public void SetAppLevel(string k, int p) { Calls.Add(k + p); } public void SetAppMuted(string k, bool m) { Calls.Add(k + m); } public void SetMicMuted(bool m) { Calls.Add("mic" + m); Mic = m; Push(); } public void SetDiscordMuted(bool m) { Calls.Add("dis" + m); Dis = m; Push(); } public void SetOutput(string id) { Calls.Add("out" + id); Out = id; Push(); }
        public override void Push() => Changed?.Invoke(new MixState { Apps = Apps.Select(a => new AppSound { Key = a.Key, Name = a.Name, Level = a.Level, Muted = a.Muted, Icon = AppCatalog.GetFileIcon(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\" + (a.Key == "d" ? "explorer.exe" : "notepad.exe"), 40) }).ToList(), MicAvailable = true, MicMuted = Mic, DiscordRuns = Runs, DiscordListens = Listens, DiscordMuted = Dis,
            Outputs = new List<OutputDevice> { new OutputDevice { Id = "a", Name = "Main Out 1-2 (test)", Current = Out == "a" }, new OutputDevice { Id = "b", Name = "Headphones (test)", Current = Out == "b" } } });
    }
    class FakeRemote : Fake, IRemoteService
    {
        public event Action<RemoteState> Changed; public RemoteState S = new RemoteState(); public List<string> Calls = new List<string>();
        public void SetSpotify(int p) { Calls.Add("s" + p); } public void SetDiscordMuted(bool on) { Calls.Add("m" + on); S.Muted = on; Push(); } public void SetDiscordDeafened(bool on) { Calls.Add("d" + on); S.Deafened = on; Push(); }
        public override void Push() => Changed?.Invoke(new RemoteState { SpotifyRuns = S.SpotifyRuns, SpotifyReady = S.SpotifyReady, SpotifyLevel = S.SpotifyLevel, DiscordRuns = S.DiscordRuns, DiscordReady = S.DiscordReady, Muted = S.Muted, Deafened = S.Deafened });
    }
    [System.Runtime.InteropServices.DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    static int _failed;
    static void Check(string what, bool ok) { if (!ok) _failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static T Pattern<T>(UIElement e, PatternInterface p) where T : class => UIElementAutomationPeer.CreatePeerForElement(e).GetPattern(p) as T;

    [STAThread] static int Main(string[] a)
    {
        var mode = a.Length > 0 ? a[0] : "ui"; var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        new Thread(() => { Thread.Sleep(14000); Console.WriteLine("timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        Theme.Start(app.Dispatcher, a.Length > 1 ? a[1] : "dark"); Settings.Current.ScreenLights = false;
        if (mode == "real") Real(); else if (mode == "shot") Shot(a.Length > 2 ? a[2] : ""); else UiTests();
        return _failed;
    }

    static void UiTests()
    {
        var v = new FakeVolume(); var r = new FakeRadios(); var m = new FakeMedia(); var far = new FakeRemote(); var x = new FakeMix(); var told = new List<bool>(); var launched = new List<string>(); var opens = new List<bool>();
        var w = new QuickPanelWindow(v, r, m, x, far, launched.Add) { ShowActivated = false }; w.DiscordMutedChanged += told.Add; w.OpenChanged += opens.Add;
        double sc; var mon = Native.MonitorAt(1, out sc); double right = mon.Right, top = mon.Top + 28 * sc;
        Wait(50);
        Check("closed: one read, nothing subscribed", !w.IsOpen && v.Refreshes == 1 && v.Starts + r.Starts + m.Starts == 0);
        var before = Native.GetForegroundWindow();
        w.Toggle(right, top); Wait(400);
        Check("open: event, all services started once", w.IsOpen && opens.SequenceEqual(new[] { true }) && v.Starts == 1 && r.Starts == 1 && m.Starts == 1);
        { uint own; GetWindowThreadProcessId(Native.GetForegroundWindow(), out own); Check("did not take the focus in this test", own != System.Diagnostics.Process.GetCurrentProcess().Id); }
        Check("fully shown", w.RootForTest.Opacity == 1 && w.HasBlur);
        Native.RECT rc; Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(w).Handle, out rc);
        Check("window ends at the anchor, panel 12 DIP inside", rc.Right == (int)right && rc.Top == (int)Math.Round(top));
        double full = w.PanelHeightForTest; Console.WriteLine("      panel height " + full);
        Check("window is tall enough", full <= QuickPanelWindow.MaxPanel);

        var s = w.SliderForTest;
        Check("volume from service", s.Value == 38 && v.Levels.Count == 0);
        s.Press(Key.Right); s.Press(Key.PageDown); s.Press(Key.End); s.Press(Key.Home); s.Press(Key.Up);
        Check("slider keys", v.Levels.SequenceEqual(new[] { 40, 30, 100, 0, 2 }));
        var range = Pattern<IRangeValueProvider>(s, PatternInterface.RangeValue); range.SetValue(50);
        Check("slider automation", range.Value == 50 && v.Levels.Last() == 50 && UIElementAutomationPeer.CreatePeerForElement(s).GetAutomationControlType() == AutomationControlType.Slider);
        w.Wheel(120); w.Wheel(-60); w.Wheel(-60); w.Wheel(-240);
        Check("wheel is 2% a notch, fractions add up", v.Levels.Skip(6).SequenceEqual(new[] { 52, 50, 46 }));
        Check("pointer maths", VolumeSlider.ValueAt(0, 216) == 0 && VolumeSlider.ValueAt(108, 216) == 50 && VolumeSlider.ValueAt(500, 216) == 100);
        int n = v.Levels.Count; v.S.Level = 71; v.Push(); Wait(50);
        Check("outside change shows and is not written back", s.Value == 71 && v.Levels.Count == n);
        Pattern<IInvokeProvider>(w.SpeakerForTest, PatternInterface.Invoke).Invoke(); Wait(50);
        Check("speaker mutes, name follows", v.Mutes.SequenceEqual(new[] { true }) && s.Dimmed && AutomationProperties.GetName(w.SpeakerForTest) == "Unmute");
        s.Press(Key.Up); Check("changing the level unmutes", !v.S.Muted && !s.Dimmed);
        v.S.Available = false; v.Push(); Wait(50); Check("no device: slider disabled", !s.IsEnabled); v.S.Available = true; v.Push(); Wait(50);

        var tog = Pattern<IToggleProvider>(w.WifiForTest, PatternInterface.Toggle);
        Check("switch state", tog.ToggleState == ToggleState.On && w.WifiForTest.StateText == "Connected" && r.Sets.Count == 0);
        tog.Toggle(); Wait(200); Check("switch off through automation", r.Sets.SequenceEqual(new[] { "WiFi:False" }) && w.WifiForTest.StateText == "Off");
        r.Refuse = true; tog.Toggle(); Wait(200); Check("refused change goes back", tog.ToggleState == ToggleState.Off && r.Sets.Count == 2); r.Refuse = false;
        r.HasBt = false; r.Push(); Wait(50); Check("missing radio", !w.BtForTest.IsEnabled && w.BtForTest.StateText == "Not available");

        Pattern<IInvokeProvider>(w.PlayForTest, PatternInterface.Invoke).Invoke(); Wait(50);
        Check("play/pause", m.Plays == 1 && AutomationProperties.GetName(w.PlayForTest) == "Play");
        m.S.Active = false; m.Push(); Wait(50);
        Check("nothing playing: section gone, panel shorter", w.PlayingForTest.Visibility == Visibility.Collapsed && w.PanelHeightForTest < full - 60);
        m.S.Active = true; m.Push();

        var rows = w.AppsForTest.Children.Cast<AppSoundRow>().ToList(); Check("a row per app", rows.Count == 2 && rows[1].Slider.Value == 45 && x.Calls.Count == 0);
        rows[1].Slider.Press(Key.Right); Check("app volume", x.Calls.SequenceEqual(new[] { "s47" })); Pattern<IInvokeProvider>(rows[1].MuteButton, PatternInterface.Invoke).Invoke(); Wait(50); Check("app mute", x.Calls.Last() == "sTrue" && AutomationProperties.GetName(rows[1].MuteButton) == "Unmute Spotify");
        x.Apps[1].Level = 60; x.Apps.Add(new AppSound { Key = "z", Name = "Zed", Level = 5 }); x.Apps.RemoveAt(0); x.Push(); Wait(50); Check("rows follow apps and are kept", w.AppsForTest.Children.Count == 2 && w.AppsForTest.Children[0] == rows[1] && rows[1].Slider.Value == 60);
        Pattern<IToggleProvider>(w.MicForTest, PatternInterface.Toggle).Toggle(); Wait(50); Check("microphone", x.Calls.Last() == "micTrue" && w.MicForTest.StateText == "Muted");
        void Hit(Button b) { Pattern<IInvokeProvider>(b, PatternInterface.Invoke).Invoke(); Wait(50); }
        Check("no discord, no row", w.DiscordForTest.Visibility == Visibility.Collapsed); far.S.DiscordRuns = true; far.Push(); Wait(50); Check("discord without its window", w.DiscordForTest.IsVisible && !w.DiscordForTest.MuteButton.IsEnabled);
        far.S.DiscordReady = true; far.Push(); Wait(50); Hit(w.DiscordForTest.MuteButton); Check("discord mute", far.Calls.Last() == "mTrue" && w.DiscordForTest.StateText == "Muted"); Hit(w.DiscordForTest.DeafenButton); Check("discord deafen", far.Calls.Last() == "dTrue" && w.DiscordForTest.StateText == "Deafened"); Hit(w.DiscordForTest.DeafenButton); Hit(w.DiscordForTest.MuteButton); Check("and back", far.Calls.Last() == "mFalse" && w.DiscordForTest.StateText == "");
        x.Dis = true; x.Push(); Wait(50); Check("muted through Windows shows", w.DiscordForTest.StateText == "Muted" && told.SequenceEqual(new[] { true })); Hit(w.DiscordForTest.MuteButton); Check("and unmuting clears it", x.Calls.Last() == "disFalse" && told.Count == 2);
        x.Apps.Add(new AppSound { Key = "C:\\x\\Spotify.exe", Name = "Spotify", Level = 100 }); far.S.SpotifyReady = true; far.S.SpotifyLevel = 30; x.Push(); far.Push(); Wait(50); var sp = w.AppsForTest.Children.Cast<AppSoundRow>().Last(); int calls = far.Calls.Count;
        Check("spotify row shows its Windows level", sp.Slider.Value == 100); sp.Slider.Press(Key.PageDown); Check("and sets it there, not in Spotify", x.Calls.Last().EndsWith("90") && far.Calls.Count == calls);
        Check("steps of ten", RemoteService.Snap(34) == 30 && RemoteService.Snap(36) == 40 && RemoteService.Snap(140) == 100);
        ClickAway.Dismiss(); Check("click elsewhere closes", !w.IsOpen); Wait(400); Check("mouse hook gone", !ClickAway.ArmedForTest); w.ExpireGuardForTest(); w.Toggle(right, top); Wait(100); Check("mouse hook while open", w.IsOpen && ClickAway.ArmedForTest);
        Pattern<IInvokeProvider>(w.DeviceForTest, PatternInterface.Invoke).Invoke(); Wait(50); Check("outputs open", w.OutputsForTest.IsVisible && w.OutputsForTest.Children.Count == 3 && w.PanelHeightForTest <= QuickPanelWindow.MaxPanel); Console.WriteLine("      tallest here " + w.PanelHeightForTest);
        Pattern<IInvokeProvider>((Button)w.OutputsForTest.Children[1], PatternInterface.Invoke).Invoke(); Wait(50); Check("output chosen", x.Calls.Last() == "outb" && !w.OutputsForTest.IsVisible);

        Theme.SetMode("light"); Wait(50); Check("theme rebuild keeps values", w.SliderForTest != s && w.SliderForTest.Value == v.S.Level && w.PlayingForTest.IsVisible && v.Levels.Last() == v.S.Level);

        w.Toggle(right, top); Check("toggle closes", !w.IsOpen); Wait(300); Check("hidden, services stopped", !w.IsVisible && v.Stops == 2 && r.Stops == 2 && m.Stops == 2);
        w.Toggle(right, top); Check("reopens after a normal close", w.IsOpen); Wait(50);
        w.LostFocusTo(); w.Toggle(right, top); Check("deactivate then click stays closed", !w.IsOpen);
        w.Toggle(right, top); Check("the click after that opens", w.IsOpen); Wait(50);
        w.LostFocusTo(); Wait(400); w.Toggle(right, top); Check("guard runs out", w.IsOpen); Wait(50);
        Pattern<IInvokeProvider>((Button)w.OutputsForTest.Children[2], PatternInterface.Invoke).Invoke(); Wait(50);
        Check("sound settings and closes", launched.SequenceEqual(new[] { "ms-settings:sound" }) && !w.IsOpen);
        w.Toggle(right, top); Wait(50); w.Close(); Check("Alt+F4 only dismisses", !w.IsOpen); Wait(200);
        w.Toggle(right, top); Wait(50); w.Dismiss(); Wait(200); w.Close(); Check("closes for good when dismissed", v.Starts == v.Stops - 1);
        Console.WriteLine(_failed == 0 ? "all passed" : _failed + " failed");
    }

    static void Shot(string kind)
    {
        var v = new FakeVolume(); var m = new FakeMedia();
        var g = new DrawingVisual(); using (var d = g.RenderOpen()) { d.DrawRectangle(new SolidColorBrush(Color.FromRgb(214, 158, 156)), null, new Rect(0, 0, 144, 144)); d.DrawEllipse(new SolidColorBrush(Color.FromRgb(236, 200, 196)), null, new Point(50, 90), 60, 60); }
        var b = new RenderTargetBitmap(144, 144, 96, 96, PixelFormats.Pbgra32); b.Render(g); b.Freeze(); m.S.Cover = b;
        if (kind == "nomedia") m.S.Active = false; if (kind == "muted") { v.S.Muted = true; m.S.Cover = null; m.S.Playing = false; }
        var r = new FakeRadios { HasBt = kind != "muted" }; if (kind == "nomedia") r.Wifi = false;
        var w = new QuickPanelWindow(v, r, m, new FakeMix(), new FakeRemote { S = new RemoteState { DiscordRuns = true, DiscordReady = true, Muted = kind == "muted" } }, u => { }) { ShowActivated = false };
        double sc; var mon = Native.MonitorAt(1, out sc); double right = mon.Right, top = mon.Top + 32 * sc;
        w.Toggle(right, top); Wait(300);
        if (kind == "ring")     // the ring only appears with real keyboard focus, so draw the same style where it would be
            foreach (var c in new Control[] { w.SliderForTest, w.WifiForTest, w.PlayForTest, w.SpeakerForTest, w.DeviceForTest })
            {
                var p = c.TranslatePoint(new Point(), w.RootForTest);
                w.RootForTest.Children.Add(new Control { Style = c.FocusVisualStyle, Width = c.ActualWidth, Height = c.ActualHeight, Margin = new Thickness(p.X, p.Y, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
            }
        Console.WriteLine("RECT " + (int)(right - 348 * sc) + " " + (int)(top + 8 * sc) + " " + (int)(336 * sc) + " " + (int)(w.PanelHeightForTest * sc));
        Wait(5000);
    }

    static void Real()
    {
        var v = new AudioService(); var r = new RadioService(); var m = new MediaService(); int vn = 0, rn = 0, mn = 0; VolumeState vs = null; var rs = new Dictionary<RadioId, RadioInfo>(); MediaInfo ms = null;
        v.Changed += s => { vs = s; vn++; }; r.Changed += (i, s) => { lock (rs) { rs[i] = s; rn++; } }; m.Changed += s => { ms = s; mn++; };
        void Print(string when)
        {
            Console.WriteLine(when + ": events volume=" + vn + " radio=" + rn + " media=" + mn);
            if (vs != null) Console.WriteLine("  volume available=" + vs.Available + " level=" + vs.Level + " muted=" + vs.Muted + " hasName=" + (vs.Device.Length > 0) + " hasFullName=" + (vs.DeviceFull.Length > 0));
            lock (rs) foreach (var p in rs) Console.WriteLine("  " + p.Key + " available=" + p.Value.Available + " on=" + p.Value.On + " hasNetworkName=" + !string.IsNullOrEmpty(p.Value.Detail));
            if (ms != null) Console.WriteLine("  media active=" + ms.Active + " playing=" + ms.Playing + " canToggle=" + ms.CanPlayPause + " canNext=" + ms.CanNext + " hasTitle=" + (ms.Title.Length > 0) + " hasSource=" + (ms.Source.Length > 0) + " coverHeight=" + ((ms.Cover as BitmapSource)?.PixelHeight ?? 0));
        }
        var t = System.Diagnostics.Stopwatch.StartNew();
        v.Refresh(); r.Refresh(); m.Refresh(); Console.WriteLine("calls returned in " + t.ElapsedMilliseconds + " ms"); Wait(3000); Print("read once");
        v.Start(); r.Start(); m.Start(); Wait(3000); Print("live 3 s");
        v.Stop(); r.Stop(); m.Stop(); Wait(500); int a = vn, b = rn, c = mn; v.Start(); r.Start(); m.Start(); Wait(1500); Print("started again"); Check("restart publishes", vn > a && rn > b && mn > c);
        v.Stop(); r.Stop(); m.Stop(); Wait(500);
    }
}
