// Usage: BarExtrasTest ui | net | real | cost | shot light|dark song|weather|calendar|bar
// Copy the exe out of bin before running it: it saves settings next to itself.
// ui and shot use fakes only. net asks Open-Meteo about Berlin. real only reads the player and prints no names.
using Border = GlassDesktop.Border; using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlassDesktop;

static class BarExtrasTest
{
    class FakeSongs : ISongService
    {
        public event Action Changed; public SongState S = new SongState { Active = true, Playing = true, CanPlayPause = true, CanNext = true, CanPrevious = true, CanSeek = true, Title = "low tide v4 bounce", Artist = "Test artist", Length = TimeSpan.FromSeconds(225) };
        public int Users, Followers, Plays, Nexts, Previouses; public List<double> Seeks = new List<double>(); public SongState Current => S;
        public void Start(bool t) { Users++; if (t) Followers++; Push(); } public void Stop(bool t) { Users--; if (t) Followers--; }
        public void PlayPause() { Plays++; S.Playing = !S.Playing; Clock(S.PositionAt(DateTime.UtcNow).TotalSeconds); Push(); } public void Next() => Nexts++; public void Previous() => Previouses++;
        public void Seek(TimeSpan to) { Seeks.Add(Math.Round(to.TotalSeconds)); Clock(to.TotalSeconds); Push(); }
        public void Clock(double s) => S.Clock = new SongClock().Report(TimeSpan.FromSeconds(s), DateTime.UtcNow, S.Playing, 1, DateTime.UtcNow);
        public void Push() => Changed?.Invoke();
    }
    /// Stands in for the bar: 28 DIP, does not activate, off-screen clicks do not matter.
    class Host : GlassWindow
    {
        public readonly StackPanel Row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        public double Scale; public Native.RECT Mon;
        public Host() : base(false) { FontSize = 13; Title = "Test bar"; var t = Theme.Current; Content = new Border { Background = t.GlassB, BorderBrush = t.LineB, BorderThickness = new Thickness(0, 0, 0, 1), Child = Row }; }
        public void Open(double y) { new WindowInteropHelper(this).EnsureHandle(); Mon = Native.PrimaryMonitor(out Scale); Show(); double w = 700 * Scale; Place(Mon.Right - w, Mon.Top + y * Scale, w, 28 * Scale); SetGlass(0, 0, w, 28 * Scale, 0); }
    }
    static int _failed;
    static void Check(string what, bool ok) { if (!ok) _failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static void Press(UIElement b) => ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(b).GetPattern(PatternInterface.Invoke)).Invoke();
    static bool Shown(UIElement e) => e.Visibility == Visibility.Visible;

