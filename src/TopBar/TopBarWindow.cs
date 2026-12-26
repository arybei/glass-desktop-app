using System;
using System.Linq;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// The bar across the top of the primary monitor: foreground app and window title, search, status, date and time.
    public class TopBarWindow : GlassWindow
    {
        internal override bool Flows => false;
        public const double BarHeight = 28;
        public event Action SearchClicked;
        /// Physical pixels: right edge and bottom of the bar, to hang the quick panel from.
        public event Action<double, double> StatusClicked;
        public event Action QuitRequested, SettingsRequested, TaskManagerRequested;
        /// Right end and bottom of the arrow, physical pixels.
        public event Action<double, double> TrayClicked;
        /// Extra on/off rows for the menu, read each time it opens.
        public Func<MenuToggle[]> MenuToggles;
        /// "system", "light" or "dark". The bar only asks; applying and saving it is up to the listener.
        public event Action<string> ThemeRequested;

        // Seams for tests.
        internal Func<WinInfo> ForegroundSource;
        internal Func<bool> FullScreenSource;
        readonly int _monitor;
        internal bool MenuActivates = true;
        internal Native.RECT Bounds_ => _bar;
        internal BarMenu Menu_ { get; private set; }
        internal VolumeWatcher Volume => _volume;
        internal NetworkWatcher Network => _network;

        [StructLayout(LayoutKind.Sequential)] struct POWER { public byte Ac, Flag, Percent, Saver; public int Life, FullLife; }
        [DllImport("kernel32")] static extern bool GetSystemPowerStatus(out POWER p);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
        static readonly uint AppBarMsg = RegisterWindowMessage("GlassDesktop.TopBar.AppBar"), TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;

        readonly DispatcherTimer _minute, _settle; readonly BarTween _slide; readonly TranslateTransform _shift = new TranslateTransform();
        TextBlock _app, _title, _date, _time; StackPanel _icons; BarButton _status, _clock;
        NetworkWatcher _network; VolumeWatcher _volume; volatile SpaceReservation _space;
        Native.RECT _bar; double _scale = 1; bool _open, _hidden, _closed; string _iconKey;

        public TopBarWindow(int monitor = 0) : base(false)
        {
            _monitor = monitor; ForegroundSource = () => WindowTracker.FrontOn(monitor); FullScreenSource = () => !BarCall.On(monitor) && (WindowTracker.FullScreenOn(monitor) || GameMode.Active || (Settings.Current.TopBarHides && !_peek));
            Title = "Top bar"; Left = Top = 0; Height = BarHeight; Width = 800; FontSize = Ui.Pt(13);
            _slide = new BarTween(0, Slide);
            _minute = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher); _minute.Tick += (s, e) => Tick();
            _settle = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(150) };
            _settle.Tick += (s, e) => { _settle.Stop(); Relayout(); }; _proof.Tick += (s, e) => { _proof.Stop(); Prove(); };
            Build();
        }

        // ---- lifetime ----
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ((HwndSource)PresentationSource.FromVisual(this)).AddHook(Hook);
            Reserve(); Relayout();
            _network = new NetworkWatcher(Dispatcher, UpdateStatus); _volume = new VolumeWatcher(Dispatcher, UpdateStatus);
            Theme.Changed += OnTheme; Settings.Changed += OnSettings; WindowTracker.Changed += OnTracker;
            SystemEvents.DisplaySettingsChanged += OnDisplay; SystemEvents.TimeChanged += OnTime;
            SystemEvents.PowerModeChanged += OnPower; SystemEvents.UserPreferenceChanged += OnPreference;
            Tick(); Post(OnTracker);
        }
        /// Keeps maximized windows below the bar, unless it hides itself. True when that changed.
        bool Reserve()
        {
            var want = Settings.Current.TopBarReservesSpace && !Settings.Current.TopBarHides; if (want == (_space != null)) return false;
            if (want) _space = new SpaceReservation(Hwnd, AppBarMsg, r => Dispatcher.BeginInvoke(new Action(() => { if (_space != null) PlaceBar(r); }))); else { var old = _space; _space = null; _proof.Stop(); Task.Run(() => old.Release()); }
            return true;
        }
        bool _peek; string _order;
        /// While the bar hides itself: shown for now, because the pointer went to the top edge.
        public void Peek(bool on) { if (_peek == on) return; _peek = on; UpdateFullScreen(); }
        internal bool Peeking => _peek;
        /// Physical pixels.
        internal Native.RECT Area => _bar;
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { base.OnClosing(e); if (!e.Cancel) ReleaseSpace(); }
        protected override void OnClosed(EventArgs e)
        { _proof.Stop();
            _closed = true; ReleaseSpace();
            Theme.Changed -= OnTheme; Settings.Changed -= OnSettings; WindowTracker.Changed -= OnTracker;
            SystemEvents.DisplaySettingsChanged -= OnDisplay; SystemEvents.TimeChanged -= OnTime;
            SystemEvents.PowerModeChanged -= OnPower; SystemEvents.UserPreferenceChanged -= OnPreference;
            _minute.Stop(); _settle.Stop(); _slide.Stop(); _network?.Dispose(); _volume?.Dispose(); Menu_?.Dismiss(false);
            base.OnClosed(e);
        }
        /// Gives the reserved strip back to Windows. For exit and crash handlers: any thread, any number of times. Final for this window.
        public void ReleaseSpace() { try { _space?.Release(); } catch { } }

        // SystemEvents may arrive on another thread.
        void Post(Action a) => Dispatcher.BeginInvoke(new Action(() => { if (!_closed) a(); }));
        void OnDisplay(object s, EventArgs e) => Post(Settle);
        void OnTime(object s, EventArgs e) => Post(() => { TimeZoneInfo.ClearCachedData(); Tick(); });
        void OnPower(object s, PowerModeChangedEventArgs e) => Post(() => { Tick(); if (e.Mode == PowerModes.Resume) { _network?.Refresh(1000); _volume?.Refresh(1000); Settle(); } });
        void OnPreference(object s, UserPreferenceChangedEventArgs e) { if (e.Category == UserPreferenceCategory.Locale) Post(() => { CultureInfo.CurrentCulture.ClearCachedData(); Tick(); }); }
        void OnSettings() { if (_closed) return; if (Reserve()) Relayout(); UpdateFullScreen(); if (_coinsLeft != Settings.Current.CoinsLeft || _order != string.Join(" ", Settings.OrderOf(Settings.Current.TopBarOrder))) Rearrange(); UpdateForeground(); Tick(); }
        readonly System.Collections.Generic.Dictionary<string, FrameworkElement> _places = new System.Collections.Generic.Dictionary<string, FrameworkElement>();
        double At(FrameworkElement e) => e.IsVisible && e.IsDescendantOf(this) ? e.TranslatePoint(new Point(), this).X : double.NaN;
        /// A new order: everything slides over from its old place.
        void Rearrange()
        {
            var was = _places.ToDictionary(p => p.Key, p => At(p.Value)); Build(); UpdateLayout();
            foreach (var p in _places) { double x; p.Value.RenderTransform = null; if (was.TryGetValue(p.Key, out x) && !double.IsNaN(x)) { var now = At(p.Value); if (!double.IsNaN(now)) Ui.Glide(p.Value, x - now, 260); } }
        }
        void OnTheme() { FontSize = Ui.Pt(13); Menu_?.Dismiss(false); Build(); }
        void OnTracker() { UpdateForeground(); UpdateFullScreen(); }
        internal void Refresh() => OnTracker();

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == WM_MOUSEACTIVATE) { handled = true; return new IntPtr(MA_NOACTIVATE); }
            if (msg == 0x1A && w.ToInt64() == 0x2F && _space != null && !_proof.IsEnabled && _proofs == 0) _proof.Start();      // the work area changed
            if ((uint)msg == TaskbarCreated && _space != null) { _space.Forget(); Settle(); }
            else if ((uint)msg == AppBarMsg && _space != null)
            {
                // Never answer from inside the message: the shell may still be in the middle of our own SETPOS.
                handled = true; var code = w.ToInt32();
                if (code == SpaceReservation.ABN_POSCHANGED) Settle();
                else if (code == SpaceReservation.ABN_FULLSCREENAPP) Post(UpdateFullScreen);
            }
            return IntPtr.Zero;
        }

        // ---- geometry ----
        void Settle() { if (_closed) return; _settle.Stop(); _settle.Start(); }
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Post(Relayout); }
        /// While taskbars come and go, Windows sometimes drops our strip without a word. So look whether it is there, and sign up anew if not.
        readonly DispatcherTimer _proof = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; int _proofs;
        void Prove()
        {
            if (_closed || _space == null || _space.Released || _bar.Width == 0) return;
            var i = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MONITORINFO)) };
            if (!Native.GetMonitorInfo(Native.MonitorFromPoint(new Native.POINT { X = _bar.Left + 1, Y = _bar.Top }, 2), ref i) || i.rcWork.Top >= _bar.Bottom) { _proofs = 0; _proof.Interval = TimeSpan.FromSeconds(2); return; }
            if (++_proofs == 5) { Log.Write("app bar: no space kept on monitor " + _monitor + ", trying less often"); _proof.Interval = TimeSpan.FromSeconds(30); }
            _space.Forget(); Relayout(); _proof.Start();
        }
        void Relayout()
        {
            var m = Native.MonitorAt(_monitor, out _scale); var h = (int)Math.Round(BarHeight * _scale);
            if (_space == null || _space.Released) { PlaceBar(new Native.RECT { Left = m.Left, Top = m.Top, Right = m.Right, Bottom = m.Top + h }); return; }
            if (_bar.Width == 0) PlaceBar(new Native.RECT { Left = m.Left, Top = m.Top, Right = m.Right, Bottom = m.Top + h });
            _space.Request(m, h); _proof.Stop(); _proof.Start();       // answers through PlaceBar
        }
        void PlaceBar(Native.RECT r)
        {
            if (_closed || r.Width <= 0) return;
            var moved = !SpaceReservation.Same(r, _bar); _bar = r;
            Place(r.Left, r.Top, r.Width, r.Height); Slide(_slide.Value);
            _title.MaxWidth = r.Width / _scale * .45; _app.MaxWidth = r.Width / _scale * .2;
            if (moved) _space?.MovedNote();
        }
        /// 0 = in place, 1 = fully above the screen edge. The window stays put; glass and content move inside it.
        void Slide(double v) { _shift.Y = -v * BarHeight; SetGlass(0, -v * _bar.Height, _bar.Width, _bar.Height, 0); }

        void UpdateFullScreen()
        {
            var hide = FullScreenSource();
            if (_closed || hide == _hidden) return;
            _hidden = hide;
            if (hide) { Menu_?.Dismiss(false); _slide.To(1, 160, () => { SetTopmost(false); Hide(); }); }
            else { Show(); SetTopmost(true); _slide.To(0, 200); }
        }

        // ---- content ----
        void Build()
        {
            var t = Theme.Current; Foreground = t.InkB;
            _app = Ui.Text("", t.InkB, 13, FontWeights.SemiBold); _title = Ui.Text("", t.SubB, 13); _title.Margin = new Thickness(16, 0, 0, 0);
            _title.HorizontalAlignment = HorizontalAlignment.Left;
            _date = Ui.Text("", t.InkB, 13); _time = Ui.Text("", t.InkB, 13); _time.Margin = new Thickness(12, 0, 0, 0);
            Typography.SetNumeralAlignment(_date, FontNumeralAlignment.Tabular); Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);

            // Each button carries 8 DIP of its own padding, so the margins below add up to the mockup's 16 DIP gaps.
            var pad = new Thickness(8, 0, 8, 0);
            var search = new BarButton(BarIcons.Make("search", 16, t.InkB), 24, pad, false, () => SearchClicked?.Invoke());
            AutomationProperties.SetName(search, "Search");
            _tray = new BarButton(Ui.Icon("down", 16, t.InkB), 24, pad, false, null) { On = _trayOpen, Visibility = _hasTray ? Visibility.Visible : Visibility.Collapsed };
            _tray.Click += (s, e) => { var p = _tray.PointToScreen(new Point(_tray.ActualWidth, 0)); TrayClicked?.Invoke(p.X + 12 * _scale, _bar.Bottom); }; AutomationProperties.SetName(_tray, "Background apps"); _tray.ToolTip = "Background apps";
            _icons = new StackPanel { Orientation = Orientation.Horizontal };
            _status = new BarButton(_icons, 24, pad, false, () => StatusClicked?.Invoke(_bar.Right, _bar.Bottom)) { Margin = new Thickness(8, 0, 8, 0), On = _open };
            var when = new StackPanel { Orientation = Orientation.Horizontal, Children = { _date, _time } };
            _clock = new BarButton(when, 24, pad, false, () => { if (CalendarRequested != null) CalendarRequested(_bar.Right, _bar.Bottom); else OpenCalendar(); });

            foreach (var x in _extras) { (x.Parent as Panel)?.Children.Remove(x); if (x.Parent is Border old) old.Child = null; }      // they outlive the rows they sit in
            var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 8, 0) };
            var order = Settings.OrderOf(Settings.Current.TopBarOrder); _order = string.Join(" ", order);
            var left = Settings.Current.CoinsLeft ? _extras.FirstOrDefault(e => (string)e.Tag == "coins") : null; _coinsLeft = Settings.Current.CoinsLeft;
            _places.Clear(); if (left != null) _places["coins"] = left;
            foreach (var k in order) { if (left != null && k == "coins") continue; var x = k == "search" ? search : k == "tray" ? _tray : k == "status" ? _status : k == "clock" ? _clock : _extras.FirstOrDefault(e => (string)e.Tag == k); if (x != null) { right.Children.Add(x); _places[k] = x; } }
            _status.Margin = new Thickness(right.Children.IndexOf(_status) == 0 ? 0 : 8, 0, 8, 0);
            DockPanel.SetDock(right, Dock.Right); DockPanel.SetDock(_app, Dock.Left); _app.Margin = new Thickness(16, 0, 0, 0);
            // The app, then the prices, then the title of its window.
            var row = new DockPanel { Children = { right, _app } }; if (left != null) { var slot = new Border { Child = left, Padding = new Thickness(8, 0, 0, 0) }; DockPanel.SetDock(slot, Dock.Left); row.Children.Add(slot); _title.Margin = new Thickness(8, 0, 0, 0); } row.Children.Add(_title);
            Content = new Border { Background = t.GlassB, BorderBrush = t.LineB, BorderThickness = new Thickness(0, 0, 0, 1), Child = row, RenderTransform = _shift };

            if (_bar.Width > 0) { _title.MaxWidth = _bar.Width / _scale * .45; _app.MaxWidth = _bar.Width / _scale * .2; }
            _iconKey = null; UpdateForeground(); UpdateStatus(); ShowTime(DateTime.Now);
        }
        bool _coinsLeft; System.Collections.Generic.IList<FrameworkElement> _extras = new FrameworkElement[0];
        /// More things for the right side. Their Tag is their name in Settings.TopBarOrder.
        public void SetExtras(System.Collections.Generic.IList<FrameworkElement> items) { _extras = items; Build(); }
        /// Our calendar instead of the one of Windows; right end and bottom of the clock.
        public Action<double, double> CalendarRequested;
        BarButton _tray; bool _trayOpen, _hasTray;
        public void SetTray(bool available, bool open) { _hasTray = available; _trayOpen = open; _tray.On = open; _tray.Visibility = available ? Visibility.Visible : Visibility.Collapsed; }
        public void SetStatusOpen(bool open) { _open = open; _status.On = open; }

        /// Discord does not hear the user although it looks as if it did, so say it where it is always seen.
        public void SetCallMuted(bool on) { _callMuted = on; UpdateStatus(); }
        bool _callMuted;

        void UpdateForeground()
        {
            string app, title; Describe(ForegroundSource(), out app, out title);
            if (_app.Text != app) _app.Text = app;
            if (_title.Text != title) _title.Text = title;
            _title.Visibility = title.Length == 0 || !Settings.Current.TopBarShowsTitle ? Visibility.Collapsed : Visibility.Visible;
        }
        internal static void Describe(WinInfo w, out string app, out string title)
        {
            title = ""; if (w == null) { app = "Desktop"; return; }
            title = Clean(w.Title); app = Clean(w.AppName);
            if (app.Length == 0) { app = title.Length > 0 ? title : "Desktop"; title = ""; return; }
            if (title.EndsWith(app, StringComparison.CurrentCultureIgnoreCase))
            {
                var rest = title.Substring(0, title.Length - app.Length).TrimEnd();
                if (rest.Length == 0 || rest == "-") title = "";
                else if (rest.EndsWith(" -") || rest.EndsWith(" \u2013") || rest.EndsWith(" \u2014")) title = rest.Substring(0, rest.Length - 2).TrimEnd();
            }
        }
        /// Titles may contain line breaks and invisible marks (Edge puts a zero-width space in its own name).
        static string Clean(string s) => (s ?? "").Replace("\u200B", "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();

        void UpdateStatus()
        {
            var v = _volume?.Current; var net = _network != null && _network.Known ? _network.Kind : NetKind.Wired;
            var netIcon = net == NetKind.Wifi ? "wifi" : net == NetKind.Wired ? "wired" : "offline";
            var volIcon = VolumeIcon(v);
            POWER p; var battery = GetSystemPowerStatus(out p) && (p.Flag & 128) == 0 && p.Percent <= 100 ? p.Percent : -1;

            AutomationProperties.SetName(_status, "Quick panel. " + (net == NetKind.Wifi ? "Wi-Fi" : net == NetKind.Wired ? "Wired network" : "Offline")
                + (v == null ? "" : !v.Device ? ", no sound device" : v.Muted ? ", muted" : ", volume " + v.Percent + "%") + (battery < 0 ? "" : ", battery " + battery + "%" + (p.Ac == 1 ? ", plugged in" : "")) + (_callMuted ? ", Discord microphone muted" : ""));
            var key = netIcon + volIcon + battery + _callMuted; if (key == _iconKey) return; _iconKey = key;
            var ink = Theme.Current.InkB; _icons.Children.Clear();
            if (_callMuted) _icons.Children.Add(Ui.Icon("micoff", 16, ink));
            AddIcon(BarIcons.Make(netIcon, 16, ink), _callMuted ? 12 : 0); AddIcon(BarIcons.Make(volIcon, 16, ink), 12);
            if (battery >= 0) { AddIcon(BarIcons.Make("battery", 16, ink, battery / 100.0), 12); AddIcon(Ui.Text(battery + "%", ink, 13), 6); }
        }
        void AddIcon(FrameworkElement e, double gap) { e.Margin = new Thickness(gap, 0, 0, 0); _icons.Children.Add(e); }
        internal static string VolumeIcon(VolumeWatcher.State v) => v == null ? "vol2" : !v.Device || v.Muted || v.Percent == 0 ? "vol0" : v.Percent < 33 ? "vol1" : "vol2";

        // ---- date and time ----
        void Tick()
        {
            var now = DateTime.Now; ShowTime(now); UpdateStatus();
            _minute.Stop(); _minute.Interval = Settings.Current.ClockSeconds ? TimeSpan.FromMilliseconds(1005 - now.Millisecond) : ToNextMinute(now); _minute.Start();
        }
        /// A few ms past the minute; if the timer still fires early it simply runs again right after.
        internal static TimeSpan ToNextMinute(DateTime now) => TimeSpan.FromTicks(TimeSpan.TicksPerMinute - now.Ticks % TimeSpan.TicksPerMinute + 5 * TimeSpan.TicksPerMillisecond);
        void ShowTime(DateTime now)
        {
            var c = CultureInfo.CurrentCulture; string d = now.ToString(DatePattern(c.DateTimeFormat), c), t = now.ToString(Settings.Current.ClockSeconds ? c.DateTimeFormat.LongTimePattern : c.DateTimeFormat.ShortTimePattern, c);
            if (_date.Text != d) _date.Text = d; if (_time.Text != t) _time.Text = t;
            AutomationProperties.SetName(_clock, now.ToString("D", c) + ", " + t + ". Open notifications and calendar");
        }
        /// Short weekday, day and short month, in the order of the user's own short date.
        internal static string DatePattern(DateTimeFormatInfo f)
        {
            var md = f.MonthDayPattern.Replace("MMMM", "MMM"); string sd = f.ShortDatePattern; int d = sd.IndexOf('d'), m = sd.IndexOf('M');
            if (d >= 0 && m >= 0 && (d < m) != (md.IndexOf('d') < md.IndexOf('M'))) md = d < m ? "d MMM" : "MMM d";
            return "ddd " + md;
        }
        /// Windows' own notification centre with the calendar, through its URI.
        static void OpenCalendar() => Task.Run(() =>
        {
            try { using (Process.Start(new ProcessStartInfo("ms-actioncenter:") { UseShellExecute = true })) { } }
            catch (Exception x) { Log.Write("notification centre: " + x.GetType().Name); }
        });

        // ---- menu ----
        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { base.OnMouseRightButtonUp(e); e.Handled = true; ShowMenu(PointToScreen(e.GetPosition(this)).X); }
        internal Func<System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string, Action>>> MenuExtras;
        internal void ShowMenu(double x)
        {
            Menu_?.Dismiss(false);
            var m = new BarMenu(Math.Min(x, _bar.Right - 1), _bar.Bottom + 4 * _scale, MenuActivates, k => ThemeRequested?.Invoke(k), () => QuitRequested?.Invoke(), MenuToggles?.Invoke(), SettingsRequested == null ? (Action)null : () => SettingsRequested(), TaskManagerRequested == null ? (Action)null : () => TaskManagerRequested(), MenuExtras?.Invoke());
            m.Ended += () => { if (ReferenceEquals(Menu_, m)) Menu_ = null; }; m.Closed += (s, e) => { if (ReferenceEquals(Menu_, m)) Menu_ = null; };
            Menu_ = m; m.Show(); if (MenuActivates) m.Activate();
        }
    }
}
