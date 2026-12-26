using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// The Start menu: pinned apps, all apps, folders and power. Create it once at start and keep it: Toggle only shows and hides it.
    public class StartWindow : GlassWindow
    {
        // The window is larger than the panel: room for the shadow and for the 8 DIP rise.
        const double Wide = 600, High = 500, Room = 28, Radius = 18, FromBottom = 92, Side = 14, Rise = 8;
        static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(StartWindow), new PropertyMetadata(0.0, (d, e) => ((StartWindow)d).ApplyShown()));

        readonly StartHost _host; readonly Grid _root = new Grid { Opacity = 0 }; readonly TranslateTransform _rise = new TranslateTransform();
        readonly DispatcherTimer _hide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) }, _later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        Border _surface; StartMenuLayer _menu; PanelButton _search, _switch, _power; TextBlock _title, _none, _user; List<PanelButton> _foot;
        Grid _pinPage, _allPage; Canvas _grid; ScrollViewer _pinScroll; AppList _list;
        List<PinTile> _tiles = new List<PinTile>(); List<StartLine> _lines = new List<StartLine>();
        List<string> _defaults; readonly List<Action> _whenDefaults = new List<Action>(); bool _reading;
        double _scale = 1, _w = Wide, _h = High; int _row; string _userName = "";
        bool _open, _closed, _all, _keyboard, _warming, _stale, _used;

        public bool IsOpen => _open;
        /// The user clicked the search field or started typing (then with the first text). The window is already closing: take the
        /// keyboard inside the handler, and everything typed after it goes to the search window.
        public event Action<string> SearchRequested;
        public event Action SettingsRequested;
        public event Action<bool> OpenChanged;

        public StartWindow() : this(new StartHost()) { }
        internal StartWindow(StartHost host) : base(activates: true)
        {
            _host = host; Shadow = Elevation.Window; Title = "Start"; AutomationProperties.SetName(this, "Start");
            _root.RenderTransform = _rise; Content = _root;
            Build();
            _hide.Tick += (s, e) => { _hide.Stop(); if (_open || _closed) return; if (_warming) { ShowPage(false, false); _warming = false; } Hide(); };
            _later.Tick += (s, e) => { _later.Stop(); if (_stale && !_open) Rebuild(); };
            Deactivated += (s, e) => { if (_open) Close_(false); }; ClickAway.Watch(this, () => { if (_open) Close_(false); });
            PreviewKeyDown += OnKey; PreviewTextInput += OnText;
            _host.Listen(AppsChanged); Theme.Changed += ThemeChanged; AppIcons.Changed += IconChanged; Settings.Changed += SettingsChanged; SystemEvents.DisplaySettingsChanged += DisplayChanged;
            new WindowInteropHelper(this).EnsureHandle();
            AppsChanged();
            Task.Run(() => { var n = _host.UserName(); Dispatcher.BeginInvoke(new Action(() => { _userName = n; _user.Text = n; Face(); })); });
        }

        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); Paint(); Position(); }
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Dispatcher.BeginInvoke(new Action(Position)); }
        void DisplayChanged(object s, EventArgs e) => Dispatcher.BeginInvoke(new Action(() => { Dismiss(); Position(); }));
        protected override void OnClosed(EventArgs e)
        {
            _closed = true; _open = false; _hide.Stop(); _later.Stop(); BeginAnimation(ShownProperty, null);
            _host.Unlisten(AppsChanged); Theme.Changed -= ThemeChanged; AppIcons.Changed -= IconChanged; Settings.Changed -= SettingsChanged; SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            base.OnClosed(e);
        }

        // ---- opening and closing

        public void Toggle() { if (_open) Dismiss(); else Open(true); }
        /// Closes and gives the keyboard back to the window that had it.
        public void Dismiss() => Close_(true);

        /// Without activation for tests, so they never take the keyboard from whoever is using the PC.
        internal void Open(bool activate)
        {
            if (_open || _closed) return;
            _open = true; _area = new Native.RECT(); _keyboard = activate; _warming = false; _hide.Stop(); FocusReturn.Remember();
            if (_stale) Rebuild();
            ShowPage(false, false); _pinScroll.ScrollToTop(); _list.Scroll.ScrollToTop(); _row = 0;
            Position(); ShowActivated = activate; _surface.IsHitTestVisible = true;
            if (!IsVisible) { Show(); Position(); }
            Animate(1, 150); OpenChanged?.Invoke(true);
            if (activate) { if (!FocusReturn.Take(Hwnd)) Log.Write("start could not take the keyboard"); Activate(); }
            Focus_(_search);
            if (!_used) { _used = true; Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(FetchIcons)); }
        }
        void Close_(bool giveBack)
        {
            if (!_open) return;
            EndDrag(false); _menu.Close(false);
            _open = false; _surface.IsHitTestVisible = false;
            if (giveBack) FocusReturn.Now();
            Animate(0, Ui.Out); OpenChanged?.Invoke(false);
        }
        /// Shows both pages once, fully transparent and without focus, so the first real opening is quick.
        void Warm()
        {
            if (_open || _closed || IsVisible) return;
            _warming = true; ShowActivated = false; ShowPage(true, false); Position(); Show(); Position(); _hide.Start();
        }

        // ---- place and fade

        /// Size of the panel in DIPs on a monitor of this size; room is left for the top bar and the dock.
        internal static Size Fit(double w, double h) => new Size(Math.Max(320, Math.Min(Wide, w - 24)), Math.Max(300, Math.Min(High, h - FromBottom - 44)));
        Native.RECT _area; double _areaScale = 1;
        void Position()
        {
            if (Hwnd == IntPtr.Zero || _closed) return;
            if (!_open || _area.Width == 0) _area = Native.PanelMonitor(out _areaScale); var m = _area; var scale = _areaScale; var size = Fit(m.Width / scale, m.Height / scale);
            if (scale != _scale || size.Width != _w || size.Height != _h) { _scale = scale; _w = size.Width; _h = size.Height; _surface.Width = _w; _surface.Height = _h; Fill(); }
            Place(m.Left + (m.Width - _w * _scale) / 2 - Room * _scale, m.Bottom - (FromBottom + _h + Room) * _scale, (_w + 2 * Room) * _scale, (_h + 2 * Room) * _scale);
            ApplyShown();
        }
        void Animate(double to, int ms)
        {
            if (!Ui.Motion) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, to); ApplyShown(); if (!_open) Hide(); return; }
            var a = new DoubleAnimation(to, Ui.Time(ms)) { EasingFunction = Ui.Ease };
            a.Completed += (s, e) => { if (!_open && !_closed) Hide(); };
            BeginAnimation(ShownProperty, a);
        }
        void ApplyShown()
        {
            var p = (double)GetValue(ShownProperty); _root.Opacity = p; _rise.Y = Rise * (1 - p);
            SetGlass(Room * _scale, (Room + _rise.Y) * _scale, _w * _scale, _h * _scale, Radius * _scale); SetGlassOpacity(p);
        }

        // ---- what is shown

        void AppsChanged()
        {
            foreach (var k in _icons.Where(p => p.Value == null).Select(p => p.Key).ToList()) _icons.Remove(k);
            if (_host.Apps.Count > 0 && Settings.Current.StartPins == null) ReadDefaults();
            Fill();
            if (!_used) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Warm));
        }
        void SettingsChanged() { if (_drag == null && !Shown_().SequenceEqual(_tiles.Select(t => t.Id), StringComparer.OrdinalIgnoreCase)) ShowPins(); }
        void ThemeChanged() { _stale = true; if (_open) Rebuild(); else { _later.Stop(); _later.Start(); } }     // the settings window can change it many times a second
        void Rebuild()
        {
            var at = _switch; var focus = FocusManager.GetFocusedElement(this); EndDrag(false); _menu.Close(false);
            _stale = false; Build(); Fill(); ShowPage(_all, false); UpdateLayout();
            if (_open) Focus_(ReferenceEquals(focus, at) ? _switch : _search);
        }
        void Fill()
        {
            _lines = StartLists.Lines(_host.Apps); _list.ItemsSource = _lines; _row = Math.Min(_row, Math.Max(0, _lines.Count - 1));
            ShowPins();
        }

        /// The taskbar pins stand in until the user changes something. Reading them touches the disk.
        void ReadDefaults()
        {
            if (_reading) return; _reading = true;
            Task.Run(() =>
            {
                List<string> pins; try { pins = _host.TaskbarPins(); } catch (Exception x) { Log.Write("start: no taskbar pins: " + x.GetType().Name); pins = new List<string>(); }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _reading = false; if (_closed) return; _defaults = pins; SettingsChanged();
                    foreach (var a in _whenDefaults.ToList()) a(); _whenDefaults.Clear();
                }));
            });
        }
        IReadOnlyList<string> Pins => Settings.Current.StartPins ?? _defaults ?? (IReadOnlyList<string>)new string[0];
        string NameOf(string id) => _host.Find(id)?.Name ?? (DockHost.IsPath(id) ? System.IO.Path.GetFileNameWithoutExtension(id) : null);
        List<string> Shown_() => Pins.Where(id => NameOf(id) != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        void EditPins(Func<IEnumerable<string>, List<string>> change)
        {
            if (Settings.Current.StartPins == null && _defaults == null) { _whenDefaults.Add(() => EditPins(change)); ReadDefaults(); return; }
            Settings.Current.StartPins = change(Pins); _host.ApplySettings(); ShowPins();
        }
        internal void Pin(string id, bool on) => EditPins(p => StartLists.With(p, id, on));
        internal bool IsPinned(string id) => StartLists.Has(Pins, id);
        internal bool InDock(string id) => StartLists.Has(Settings.Current.DockApps ?? _defaults, id);
        internal void PinToDock(string id, bool on)
        {
            // Null means the dock has not written its first list yet; it starts from the same taskbar pins.
            if (Settings.Current.DockApps == null && _defaults == null) { _whenDefaults.Add(() => PinToDock(id, on)); ReadDefaults(); return; }
            Settings.Current.DockApps = StartLists.With(Settings.Current.DockApps ?? _defaults, id, on); _host.ApplySettings();
        }

        void ShowPins()
        {
            if (_drag != null) return;
            var ids = Shown_(); var old = _tiles.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase); var focus = FocusManager.GetFocusedElement(this) as PinTile;
            _tiles = ids.Select(id => old.TryGetValue(id, out var t) && AutomationProperties.GetName(t) == NameOf(id) ? t : NewTile(id)).ToList();
            foreach (var t in old.Values.Except(_tiles)) _grid.Children.Remove(t);
            foreach (var t in _tiles) { if (!_grid.Children.Contains(t)) _grid.Children.Add(t); LoadIcon(t.Id, 40, i => t.Icon = i); }
            _none.Visibility = _tiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Arrange_(_tiles, _open);
            if (focus != null && !_tiles.Contains(focus) && _open && !_all) Focus_(_tiles.Count > 0 ? (UIElement)_tiles[0] : _switch);
        }
        double Inner => _w - 2 - 2 * Side;
        internal int Columns => Math.Max(1, (int)(Inner / 92));
        void Arrange_(IList<PinTile> order, bool animate)
        {
            double wide = Math.Floor(Inner / Columns);
            for (var i = 0; i < order.Count; i++) { order[i].Width = wide; if (order[i] != _drag) order[i].MoveTo(i % Columns * wide, i / Columns * PinTile.High, animate); }
            _grid.Height = Math.Ceiling(order.Count / (double)Columns) * PinTile.High; KeyOrder(order);
        }
        static void KeyOrder(IList<PinTile> order) { for (var i = 0; i < order.Count; i++) { KeyboardNavigation.SetTabIndex(order[i], i); AutomationProperties.SetPositionInSet(order[i], i + 1); AutomationProperties.SetSizeOfSet(order[i], order.Count); } }
        PinTile NewTile(string id)
        {
            var t = new PinTile(id, NameOf(id));
            t.Click += (s, e) => Launch(id);
            t.MouseRightButtonUp += (s, e) => { e.Handled = true; if (_drag == null) AppMenu(id, e.GetPosition(_surface), t); };
            t.PreviewMouseLeftButtonDown += (s, e) => { _pressed = t; _pressAt = e.GetPosition(_grid); };
            t.PreviewMouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) { _pressed = null; return; }
                var p = e.GetPosition(_grid);
                if (_drag == null && _pressed == t && (p - _pressAt).Length > 6) StartDrag(t, _pressAt);
                if (_drag == t) { DragTo(p); e.Handled = true; }
            };
            t.PreviewMouseLeftButtonUp += (s, e) => { _pressed = null; if (_drag == null) return; e.Handled = true; EndDrag(true); };
            t.LostMouseCapture += (s, e) => { _pressed = null; if (_drag == t) EndDrag(false); };
            return t;
        }

        // ---- dragging pins

        PinTile _drag, _pressed; Point _pressAt; Vector _grab; List<PinTile> _order;
        internal void StartDrag(PinTile t, Point at) { _drag = t; _order = _tiles.ToList(); _grab = at - t.At; Panel.SetZIndex(t, 1); t.Opacity = .85; }
        internal void DragTo(Point p)
        {
            var at = p - _grab; _drag.MoveTo(at.X, at.Y, false);
            double wide = _drag.Width; int col = (int)Math.Max(0, Math.Min(Columns - 1, Math.Floor((at.X + wide / 2) / wide))), row = (int)Math.Max(0, Math.Floor((at.Y + PinTile.High / 2) / PinTile.High));
            var to = Math.Min(_order.Count - 1, row * Columns + col);
            if (_order.IndexOf(_drag) != to) { _order.Remove(_drag); _order.Insert(to, _drag); Arrange_(_order, true); }
            var y = at.Y - _pinScroll.VerticalOffset;
            if (y < 0) _pinScroll.ScrollToVerticalOffset(_pinScroll.VerticalOffset - 10); else if (y + PinTile.High > _pinScroll.ViewportHeight) _pinScroll.ScrollToVerticalOffset(_pinScroll.VerticalOffset + 10);
        }
        internal void EndDrag(bool keep)
        {
            var t = _drag; if (t == null) return;
            var order = _order; _drag = null; _order = null; Panel.SetZIndex(t, 0); t.Opacity = 1; if (t.IsMouseCaptured) t.ReleaseMouseCapture();
            var moved = keep && !order.SequenceEqual(_tiles); var i = order.IndexOf(t);
            Arrange_(keep ? order : _tiles, true);
            if (moved) MovePin(t.Id, i + 1 < order.Count ? order[i + 1].Id : null); else ShowPins();
        }
        void MovePin(string id, string before) => EditPins(p => StartLists.Move(p, id, before));

        // ---- icons, loaded away from the UI thread

        readonly Dictionary<string, ImageSource> _icons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, List<Action<ImageSource>>> _waiting = new Dictionary<string, List<Action<ImageSource>>>(StringComparer.OrdinalIgnoreCase);
        void IconChanged(string id) { foreach (var k in _icons.Keys.Where(k => k.EndsWith("|" + id, StringComparison.OrdinalIgnoreCase)).ToList()) _icons.Remove(k); }
        int Px(double dip) => (int)Math.Round(dip * _scale);
        void LoadIcon(string id, double dip, Action<ImageSource> ready)
        {
            var px = Px(dip); var key = px + "|" + id;
            if (_icons.TryGetValue(key, out var have)) { ready(have); return; }
            if (_waiting.TryGetValue(key, out var line)) { line.Add(ready); return; }
            _waiting[key] = new List<Action<ImageSource>> { ready };
            Task.Run(() =>
            {
                ImageSource i = null; try { i = _host.Icon(id, px); } catch (Exception x) { Log.Write("start icon failed: " + x.GetType().Name); }
                Dispatcher.BeginInvoke(new Action(() => { _icons[key] = i; var all = _waiting[key]; _waiting.Remove(key); foreach (var a in all) a(i); }));
            });
        }
        /// After the first opening: all list icons one after another, so scrolling never waits for them.
        void FetchIcons()
        {
            var px = Px(24); var ids = _lines.Where(l => l.App != null).Select(l => l.App.Id).ToList();
            Task.Run(() =>
            {
                var got = new List<KeyValuePair<string, ImageSource>>();
                foreach (var id in ids) { if (_closed) return; try { got.Add(new KeyValuePair<string, ImageSource>(px + "|" + id, _host.Icon(id, px))); } catch (Exception x) { Log.Write("start icon failed: " + x.GetType().Name); } }
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { foreach (var p in got) _icons[p.Key] = p.Value; }));
            });
        }

        // ---- actions

        void Launch(string id) { Close_(false); _host.Launch(id); }
        void Go(string target) { Close_(false); _host.Open(target); }
        internal void ToSearch(string text) { if (!_open) return; Close_(false); SearchRequested?.Invoke(text); }

        internal void AppMenu(string id, Point at, UIElement from)
        {
            var pinned = IsPinned(id); var dock = InDock(id);
            _menu.Open("App menu", new[]
            {
                new StartChoice { Text = "Open", Run = () => Launch(id) },
                new StartChoice { Text = "Run as administrator", Run = () => { Close_(false); _host.LaunchAsAdmin(id); } },
                new StartChoice(),
                new StartChoice { Text = pinned ? "Unpin from Start" : "Pin to Start", Run = () => { Focus_(from); Pin(id, !pinned); } },
                new StartChoice { Text = dock ? "Unpin from dock" : "Pin to dock", Run = () => { Focus_(from); PinToDock(id, !dock); } },
            }, s => at, from);
        }
        Border _face; PanelButton _person; void Face() => _face.Child = MessagePill.Person(_userName, 32);
        internal void PersonMenu() => _menu.Open("Your folders", new[]
        {
            new StartChoice { Text = "Documents", Run = () => Go("shell:Personal") }, new StartChoice { Text = "Downloads", Run = () => Go("shell:Downloads") }, new StartChoice { Text = "Pictures", Run = () => Go("shell:My Pictures") }, new StartChoice(), new StartChoice { Text = "Account settings", Run = () => Go("ms-settings:yourinfo") },
        }, s => { var p = _person.TranslatePoint(new Point(0, 0), _surface); return new Point(p.X, p.Y - s.Height - 6); }, _person);
        internal void PowerMenu()
        {
            StartChoice C(string text, PowerChoice what, string confirm = null) => new StartChoice { Text = text, Confirm = confirm, Run = () => { Close_(false); _host.Power(what); } };
            _menu.Open("Power menu", new[]
            {
                C("Lock", PowerChoice.Lock), C("Sleep", PowerChoice.Sleep), new StartChoice(),
                C("Sign out", PowerChoice.SignOut, "Sign out now?"), C("Restart", PowerChoice.Restart, "Restart now?"), C("Shut down", PowerChoice.ShutDown, "Shut down now?"),
            }, s => { var p = _power.TranslatePoint(new Point(_power.ActualWidth, 0), _surface); return new Point(p.X - s.Width, p.Y - s.Height - 6); }, _power);
        }

        // ---- keys

        void OnText(object sender, TextCompositionEventArgs e)
        {
            if (!_open || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
            e.Handled = true; ToSearch(e.Text);
        }
        void OnKey(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (!_open || (e.IsRepeat && (key == Key.Enter || key == Key.Space))) { e.Handled = true; return; }      // a held key must not answer "Restart now?"
            if (Press(key, Keyboard.Modifiers)) e.Handled = true;
        }
        IInputElement Focused => FocusManager.GetFocusedElement(this);
        void Focus_(UIElement e) { if (e == null) return; if (_keyboard) e.Focus(); else FocusManager.SetFocusedElement(this, (IInputElement)e); }

        /// True when the key is used up. Enter, Space and Tab are left to the focused button.
        internal bool Press(Key key, ModifierKeys mods)
        {
            var f = Focused;
            if (key == Key.Escape) { if (_drag != null) EndDrag(false); else if (_menu.IsOpen) _menu.Close(true); else Dismiss(); return true; }
            if (key == Key.F4 && mods == ModifierKeys.Alt) { Dismiss(); return true; }
            if (_menu.IsOpen)
            {
                if (key == Key.Up) _menu.Step(f, -1); else if (key == Key.Down) _menu.Step(f, 1); else return key is Key.Left or Key.Right or Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Apps;
                return true;
            }
            if (key == Key.Apps || (key == Key.F10 && mods == ModifierKeys.Shift))
            {
                var id = (f as PinTile)?.Id ?? (f as AppRow)?.Line?.App?.Id; if (id == null) return true;
                var b = (Button)f; AppMenu(id, b.TranslatePoint(new Point(f is PinTile ? b.ActualWidth / 2 : 46, b.ActualHeight / 2), _surface), b); return true;
            }
            if (mods == ModifierKeys.Control && f is PinTile m && key is Key.Left or Key.Right or Key.Up or Key.Down)
            {
                int from = _tiles.IndexOf(m), to = from + (key == Key.Left ? -1 : key == Key.Right ? 1 : key == Key.Up ? -Columns : Columns);
                if (to >= 0 && to < _tiles.Count) { var rest = _tiles.Where(t => t != m).ToList(); MovePin(m.Id, to < rest.Count ? rest[to].Id : null); m.BringIntoView(); }
                return true;
            }
            var step = key switch { Key.Left => -1, Key.Right => 1, Key.Up => -10, Key.Down => 10, Key.PageUp => -100, Key.PageDown => 100, Key.Home => -1000, Key.End => 1000, _ => 0 };
            if (step == 0 || mods != ModifierKeys.None) return false;
            if (f is PinTile tile) InPins(_tiles.IndexOf(tile), step);
            else if (f is AppRow row) InList(_lines.IndexOf(row.Line), step);
            else if (f is PanelButton b && _foot.Contains(b))
            {
                if (step == -10) { if (_all) FocusRow(_row, 1); else FocusTile(_tiles.Count - 1); }
                else if (Math.Abs(step) == 1) Focus_(_foot[Math.Max(0, Math.Min(_foot.Count - 1, _foot.IndexOf(b) + step))]);
            }
            else if (ReferenceEquals(f, _switch) && step == -10) Focus_(_search);
            else if (step > 0) { if (_all) FocusRow(_row, 1); else FocusTile(0); }
            return true;
        }
        void InPins(int i, int step)
        {
            int c = Columns, last = _tiles.Count - 1;
            switch (step)
            {
                case -1: case 1: if (i + step >= 0 && i + step <= last) FocusTile(i + step); break;
                case -10: if (i < c) Focus_(_switch); else FocusTile(i - c); break;
                case 10: if (i + c <= last) FocusTile(i + c); else if (i / c < last / c) FocusTile(last); else Focus_(_foot[0]); break;
                default: FocusTile(step < 0 ? (step == -100 ? Math.Max(i % c, i - 3 * c) : 0) : step == 100 ? Math.Min(last, i + 3 * c) : last); break;
            }
        }
        void FocusTile(int i) { if (i < 0 || i >= _tiles.Count) { Focus_(_switch); return; } _tiles[i].BringIntoView(); Focus_(_tiles[i]); }
        void InList(int i, int step)
        {
            int page = Math.Max(1, (int)(_list.Scroll.ViewportHeight / AppRow.High) - 1);
            switch (step)
            {
                case -10: if (i <= 1) Focus_(_switch); else FocusRow(i - 1, -1); break;
                case 10: if (i >= _lines.Count - 1) Focus_(_foot[0]); else FocusRow(i + 1, 1); break;
                case -100: FocusRow(Math.Max(1, i - page), -1); break;
                case 100: FocusRow(Math.Min(_lines.Count - 1, i + page), 1); break;
                case -1000: FocusRow(0, 1); break;
                case 1000: FocusRow(_lines.Count - 1, -1); break;
            }
        }
        /// Letters are skipped in the given direction. A letter is always followed by an app.
        void FocusRow(int i, int skip)
        {
            if (_lines.Count == 0) { Focus_(_switch); return; }
            if (_lines[i].App == null) i += i == 0 ? 1 : skip;
            _row = i; Focus_(_list.Row(i));
        }

        // ---- visuals

        internal void ShowPage(bool all, bool animate = true)
        {
            _all = all; _pinPage.Visibility = all ? Visibility.Collapsed : Visibility.Visible; _allPage.Visibility = all ? Visibility.Visible : Visibility.Collapsed;
            _title.Text = all ? "All apps" : "Pinned"; _row = 0;
            var ink = Theme.Current.SubB; var icon = Ui.Icon("chev", 14, ink); var text = Ui.Text(all ? "Pinned" : "All apps", ink, 13);
            if (all) { icon.RenderTransformOrigin = new Point(.5, .5); icon.RenderTransform = new RotateTransform(180); }
            icon.Margin = all ? new Thickness(0, 0, 4, 0) : new Thickness(4, 0, 0, 0);
            _switch.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { all ? icon : (UIElement)text, all ? text : (UIElement)icon } };
            AutomationProperties.SetName(_switch, all ? "Pinned, go back" : "All apps");
            if (animate && Ui.Motion) (all ? _allPage : _pinPage).BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ui.Time(140)) { EasingFunction = Ui.Ease, FillBehavior = FillBehavior.Stop });
        }
        void Paint() { if (!HasBlur && Hwnd != IntPtr.Zero) _surface.Background = Theme.B(Theme.Current.Solid); }
        void Build()
        {
            var t = Theme.Current; Foreground = t.InkB;
            var glass = Ui.Icon("search", 18, t.SubB); glass.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(glass, Dock.Left);
            _search = new PanelButton(10, "Search apps, files and settings") { Height = 44, Padding = new Thickness(14, 0, 14, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.IBeam,
                Content = new DockPanel { Children = { glass, Ui.Text("Search apps, files and settings", t.SubB) } } };
            _search.Click += (s, e) => ToSearch("");
            var field = new Border { CornerRadius = new CornerRadius(10), Background = t.HoverB, Margin = new Thickness(Side + 6, 20, Side + 6, 0), Child = _search };

            _title = Ui.Text("", t.InkB, 14, FontWeights.SemiBold); AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level1);
            _switch = new PanelButton(6, "All apps") { Height = 30, Padding = new Thickness(10, 0, 8, 0) }; _switch.Click += (s, e) => ShowPage(!_all); DockPanel.SetDock(_switch, Dock.Right);
            var head = new DockPanel { Margin = new Thickness(Side + 10, 14, Side + 6, 6), Children = { _switch, _title } };

            _grid = new Canvas { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top }; _tiles = new List<PinTile>();
            KeyboardNavigation.SetTabNavigation(_grid, KeyboardNavigationMode.Once); AutomationProperties.SetName(_grid, "Pinned");
            _pinScroll = new ScrollViewer { Content = _grid, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
            _none = Ui.Text("Nothing pinned. Right-click an app in All apps to pin it.", t.SubB); _none.HorizontalAlignment = HorizontalAlignment.Center; _none.IsHitTestVisible = false;
            _pinPage = new Grid { Margin = new Thickness(Side, 0, 0, 0), Children = { new Border { Margin = new Thickness(0, 0, Side, 0), Child = _pinScroll }, _none, new ScrollHandle(_pinScroll) } };
            _list = new AppList(NewRow, (id, ready) => LoadIcon(id, 24, ready)) { Margin = new Thickness(0, 0, Side, 0) };
            _allPage = new Grid { Margin = new Thickness(Side, 0, 0, 0), Children = { _list, new ScrollHandle(_list.Scroll) } };
            var pages = new Grid { ClipToBounds = true, Children = { _pinPage, _allPage } };

            _user = Ui.Text(_userName, t.InkB, 14, FontWeights.SemiBold); _user.Margin = new Thickness(12, 0, 0, 0); _face = new Border { VerticalAlignment = VerticalAlignment.Center }; Face();
            _person = new PanelButton(10, "Your folders") { Height = 44, Padding = new Thickness(6, 0, 14, 0), HorizontalAlignment = HorizontalAlignment.Left, Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _face, _user } } }; _person.Click += (s, e) => PersonMenu();
            var set = Foot("Settings", StartIcons.Gear, () => { Close_(false); SettingsRequested?.Invoke(); }); AutomationProperties.SetName(set, "Settings for Gloop"); var lockIt = Foot("Lock", StartIcons.Lock, () => { Close_(false); _host.Power(PowerChoice.Lock); });
            _power = Foot("Power", StartIcons.Power, PowerMenu); _foot = new List<PanelButton> { _person, set, lockIt, _power };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; foreach (var b in _foot.Skip(1)) buttons.Children.Add(b); DockPanel.SetDock(buttons, Dock.Right);
            var foot = new Border { Height = 64, Child = new DockPanel { Margin = new Thickness(Side + 2, 0, Side + 4, 6), Children = { buttons, _person } } };

            var all = new DockPanel(); DockPanel.SetDock(field, Dock.Top); DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
            foreach (var x in new UIElement[] { field, head, foot, pages }) all.Children.Add(x);
            KeyboardNavigation.SetTabNavigation(all, KeyboardNavigationMode.Cycle);
            _menu = new StartMenuLayer(Focus_);
            _surface = Ui.Surface(Radius, new Grid { Children = { all, _menu } }); _surface.Width = _w; _surface.Height = _h; _surface.IsHitTestVisible = _open; Paint();
            _root.Children.Clear();
            _root.Children.Add(new AdornerDecorator { Child = _surface, Margin = new Thickness(Room), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
            ShowPage(_all, false);
        }
        PanelButton Foot(string text, string icon, Action run)
        {
            var b = new PanelButton(10, text) { Width = 40, Height = 40, HorizontalContentAlignment = HorizontalAlignment.Center, ToolTip = text, Content = StartIcons.Draw(icon, 20, Theme.Current.SubB) }; b.Click += (s, e) => run(); return b;
        }
        void NewRow(AppRow r)
        {
            r.Click += (s, e) => { if (r.Line?.App != null) Launch(r.Line.App.Id); };
            r.GotFocus += (s, e) => { if (r.Line != null) _row = _lines.IndexOf(r.Line); };
            r.MouseRightButtonUp += (s, e) => { var app = r.Line?.App; if (app == null) return; e.Handled = true; AppMenu(app.Id, e.GetPosition(_surface), r); };
        }

        // For tests.
        internal IReadOnlyList<PinTile> TilesForTest => _tiles; internal AppList ListForTest => _list; internal IReadOnlyList<StartLine> LinesForTest => _lines; internal StartMenuLayer MenuForTest => _menu;
        internal IInputElement FocusForTest => Focused; internal Button SearchForTest => _search; internal Button SwitchForTest => _switch; internal IReadOnlyList<Button> FootForTest => _foot; internal bool AllForTest => _all; internal Size PanelForTest => new Size(_w, _h);
        internal void TypeForTest(string text) { var c = new TextComposition(InputManager.Current, this, text); OnText(this, new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice, c) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent }); }
    }
}
