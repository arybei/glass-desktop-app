using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace GlassDesktop
{
    static class Program
    {
        const string Id = @"Local\GlassDesktop.9b1f";
        static TopBarWindow _bar; static DockWindow _dock; static QuickPanelWindow _panel; static SearchWindow _search; static Hotkey _hotkey; static StartWindow _start; static SettingsWindow _settings; static TrayPanel _tray; static Application _app;

        /// GlassDesktop.exe          start (opens the settings when already running)
        /// GlassDesktop.exe --quit   ask the running copy to close cleanly, and the file explorer with it: updates need the file free
        /// GlassDesktop.exe --files [folder] [--select file]   the file explorer, a process of its own (FilesApp)
        [STAThread]
        static void Main(string[] args)
        {
            int watched;
            if (args.Length == 2 && args[0] == "--watch" && int.TryParse(args[1], out watched)) { Taskbar.Watch(watched); return; }
            if (args.Length > 0 && args[0] == "--files") { FilesApp.Run(args); return; }
            if (args.Contains("--uninstall")) { Environment.ExitCode = Removal.Run(args.Contains("--quiet"), args.Contains("--data"), args.Contains("--alone")); return; }
            bool first, leave = false;
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Id + ".quit"))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, Id + ".show"))
            using (var mutex = new Mutex(true, Id, out first))
            {
                if (args.Contains("--quit")) { if (!first) quit.Set(); leave = true; }
                else
                {
                    if (!first) { AllowSetForegroundWindow(-1); show.Set(); return; }
                    quit.Reset(); show.Reset();
                    Run(quit, show);
                    GC.KeepAlive(mutex);
                }
            }
            if (leave) { FilesApp.Quit(9000); return; }
            if (_ending) ComeBackIfCancelled();
        }
        [System.Runtime.InteropServices.DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);
        static bool _started, _ready; static volatile bool _ending;
        [System.Runtime.InteropServices.DllImport("user32")] static extern int GetSystemMetrics(int i);
        /// WPF closes the app as soon as Windows asks whether it may shut down. If the user then cancels, we are still alive here: start again.
        static void ComeBackIfCancelled()
        {
            for (int i = 0; i < 120; i++) { Thread.Sleep(5000); if (GetSystemMetrics(0x2000) == 0) break; }      // SM_SHUTTINGDOWN
            try { System.Diagnostics.Process.Start(System.Reflection.Assembly.GetExecutingAssembly().Location); } catch (Exception x) { Log.Write("restart: " + x.GetType().Name); }
        }

        static void Run(EventWaitHandle quit, EventWaitHandle show)
        {
            var fresh = !System.IO.File.Exists(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json"));
            Settings.Load();
            System.Net.ServicePointManager.DefaultConnectionLimit = 8; System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log.Write("fatal: " + e.ExceptionObject); ReleaseSpace(); };
            // One failing click must not take the whole desktop layer down; a loop of failures should.
            _app = app; int errors = 0; var since = DateTime.UtcNow;
            app.DispatcherUnhandledException += (s, e) =>
            {
                Log.Write("error: " + e.Exception);
                if (DateTime.UtcNow - since > TimeSpan.FromSeconds(30)) { errors = 0; since = DateTime.UtcNow; }
                if (++errors <= 10 && _started) e.Handled = true;      // before the bar is up there is nothing worth keeping alive
            };
            app.SessionEnding += (s, e) => { _ending = true; ReleaseSpace(); };
            var wait = ThreadPool.RegisterWaitForSingleObject(quit, (s, t) => app.Dispatcher.BeginInvoke(new Action(app.Shutdown)), null, -1, true);

            var wait2 = ThreadPool.RegisterWaitForSingleObject(show, (s, t) => app.Dispatcher.BeginInvoke(new Action(() => { if (_ready) OpenSettings(); })), null, -1, false);
            app.Startup += async (s, e) =>
            {
                Liquid.Quiet = m => { if (GameMode.Active) return true; var at = Native.Monitors().IndexOf(m); return at >= 0 && at < 8 && WindowTracker.FullScreenOn(at) && !BarCall.On(at); };
                Theme.Start(app.Dispatcher, Settings.Current.Theme);
                // First in line: bars and docks ask GameMode when the same news reaches them.
                WindowTracker.Changed += GameMode.Update; Settings.Changed += GameMode.Update;
                WindowTracker.Start(app.Dispatcher);

                _panel = new QuickPanelWindow();
                _tray = new TrayPanel(); _tray.TaskManagerRequested += Taskbar.OpenTaskManager;
                _search = new SearchWindow();
                _search.SettingsRequested += OpenSettings; Commands.All = MyCommands; _start = new StartWindow();
                _start.SearchRequested += text => _search.OpenWith(text);
                _start.SettingsRequested += OpenSettings; _start.OpenChanged += CallBars; BarCall.Changed += () => { foreach (var x in Bars) x.Refresh(); };
                _panel.DiscordMutedChanged += on => { _callMuted = on; foreach (var x in Bars) x.SetCallMuted(on); };
                _panel.OpenChanged += open => { foreach (var x in Bars) x.SetStatusOpen(open && x == _from); };
                _tray.OpenChanged += open => { foreach (var x in Bars) x.SetTray(Taskbar.Hidden, open && x == _from); };
                MakeExtras(); _bar = AddBar(0); _started = true;

                // Alt+Space is an ordinary key combination in games.
                _searchKey = () => { if (WindowTracker.FullScreen && !_search.IsOpen) return; CloseAll(_search); _search.Toggle(); };
                _hotkey = Hotkey.TryRegister(_activeKey = Settings.Current.SearchHotkey, _searchKey);
                if (_hotkey == null)
                {
                    _hotkey = Hotkey.TryRegister(_activeKey = Settings.Current.SearchHotkeyFallback, _searchKey);
                    Log.Write(_hotkey == null ? "no search hotkey available" : "search hotkey taken, using " + Settings.Current.SearchHotkeyFallback);
                }

                try { await AppCatalog.LoadAsync(); } catch (Exception x) { Log.Write("app list: " + x.Message); }
                _dock = AddDock(0); FitMonitors();
                Settings.Changed += FitMonitors; Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (o, m) => app.Dispatcher.BeginInvoke(new Action(FitMonitors));
                ApplyStart(); Settings.Changed += ApplyStart; ApplyExtras(); Settings.Changed += ApplyExtras; ScreenEdges.Corner += AtCorner; ScreenEdges.Looked += PeekBars; ScreenEdges.Update(); Settings.Changed += ScreenEdges.Update; WindowZones.Update(); Settings.Changed += WindowZones.Update; WindowLinks.Start(); WindowStacks.Start(); TradingMode.Begin(); FitWidgets(); Settings.Changed += FitWidgets; GameMode.Changed += FitWidgets; Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (o, m) => app.Dispatcher.BeginInvoke(new Action(() => { foreach (var x in Widgets.Values) x.PutBack(); })); GameMode.Changed += DiscordStatus.Follow; GameMode.Changed += OnGame; if (GameMode.Active) OnGame();
                ApplyTaskbar();       // last, once the dock is there to replace it
                if (Settings.Current.StartWithWindows) Autostart.Set(true);        // also corrects the path after a move
                Log.Write("started, apps " + AppCatalog.All.Count + ", windows " + WindowTracker.Windows.Count); _ready = true; Updates.Found += r => _island.Tell(Island.Mark("M12 4v11M7.500 11l4.500 4.500 4.500-4.500M5 19.500h14"), "Gloop " + Updates.Text(r.Version) + " is ready", "Click to update", Updates.Install, 9000); Updates.Start(); PhoneAudio.Connected += p => _island.Tell(Island.Mark("M8 3h8a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-8a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2zM11 18h2"), "Phone audio", "Plays on this PC now"); PhoneAudio.Start();
                if (fresh) OpenSettings();       // someone new sees at once where everything is set
            };
            app.Exit += (s, e) => ReleaseSpace();
            try { app.Run(); }
            finally
            {
                wait.Unregister(null); wait2.Unregister(null);
                Updates.Stop(); PhoneAudio.Stop(); WindowsKey.Stop(); ScreenEdges.Stop(); TradingMode.Stop(); WindowZones.Stop(); WindowLinks.Stop(); WindowStacks.Stop(); foreach (var x in Widgets.Values.ToList()) x.Close(); Workspaces.Stop(); TrayHost.Stop(); _hotkey?.Dispose(); EndExtras();
                foreach (Window w in new Window[] { _settings, _tray, _start }.Concat(Docks).Concat(Bars).Concat(new Window[] { _panel, _search }).ToList()) { try { w?.Close(); } catch (Exception x) { Log.Write("close: " + x.Message); } }
                WindowTracker.Stop(); DockHost.FlushSaves(); Settings.Flush();
            }
        }

        // ---- one bar and one dock per monitor; number 0 is the primary one
        static readonly System.Collections.Generic.List<TopBarWindow> Bars = new System.Collections.Generic.List<TopBarWindow>(); static readonly System.Collections.Generic.List<DockWindow> Docks = new System.Collections.Generic.List<DockWindow>();
        static TopBarWindow _from; static bool _callMuted;
        /// Before one of our panels opens: only one is open at a time.
        /// What the user works in (settings, notes, lists of windows and shortcuts) stays, unless everything has to go.
        static void CloseAll(Window except = null, bool everything = false)
        {
            if (except != _panel || except == null) _panel.Dismiss(); if (except != _tray || except == null) _tray.Dismiss(); if (except != _search || except == null) _search.Dismiss(); if (except != _start || except == null) _start.Dismiss();
            if (everything) { _settings?.Close(); _look.Shut(); foreach (var x in new ToolWindow[] { _notes, _links, _stacks, _sheet, _recent, _today, _time, _alert, _phone, _codes }) x.Dismiss(); }
            foreach (var x in new BarPanel[] { _songPanel, _weatherPanel, _calendar, _walletPanel, _limits }) if (x != except) x.Dismiss();
            foreach (var x in new ToolWindow[] { _clipWindow, _shotMenu, _folderPopup, _group }) if (x != except) x.Dismiss();
            _previews.Dismiss(); _arrange.Dismiss(); if (_overview.IsOpen) _overview.Dismiss();
        }
        static void CloseMenus<T>() where T : Window { foreach (var x in _app.Windows.OfType<T>().ToList()) { var d = x as DockMenu; if (d != null) d.Dismiss(true); var b = x as BarMenu; if (b != null) b.Dismiss(true); } }
        static TopBarWindow AddBar(int monitor)
        {
            var bar = new TopBarWindow(monitor); Bars.Add(bar);
            bar.SearchClicked += () => { CloseAll(_search); _search.Toggle(); };
            bar.StatusClicked += (right, bottom) => { _from = bar; CloseAll(_panel); _panel.Toggle(right, bottom); };
            bar.TrayClicked += (right, bottom) => { _from = bar; CloseAll(_tray); _tray.Toggle(right, bottom); };
            bar.TaskManagerRequested += Taskbar.OpenTaskManager; bar.SettingsRequested += OpenSettings; bar.ThemeRequested += SetTheme; bar.QuitRequested += _app.Shutdown;
            bar.MenuExtras = () => Workspaces.All.Take(6).Select(w => new System.Collections.Generic.KeyValuePair<string, Action>("Open " + w.Name, () => OpenWorkspace(w)));
            bar.MenuToggles = () => new[] { new MenuToggle { Text = "Show Windows taskbar", On = !Taskbar.Hidden, Set = on => SetTaskbar(!on) } };
            // The bar never takes focus either, so menus do not notice a click on it.
            bar.PreviewMouseDown += (o, m) => CloseMenus<DockMenu>();
            bar.CalendarRequested = (right, bottom) => { CloseAll(_calendar); _calendar.Toggle(right, bottom); }; Shelf.Attach(bar); FillBar(bar);
            bar.Show(); bar.SetTray(Taskbar.Hidden, false); bar.SetCallMuted(_callMuted); return bar;
        }
        static DockWindow AddDock(int monitor)
        {
            var dock = new DockWindow(monitor); Docks.Add(dock);
            dock.SettingsRequested = OpenSettings; dock.TaskManagerRequested = Taskbar.OpenTaskManager; dock.StartRequested = _ownStart ? ToggleStart : (Action)null;
            // The dock never takes focus, so a click on it has to close open panels itself.
            dock.PreviewMouseDown += (o, m) => { CloseAll(dock.OverStart ? _start : null); CloseMenus<BarMenu>(); };
            dock.AddFolderRequested = AddFolder;
            dock.FolderRequested = (path, x, y) =>
            {
                if (path == _lastFolder && unchecked(Environment.TickCount - _folderPopup.ClosedAt) < 300) return;      // this very click closed it
                _lastFolder = path; _folderPopup.ShowFor(path, x, y);
            };
            dock.GroupRequested = (pin, x, y) => { if (pin == _lastFolder && unchecked(Environment.TickCount - _group.ClosedAt) < 300) return; _lastFolder = pin; _group.ShowFor(pin, x, y); };
            dock.PreviewRequested = (windows, x, y) => { if (!_folderPopup.IsOpen && !_group.IsOpen && !_arrange.IsOpen) _previews.ShowFor(windows, x, y); };
            dock.PreviewLeft = now => { if (now) _previews.Dismiss(); else _previews.HideSoon(); };
            dock.ArrangeRequested = (h, x, y) => { _previews.Dismiss(); _arrange.ShowFor(h, x, y); }; dock.LinkRequested = OpenLinks; dock.StackRequested = OpenStacks; dock.VolumeRequested = (exe, name, by, tell) => (_wheel ?? (_wheel = new DockVolume())).Turn(exe, name, by, tell);
            dock.Show(); return dock;
        }
        /// Adds or removes bars and docks after a monitor or the setting changed.
        static void FitMonitors()
        {
            if (_ending) return; var want = Settings.Current.SecondMonitor ? Math.Min(8, Native.Monitors().Count) : 1;
            while (Bars.Count > want) { var b = Bars[Bars.Count - 1]; Bars.Remove(b); Empty(b); b.Close(); } while (Docks.Count > want) { var d = Docks[Docks.Count - 1]; Docks.Remove(d); d.Close(); }
            while (Bars.Count < want) AddBar(Bars.Count); while (Docks.Count < want) AddDock(Docks.Count);
        }

        // ---- everything that hangs from the bar and the dock, one of each for all monitors
        static SongPanel _songPanel; static WeatherPanel _weatherPanel; static CalendarPanel _calendar; static ClipboardHistory _clips; static ClipboardWindow _clipWindow; static ScreenshotTool _shots; static ScreenshotMenu _shotMenu;
        static FolderPopup _folderPopup; static VolumePopup _volumePopup; static WindowPreviews _previews; static ArrangeMenu _arrange; static LinkMenu _links; static Overview _overview; static string _lastFolder; static QuickLook _look; static AppSwitcher _switcher; static NotesWindow _notes; static RecordTool _record; static GroupPopup _group; static bool _lookOn, _tabOn;
        static AudioService _keyVolume; static VolumeState _level = new VolumeState(); static string _barItems; static bool _volumeOn;
        static readonly System.Collections.Generic.Dictionary<TopBarWindow, System.Collections.Generic.List<BarItem>> Items = new System.Collections.Generic.Dictionary<TopBarWindow, System.Collections.Generic.List<BarItem>>();
        static Island _island; static FloatingLyrics _float; static ShelfWindow _shelf; static CoinChart _chart; static CoinCard _card; static LinkMenu _stacks; static DockVolume _wheel; static Downloads _loads;
        static void MakeNew()
        {
            _island = new Island(); _float = new FloatingLyrics(); _shelf = new ShelfWindow(); CoinItem.Chart = _chart = new CoinChart(); _card = new CoinCard(); _stacks = new LinkMenu(true); _sheet = new KeySheet(); _recent = new RecentCoins(); _recent.Chosen += _card.Show; _card.RecentRequested += OpenRecent; _limits = new LimitsPanel(); _walletPanel = new WalletPanel(); _walletPanel.Chosen += _card.Show; _walletPanel.SettingsRequested += () => OpenPage("Coins"); _sheet.ChangeRequested += () => OpenPage("Shortcuts"); Keys.PausedChanged += BindKeys; SongWatch.Island = _island; SongWatch.Open = () => { var i = Items.Count > 0 && Items.ContainsKey(_bar) ? Items[_bar].OfType<SongItem>().FirstOrDefault() : null; if (i == null) return; CloseAll(_songPanel); i.Anchor(_songPanel.Toggle); };
            Clips.Caught += () => _island.Tell(Island.Mark(Clips.Icon), "Clip caught", null, null, 1600); Clips.Finished += f => { if (f != null && (GameMode.Active || WindowTracker.FullScreen)) System.Media.SystemSounds.Asterisk.Play(); _shots.ShowRecording(f); };
            _record.Started += () => _island.Tell(Island.Dot(), "Recording", null, null, 1800, true); MakeDaily(); TradingMode.Open = OpenWorkspace; TradingMode.Turned = on => _island.Tell(Island.Mark(SpaceIcon, 18), on ? "Trading mode on" : "Trading mode off", null, null, 1800);
        }
        static TodayWindow _today; static ScreenTimeWindow _time; static AlertWindow _alert; static PhoneWindow _phone;
        static CodesWindow _codes; static void OpenCodes() { CloseAll(_codes); _codes.Toggle(); }
        static void OpenPhone() { CloseAll(_phone); _phone.Toggle(); }
        static void OpenToday() { CloseAll(_today); _today.Toggle(); }
        static void OpenTime() { CloseAll(_time); _time.Toggle(); }
        static void MakeDaily()
        {
            _today = new TodayWindow { NotesRequested = OpenNotes }; _time = new ScreenTimeWindow(); _alert = new AlertWindow(); _phone = new PhoneWindow(); _codes = new CodesWindow(); LoginCodes.Tell = (code, sub, click, ms) => _island.Tell(Island.Mark(LoginCodes.Icon), code, sub, click, ms, true); PhoneLink.Tell = (icon, head, sub, click) => _island.Tell(Island.Mark(icon), head, sub, click, 4000); CoinItem.AlertRequested = _alert.Open; Batteries.Warn = b => _island.Tell(Island.Mark("M5 8h11a2 2 0 0 1 2 2v4a2 2 0 0 1 -2 2h-11a2 2 0 0 1 -2 -2v-4a2 2 0 0 1 2 -2zM21 11v2"), b.Name + " battery is low", b.Level + "% left", null, 6000); CoinAlerts.Open = c => _card.Show(c.Id); Alarm.Start(); Reminders.Start(); CoinAlerts.Start();
            ClaudeWatch.Tell = (icon, head, sub) => _island.Tell(Island.Mark(icon), head, sub, ClaudeWatch.Go, 5000, true);
            SearchWindow.Reminded = r => _island.Tell(Island.Mark(Alarm.Bell), r.Text, "Reminder " + ReminderText.When(r.Due, DateTime.Now)); _shots.TextRead += (head, sub) => _island.Tell(Island.Mark(ToolIcons.Text), head, sub, null, 3200, true);
        }
        static void EndDaily() { Clips.Stop(); MessagePill.End(); DiscordStatus.Stop(); ClaudeWatch.Stop(); Attention.Stop(); MailWatch.Stop(); NoticeWatch.Stop(); FilesLink.Stop(); PhoneLink.Stop(); BluetoothSound.Stop(); Batteries.Stop(); AppMenus.Forget(); TodayWindow.StopWatching(); ScreenTime.Stop(); CoinAlerts.Stop(); Reminders.Stop(); Alarm.Stop(); foreach (var w in new Window[] { _today, _time, _alert, _phone, _codes }) w?.Close(); }
        static void FollowNew()
        {
            Clips.Follow(); ScreenTime.Follow(); DiscordStatus.Follow(); ClaudeWatch.Follow(); Attention.Follow(); PhoneLink.Follow(); FilesLink.Follow(Settings.Current.Files); MailWatch.Follow(); NoticeWatch.Follow(); Batteries.Follow(); TodayWindow.Follow(_today.Open); var s = Settings.Current; BindKeys(); _float.Follow(); _card.Follow(); SongWatch.Follow(); if (!s.DropShelf && _shelf.IsOpen) _shelf.Dismiss();
            var want = (s.DockDownloads || s.Island) && !GameMode.Active; if (want == (_loads != null)) return; if (!want) { _loads.Dispose(); _loads = null; Ring(false); return; }
            _loads = new Downloads(); _loads.Busy += on => _app.Dispatcher.BeginInvoke(new Action(() => Ring(on))); _loads.Finished += file => _app.Dispatcher.BeginInvoke(new Action(() => _island.Tell(Island.Mark("M12 4v11M7.500 11l4.500 4.500 4.500-4.500M5 19.500h14"), "Download finished", System.IO.Path.GetFileName(file), () => FilesApp.Reveal(file))));
        }
        static void Ring(bool on) { DockWindow.Downloading = on && Settings.Current.DockDownloads; foreach (var d in Docks) d.ShowDownloads(); }
        static void OpenStacks(IntPtr first) { CloseAll(_stacks); _stacks.Toggle(first); }
        static void MakeExtras()
        {
            _songPanel = new SongPanel(); _weatherPanel = new WeatherPanel(); _calendar = new CalendarPanel(); _clips = new ClipboardHistory(); _clipWindow = new ClipboardWindow(_clips); _clipWindow.PasteRequested += WindowsKey.Paste;
            _shots = new ScreenshotTool(); _shotMenu = new ScreenshotMenu(_shots, _record = new RecordTool()); _folderPopup = new FolderPopup(); _volumePopup = new VolumePopup(); _previews = new WindowPreviews(); _arrange = new ArrangeMenu(); _links = new LinkMenu(); _overview = new Overview();
            _panel.ScreenshotRequested += (right, top) => { CloseAll(_shotMenu); _shotMenu.ShowAt(right, top); };
            _look = new QuickLook(); _switcher = new AppSwitcher(); _notes = new NotesWindow(); _group = new GroupPopup { Change = c => { if (Docks.Count > 0) Docks[0].ChangeGroups(c); } }; _record.Finished += _shots.ShowRecording; KeyTaps.LookClose = _look.Shut; KeyTaps.SwitchMove = _switcher.Move_; KeyTaps.SwitchEnd = _switcher.End; KeyTaps.SwitchClose = _switcher.CloseChosen;
            _keyVolume = new AudioService(); _keyVolume.Changed += v => _app.Dispatcher.BeginInvoke(new Action(() => _level = v)); _barItems = BarItems(); MakeNew();
        }
        static string BarItems() { var s = Settings.Current; return (s.TopBarSong ? "s" : "") + (s.TopBarStats ? "c" : "") + (s.TopBarWeather ? "w" : "") + (CoinService.Chosen.Count > 0 ? "k" : "") + (Wallet.All.Count > 0 ? "a" : "") + (s.DropShelf ? "d" : "") + (s.TopBarLimits ? "l" : "") + (s.TopBarSensors ? "m" : ""); }
        static void FillBar(TopBarWindow bar)
        {
            Empty(bar); var list = Items[bar] = new System.Collections.Generic.List<BarItem>(); var s = Settings.Current;
            if (s.TopBarSong) { var i = new SongItem { Tag = "song" }; i.Clicked += (right, bottom) => { CloseAll(_songPanel); _songPanel.Toggle(right, bottom); }; list.Add(i); }
            if (s.TopBarStats) { var i = new StatsItem { Tag = "stats" }; i.Clicked += Taskbar.OpenTaskManager; list.Add(i); }
            if (s.TopBarLimits) { var i = new LimitsItem { Tag = "limits" }; i.Clicked += (right, bottom) => { CloseAll(_limits); _limits.Toggle(right, bottom); }; list.Add(i); }
            if (s.TopBarSensors) list.Add(new SensorItem { Tag = "sensors" });
            if (CoinService.Chosen.Count > 0) { var i = new CoinItem { Tag = "coins" }; i.Clicked += () => OpenPage("Coins"); list.Add(i); }
            if (Wallet.All.Count > 0) { var i = new WalletItem { Tag = "wallet" }; i.SettingsRequested += () => OpenPage("Coins"); i.Clicked += (right, bottom) => { CloseAll(_walletPanel); _walletPanel.Toggle(right, bottom); }; list.Add(i); }
            if (s.TopBarWeather) { var i = new WeatherItem { Tag = "weather" }; i.Clicked += (right, bottom) => { CloseAll(_weatherPanel); _weatherPanel.Toggle(right, bottom); }; list.Add(i); }
            if (s.DropShelf) { var i = new ShelfItem { Tag = "shelf" }; i.Clicked += () => _shelf.Toggle(bar.Area); list.Add(i); }
            bar.SetExtras(list.Cast<FrameworkElement>().ToList());
        }
        static void Empty(TopBarWindow bar) { System.Collections.Generic.List<BarItem> old; if (!Items.TryGetValue(bar, out old)) return; Items.Remove(bar); bar.SetExtras(new FrameworkElement[0]); foreach (var i in old) i.Dispose(); }
        static void ApplyExtras()
        {
            var s = Settings.Current; var items = BarItems(); if (items != _barItems) { _barItems = items; foreach (var b in Bars) FillBar(b); }
            if (s.OwnVolumePopup != _volumeOn) { _volumeOn = s.OwnVolumePopup; if (_volumeOn) _keyVolume.Start(); else _keyVolume.Stop(); }
            if (!s.FastFileSearch) FastFiles.Update(false); else if (!GameMode.Active) FastFiles.Update(true);
            FollowNew();
        }
        static readonly System.Collections.Generic.Dictionary<string, Hotkey> Held = new System.Collections.Generic.Dictionary<string, Hotkey>(); static readonly System.Collections.Generic.Dictionary<string, string> Combos = new System.Collections.Generic.Dictionary<string, string>(); static KeySheet _sheet;
        static Action KeyAction(string id)
        {
            switch (id)
            {
                case "clip": return Clips.Save; case "clipboard": return () => { CloseAll(_clipWindow); _clipWindow.Toggle(); }; case "notes": return OpenNotes; case "text": return _shots.ReadText; case "today": return OpenToday; case "overview": return ToggleOverview; case "trading": return TradingMode.Toggle; case "keys": return OpenSheet; case "recent": return OpenRecent;
                case "stack": return () => OpenStacks(WindowTracker.Windows.Count > 0 ? WindowTracker.Windows[0].Handle : IntPtr.Zero); default: return () => { Settings.Current.FloatLyrics = !Settings.Current.FloatLyrics; Settings.Apply(); };
            }
        }
        static RecentCoins _recent; static WalletPanel _walletPanel; static LimitsPanel _limits;
        static void OpenRecent() { CloseAll(_recent); _recent.Toggle(); }
        static void OpenSheet() { CloseAll(_sheet); _sheet.Toggle(); }
        /// All old ones go before any new one comes: two may have traded places.
        static void BindKeys()
        {
            var changed = Keys.All.Where(k => { string was; Combos.TryGetValue(k.Id, out was); return was != Keys.Active(k); }).ToList();
            foreach (var k in changed) { Hotkey h; if (Held.TryGetValue(k.Id, out h)) h?.Dispose(); Held.Remove(k.Id); Combos[k.Id] = Keys.Active(k); } foreach (var k in changed) { Hotkey h = null; Bind(ref h, Combos[k.Id], KeyAction(k.Id), k.Always); if (h != null) Held[k.Id] = h; }
        }
        static void Bind(ref Hotkey key, string combo, Action run, bool always = false)
        {
            if (string.IsNullOrWhiteSpace(combo)) return;
            key = Hotkey.TryRegister(combo, () => { if (always || !WindowTracker.FullScreen) run(); }); if (key == null) Log.Write("shortcut taken: " + combo);
        }
        static void VolumeKey(int step)
        {
            if (!_level.Available) return; var v = _level; bool muted = step == 0 ? !v.Muted : step < 0 && v.Muted; var level = Math.Max(0, Math.Min(100, v.Level + 2 * step));
            _level = new VolumeState { Available = true, Device = v.Device, DeviceFull = v.DeviceFull, Level = level, Muted = muted };
            if (muted != v.Muted) _keyVolume.SetMuted(muted); if (level != v.Level) _keyVolume.SetLevel(level); _volumePopup.Show(level, muted);
        }
        static void ToggleOverview() { if (_overview.IsOpen) { _overview.Dismiss(); return; } CloseAll(); _overview.Toggle(); }
        /// A game came to the front or left it.
        static void OnGame()
        {
            if (GameMode.Active) { CloseAll(null, true); _hotkey?.Dispose(); _hotkey = null; } else if (_hotkey == null && _activeKey != null) _hotkey = Hotkey.TryRegister(_activeKey, _searchKey);
            ApplyStart(); ApplyExtras(); ScreenEdges.Update(); WindowZones.Update();
        }
        [System.Runtime.InteropServices.DllImport("user32")] static extern bool LockWorkStation();
        static void AtCorner(int k)
        {
            if (GameMode.Active || WindowTracker.FullScreen) return;
            switch (Settings.CornerAt(k)) { case "overview": ToggleOverview(); break; case "desktop": if (Settings.Current.OwnShowDesktop) Desk(); else { CloseAll(); WindowsKey.Press(0x44); } break; case "lock": CloseAll(); LockWorkStation(); break; }
        }
        static readonly System.Collections.Generic.Dictionary<TopBarWindow, int> Waiting = new System.Collections.Generic.Dictionary<TopBarWindow, int>();
        /// The bar that hides itself comes when the pointer rests at the top edge, and leaves half a second after the pointer and its panels have.
        static void PeekBars(Native.POINT p)
        {
            if (!Settings.Current.TopBarHides) return;
            var busy = PanelOpen;
            foreach (var b in Bars)
            {
                var a = b.Area; if (a.Width == 0) continue; int n; Waiting.TryGetValue(b, out n); var over = p.X >= a.Left && p.X < a.Right && p.Y >= a.Top && p.Y < (b.Peeking ? a.Bottom + 6 : a.Top + 2);
                if (over == b.Peeking || (b.Peeking && (busy || b.Menu_ != null))) { Waiting[b] = 0; continue; }
                Waiting[b] = ++n; if (n >= (b.Peeking ? 5 : 2)) { Waiting[b] = 0; b.Peek(!b.Peeking); }
            }
        }
        static DispatcherTimer _called;
        /// They come with Start and leave when neither Start nor anything opened from them is in use and the pointer has gone.
        static void CallBars(bool open)
        {
            if (_called == null) { _called = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; _called.Tick += (s, e) => EndCall(); }
            if (open) { _called.Stop(); if (Settings.Current.StartShowsBars && !GameMode.Active) BarCall.Set(Native.Monitors().IndexOf(_start.Screen)); return; }
            if (BarCall.Any) { _called.Start(); _app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(EndCall)); }      // a click on the bar closes Start first and then opens a panel
        }
        static void EndCall()
        {
            if (!BarCall.Any) { _called.Stop(); return; } if (_start.IsOpen) return; Native.POINT p; Native.GetCursorPos(out p);
            if (!GameMode.Active && (PanelOpen || _previews.IsOpen || _folderPopup.IsOpen || _group.IsOpen || _arrange.IsOpen || Docks.Any(d => d.InUse) || Bars.Any(b => b.Menu_ != null || p.X >= b.Area.Left && p.X < b.Area.Right && p.Y >= b.Area.Top && p.Y < b.Area.Bottom + 6 && BarCall.On(Native.Monitors().IndexOf(b.Screen))))) return;
            _called.Stop(); BarCall.Set(-1);
        }
        static bool PanelOpen => _panel.IsOpen || _tray.IsOpen || _songPanel.IsOpen || _weatherPanel.IsOpen || _calendar.IsOpen || _walletPanel.IsOpen || _limits.IsOpen || _search.IsOpen || _shotMenu.IsOpen;
        static void OpenWorkspace(Workspace w) { CloseAll(); Workspaces.Open(w); }
        /// What the search can do besides opening things.
        static System.Collections.Generic.IEnumerable<Command> MyCommands()
        {
            if (Settings.Current.QuickNotes) yield return new Command { Id = "notes", Name = "Quick notes", Info = Shortcut.Show(Settings.Current.NotesHotkey), Icon = ToolIcons.Text, Words = new[] { "notes", "memo" }, Run = OpenNotes };
            if (Settings.Current.TradingKey) yield return new Command { Id = "trading", Name = TradingMode.On ? "Turn trading mode off" : "Trading mode", Info = Shortcut.Show(Settings.Current.TradingHotkey), Icon = SpaceIcon, Words = new[] { "axiom", "j7", "mute" }, Run = TradingMode.Toggle };
            foreach (var p in PhoneAudio.All) { var one = p; yield return new Command { Id = "phone" + p.Id.GetHashCode(), Name = PhoneAudio.IsOn(p) ? "Turn phone audio off" : "Phone audio", Info = p.Name, Icon = ToolIcons.Window, Words = new[] { "phone", "iphone", "android", "bluetooth", "speaker", "sound" }, Run = () => PhoneAudio.Set(one, !PhoneAudio.IsOn(one)) }; }
            if (FilesApp.On)
            {
                var open = WindowTracker.Windows.FirstOrDefault(w => FilesApp.Is(w.AppId));
                yield return new Command { Id = "files", Name = FilesApp.Title, Info = "Win + E", Icon = FilesApp.Icon, Words = open == null ? new[] { "explorer", "folders", "new", "window" } : new[] { "explorer", "folders" }, Run = () => { if (open != null) WindowTracker.Activate(open.Handle); else FilesApp.Open(null); } };
                if (open != null) yield return new Command { Id = "files-new", Name = "New files window", Info = "Win + E", Icon = FilesApp.Icon, Words = new[] { "explorer", "folders" }, Run = OpenFiles };
            }
            yield return new Command { Id = "text", Name = "Copy text from the screen", Info = Shortcut.Show(Settings.Current.TextHotkey), Icon = ToolIcons.Text, Words = new[] { "ocr", "read", "recognize" }, Run = _shots.ReadText };
            yield return new Command { Id = "today", Name = "Today", Info = "Weather, reminders, coins", Icon = Alarm.Bell, Words = new[] { "reminders", "timers", "glance", "day" }, Run = OpenToday };
            if (LoginCodes.Last != null) yield return new Command { Id = "copy-code", Name = "Copy login code", Info = LoginCodes.Last, Icon = LoginCodes.Icon, Words = new[] { "code", "otp", "sms" }, Run = LoginCodes.CopyLast };
            yield return new Command { Id = "login-codes", Name = "Login codes", Info = "From SMS and email", Icon = LoginCodes.Icon, Words = new[] { "otp", "sms", "mail", "2fa" }, Run = OpenCodes };
            yield return new Command { Id = "iphone", Name = "iPhone", Info = PhoneLink.Paired ? "Send files and text" : "Connect the app", Icon = PhoneLink.Icon, Words = new[] { "phone", "send", "pair", "airdrop" }, Run = OpenPhone };
            yield return new Command { Id = "time", Name = "Screen time", Info = "Time per app", Icon = "M4 12a8 8 0 1 0 16 0a8 8 0 1 0 -16 0zM12 8v4.500l3 1.500", Words = new[] { "usage", "hours" }, Run = OpenTime };
            yield return new Command { Id = "recent", Name = "Recent coins", Info = "Coins you copied", Icon = ToolIcons.Text, Words = new[] { "copied", "address", "history", "tokens" }, Run = OpenRecent };
            yield return new Command { Id = "keys", Name = "Shortcuts", Info = Shortcut.Show(Settings.Current.ShortcutsHotkey), Icon = ToolIcons.Text, Words = new[] { "keyboard", "keys", "hotkeys", "help" }, Run = OpenSheet };
            yield return new Command { Id = "stack", Name = "Stack windows", Info = "Tabs in one place", Icon = ToolIcons.Window, Words = new[] { "tabs", "group" }, Run = () => OpenStacks(WindowTracker.Windows.Count > 0 ? WindowTracker.Windows[0].Handle : IntPtr.Zero) };
            yield return new Command { Id = "link", Name = "Link windows", Info = "Open them together", Icon = ToolIcons.Window, Words = new[] { "together", "snap", "group" }, Run = () => OpenLinks(WindowTracker.Windows.Count > 0 ? WindowTracker.Windows[0].Handle : IntPtr.Zero) };
            foreach (var page in SettingsWindow.PageNames) { var to = page; yield return new Command { Id = "settings:" + page, Name = page + " settings", Info = "Settings", Icon = "M4 8h9M17 8h3M4 16h3M11 16h9M13 8a2 2 0 1 0 4 0a2 2 0 1 0 -4 0zM7 16a2 2 0 1 0 4 0a2 2 0 1 0 -4 0z", Words = new[] { "settings" }, Run = () => OpenPage(to) }; }
            if (Clips.On) yield return new Command { Id = "clip", Name = "Save a clip", Info = Shortcut.Show(Settings.Current.ClipHotkey), Icon = Clips.Icon, Words = new[] { "record", "replay", "medal", "recording" }, Run = Clips.Save };
            if (_record.IsOn) yield return new Command { Id = "stop", Name = "Stop recording", Info = "Screen recording", Icon = "M7 7h10v10H7z", Words = new[] { "record" }, Run = _record.Stop };
            else foreach (var k in new[] { ShotKind.Area, ShotKind.Window, ShotKind.Screen }) { var kind = k; yield return new Command { Id = "record" + k, Name = k == ShotKind.Area ? "Record an area" : k == ShotKind.Window ? "Record a window" : "Record the screen", Info = "Screen recording", Icon = ToolIcons.Window, Words = new[] { "recording" }, Run = () => _shots.Choose(kind, r => _record.Start(kind, r)) }; }
            foreach (var w in Workspaces.All) { var one = w; yield return new Command { Id = "space:" + w.Name, Name = w.Name, Info = "Workspace", Icon = SpaceIcon, Words = new[] { "workspace" }, Run = () => OpenWorkspace(one) }; }
        }
        internal const string SpaceIcon = "M4 5h7v14H4zM14 5h6v6h-6zM14 14h6v5h-6z";
        static bool LoadSetup(string file)
        {
            var next = Settings.ReadFrom(file); if (next == null) return false; Settings.Replace(next);
            Theme.SetMode(next.Theme); Theme.Restyle(); if (!Autostart.Set(next.StartWithWindows)) next.StartWithWindows = false;
            _hotkey?.Dispose(); var key = Hotkey.TryRegister(next.SearchHotkey, _searchKey); if (key != null) _activeKey = next.SearchHotkey; else if (_activeKey != null) key = Hotkey.TryRegister(_activeKey, _searchKey); _hotkey = key;
            ApplyTaskbar(); Settings.Apply(); return true;
        }
        static void AddFolder()
        {
            CloseAll(); var path = FolderPicker.Ask("Choose a folder for the dock", _settings == null ? IntPtr.Zero : new System.Windows.Interop.WindowInteropHelper(_settings).Handle); if (path == null) return;
            var now = Settings.Current.DockFolders ?? new System.Collections.Generic.List<string>(); if (now.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
            Settings.Current.DockFolders = now.Concat(new[] { path }).ToList(); Settings.Apply();
        }
        static void EndExtras()
        {
            FastFiles.Stop(); if (_clips == null) return; EndDaily(); SongWatch.Stop(); _loads?.Dispose(); foreach (var k in Held.Values) k.Dispose(); Held.Clear(); CoinItem.Chart = null; foreach (var w in new Window[] { _island, _float, _shelf, _chart, _card, _stacks, _sheet, _recent, _walletPanel }) try { w.Close(); } catch (Exception x) { Log.Write("close: " + x.Message); } if (_overview.IsOpen) _overview.Dismiss(); foreach (var b in Bars) Empty(b);
            foreach (var w in new Window[] { _songPanel, _weatherPanel, _calendar, _limits, _clipWindow, _shotMenu, _folderPopup, _volumePopup, _previews, _arrange, _look, _switcher, _notes, _group, _links }) try { w.Close(); } catch (Exception x) { Log.Write("close: " + x.Message); }
            _record.Dispose(); _shots.Dispose(); _clips.Dispose(); _keyVolume.Stop();
        }

        static Action _searchKey; static string _activeKey;
        static void ToggleStart() { CloseAll(_start); _start.Toggle(); }
        static bool _ownStart, _ownVolume, _quiet;
        /// Our Start menu or the one of Windows, for the Windows key and the dock's button.
        static void ApplyStart()
        {
            bool own = Settings.Current.WindowsKeyOpensStart, volume = Settings.Current.OwnVolumePopup; var quiet = GameMode.Active; bool look = Settings.Current.QuickLook, tab = Settings.Current.GlassAltTab, desk = Settings.Current.OwnShowDesktop, files = Settings.Current.Files;
            if (own == _ownStart && volume == _ownVolume && quiet == _quiet && look == _lookOn && tab == _tabOn && desk == _deskOn && files == _filesOn) return; _filesOn = files; KeyTaps.Files = files && !quiet ? OpenFiles : (Action)null; _deskOn = desk; KeyTaps.Desk = desk && !quiet ? Desk : (Action)null; if (!desk) ShowDesktop.Forget(); _lookOn = look; _tabOn = tab; KeyTaps.Look = look && !quiet ? _look.Toggle : (Action)null; KeyTaps.SwitchStep = tab && !quiet ? Switch : (Action<int>)null; if (quiet) { _look.Shut(); _switcher.End(false); } _ownStart = own; _ownVolume = volume; _quiet = quiet;
            WindowsKey.Listen(_app.Dispatcher, own && !quiet ? ToggleStart : (Action)null, volume && !quiet ? VolumeKey : (Action<int>)null); if (!own) _start.Dismiss();
            foreach (var d in Docks) d.StartRequested = own ? ToggleStart : (Action)null;
        }
        static void OpenLinks(IntPtr first) { CloseAll(_links); _links.Toggle(first); }
        static readonly System.Collections.Generic.Dictionary<string, DesktopWidget> Widgets = new System.Collections.Generic.Dictionary<string, DesktopWidget>();
        /// The widgets the user switched on, and none while a game is in front.
        static void FitWidgets()
        {
            if (_ending) return; var want = GameMode.Active ? new System.Collections.Generic.List<WidgetSpot>() : DesktopWidget.Chosen;
            foreach (var k in Widgets.Keys.Where(k => want.All(w => w.Kind != k)).ToList()) { var w = Widgets[k]; Widgets.Remove(k); w.Close(); }
            foreach (var w in want) if (!Widgets.ContainsKey(w.Kind)) { var x = DesktopWidget.Make(w.Kind); if (x == null) continue; Widgets[w.Kind] = x; x.SettingsRequested += () => OpenPage("Widgets"); x.OpenRequested += OpenFromWidget; x.Begin(); } else Widgets[w.Kind].Follow();
        }
        static void OpenFromWidget(string kind) { if (kind == "note") OpenNotes(); else if (kind == "coins") OpenPage("Coins"); else if (kind == "stats") Taskbar.OpenTaskManager(); }
        static void OpenPage(string page) { OpenSettings(); _settings.GoTo(page); }
        static void OpenNotes() { CloseAll(_notes); _notes.Toggle(); }
        static bool _deskOn, _filesOn;
        static void OpenFiles() { CloseAll(_settings); FilesApp.Open(null); }
        static void Desk() { CloseAll(_settings); ShowDesktop.Toggle(); }
        static void Switch(int by) { if (!_switcher.IsOpen) CloseAll(_settings); _switcher.Step(by); }
        static void SetTheme(string mode) { Theme.SetMode(mode); Settings.Current.Theme = Theme.Mode; Settings.Apply(); }
        static void SetTaskbar(bool hidden) { Settings.Current.HideWindowsTaskbar = hidden; ApplyTaskbar(); Settings.Apply(); }
        static void OpenSettings()
        {
            CloseAll(_settings);
            if (_settings == null)
            {
                var w = _settings = new SettingsWindow();
                w.Closed += (s, e) => _settings = null;
                w.TaskbarHiddenRequested += SetTaskbar; w.ThemeRequested += SetTheme; w.AddFolderRequested += AddFolder; w.LoadRequested += LoadSetup; w.WorkspaceRequested += OpenWorkspace; w.StackRequested += () => OpenStacks(WindowTracker.Windows.Count > 0 ? WindowTracker.Windows[0].Handle : IntPtr.Zero); w.LinkRequested += () => OpenLinks(WindowTracker.Windows.Count > 0 ? WindowTracker.Windows[0].Handle : IntPtr.Zero); w.QuitRequested += _app.Shutdown;
                w.AutostartRequested += on => { if (Autostart.Set(on)) { Settings.Current.StartWithWindows = on; Settings.Apply(); } };
                w.HotkeyRequested += combo =>
                {
                    var old = _hotkey; if (old != null) old.Dispose();
                    var next = Hotkey.TryRegister(combo, _searchKey); var ok = next != null;
                    if (ok) Settings.Current.SearchHotkey = _activeKey = combo; else if (_activeKey != null) next = Hotkey.TryRegister(_activeKey, _searchKey);
                    _hotkey = next; Settings.Apply(); w.SetHotkeyResult(ok, _activeKey);
                };
            }
            _settings.Open();
            if (_activeKey != Settings.Current.SearchHotkey) _settings.SetHotkeyResult(false, _activeKey);
        }
        static void ApplyTaskbar() { if (Settings.Current.HideWindowsTaskbar) Taskbar.Hide(); else Taskbar.Restore(); if (Taskbar.Hidden) TrayHost.Start(_app.Dispatcher); else { TrayHost.Stop(); _tray?.Dismiss(); } foreach (var b in Bars) b.SetTray(Taskbar.Hidden, false); foreach (var d in Docks) d.Update(); }
        static void ReleaseSpace() { try { Taskbar.Restore(); } catch { } foreach (var b in Bars.ToArray()) try { b.ReleaseSpace(); } catch { } }
    }
}