    [STAThread] static int Main(string[] a)
    { ClickAway.DeafForTest = true;
        var mode = a.Length > 0 ? a[0] : "ui"; var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        new Thread(() => { Thread.Sleep(14500); Console.WriteLine("timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher)); NoticeService.Read = () => System.Threading.Tasks.Task.FromResult(new System.Collections.Generic.List<Notice>());        // nobody's real notifications
        Theme.Start(app.Dispatcher, a.Length > 1 ? a[1] : "dark");
        if (mode == "net") Net(); else if (mode == "real") Real(); else if (mode == "cost") Cost(); else if (mode == "shot") Shot(a.Length > 2 ? a[2] : "song"); else { Logic(); Weather(); Bar(); Panels(); }
        Console.WriteLine(_failed == 0 ? "all passed" : _failed + " failed"); Environment.Exit(_failed); return _failed;
    }

    static WeatherData Sample(DateTime utc)
    {
        var d = new WeatherData { At = utc, Offset = TimeSpan.FromHours(1), Temp = 6.6, Feels = 3.4, Wind = 14.4, WindFrom = 225, Code = 2, Day = true }; var h = utc + d.Offset; h = h.Date.AddHours(h.Hour);
        var codes = new[] { 2, 3, 61, 63, 45, 0, 1, 95 }; for (int i = 0; i < 24; i++) d.Hours.Add(new HourCast { Time = h.AddHours(i), Temp = 6 - i * .7, Code = codes[i % 8], Day = i < 3 });
        var days = new[] { 2, 63, 71, 95, 45, 53, 0 }; for (int i = 0; i < 7; i++) d.Days.Add(new DayCast { Date = h.Date.AddDays(i), Low = -2 + i, High = 5 + i, Code = days[i] }); return d;
    }

    static void Logic()
    {
        Check("speed text", new[] { 0.0, 1023 * 1024, 1.24 * 1048576, 120 * 1048576.0, 1.2 * 1073741824 }.Select(StatsItem.Speed).All(s => s.Length <= 8) && StatsItem.Speed(2048) == "2 KB/s" && StatsItem.Speed(120 * 1048576.0) == "120 MB/s");
        Check("cpu maths", StatsSampler.Busy(75, 100) == 25 && StatsSampler.Busy(0, 0) == 0 && StatsSampler.Busy(110, 100) == 0);
        Check("song time", SongPanel.Time(65) == "1:05" && SongPanel.Time(3725) == "1:02:05" && SongPanel.Time(-3) == "0:00");
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); Func<int, TimeSpan> sec = s => TimeSpan.FromSeconds(s); var c = new SongClock().Report(sec(10), t0, true, 1, t0.AddSeconds(5));
        Check("clock runs from the player's time", c.At(t0.AddSeconds(5)) == sec(15));
        c = c.Report(sec(10), t0, false, 1, t0.AddSeconds(8)); Check("pause without a new position holds", c.At(t0.AddSeconds(60)) == sec(18));
        c = c.Report(sec(10), t0, true, 1, t0.AddSeconds(100)); Check("and resumes from there", c.At(t0.AddSeconds(103)) == sec(21));
        c = c.Moved(sec(50), t0.AddSeconds(103)).Report(sec(10), t0, true, 1, t0.AddSeconds(104)); Check("old report does not undo a seek", c.At(t0.AddSeconds(105)) == sec(52));
        Check("useless time stamp", new SongClock().Report(sec(10), new DateTime(1601, 1, 1), true, 1, t0).At(t0) == sec(10));
        var cells = CalendarPanel.Cells(new DateTime(2026, 12, 1), DayOfWeek.Monday); Check("month cells", cells[0] == new DateTime(2026, 11, 30) && cells.Length == 42 && CalendarPanel.Cells(new DateTime(2026, 11, 1), DayOfWeek.Sunday)[0] == new DateTime(2026, 11, 1));
        var de = new CultureInfo("de-DE", false); Check("ISO weeks", CalendarPanel.Week(new DateTime(2024, 12, 30), de) == 1 && CalendarPanel.Week(new DateTime(2026, 12, 28), de) == 53 && CalendarPanel.Week(new DateTime(2026, 12, 27), new CultureInfo("en-US", false)) == 1);
        foreach (var n in WeatherLook.Names) WeatherLook.Icon(n, 16, Brushes.Black); Check("an icon and words for every code", Enumerable.Range(0, 100).All(i => WeatherLook.Names.Contains(WeatherLook.Name(i, true)) && WeatherLook.Names.Contains(WeatherLook.Name(i, false)) && WeatherLook.Words(i).Length > 0));
        Check("wind", WeatherLook.Wind(14.4, 225) == "Wind 14 km/h from the southwest" && WeatherLook.Wind(10, 359) == "Wind 10 km/h from the north" && WeatherLook.Wind(.2, 0) == "No wind" && WeatherLook.Degrees(-.3) == "0\u00B0");
        Check("places: none, and missing fields", WeatherService.ParsePlaces("{\"generationtime_ms\":0.1}").Count == 0 && WeatherService.ParsePlaces("{\"results\":[{\"name\":\"X\",\"latitude\":1,\"longitude\":2.5,\"country\":\"Y\"}]}")[0].Label == "X, Y");
        var p = WeatherService.Parse("{\"utc_offset_seconds\":3600,\"current\":{\"temperature_2m\":1,\"apparent_temperature\":-2.5,\"weather_code\":3,\"is_day\":0,\"wind_speed_10m\":5,\"wind_direction_10m\":90},\"hourly\":{\"time\":[1767222000,1767225600],\"temperature_2m\":[1.5,null],\"weather_code\":[3,3],\"is_day\":[0,0]},\"daily\":{\"time\":[1767222000],\"weather_code\":[3],\"temperature_2m_max\":[4],\"temperature_2m_min\":[-1]}}");
        Check("forecast: local times, gaps skipped", p.Hours.Count == 1 && p.Hours[0].Time == new DateTime(2026, 1, 1) && p.Days[0].Date == new DateTime(2026, 1, 1) && p.Feels == -2.5 && !p.Day);
        var broken = false; try { WeatherService.Parse("{\"error\":true}"); } catch (Exception) { broken = true; } Check("an error answer is a failure", broken);
    }

    static void Weather()
    {
        var now = DateTime.UtcNow; int calls = 0; var fail = false; TaskCompletionSource<WeatherData> slow = null; var s = Settings.Current; s.WeatherPlace = "";
        var w = new WeatherService((la, lo) => { calls++; if (slow != null) return slow.Task; if (fail) throw new Exception("never sync"); return Task.FromResult(Sample(now)); }, () => now);
        // A loader that fails does so through its task.
        var w2 = w; w = new WeatherService((la, lo) => { calls++; if (slow != null) return slow.Task; return fail ? Task.FromException<WeatherData>(new WebException("x")) : Task.FromResult(Sample(now)); }, () => now);
        var item = new WeatherItem(w); Wait(50); Check("no place: hidden, no traffic, no timer", !Shown(item) && calls == 0 && !w.WaitingForTest);
        s.WeatherPlace = "Berlin"; s.WeatherLat = 52.52; s.WeatherLon = 13.41; Settings.Apply(); Wait(80);
        Check("place set: one call, shown", calls == 1 && Shown(item) && item.TextForTest.Text == "7\u00B0" && w.WaitingForTest);
        var second = new WeatherItem(w); Settings.Apply(); Wait(50); Check("second bar and other settings: no more calls", calls == 1);
        s.WeatherFahrenheit = true; Settings.Apply(); Check("Fahrenheit without a call", item.TextForTest.Text == "44\u00B0" && calls == 1); s.WeatherFahrenheit = false; Settings.Apply();
        now = now.AddMinutes(20); w.Woke(); Wait(50); Check("woke, still fresh: no call", calls == 1 && w.DueForTest == TimeSpan.FromMinutes(10));
        now = now.AddMinutes(20); fail = true; w.Woke(); Check("woke, old: waits 8 s for the network", w.DueForTest == TimeSpan.FromSeconds(8)); now = now.AddSeconds(8); Settings.Apply(); Wait(80);
        Check("failure keeps the values, retries in a minute", calls == 2 && w.Failed && w.Current != null && !w.Stale && w.DueForTest == TimeSpan.FromMinutes(1)); Settings.Apply(); Wait(50); Check("settings do not hurry a retry", calls == 2);
        now = now.AddHours(3); Settings.Apply(); Wait(80); Check("grey after three hours", w.Stale && ((SolidColorBrush)item.TextForTest.Foreground).Color == Theme.Current.Mute);
        fail = false; now = now.AddMinutes(30); Settings.Apply(); Wait(80); Check("recovers", !w.Stale && !w.Failed);
        slow = new TaskCompletionSource<WeatherData>(); s.WeatherLat = 1; Settings.Apply(); Check("other place: old values gone at once", w.Current == null); var late = slow; slow = null; s.WeatherLat = 2; Settings.Apply(); Wait(80); var kept = w.Current; late.SetResult(Sample(now)); Wait(80); Check("late answer for the former place is dropped", kept != null && ReferenceEquals(w.Current, kept));
        s.TopBarWeather = false; Settings.Apply(); Check("off: hidden, timer gone", !Shown(item) && !w.WaitingForTest); s.TopBarWeather = true; Settings.Apply(); Wait(50); Check("on again", w.WaitingForTest);
        item.Dispose(); Check("one of two gone: still running", w.WaitingForTest); second.Dispose(); Check("both gone: stopped", !w.WaitingForTest); s.WeatherPlace = "";
    }

    static void Bar()
    {
        var f = new FakeSongs(); f.Clock(60); var h = new Host(); var song = new SongItem(f); var stats = new StatsItem(); double r = 0, b = 0; song.Clicked += (x, y) => { r = x; b = y; }; int clicks = 0; stats.Clicked += () => clicks++;
        h.Row.Children.Add(song); h.Row.Children.Add(stats); Check("no sampling before the bar shows", !StatsSampler.Shared.RunningForTest); h.Open(40); Wait(300);
        Check("song text", Shown(song) && song.TextForTest.Text == "low tide v4 bounce, Test artist" && f.Users == 1 && f.Followers == 0); Press(song.Button); Wait(30); Native.RECT hr; Native.GetWindowRect(new WindowInteropHelper(h).Handle, out hr);
        Check("click gives the anchor", b == hr.Bottom && r > hr.Left && r <= hr.Right && f.Plays == 0); Press(song.MarkForTest); Wait(30); Check("mark plays and pauses", f.Plays == 1 && AutomationProperties.GetName(song.MarkForTest) == "Play");
        f.S.Title = new string('m', 80); f.Push(); Wait(50); Check("long title is cut at 220", song.TextForTest.ActualWidth <= 220.5); f.S.Active = false; f.Push(); Wait(30); Check("nothing plays: gone", !Shown(song));
        Wait(1500); var name = AutomationProperties.GetName(stats.Button); Check("stats show", StatsSampler.Shared.RunningForTest && name.Contains("CPU ") && !name.Contains("\u2013")); double width = stats.ActualWidth; Wait(2100); Check("width stays, " + Math.Round(width) + " DIP", stats.ActualWidth == width); Press(stats.Button); Wait(30); Check("stats click", clicks == 1);
        Theme.SetMode("light"); Wait(50); Check("theme rebuilds", ((SolidColorBrush)song.TextForTest.Foreground).Color == Theme.Light.Ink && stats.ActualWidth == width); Theme.SetMode("dark");
        h.Hide(); Wait(30); Check("hidden bar: no sampling", !StatsSampler.Shared.RunningForTest); h.Show(); Wait(30); Check("back", StatsSampler.Shared.RunningForTest); Settings.Current.TopBarStats = Settings.Current.TopBarSong = false; Settings.Apply(); Check("switched off", !StatsSampler.Shared.RunningForTest && f.Users == 0 && !Shown(stats));
        Settings.Current.TopBarStats = Settings.Current.TopBarSong = true; Settings.Apply(); song.Dispose(); stats.Dispose(); Check("disposed", !StatsSampler.Shared.RunningForTest && f.Users == 0); h.Close();
    }

    static void Panels()
    {
        double sc; var mon = Native.PrimaryMonitor(out sc); double right = mon.Right, top = mon.Top + 28 * sc; var before = Native.GetForegroundWindow();
        var f = new FakeSongs(); f.Clock(60); var p = new SongPanel(f) { ShowActivated = false }; var opens = new List<bool>(); p.OpenChanged += opens.Add;
        p.Toggle(right, top); Wait(300); Check("song panel opens without taking focus here", p.IsOpen && p.HasBlur && Native.GetForegroundWindow() == before && f.Followers == 1 && p.TicksForTest);
        Check("position", Math.Abs(p.LineForTest.Value - 60) < 3 && p.LineForTest.Maximum == 225); p.LineForTest.DragTo(p.LineForTest.ActualWidth / 2); f.Push(); Wait(50); Check("nothing moves the line during a drag", Math.Abs(p.LineForTest.Value - 112.5) < .1 && f.Seeks.Count == 0);
        p.LineForTest.LetGo(); Wait(50); Check("one seek on release", f.Seeks.Count == 1 && f.Seeks[0] == 112 || f.Seeks[0] == 113); p.LineForTest.Press(Key.Right); p.LineForTest.Press(Key.Right); p.LineForTest.Press(Key.Right); Wait(400); Check("three keys, one seek", f.Seeks.Count == 2 && Math.Abs(f.Seeks[1] - 128) <= 2);
        Press(p.PlayForTest); Wait(50); Check("paused: no ticking", f.Plays == 1 && !p.TicksForTest); Console.WriteLine("note panel still open: " + p.IsOpen + ", closed by: " + ClickAway.LastForTest); f.S.CanSeek = false; f.Push(); Wait(30); Check("no seeking: line is only a picture", !p.LineForTest.IsEnabled && !p.LineForTest.Focusable); f.S.Length = TimeSpan.Zero; f.Push(); Wait(30); Check("no length: no line", !Shown(p.ProgressForTest));
        f.S.Active = false; f.Push(); Wait(30); Check("stopped while open", p.TitleForTest.Text == "Nothing is playing" && !p.PlayForTest.IsEnabled); p.LostFocusTo(); Check("closed: everything stopped", !p.IsOpen && f.Users == 0 && f.Followers == 0 && !p.TicksForTest); p.Toggle(right, top); Check("same click does not reopen", !p.IsOpen); p.Toggle(right, top); Check("next one does", p.IsOpen);

        var day = new DateTime(2026, 12, 24, 15, 0, 0); var old = CultureInfo.CurrentCulture; CultureInfo.CurrentCulture = new CultureInfo("de-DE", false);
        var c = new CalendarPanel(true) { ShowActivated = false, Now = () => day }; c.Toggle(right, top); Wait(200); Check("opening one closes the other", c.IsOpen && !p.IsOpen); Check("German month, Monday first", c.NameForTest == "Dezember 2026" && c.DatesForTest[0].DayOfWeek == DayOfWeek.Monday);
        int at = Array.IndexOf(c.DatesForTest, day.Date); Check("today marked and named", ((SolidColorBrush)c.DaysForTest[at].Background).Color == Theme.Current.Accent && AutomationProperties.GetName(c.DaysForTest[at]).EndsWith(", today") && !Shown(c.BackForTest)); Console.WriteLine("      calendar height " + c.PanelHeightForTest);
        c.Press(Key.PageDown); Check("PageDown", c.NameForTest == "Januar 2027" && c.FocusForTest == new DateTime(2027, 1, 24) && Shown(c.BackForTest)); c.Press(Key.PageUp); c.Press(Key.Down); c.Press(Key.Right); Check("arrows cross the month", c.FocusForTest == new DateTime(2027, 1, 1) && c.NameForTest == "Januar 2027"); c.Press(Key.Home); Check("Home is today", c.FocusForTest == day.Date);
        for (int i = 0; i < 200000 && i < 3; i++) c.Press(Key.Up); c.Dismiss(); Check("closed: no timer", !c.WaitsForTest); CultureInfo.CurrentCulture = new CultureInfo("fa-IR", false); c.ExpireGuardForTest(); c.Toggle(right, top); Wait(100); Check("another calendar and language: month starts on its first day", c.DatesForTest.Contains(day.Date) && c.DatesForTest[0].DayOfWeek == DayOfWeek.Saturday); c.Dismiss(); CultureInfo.CurrentCulture = old;
        var limits = new CalendarPanel { ShowActivated = false, Now = () => new DateTime(9999, 11, 10) }; limits.Toggle(right, top); for (int i = 0; i < 5; i++) limits.Press(Key.PageDown); Check("end of time does not throw", limits.FocusForTest.Year == 9999); limits.Close();

        Settings.Current.WeatherPlace = "Berlin"; var w = new WeatherService((a, b) => Task.FromResult(Sample(DateTime.UtcNow)), () => DateTime.UtcNow); var urls = new List<string>(); var wp = new WeatherPanel(w, urls.Add) { ShowActivated = false };
        wp.Toggle(right, top); Wait(300); Console.WriteLine("      weather height " + wp.PanelHeightForTest); Check("weather panel fits", wp.IsOpen && wp.PanelHeightForTest < 560 && wp.ContentForTest.Children.Count == 15); Theme.SetMode("light"); Wait(50); Theme.SetMode("dark"); Check("theme while open", wp.IsOpen);
        Native.RECT rc; Native.GetWindowRect(wp.HandleForTest, out rc); Check("anchored right", rc.Right == (int)right && rc.Top == (int)Math.Round(top)); Press(wp.CreditForTest); Wait(50); Check("credit opens the site and closes the panel", urls.Count == 1 && !wp.IsOpen && !w.WaitingForTest);
        wp.Toggle(mon.Left + 100, top); Wait(100); Native.GetWindowRect(wp.HandleForTest, out rc); Check("kept on the monitor at the left", rc.Left >= mon.Left && rc.Left < mon.Left + 20); ClickAway.Dismiss(); Check("click elsewhere closes", !wp.IsOpen); Settings.Current.WeatherPlace = "";
        Wait(300); foreach (var x in new Window[] { p, c, wp }) { Check("hidden after closing: " + x.Title, !x.IsVisible); x.Close(); }
    }

    static void Net()
    {
        var f = WeatherService.Find("Berlin"); f.Wait(11000); var l = f.Result; Check("Berlin found, " + l.Count + " matches", l.Count > 0 && l.Count <= 5 && l[0].Label.Contains("Berlin") && l[0].Country == "Germany"); Console.WriteLine("      " + l[0].Label);
        Settings.Current.WeatherPlace = "Berlin"; Settings.Current.WeatherLat = l[0].Lat; Settings.Current.WeatherLon = l[0].Lon; var w = WeatherService.Shared; w.Start(); for (int i = 0; i < 50 && w.Current == null && !w.Failed; i++) Wait(200);
        var d = w.Current; Check("forecast arrives", d != null); if (d == null) return; var local = DateTime.UtcNow + d.Offset;
        Check("24 hours from this one, 7 days from today", d.Hours.Count == 24 && Math.Abs((d.Hours[0].Time - local).TotalHours) <= 1 && d.Days.Count == 7 && d.Days[0].Date == local.Date); Check("plausible", Math.Abs(d.Temp) < 50 && d.Days.All(x => x.Low <= x.High)); w.Stop();
        Check("too short a name: no traffic", WeatherService.Find("B").Result.Count == 0);
    }
    static void Real()
    {
        var s = SongService.Shared; int n = 0; s.Changed += () => Interlocked.Increment(ref n); s.Start(false); Wait(1500); var c = s.Current;
        Console.WriteLine("      session: " + c.Active + ", playing " + c.Playing + ", length known " + (c.Length > TimeSpan.Zero) + ", can seek " + c.CanSeek + ", cover " + (c.Cover != null) + ", artist " + (c.Artist.Length > 0)); Check("state arrives", n > 0);
        s.Start(true); Wait(300); var a = s.Current.PositionAt(DateTime.UtcNow); Wait(2000); var b = s.Current.PositionAt(DateTime.UtcNow); Console.WriteLine("      moved " + (b - a).TotalSeconds.ToString("0.0") + " s in 2 s"); s.Stop(true); s.Stop(false); Wait(200); Check("stopped is empty", !s.Current.Active);
    }
    static void Cost()
    {
        var s = new StatsSampler(); s.Read(); var w = Stopwatch.StartNew(); for (int i = 0; i < 200; i++) s.Read(); Console.WriteLine("one reading " + (w.Elapsed.TotalMilliseconds / 200).ToString("0.000") + " ms");
        var h = new Host(); h.Row.Children.Add(new StatsItem()); h.Row.Children.Add(new StatsItem()); h.Open(40); Wait(2000); var me = Process.GetCurrentProcess(); var t = me.TotalProcessorTime; Wait(10000); me.Refresh(); Console.WriteLine("two stats items: " + (me.TotalProcessorTime - t).TotalMilliseconds + " ms CPU in 10 s");
    }
    static void Shot(string kind)
    {
        double sc; var mon = Native.PrimaryMonitor(out sc); double right = mon.Right, top = mon.Top + 60 * sc; Settings.Current.WeatherPlace = "Berlin"; var weather = new WeatherService((x, y) => Task.FromResult(Sample(DateTime.UtcNow)), () => DateTime.UtcNow);
        var g = new DrawingVisual(); using (var d = g.RenderOpen()) { d.DrawRectangle(new SolidColorBrush(Color.FromRgb(214, 158, 156)), null, new Rect(0, 0, 144, 144)); d.DrawEllipse(new SolidColorBrush(Color.FromRgb(236, 200, 196)), null, new Point(50, 90), 60, 60); }
        var b = new RenderTargetBitmap(144, 144, 96, 96, PixelFormats.Pbgra32); b.Render(g); b.Freeze(); var f = new FakeSongs(); f.S.Cover = b; f.Clock(84);
        if (kind == "bar")
        {
            var h = new Host(); h.Row.Children.Add(new SongItem(f)); h.Row.Children.Add(new StatsItem()); h.Row.Children.Add(new WeatherItem(weather)); var t = Theme.Current; foreach (var n in WeatherLook.Names) { var i = WeatherLook.Icon(n, 16, t.InkB); i.Margin = new Thickness(3, 0, 3, 0); h.Row.Children.Add(i); }
            h.Open(60); Wait(3500); Console.WriteLine("RECT " + (int)(mon.Right - 700 * sc) + " " + (int)top + " " + (int)(700 * sc) + " " + (int)(28 * sc)); Wait(6000); return;
        }
        BarPanel p = kind == "song" ? new SongPanel(f) : kind == "weather" ? new WeatherPanel(weather, u => { }) : (BarPanel)new CalendarPanel(); p.ShowActivated = false; double w = kind == "calendar" ? 304 : 336; p.Toggle(right, top); Wait(500);
        Console.WriteLine("RECT " + (int)(right - (w + 12) * sc) + " " + (int)(top + 8 * sc) + " " + (int)(w * sc) + " " + (int)(p.PanelHeightForTest * sc)); Wait(6000);
    }
}
