using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    enum HitKind { App, File, Setting, Answer, Command, Emoji }
    sealed class SearchHit
    {
        public HitKind Kind; public string Target, Name, Info; public double Score; public bool Folder; public string Icon; public Action Act;
        public bool Same(SearchHit o) => o != null && Kind == o.Kind && string.Equals(Target, o.Target, StringComparison.OrdinalIgnoreCase);
    }

    /// The search field and its results. Create it once at start and keep it: Toggle only shows and hides it.
    public class SearchWindow : GlassWindow
    {
        [DllImport("user32")] static extern short GetAsyncKeyState(int key);

        const double Wide = 640, Radius = 14, Field = 56, RowHeight = 44, ListPad = 8, TopShare = .2044;
        const int MaxRows = 7, MaxHits = 60;
        const double Collapsed = Field + 2, Tallest = Field + 3 + 2 * ListPad + MaxRows * RowHeight;
        const string SettingsApp = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";

        // Seams for tests: sample data in place of this PC's apps, files and icons.
        internal IReadOnlyList<AppEntry> SampleApps;
        internal Func<string, List<FileHit>> SampleFiles;
        internal Func<SearchHit, int, ImageSource> SampleIcon;

        readonly SearchUsage _usage; readonly FileIndex _index;
        readonly Row[] _rows = new Row[MaxRows];
        readonly DispatcherTimer _hide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        TextBox _box; TextBlock _hint, _none; Border _surface, _thumb;
        List<KeyValuePair<AppEntry, MatchText>> _apps = new List<KeyValuePair<AppEntry, MatchText>>();
        List<SearchHit> _hits = new List<SearchHit>(); List<FileHit> _files = new List<FileHit>();
        int _sel, _top, _ticket; bool _open, _waiting, _quiet, _altHeld, _warming, _closed;
        double _scale = 1; Native.POINT _mouse;

        public bool IsOpen => _open;
        public event Action SettingsRequested;

        public SearchWindow() : this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "search-usage.json")) { }
        internal SearchWindow(string usageFile) : base(activates: true)
        {
            Shadow = Elevation.Window;
            Title = "Search";
            _usage = new SearchUsage(usageFile);
            _index = new FileIndex((ticket, files) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => FilesFound(ticket, files))));
            _hide.Tick += (s, e) => { _hide.Stop(); if (!_open) Hide(); };
            Deactivated += (s, e) => { if (_open) Close_(false); }; ClickAway.Watch(this, () => { if (_open) Close_(false); });
            PreviewKeyDown += OnKey;
            PreviewKeyUp += (s, e) => { if ((e.Key == Key.System ? e.SystemKey : e.Key) is Key.LeftAlt or Key.RightAlt) _altHeld = false; };
            PreviewTextInput += OnText;
            Build();
            IndexApps();
            AppCatalog.Changed += AppsChanged; Converter.Arrived += RatesCame; Theme.Changed += Build; SystemEvents.DisplaySettingsChanged += DisplayChanged;
            new WindowInteropHelper(this).EnsureHandle();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Warm));
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource.FromHwnd(Hwnd).AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                // Letting go of Alt after Alt+Space would otherwise open the window menu, which eats the next key.
                if (msg == 0x112 && ((long)w & 0xFFF0) == 0xF100) handled = true;
                return IntPtr.Zero;
            });
            Position();
        }
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Dispatcher.BeginInvoke(new Action(Position)); }
        void DisplayChanged(object s, EventArgs e) => Dispatcher.BeginInvoke(new Action(Position));
        protected override void OnClosed(EventArgs e)
        {
            _closed = true; _open = false; _hide.Stop(); StopMotion(); _index.Dispose();
            AppCatalog.Changed -= AppsChanged; Converter.Arrived -= RatesCame; Theme.Changed -= Build; SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            base.OnClosed(e);
        }

        // ---- opening and closing

        /// Opens with a text already typed, for the Start menu.
        public void OpenWith(string text) { if (!_open) Open(true); if (!string.IsNullOrEmpty(text)) Query = text; }
        public void Toggle() { if (_open) Dismiss(); else Open(true); }
        /// Closes and gives the keyboard back to the window that had it.
        public void Dismiss() => Close_(true);

        /// Without activation for tests, so they never take the keyboard from whoever is using the PC.
        internal void Open(bool activate)
        {
            if (_open || _closed) return;
            _open = true; _hide.Stop(); _warming = false;
            FocusReturn.Remember(); MarkMouse(); Steam.Refresh();
            _altHeld = GetAsyncKeyState(0x12) < 0;        // WPF does not know the keys yet when the hotkey arrives
            Clear(); Position();
            if (!IsVisible) _opacity = 0;
            _height = Collapsed; Apply();
            ShowActivated = activate;
            if (!IsVisible) { Show(); Position(); }
            Move(Collapsed, 1);
            if (activate) TakeKeyboard();
        }
        void TakeKeyboard()
        {
            FocusReturn.Take(Hwnd); Activate(); _box.Focus(); Keyboard.Focus(_box);
            if (Native.GetForegroundWindow() != Hwnd) Log.Write("search could not take the keyboard");
        }
        void Close_(bool giveBack)
        {
            if (!_open) return;
            _open = false; _ticket++; _index.Cancel(); _files.Clear();
            if (giveBack) FocusReturn.Now();
            Move(_height, 0);          // then hides; hiding only once faded keeps old results from flashing next time
        }
        void Clear()
        {
            _quiet = true; _box.Clear(); _box.IsUndoEnabled = false; _box.IsUndoEnabled = true; _quiet = false;
            _hits.Clear(); _files.Clear(); _sel = _top = 0; _waiting = false; _hint.Visibility = Visibility.Visible; ShowHits();
        }
        /// Shows the window once, fully transparent and without focus, so the first real opening is quick.
        void Warm()
        {
            if (_open || _closed || IsVisible) return;
            Steam.Refresh(); _warming = true; _opacity = 0; _height = Tallest; Apply(); ShowActivated = false; Show(); Position();
            _hide.Start();
        }

        // ---- place, height and fade

        void Position()
        {
            if (Hwnd == IntPtr.Zero || _closed) return;
            var m = Native.PanelMonitor(out _scale);
            Place(m.Left + (m.Width - Wide * _scale) / 2, m.Top + m.Height * TopShare, Wide * _scale, Tallest * _scale);
            Apply();
        }

        double _height = Collapsed, _opacity, _h0, _h1, _o0, _o1; readonly Stopwatch _clock = new Stopwatch(); bool _moving;
        void Move(double height, double opacity)
        {
            if (_moving && height == _h1 && opacity == _o1) return;
            _h0 = _height; _h1 = height; _o0 = _opacity; _o1 = opacity;
            if (_h0 == _h1 && _o0 == _o1) { Settle(); return; }
            if (!Ui.Motion) { _height = height; _opacity = opacity; Apply(); Settle(); return; }
            _clock.Restart(); if (!_moving) { _moving = true; CompositionTarget.Rendering += Frame; }
        }
        void Frame(object s, EventArgs e)
        {
            var t = Math.Min(1, _clock.Elapsed.TotalMilliseconds / Ui.Ms(_o1 == 0 ? Ui.Out : 140)); var k = Ui.Ease.Ease(t);
            _height = _h0 + (_h1 - _h0) * k; _opacity = _o0 + (_o1 - _o0) * k; Apply();
            if (t >= 1) Settle();
        }
        void Settle() { StopMotion(); if (!_open && !_closed && !_warming && IsVisible) _hide.Start(); }
        void StopMotion() { if (_moving) CompositionTarget.Rendering -= Frame; _moving = false; }
        void Apply()
        {
            _surface.Height = _height; _surface.Opacity = _opacity;
            SetGlass(0, 0, Wide * _scale, _height * _scale, Radius * _scale); SetGlassOpacity(_opacity);
        }

        // ---- finding

        void AppsChanged() { IndexApps(); _icons.Clear(); if (_open && _box.Text.Trim().Length > 0) Merge(); }
        internal void IndexApps() => _apps = (SampleApps ?? AppCatalog.All).Where(a => !string.IsNullOrEmpty(a?.Name)).Select(a => new KeyValuePair<AppEntry, MatchText>(a, new MatchText(a.Name))).ToList();
        internal SearchUsage Usage => _usage;
        internal string Query { get => _box.Text; set { _box.Text = value; _box.CaretIndex = value.Length; } }
        internal IReadOnlyList<SearchHit> Hits => _hits;
        internal int Selected => _sel;
        internal double ShownHeight => _height;

        void QueryChanged()
        {
            _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_quiet) return;
            _ticket++; _sel = _top = 0; MarkMouse();
            var text = _box.Text.Trim(); var q = new MatchText(text); var path = FolderBrowser.PathOf(text);
            if (path != null)
            {
                _files = _files.Where(f => f.Path.StartsWith(path, StringComparison.OrdinalIgnoreCase)).ToList(); _waiting = true; _index.Request(_ticket, text);
            }
            else if (q.Norm.Length == 0) { _files.Clear(); _waiting = false; _index.Cancel(); }
            else
            {
                // Files already found stay as long as they still match, so the list does not blink between keystrokes.
                foreach (var f in _files) f.Score = Matcher.Score(q, f.Text);
                _files = FileIndex.Order(_files.Where(f => f.Score >= 400));
                _waiting = SampleFiles == null;
                if (_waiting) _index.Request(_ticket, text); else _files = SampleFiles(text);
            }
            _hits = text.Length == 0 ? new List<SearchHit>() : Ranked(text, q);
            ShowHits();
        }
        /// The line that said "Getting the rates" becomes the answer.
        void RatesCame() { if (!_open || _hits.Count == 0 || _hits[0].Kind != HitKind.Answer) return; var text = _box.Text.Trim(); _hits = Ranked(text, new MatchText(text)); ShowHits(); }
        internal void FilesFound(int ticket, List<FileHit> files)
        {
            if (ticket != _ticket || !_open) return;
            _files = files; _waiting = false; Merge();
        }
        internal int Ticket => _ticket;
        /// Takes new results in without moving the selected row or anything above it.
        void Merge()
        {
            var text = _box.Text.Trim(); var fresh = Ranked(text, new MatchText(text));
            var keep = _hits.Take(_hits.Count == 0 || (_sel == 0 && FolderBrowser.PathOf(text) != null) ? 0 : _sel + 1).ToList();
            _hits = keep.Concat(fresh.Where(f => !keep.Any(f.Same))).Take(Math.Max(MaxHits, fresh.Count)).ToList();
            ShowHits();
        }

        /// Strong app and settings matches, then files, then loose matches.
        List<SearchHit> Ranked(string text, MatchText q)
        {
            if (FolderBrowser.PathOf(text) != null) return _files.Select(FromFile).ToList();
            bool exact, only; var faces = Emoji.Find(text, out exact, out only).Select(e => new SearchHit { Kind = HitKind.Emoji, Target = e.Text, Name = char.ToUpperInvariant(e.Name[0]) + e.Name.Substring(1), Info = "Copy emoji" }).ToList(); if (only) return faces;
            var found = new List<SearchHit>();
            foreach (var a in _apps)
            {
                var s = Matcher.Score(q, a.Value);
                if (s > 0) found.Add(new SearchHit { Kind = HitKind.App, Target = a.Key.Id, Name = a.Key.Name, Info = "App", Score = s + _usage.Bonus(a.Key.Id) + (Settings.Current.DockApps?.Contains(a.Key.Id) == true ? 25 : 0) });
            }
            if (Settings.Current.SearchExtras) foreach (var g in Steam.Games) { var s = Matcher.Score(q, g.Text); if (s > 0 && !_apps.Any(a => string.Equals(a.Key.Name, g.Name, StringComparison.CurrentCultureIgnoreCase))) found.Add(new SearchHit { Kind = HitKind.App, Target = Steam.Run + g.Id, Name = g.Name, Info = "Steam game", Score = s + _usage.Bonus(Steam.Run + g.Id) }); }
            found.AddRange(SettingsPage.All.Select(p => new SearchHit { Kind = HitKind.Setting, Target = p.Uri, Name = p.Name, Info = "Settings", Score = p.Score(q) }).Where(p => p.Score > 0).OrderByDescending(p => p.Score).Take(q.Tight.Length == 1 ? 1 : 3));
            foreach (var c in Commands.All()) { var s = Commands.Score(c, q); if (s > 0) found.Add(new SearchHit { Kind = HitKind.Command, Target = c.Id, Name = c.Name, Info = c.Info, Score = s, Icon = c.Icon }); }
            found = found.OrderByDescending(h => h.Score).ToList();
            var files = _files.Select(FromFile).ToList();
            var strong = found.Where(h => h.Score >= Matcher.Strong).ToList();
            var first = strong.Take(files.Count == 0 ? MaxRows : Math.Max(4, MaxRows - files.Count)).ToList();
            var list = new List<SearchHit>();
            var ring = ReminderText.Parse(text, DateTime.Now); if (ring != null) list.Add(new SearchHit { Kind = HitKind.Command, Target = "remind" + ring.Due.Ticks, Name = ring.Text, Info = "Remind me " + ReminderText.When(ring.Due, DateTime.Now), Icon = Alarm.Bell, Act = () => Remind(text) });
            if (Settings.Current.SearchExtras && QuickWords.Try(text, out var what, out var where, out var url)) list.Add(new SearchHit { Kind = HitKind.Command, Target = "web" + where, Name = what, Info = "Search on " + where, Icon = QuickWords.Globe, Act = () => AppCatalog.Open(url) });
            if (Calculator.TryEvaluate(text, out var answer)) list.Add(new SearchHit { Kind = HitKind.Answer, Target = answer, Name = answer, Info = "Copy result" });
            else if (Converter.Try(text, out var shown, out var info, out var copied)) list.Add(new SearchHit { Kind = HitKind.Answer, Target = copied ?? "", Name = shown, Info = info });
            // A whole word such as "fire" means the emoji, unless an app is called that.
            if (exact && first.All(h => h.Kind != HitKind.App)) list.AddRange(faces); else if (exact) first.AddRange(faces); else files.AddRange(faces);
            return list.Concat(first).Concat(files).Concat(strong.Where(h => !first.Contains(h))).Concat(found.Skip(strong.Count)).Take(MaxHits).ToList();
        }
        /// Counted from Enter, not from the last letter typed.
        internal static Action<Reminder> Reminded; static void Remind(string text) { var r = ReminderText.Parse(text, DateTime.Now); if (r == null) return; Reminders.Add(r); Reminded?.Invoke(r); }
        static SearchHit FromFile(FileHit f) => new SearchHit { Kind = HitKind.File, Target = f.Path, Name = f.Name, Info = f.Where, Score = f.Score, Folder = f.Folder };

        void ShowHits()
        {
            var typed = _box.Text.Trim().Length > 0; var none = typed && _hits.Count == 0 && !_waiting;
            if (_sel >= _hits.Count) _sel = Math.Max(0, _hits.Count - 1);
            _top = Math.Max(0, Math.Min(_top, _hits.Count - MaxRows)); if (_sel < _top) _top = _sel; else if (_sel >= _top + MaxRows) _top = _sel - MaxRows + 1;
            for (var i = 0; i < MaxRows; i++) _rows[i].Set(_top + i < _hits.Count ? _hits[_top + i] : null, _top + i == _sel);
            var all = MaxRows * RowHeight; _thumb.Visibility = _hits.Count > MaxRows ? Visibility.Visible : Visibility.Collapsed;
            if (_hits.Count > MaxRows) { _thumb.Height = Math.Max(24, all * MaxRows / _hits.Count); _thumb.Margin = new Thickness(0, ListPad + (all - _thumb.Height) * _top / (_hits.Count - MaxRows), 3, 0); }
            _none.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
            foreach (var h in _hits.Skip(_top).Take(MaxRows)) LoadIcon(h);
            if (!_open) return;
            if (none) Say(_none.Text); else Announce();
            var lines = none ? 1 : Math.Min(MaxRows, _hits.Count);
            // Nothing yet but still looking: keep the current height instead of closing and opening again.
            Move(!typed ? Collapsed : lines == 0 ? (_moving ? _h1 : _height) : Field + 3 + 2 * ListPad + lines * RowHeight, 1);
        }

        // ---- icons, loaded away from the UI thread

        readonly Dictionary<string, ImageSource> _icons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase); readonly HashSet<string> _loading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int IconPx => (int)Math.Round(24 * _scale);
        string IconKey(SearchHit h) => (h.Kind == HitKind.Emoji ? "e" + h.Target : h.Kind == HitKind.Command ? "c" + Theme.Current.IsDark + h.Icon : h.Kind == HitKind.Setting ? "s" : h.Kind == HitKind.App ? "a" + h.Target : "f" + h.Target) + "|" + IconPx;
        void LoadIcon(SearchHit h)
        {
            if (h.Kind == HitKind.Answer) return;
            var key = IconKey(h); if (_icons.ContainsKey(key) || !_loading.Add(key)) return;
            var px = IconPx; var sample = SampleIcon; var ink = Theme.Current.InkB;
            Task.Run(() =>
            {
                ImageSource image = null;
                try { image = sample != null ? sample(h, px) : h.Kind == HitKind.File ? AppCatalog.GetFileIcon(h.Target, px) : h.Kind == HitKind.Emoji ? Emoji.Picture(h.Target, ((SolidColorBrush)ink).Color) : h.Kind == HitKind.Command ? Commands.Picture(h.Icon, ink) : h.Target.StartsWith(Steam.Run) ? Steam.Icon(h.Target, px) : AppCatalog.GetIcon(h.Kind == HitKind.Setting ? SettingsApp : h.Target, px); }
                catch (Exception x) { Log.Write("search icon failed: " + x.GetType().Name); }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _loading.Remove(key); if (_icons.Count > 400) _icons.Clear();
                    _icons[key] = image;
                    foreach (var r in _rows) r.RefreshIcon();
                }));
            });
        }

        // ---- keys and mouse

        void OnKey(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key; var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            switch (key)
            {
                case Key.Up: Step(-1); break;
                case Key.Down: Step(1); break;
                case Key.Tab: StepInto(); break;
                case Key.Escape: if (_box.Text.Length > 0) _box.Clear(); else Dismiss(); break;
                case Key.F4 when alt: Dismiss(); break;
                case Key.Enter: if (!e.IsRepeat && !alt) Run(_sel, (Keyboard.Modifiers & ModifierKeys.Control) != 0); break;
                default: return;
            }
            e.Handled = true;
        }
        /// Letters typed before Alt is let go after Alt+Space arrive as menu keys; take them as text instead of losing them.
        void OnText(object sender, TextCompositionEventArgs e)
        {
            if (!_altHeld || !string.IsNullOrEmpty(e.Text) || string.IsNullOrEmpty(e.SystemText) || char.IsControl(e.SystemText[0])) return;
            var at = _box.SelectionStart; _box.SelectedText = e.SystemText; _box.Select(at + e.SystemText.Length, 0); e.Handled = true;
        }
        internal void Step(int by) { if (_hits.Count > 0) { MarkMouse(); Select((_sel + by + _hits.Count) % _hits.Count); } }
        void Select(int i)
        {
            if (i == _sel || i >= _hits.Count) return;
            var old = _sel; _sel = i; if (i < _top || i >= _top + MaxRows) { ShowHits(); return; }
            _rows[old - _top].Mark(false); _rows[i - _top].Mark(true); Announce();
        }
        /// Tab looks inside the selected folder.
        internal void StepInto() { if (_sel < _hits.Count && _hits[_sel].Folder) Query = _hits[_sel].Target.TrimEnd('\\') + "\\"; }
        internal void Scroll(int rows)
        {
            if (_hits.Count <= MaxRows) return; _top = Math.Max(0, Math.Min(_top + rows, _hits.Count - MaxRows)); _sel = Math.Max(_top, Math.Min(_sel, _top + MaxRows - 1)); MarkMouse(); ShowHits();
        }
        /// Rows appearing under a resting pointer also raise MouseMove, so compare with where it was.
        void Hovered(int i)
        {
            Native.GetCursorPos(out var p); if (p.X == _mouse.X && p.Y == _mouse.Y) return;
            // A nudged mouse must not change what Enter opens: after typing it takes a real movement.
            if (!_mouseUsed && Math.Abs(p.X - _mouse.X) + Math.Abs(p.Y - _mouse.Y) < 8) return;
            _mouseUsed = true; _mouse = p; Select(_top + i);
        }
        bool _mouseUsed;
        void MarkMouse() { Native.GetCursorPos(out _mouse); _mouseUsed = false; }
        void Announce() { if (_sel < _hits.Count) Say(_hits[_sel].Name + ", " + _hits[_sel].Info); }
        void Say(string s)
        {
            if (!AutomationPeer.ListenerExists(AutomationEvents.Notification)) return;
            UIElementAutomationPeer.CreatePeerForElement(_box)?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, s, "search-selection");
        }

        void Run(int i, bool ctrl)
        {
            if (i >= _hits.Count) return;
            var h = _hits[i];
            try
            {
                switch (h.Kind)
                {
                    case HitKind.Emoji: case HitKind.Answer:
                        if (h.Target.Length == 0) return;
                        try { Clipboard.SetDataObject(h.Target, false); try { Clipboard.Flush(); } catch (ExternalException) { /* It is copied; it only would not outlive this app. */ } Dismiss(); }
                        catch (ExternalException x) { Log.Write("search could not copy: 0x" + x.HResult.ToString("X8")); h.Info = "Clipboard is busy, try again"; ShowHits(); }
                        return;
                    case HitKind.Setting: if (h.Target == SettingsPage.Ours) { Close_(false); SettingsRequested?.Invoke(); return; } AppCatalog.Open(h.Target); break;
                    case HitKind.Command: Close_(true); if (h.Act != null) { h.Act(); return; } Commands.All().FirstOrDefault(c => c.Id == h.Target)?.Run(); return;
                    case HitKind.File: if (ctrl) FilesApp.Reveal(h.Target); else AppCatalog.Open(h.Target); break;
                    case HitKind.App:
                        if (h.Target.StartsWith(Steam.Run)) { AppCatalog.Open(h.Target); _usage.Record(h.Target); break; }
                        if (ctrl) { var app = _apps.Select(a => a.Key).FirstOrDefault(a => a.Id == h.Target); var exe = app?.ExePath; if (string.IsNullOrEmpty(exe)) Shell("shell:AppsFolder\\" + h.Target, null, "runas"); else Shell(exe, app.Args, "runas"); }
                        else AppCatalog.Launch(h.Target);
                        _usage.Record(h.Target); break;
                }
            }
            catch (Exception x) { Log.Write("search could not open the result: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
            Close_(false);          // the opened window takes the keyboard, not the previous one
        }
        static void Shell(string file, string args, string verb)
        {
            var t = new Thread(() =>
            {
                try { using (Process.Start(new ProcessStartInfo { FileName = file, Arguments = args ?? "", Verb = verb ?? "", UseShellExecute = true })) { } }
                catch (Win32Exception x) when (x.NativeErrorCode == 1223) { }      // the user said no to the UAC prompt
                catch (Exception x) { Log.Write("search could not start it: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        // ---- visuals

        void Build()
        {
            var t = Theme.Current; string text = _box?.Text ?? ""; var caret = _box?.CaretIndex ?? 0; var focus = _box != null && _box.IsKeyboardFocused;
            _box = new TextBox
            {
                FontSize = Ui.Pt(20), Foreground = t.InkB, CaretBrush = t.InkB, SelectionBrush = t.AccentB, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                Margin = new Thickness(-2, 0, -2, 0), VerticalAlignment = VerticalAlignment.Center, MaxLength = 400, ContextMenu = null, FocusVisualStyle = null, Text = text, CaretIndex = caret
            };
            AutomationProperties.SetName(_box, "Search"); AutomationProperties.SetHelpText(_box, "Apps, files, settings, calculations, units and emoji. Type a path to look inside a folder; Tab opens the selected folder here.");
            _box.TextChanged += (s, e) => QueryChanged();
            _hint = Ui.Text("Search", t.SubB, 20); _hint.IsHitTestVisible = false; _hint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var icon = Ui.Icon("search", 20, t.SubB); icon.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(icon, Dock.Left);
            var field = new DockPanel { Height = Field, Margin = new Thickness(20, 0, 20, 0), Children = { icon, new Grid { Children = { _hint, _box } } } };

            var list = new StackPanel { Margin = new Thickness(ListPad) };
            _none = Ui.Text("No apps or files match", t.SubB); _none.Margin = new Thickness(12, 0, 12, 0); _none.Height = RowHeight; _none.Padding = new Thickness(0, 12, 0, 0);
            list.Children.Add(_none);
            for (var i = 0; i < MaxRows; i++) { _rows[i] = new Row(this, i); list.Children.Add(_rows[i]); }
            _thumb = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = t.LineB, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            var lower = new Grid { Background = Brushes.Transparent, Children = { list, _thumb } }; lower.PreviewMouseWheel += (s, e) => { Scroll(e.Delta > 0 ? -2 : 2); e.Handled = true; };
            var all = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Children = { field, new Border { Height = 1, Background = t.LineB }, lower } };
            _surface = Ui.Surface(Radius, all); _surface.ClipToBounds = true; _surface.VerticalAlignment = VerticalAlignment.Top; _surface.Width = Wide;
            Foreground = t.InkB; Content = _surface;
            Apply(); ShowHits();
            if (focus) Keyboard.Focus(_box);
        }

        sealed class Row : Border
        {
            readonly SearchWindow _w; readonly Image _image; readonly TextBlock _equals, _name, _info; readonly Border _key, _tab; SearchHit _hit;
            public Row(SearchWindow w, int index)
            {
                _w = w; var t = Theme.Current;
                Height = RowHeight; CornerRadius = new CornerRadius(6); Padding = new Thickness(12, 0, 12, 0); Background = Brushes.Transparent;
                _image = new Image { Width = 24, Height = 24, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
                _equals = Ui.Text("=", t.SubB, 20); _equals.HorizontalAlignment = HorizontalAlignment.Center;
                var icon = new Grid { Width = 24, Margin = new Thickness(0, 0, 12, 0), Children = { _image, _equals } };
                _name = Ui.Text("", t.InkB); _name.MaxWidth = 360; _name.Margin = new Thickness(0, 0, 12, 0);
                _info = Ui.Text("", t.SubB, 13);
                _key = Cap("Enter");
                _tab = Cap("Tab"); _tab.Margin = new Thickness(12, 0, -6, 0); DockPanel.SetDock(_tab, Dock.Right);
                DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(_key, Dock.Right); DockPanel.SetDock(_name, Dock.Left);
                Child = new DockPanel { Children = { icon, _key, _tab, _name, _info } };
                MouseMove += (s, e) => w.Hovered(index);
                MouseLeftButtonUp += (s, e) => { if (_hit != null) w.Run(w._top + index, (Keyboard.Modifiers & ModifierKeys.Control) != 0); };
            }
            static Border Cap(string text)
            {
                var t = Theme.Current; var cap = Ui.Text(text, t.InkB, 12);
                return new Border { Height = 22, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(12, 0, 0, 0), CornerRadius = new CornerRadius(4), Background = t.KeyB, BorderBrush = t.LineB, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Child = cap };
            }
            public void Set(SearchHit hit, bool selected)
            {
                _hit = hit; Visibility = hit == null ? Visibility.Collapsed : Visibility.Visible;
                _name.Text = hit?.Name ?? ""; _info.Text = hit?.Info ?? ""; AutomationProperties.SetName(this, hit == null ? "" : hit.Name + ", " + hit.Info);
                _equals.Visibility = hit?.Kind == HitKind.Answer ? Visibility.Visible : Visibility.Collapsed;
                RefreshIcon(); Mark(selected);
            }
            public void RefreshIcon() => _image.Source = _hit != null && _hit.Kind != HitKind.Answer && _w._icons.TryGetValue(_w.IconKey(_hit), out var i) ? i : null;
            public void Mark(bool on) { Background = on ? Theme.Current.HoverB : Brushes.Transparent; _key.Visibility = on ? Visibility.Visible : Visibility.Hidden; _tab.Visibility = on && _hit?.Folder == true ? Visibility.Visible : Visibility.Collapsed; }
        }
    }
}
