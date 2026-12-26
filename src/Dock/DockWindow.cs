using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// The dock: pinned apps, running apps, a hairline and the Recycle Bin on a glass bar at the bottom of the primary monitor.
    ///
    /// The window spans the monitor's width and never resizes; everything moves inside it. Sizes follow from the pointer's place
    /// in the *resting* bar only, and the widened bar is shifted so the spot under the pointer stays under it. That way layout
    /// never feeds back into itself and the icon under the pointer is always the largest one.
    public class DockWindow : GlassWindow
    {
        internal override bool Flows => false;
        protected override bool IconsOnly => true;
        double Grow = 24; double Gap = 12, Radius = 20; const double Pad = 12, BarH = 68, Reach = 130, Edge = 8, Headroom = 90, AwayBy = 84;
        const int WM_BIN = 0x8000 + 77;

        readonly DockHost _host;
        readonly Canvas _outer = new Canvas(), _root = new Canvas();
        /// While the dock is away for a window, this thin line at the screen edge brings it back.
        readonly System.Windows.Shapes.Rectangle _strip = new System.Windows.Shapes.Rectangle { Fill = Theme.B(Color.FromArgb(1, 0, 0, 0)), Visibility = Visibility.Collapsed };
        readonly DispatcherTimer _dwell = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) }, _linger = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) },
            _guard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };       // only while the dock is away for a window
        readonly DockSurface _bar = new DockSurface();
        readonly TranslateTransform _slide = new TranslateTransform(), _tipAt = new TranslateTransform();
        readonly Border _tip = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 4, 10, 5), Opacity = 0, IsHitTestVisible = false };
        readonly TextBlock _tipText = new TextBlock { FontSize = 13, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly DockItem _sep = new DockItem(DockKind.Separator, "|", null), _bin = new DockItem(DockKind.Bin, "bin", "Recycle Bin"), _start = new DockItem(DockKind.Start, "start", "Start");
        readonly Tween _near = new Tween(), _away = new Tween(1), _fit = new Tween(1), _tipShown = new Tween();
        readonly DispatcherTimer _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };       // runs only while the pointer is on the dock

        List<DockItem> _items = new List<DockItem>();       // left to right, including icons that are shrinking away
        List<string> _pins;
        double _s = 1, _w, _h, _pointer; int _px;            // scale, window size in DIPs, pointer x in DIPs, icon size in pixels
        double _barX, _barW, _restX, _restW, _edgeX; Native.RECT _mon, _zone;
        bool _covered, _reveal, _syncLater;      // a window is where the dock rests; shown anyway for the pointer; refresh waiting for a drag
        bool _over, _hooked, _dirty, _shown, _full, _binBusy, _binAgain, _closed;
        TimeSpan _lastFrame = TimeSpan.MinValue; DateTime _binRead;
        DockItem _hover, _pressed, _drag; Point _pressAt; double _grab; MouseButton _pressedWith;
        DockMenu _menu; uint _binWatch;

        public DockWindow(int monitor = 0) : this(new DockHost { Monitor = monitor }) { }
        internal DockWindow(DockHost host) : base(false)
        {
            _host = host; Grow = host.Growth; Shape(); Shadow = Elevation.Dock; Title = "Dock"; System.Windows.Automation.AutomationProperties.SetName(this, "Dock");
            _tip.Child = _tipText; _tip.RenderTransform = _tipAt;
            _root.RenderTransform = _slide; _root.UseLayoutRounding = false; _root.Opacity = 0;
            _sep.Ready = true; _sep.Presence.Set(1); _bin.Presence.Set(1); _start.Ready = true; _start.Presence.Set(1); _start.Invoked = () => Click(_start, false); _bin.Invoked = () => Click(_bin, false);
            _root.Children.Add(_bar); _root.Children.Add(_sep); _root.Children.Add(_bin); _root.Children.Add(_tip);
            Panel.SetZIndex(_tip, 10);
            _items.Add(_sep); _items.Add(_bin);
            _outer.Children.Add(_strip); _outer.Children.Add(_root); Content = _outer; Recolour();
            _dwell.Tick += (s, e) => { _dwell.Stop(); if (_closed || _full || _away.Target != 1) return; _reveal = true; SetTopmost(true); Settle(); PointerAt(_edgeX, _h - 1); _linger.Stop(); _linger.Start(); };
            _guard.Tick += (s, e) => KeepEdge(); _peek.Tick += (s, e) => ShowPeek();
            _linger.Tick += (s, e) =>
            {
                _linger.Stop(); if (_closed || _over || _menu != null || _drag != null) return;
                if (PointerInside() || PointerAtEdge()) { _linger.Start(); return; }
                _reveal = false; Settle();
            };
            _watch.Tick += (s, e) => { if (_drag == null && !PointerInside()) Leave(); };
        }

        // ---- Start and stop

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _bar.Opaque = !HasBlur; SetGlassOpacity(0);
            HwndSource.FromHwnd(Hwnd).AddHook(Hook);
            Remeasure();
            try { _binWatch = RecycleBin.Watch(Hwnd, WM_BIN); } catch (Exception x) { Log.Write("dock: no recycle bin notifications: " + x.Message); }
            Theme.Changed += Recolour; AppIcons.Changed += IconChanged; SystemEvents.DisplaySettingsChanged += DisplayChanged; Settings.Changed += Update; _size = _host.Size; _host.Listen(Refresh);
            Begin();
        }
        async void Begin()
        {
            try
            {
                // Pins need the app list. Give it a few seconds, then go on with whatever is known.
                for (int i = 0; i < 50 && !_host.CatalogReady && !_closed; i++) await Task.Delay(100);
                if (_closed) return;
                var pins = _host.LoadPins();
                if (pins == null) { pins = _host.TaskbarPins() ?? new List<string>(); _pins = pins.ToList(); if (_pins.Count > 0 && !Settings.LoadFailed) _host.SavePins(_pins.ToList()); }
                _pins = pins.ToList();
                Sync(); await ReadBin();
                for (int i = 0; i < 20 && _items.Any(x => !x.Ready) && !_closed; i++) await Task.Delay(50);
                if (_closed) return;
                _shown = true;
                foreach (var x in _items.Where(x => x.Ready && !x.Leaving)) x.Presence.Set(1);
                _fit.Set(FitScale());
                _covered = _host.Covered; Settle(); Wake();
            }
            catch (Exception x) { Log.Write("dock could not start: " + x); }
        }
        protected override void OnClosed(EventArgs e)
        {
            _closed = true; _watch.Stop(); _dwell.Stop(); _linger.Stop(); _guard.Stop(); _peek.Stop(); _menu?.Dismiss(false);
            Theme.Changed -= Recolour; AppIcons.Changed -= IconChanged; SystemEvents.DisplaySettingsChanged -= DisplayChanged; Settings.Changed -= Update; _host.Unlisten(Refresh);
            _host.SetZone(new Native.RECT()); RecycleBin.Unwatch(_binWatch);
            if (_hooked) { CompositionTarget.Rendering -= Frame; _hooked = false; }
            base.OnClosed(e);
        }
        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == WM_BIN) { handled = true; var _ = ReadBin(); }
            return IntPtr.Zero;
        }
        void DisplayChanged(object s, EventArgs e) => Dispatcher.BeginInvoke(new Action(Remeasure));
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Dispatcher.BeginInvoke(new Action(Remeasure)); }

        /// Reads the monitor and places the window along its bottom edge.
        void Remeasure()
        {
            if (_closed || Hwnd == IntPtr.Zero) return;
            var m = _mon = Native.MonitorAt(_host.Monitor, out _s);
            double h = Math.Round((Headroom + BarH + Edge) * _s);
            Place(m.Left, m.Bottom - h, m.Width, h);
            _w = m.Width / _s; _h = h / _s;
            _bar.Redraw(Math.Max(1, Math.Floor(_s)) / _s);
            foreach (var i in _items) { i.Line.Width = i.Wants ? 20 : 12; i.Line.Height = Snap(2); }
            var px = (int)Math.Ceiling((DockItem.Rest + Grow) * Math.Max(.75, _host.Size) * _s);
            if (px != _px) { _px = px; foreach (var i in _items) if (i.Kind == DockKind.App || i.Kind == DockKind.Folder || i.Kind == DockKind.Group) LoadIcon(i); _binRead = default(DateTime); if (_shown) { var _ = ReadBin(); } }
            _fit.Set(FitScale()); Wake();
        }
        double Snap(double dip) => Math.Max(1, Math.Round(dip * _s, MidpointRounding.AwayFromZero)) / _s;

        void Recolour()
        {
            var t = Theme.Current; _bar.InvalidateVisual();
            foreach (var i in _items) { i.InvalidateVisual(); i.Line.Fill = i.Wants ? DockItem.Amber : t.InkB; }
            _tipText.FontSize = Ui.Pt(13); var c = t.Glass; c.A = 235;      // the label has no blur of its own, so it is less transparent
            _tip.Background = Theme.B(c); _tip.BorderBrush = t.EdgeB; _tipText.Foreground = t.InkB;
        }

        // ---- What is in the dock

        /// Call when a setting that concerns the dock changed.
        public void Update()
        {
            if (_closed) return;
            // The Start menu can change the pins too.
            var pins = _host.LoadPins(); if (pins != null && _pins != null && _drag == null && !pins.SequenceEqual(_pins)) _pins = pins.ToList();
            double gap = Gap, round = Radius; Shape(); if (gap != Gap || round != Radius) _fit.To(FitScale(), 0);
            Refresh();
            if (Grow != _host.Growth || _size != _host.Size) { Grow = _host.Growth; _size = _host.Size; Remeasure(); }
            Wake();
        }
        double _size;
        void Shape() { Gap = Math.Max(2, Math.Min(24, Settings.Current.DockGap)); Radius = Math.Max(0, Math.Min(34, Settings.Current.DockCorners)); }
        /// The pointer is on the Start button: its click decides about the Start menu, nobody else should.
        public bool OverStart => _hover == _start && _over;
        /// Adds "Dock settings" to the menus.
        public Action SettingsRequested;
        /// Our own Start menu; null = the one of Windows.
        public Action StartRequested;
        public Action TaskManagerRequested, AddFolderRequested;
        /// Centre and bottom for a popup above the icon, physical pixels.
        public Action<string, double, double> FolderRequested; public Action<IntPtr, double, double> ArrangeRequested;
        /// The pointer rests on an app with open windows; PreviewLeft: it went away (true = at once).
        public Action<List<WinInfo>, double, double> PreviewRequested; public Action<bool> PreviewLeft;
        readonly DispatcherTimer _peek = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) }; DockItem _peeked;
        Point Above(DockItem i) => new Point(_mon.Left + (i.X + i.W / 2) * _s, _mon.Bottom - (_h - BarTop + 14) * _s);
        internal static bool Downloading;
        /// The browser used last.
        static DockItem BrowserOf(List<DockItem> all) { foreach (var w in WindowTracker.Windows) if (WorkspaceMath.IsBrowser(w.ExePath)) return all.FirstOrDefault(i => i.Kind == DockKind.App && i.Windows.Any(x => x.Handle == w.Handle)); return null; }
        internal void ShowDownloads() => Sync();
        internal Action<string, string, int, Action<string>> VolumeRequested; System.Windows.Threading.DispatcherTimer _said; int _wheel;
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e); if (VolumeRequested == null || !Settings.Current.DockWheel || _drag != null || _menu != null) return; var p = e.GetPosition(this); var i = Inside(p.X, p.Y) ? Hit(p.X) : null; if (i == null || i.Kind != DockKind.App) return; e.Handled = true;
            _wheel += e.Delta; var n = _wheel / 120; if (n == 0) return; _wheel -= n * 120; var exe = i.Windows.Select(w => w.ExePath).FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? AppCatalog.Find(i.Key)?.ExePath; HidePreview(true); if (exe == null) { Tell(i, i.Title + " makes no sound now"); return; } VolumeRequested(exe, i.Title, n, t => Tell(i, t));
        }
        /// The label says something else for a moment.
        void Tell(DockItem i, string text)
        {
            if (_hover != i || !_over) return; _tipText.Text = text; _tipShown.To(1, 80); if (_said == null) { _said = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) }; _said.Tick += (s, e) => { _said.Stop(); if (_hover != null) _tipText.Text = _hover.Title; Wake(); }; } _said.Stop(); _said.Start(); Wake();
        }
        void HidePreview(bool now) { _peek.Stop(); if (_peeked == null) return; _peeked = null; PreviewLeft?.Invoke(now); }
        /// One preview is open: moving on to the next icon switches at once.
        void Peek(DockItem i)
        {
            if (PreviewRequested == null || !Settings.Current.DockPreviews || i == _peeked) return; _peek.Stop();
            if (i == null || i.Kind != DockKind.App || i.Windows.Count == 0 || _menu != null) { HidePreview(false); return; }
            if (_peeked != null) ShowPeek(); else _peek.Start();
        }
        void ShowPeek()
        {
            _peek.Stop(); var i = _hover; if (_closed || !_over || i == null || _menu != null || _drag != null || i.Windows.Count == 0) return;
            _peeked = i; _tipShown.To(0, 80); Wake(); var at = Above(i); PreviewRequested(i.Windows.ToList(), at.X, at.Y - (i.W - DockItem.Rest * _fit.Value) * _s);
        }
        void Refresh()
        {
            if (_closed) return;
            if (_drag != null) _syncLater = true;       // a refresh would put the dragged icon back
            else if (_pins != null) Sync();
            if (_host.Covered != _covered) { _covered = !_covered; _reveal = _covered && (_over || _menu != null || _drag != null); }
            if (_host.FullScreen != _full)
            {
                _full = _host.FullScreen;
                if (_full) { Leave(); _menu?.Dismiss(false); _reveal = false; if (!_shown || (_away.Value == 1 && !_away.Active)) OutOfTheWay(); }
                else SetTopmost(true);
                Wake();
            }
            Settle();
        }
        /// Slides the dock in or out to match the current situation.
        void Settle()
        {
            if (!_shown) return;
            var away = _full || (_covered && !_reveal);
            if (away != (_away.Target == 1)) { if (away) Leave(); _away.To(away ? 1 : 0, away ? 200 : 420, !away); Wake(); }
            var guard = away && !_full; if (guard != _guard.IsEnabled) { if (guard) { _guard.Start(); KeepEdge(); } else _guard.Stop(); }
        }
        [System.Runtime.InteropServices.DllImport("user32")] static extern IntPtr WindowFromPoint(Native.POINT p);
        [System.Runtime.InteropServices.DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint f);
        /// An auto-hidden taskbar waits on the same edge and Windows keeps putting it on top. Ours goes above it in the dock's
        /// width; left and right of that the edge still opens the taskbar. While the taskbar is out, it is left alone.
        void KeepEdge()
        {
            var top = GetAncestor(WindowFromPoint(new Native.POINT { X = (_zone.Left + _zone.Right) / 2, Y = _mon.Bottom - 1 }), 2);
            if (top == Hwnd || top == IntPtr.Zero || !Native.GetWindowRect(top, out var r)) return;
            if (r.Top < _mon.Bottom - 8 && r.Top > _mon.Top + 8) return;       // a real window or an open taskbar, not a waiting one
            SetTopmost(true);
        }
        /// Below everything, so a full-screen game keeps the screen to itself.
        void OutOfTheWay()
        {
            SetTopmost(false);
            const uint f = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE;
            Native.SetWindowPos(Hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, f); Native.SetWindowPos(Backing, Native.HWND_BOTTOM, 0, 0, 0, 0, f);
        }

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// Matches the row of icons to pins + running apps; new ones grow in, old ones shrink away.
        void Sync()
        {
            var want = new List<DockItem>(); bool changed = false;       // window titles change all the time; only redraw for more than that
            DockItem Get(string id, AppEntry app, string name)
            {
                var i = _items.FirstOrDefault(x => x.Kind == DockKind.App && Same(x.Key, id));
                if (i == null)
                {
                    i = new DockItem(DockKind.App, id, name) { LaunchId = app?.Id ?? id }; var me = i; i.Invoked = () => Click(me, false);
                    i.Line.Width = 12; i.Line.Height = Snap(2); i.Line.Fill = Theme.Current.InkB;
                    LoadIcon(i);
                }
                else if (app != null && i.Title != app.Name) { i.Title = app.Name; System.Windows.Automation.AutomationProperties.SetName(i, app.Name ?? ""); }
                if (i.Leaving) { changed = true; i.Leaving = false; if (i.Ready) i.Presence.To(1, 180); }
                i.Windows = new List<WinInfo>(); want.Add(i); return i;
            }
            foreach (var id in _pins)
            {
                if (want.Any(x => Same(x.Key, id))) continue;
                if (DockGroups.Is(id)) { var g = _host.Group(id); if (g != null) want.Add(GroupItem(id, g)); continue; }
                var app = _host.Find(id);
                if (app == null && !DockHost.IsPath(id)) continue;     // uninstalled: stays in the settings, not in the dock
                Get(id, app, app?.Name ?? System.IO.Path.GetFileNameWithoutExtension(id)).Pinned = true;
            }
            DockItem GroupItem(string id, DockGroup g)
            {
                var i = _items.FirstOrDefault(x => x.Kind == DockKind.Group && x.Key == id); var inside = string.Join("|", g.Apps);
                if (i == null) { var me = i = new DockItem(DockKind.Group, id, g.Name) { LaunchId = id, Content = inside }; i.Invoked = () => Click(me, false); LoadIcon(i); } else if (i.Content != inside) { i.Content = inside; LoadIcon(i); }
                if (i.Title != g.Name) { i.Title = g.Name; System.Windows.Automation.AutomationProperties.SetName(i, g.Name); } i.Pinned = true; if (i.Leaving) { changed = true; i.Leaving = false; if (i.Ready) i.Presence.To(1, 180); } return i;
            }
            // Unpinned running apps keep the order in which they appeared; Windows itself is in most-recently-used order.
            var fresh = new List<DockItem>(); var pinned = want.Count;
            foreach (var w in _host.Windows)
            {
                var app = w.AppId == null ? null : _host.Find(w.AppId);
                var id = app?.Id ?? w.ExePath ?? w.AppId; if (id == null) continue;
                var i = want.FirstOrDefault(x => Same(x.Key, id)) ?? (app != null ? null : want.FirstOrDefault(x => w.ExePath != null && Same(_host.Find(x.Key)?.ExePath, w.ExePath)));
                if (i == null) { i = Get(id, app, app?.Name ?? w.AppName ?? ""); i.Pinned = false; }
                i.Windows.Add(w);
            }
            var running = want.Skip(pinned).ToList(); want.RemoveRange(pinned, running.Count);
            want.AddRange(running.OrderBy(x => { var n = _items.IndexOf(x); return n < 0 ? int.MaxValue : n; }));
            void Keep(DockItem i) { if (i.Leaving) { changed = true; i.Leaving = false; i.Presence.To(1, 180); } }
            var folders = _host.Folders(); if (_host.ShowsBin || folders.Count > 0) { want.Add(_sep); Keep(_sep); }
            foreach (var path in folders)
            {
                var i = _items.FirstOrDefault(x => x.Kind == DockKind.Folder && Same(x.Key, path)); if (i != null) { want.Add(i); Keep(i); continue; }
                var me = i = new DockItem(DockKind.Folder, path, FolderName(path)) { LaunchId = path }; i.Invoked = () => Click(me, false); want.Add(i); LoadIcon(i);
            }
            if (_host.ShowsBin) { want.Add(_bin); Keep(_bin); }
            if (_host.ShowsStart) { want.Insert(0, _start); Keep(_start); }

            // Icons that go away stay beside their left neighbour until they have shrunk.
            for (int n = 0; n < _items.Count; n++)
            {
                var i = _items[n]; if (want.Contains(i)) continue;
                i.Pinned = false; i.Windows.Clear(); if (!i.Leaving) { changed = true; i.Leaving = true; i.Presence.To(0, 180); }
                if (_drag == i) EndDrag(false);
                want.Insert(n == 0 ? 0 : want.IndexOf(_items[n - 1]) + 1, i);
            }
            var loading = Downloading ? BrowserOf(want) : null;
            foreach (var i in want)
            {
                i.Busy = Downloading && !i.Leaving && (i == loading || i.Kind == DockKind.Folder && Same(i.Key.TrimEnd('\\'), Downloads.Folder));
                if (i.Kind == DockKind.App) i.Badge = _host.ShowsBadges ? DockHost.Unread(i.Windows) : 0;
                if (!_root.Children.Contains(i)) { _root.Children.Add(i); _root.Children.Add(i.Line); }
                var wants = i.Kind == DockKind.App && Settings.Current.DockReacts && i.Windows.Any(w => Attention.Wants(w.Handle)); if (wants != i.Wants) { i.Wants = wants; i.Line.Fill = wants ? DockItem.Amber : Theme.Current.InkB; i.Line.Width = wants ? 20 : 12; if (wants) Hop(i); changed = true; }
                var line = i.Windows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (i.Line.Visibility != line) { i.Line.Visibility = line; changed = true; }
            }
            if (!changed && want.SequenceEqual(_items)) return;
            Reorder(want);
            _fit.To(FitScale(), 180); Wake();
        }
        static string FolderName(string p) { var n = System.IO.Path.GetFileName(p.TrimEnd('\\')); return n.Length > 0 ? n : p; }
        /// Swaps in a new order; icons glide from where they were.
        void Reorder(List<DockItem> next)
        {
            Layout(); var before = _items.ToDictionary(i => i, i => i.RestX + i.RestW / 2);
            _items = next; Layout();
            foreach (var i in _items)
                if (i != _drag && before.TryGetValue(i, out var x) && Math.Abs(x - i.RestX - i.RestW / 2) > .5)
                { var from = i.Shift.Value + x - i.RestX - i.RestW / 2; i.Shift.Set(from); i.Shift.To(0, 180); }
        }

        /// An app got another picture; a group shows those of its apps.
        void IconChanged(string id) { foreach (var i in _items.ToArray()) if (i.Kind == DockKind.Group || i.Kind == DockKind.App && Same(i.LaunchId, id)) LoadIcon(i); }
        async void LoadIcon(DockItem i)
        {
            int px = _px; var id = i.LaunchId; double fit = .94; bool tile = false; ImageSource icon = null;
            if (px == 0) return; var dark = Theme.Current.IsDark; var inside = i.Kind == DockKind.Group ? _host.Group(id)?.Apps.Take(4).ToList() ?? new List<string>() : null;
            try { icon = await Task.Run(() => { var s = inside != null ? DockGroups.Picture(inside.Select(a => _host.Icon(a, Math.Max(16, px * 2 / 5))).ToList(), dark) : i.Kind == DockKind.Folder ? _host.FolderIcon(id, px) : _host.Icon(id, px); if (s != null) fit = DockItem.Fit(s, out tile); return s; }); }
            catch (Exception x) { Log.Write("dock: icon failed: " + x.GetType().Name); }
            if (_closed || px != _px) return;
            i.SetIcon(icon, fit, tile);
            if (_shown && !i.Leaving) i.Presence.To(1, 180);
            Wake();
        }
        async Task ReadBin()
        {
            if (_binBusy) { _binAgain = true; return; } _binBusy = true;
            try
            {
                if (_shown) await Task.Delay(400);      // changes come in bursts
                _binRead = DateTime.UtcNow; int px = _px; double fit = .94; bool full = false;
                var icon = await Task.Run(() => { full = RecycleBin.IsFull(); var s = RecycleBin.Icon(full, px) ?? _host.Icon(DockHost.BinPath, px); if (s != null) fit = DockItem.Fit(s, out _); return s; });
                if (!_closed) { _bin.SetIcon(icon, fit, false); System.Windows.Automation.AutomationProperties.SetName(_bin, full ? "Recycle Bin, full" : "Recycle Bin, empty"); Wake(); }
            }
            catch (Exception x) { Log.Write("dock: recycle bin: " + x.Message); _bin.Ready = true; }
            finally { _binBusy = false; }
            if (_binAgain && !_closed) { _binAgain = false; await ReadBin(); }
        }

        // ---- Layout and frames

        /// Below 1 when the fully widened bar would not fit on the monitor.
        double FitScale()
        {
            int n = _items.Count(i => !i.Leaving && i.Kind != DockKind.Separator);
            double full = 2 * Pad + 2 + 1 + n * DockItem.Rest + n * Gap + Grow * 4 * Reach / Math.PI / (DockItem.Rest + Gap) + Grow;
            return Math.Min(_host.Size, (_w - 16) / full);
        }
        void Layout()
        {
            double k = _fit.Value, e = _near.Value, x = (Pad + 1) * k, gap = 0;
            foreach (var i in _items)
            {
                var p = i.Presence.Value; i.RestW = (i.Kind == DockKind.Separator ? 1 : DockItem.Rest) * k * p;
                i.RestX = x; gap = Gap * k * p; x += i.RestW + gap;
            }
            double rest = x - gap + (Pad + 1) * k, left = Math.Round((_w - rest) / 2 * _s) / _s; _restX = left; _restW = rest; double u = Math.Max(0, Math.Min(rest, _pointer - left));
            // Lay the widened row out from 0 and find where the pointer's resting spot u ends up in it.
            double m = (Pad + 1) * k, at = u; bool found = u <= m;
            foreach (var i in _items)
            {
                i.W = i.RestW; var d = Math.Abs(u - i.RestX - i.RestW / 2) / (Reach * k);
                if (i.Kind != DockKind.Separator && d < 1) i.W += Grow * k * i.Presence.Value * e * Math.Cos(d * Math.PI / 2);
                i.X = m; gap = Gap * k * i.Presence.Value;
                if (!found && u <= i.RestX + i.RestW) { at = i.RestW > 0 ? m + (u - i.RestX) / i.RestW * i.W : m; found = true; }
                else if (!found && u <= i.RestX + i.RestW + gap) { at = m + i.W + u - i.RestX - i.RestW; found = true; }
                m += i.W + gap;
            }
            _barW = m - gap + (Pad + 1) * k; if (!found) at = _barW - (rest - u);
            _barX = left + u - at;
            foreach (var i in _items) { i.X += _barX; i.RestX += left; }
        }
        double BarTop => _h - Edge - BarH * _fit.Value;
        double IconBottom => _h - Edge - (Pad) * _fit.Value;

        void Wake()
        {
            _dirty = true;
            if (_hooked || _closed) return;
            _hooked = true; CompositionTarget.Rendering += Frame;
        }
        internal double LastFrameMs; internal int Frames;
        void Frame(object sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime; if (now == _lastFrame) return; _lastFrame = now;
            var clock = System.Diagnostics.Stopwatch.GetTimestamp();
            bool moving = false; void Step(Tween t) { t.Step(now); moving |= t.Active; }
            var awayMoved = _away.Active;
            Step(_near); Step(_away); Step(_fit); Step(_tipShown);
            foreach (var i in _items) { i.Step(now); moving |= i.Moving; }
            foreach (var i in _items.Where(i => i.Leaving && !i.Presence.Active && i.Presence.Value == 0).ToList()) { _items.Remove(i); _root.Children.Remove(i); _root.Children.Remove(i.Line); if (_hover == i) _hover = null; }
            Draw();
            if (awayMoved && !_away.Active && _away.Value == 1 && _full) OutOfTheWay();
            if (!moving && !_dirty) { CompositionTarget.Rendering -= Frame; _hooked = false; TellZone(); }
            _dirty = false;
            LastFrameMs = (System.Diagnostics.Stopwatch.GetTimestamp() - clock) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; Frames++;
        }
        /// Tells the window tracker where the dock rests, so it can say when a window is there.
        void TellZone()
        {
            var z = new Native.RECT { Left = _mon.Left + (int)(_restX * _s), Right = _mon.Left + (int)((_restX + _restW) * _s), Top = _mon.Bottom - (int)((_h - BarTop) * _s), Bottom = _mon.Bottom };
            if (z.Left == _zone.Left && z.Right == _zone.Right && z.Top == _zone.Top && z.Bottom == _zone.Bottom) return;
            _zone = z; _host.SetZone(z);
        }
        void Draw()
        {
            Layout();
            _strip.Visibility = _shown && !_full && _away.Target == 1 ? Visibility.Visible : Visibility.Collapsed;
            var all = _host.ReplacesTaskbar; _strip.Width = all ? _w : _restW; _strip.Height = 2 / _s; Canvas.SetLeft(_strip, all ? 0 : _restX); Canvas.SetTop(_strip, _h - 2 / _s);
            double k = _fit.Value, top = BarTop, bottom = IconBottom, slide = _away.Value * AwayBy, show = Math.Min(1, 1 - _away.Value);
            _slide.Y = slide; _root.Opacity = show;
            _bar.Set(_barX, top, _barW, BarH * k, Radius * k, show == 1 ? Edge : 0);
            SetGlass(_barX * _s, (top + slide) * _s, _barW * _s, BarH * k * _s, Radius * k * _s); SetGlassOpacity(show);
            foreach (var i in _items)
            {
                if (i.Kind == DockKind.Separator)
                {
                    // 40 high, 4 above the icons' baseline; one crisp pixel line
                    var h = 40 * k; var sx = Math.Round(i.X * _s) / _s; i.RenderTransform = new MatrixTransform(Snap(1), 0, 0, h / DockItem.Rest, sx, bottom - 4 * k - h); continue;
                }
                double x = i.X + i.Shift.Value, y = bottom - i.W - 8 * Math.Sin(i.Hop.Value * Math.PI);
                if (i == _drag) x = Math.Max(_barX, Math.Min(_barX + _barW - i.W, _pointer - _grab));
                i.Move(i.W / DockItem.Rest, x, y);
                i.Opacity = i.Presence.Value * (i == _pressed && _drag == null ? .75 : 1);
                i.LineAt.X = Math.Round((x + i.W / 2 - i.Line.Width / 2) * _s) / _s; i.LineAt.Y = Math.Round((bottom + 4 * k) * _s) / _s; i.Line.Opacity = i.Presence.Value;
            }
            if (_hover != null)
            {
                _tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); var z = _tip.DesiredSize;
                _tipAt.X = Math.Round(Math.Max(4, Math.Min(_w - z.Width - 4, _hover.X + _hover.W / 2 - z.Width / 2)) * _s) / _s;
                _tipAt.Y = Math.Round((Math.Min(top, bottom - _hover.W) - 8 - z.Height) * _s) / _s;
            }
            _tip.Opacity = _tipShown.Value;
        }

        // ---- Pointer

        DockItem Hit(double x)
        {
            var half = Gap * _fit.Value / 2;
            return _items.FirstOrDefault(i => i.Kind != DockKind.Separator && !i.Leaving && x >= i.X - half && x < i.X + i.W + half);
        }
        bool Inside(double x, double y)
        {
            if (_away.Target == 1 || x < _barX || x > _barX + _barW) return false;
            if (y >= BarTop) return y <= _h;
            var i = Hit(x); return i != null && y >= IconBottom - i.W;
        }
        /// Someone who came in beside the dock slides along the edge to reach it.
        bool PointerAtEdge() => _host.ReplacesTaskbar && Native.GetCursorPos(out var p) && p.Y >= _mon.Bottom - 3 && p.Y < _mon.Bottom && p.X >= _mon.Left && p.X < _mon.Right;
        bool PointerInside()
        {
            if (!Native.GetCursorPos(out var p)) return false;
            var m = Native.MonitorAt(_host.Monitor, out var s); return Inside((p.X - m.Left) / s, _h - (m.Bottom - p.Y) / s);
        }
        /// Pointer position in DIPs inside the window. Tests call this in place of real mouse input.
        internal void PointerAt(double x, double y)
        {
            if (_drag != null) { _pointer = x; DragTo(); return; }
            if (_away.Target == 1)
            {
                if (_shown && !_full && y >= _h - 3 / _s && (_host.ReplacesTaskbar || (x >= _restX && x <= _restX + _restW))) { _edgeX = x; if (!_dwell.IsEnabled) _dwell.Start(); } else Leave();
                return;
            }
            if (!Inside(x, y)) { Leave(); return; }
            if (_pressed != null && _pressedWith == MouseButton.Left && _pressed.Pinned && Math.Abs(x - _pressAt.X) > 6) { StartDrag(x); return; }
            _pointer = x;
            if (!_over) { _over = true; if (Ui.Motion) _near.To(1, 160); _watch.Start(); if ((DateTime.UtcNow - _binRead).TotalSeconds > 10) { var _ = ReadBin(); } }
            Layout(); var i = Hit(x);
            if (i != null && i != _hover) { _hover = i; _tipText.Text = i.Title; }
            Peek(i); _tipShown.To(i != null && _menu == null && _peeked == null ? 1 : 0, 120);
            Wake();
        }
        internal void Leave()
        {
            if (_drag != null) return;
            _dwell.Stop(); if (_reveal) { _linger.Stop(); _linger.Start(); }
            _pressed = null; _tipShown.To(0, 120); HidePreview(false);
            if (_over) { _over = false; _near.To(0, 180); _watch.Stop(); }
            Wake();
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); var p = e.GetPosition(this); PointerAt(p.X, p.Y); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); Leave(); }
        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            // The dock never activates, so an open menu does not notice this click by itself. A left click only closes it.
            if (_menu != null) { _menu.Dismiss(true); if (e.ChangedButton == MouseButton.Left) { _pressed = null; return; } }
            var p = e.GetPosition(this); PointerAt(p.X, p.Y);
            var repeat = e.ChangedButton == MouseButton.Left && e.ClickCount > 1;       // a double click counts once
            _pressed = Inside(p.X, p.Y) && !repeat ? Hit(p.X) : null; _pressAt = p; _pressedWith = e.ChangedButton; Wake();
        }
        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (_drag != null) { if (e.ChangedButton == MouseButton.Left) EndDrag(true); return; }
            var p = e.GetPosition(this); var i = _pressed; _pressed = null; Wake();
            if (i == null || e.ChangedButton != _pressedWith || !Inside(p.X, p.Y) || Hit(p.X) != i) return;
            if (e.ChangedButton == MouseButton.Left) Click(i, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            else if (e.ChangedButton == MouseButton.Middle) Click(i, true);
            else if (e.ChangedButton == MouseButton.Right) { if (i.Kind == DockKind.Start) _host.OpenStart(true); else ShowMenu(i, true); }
        }
        protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); if (_drag != null) EndDrag(true); }

        // ---- Actions

        internal void Click(DockItem i, bool another)
        {
            try
            {
                if (i.Kind == DockKind.Bin) { Hop(i); _host.OpenBin(); return; }
                if (i.Kind == DockKind.Folder) { var at = Above(i); HidePreview(true); if (FolderRequested != null && !another) FolderRequested(i.Key, at.X, at.Y); else _host.Open(i.Key); return; }
                HidePreview(true);
                if (i.Kind == DockKind.Group) { var at = Above(i); GroupRequested?.Invoke(i.Key, at.X, at.Y); return; }
                if (i.Kind == DockKind.Start) { if (StartRequested != null) StartRequested(); else _host.OpenStart(false); return; }
                if (another || i.Windows.Count == 0)
                {
                    // Slow starters get clicked again before their window shows up.
                    var now = Environment.TickCount; if (!another && i.LaunchedAt != 0 && unchecked(now - i.LaunchedAt) < 1000) return;
                    i.LaunchedAt = now; if (Settings.Current.DockReacts && i.Kind == DockKind.App && Ui.Motion) { i.WaitFrom = i.Windows.Count; i.WaitTill = unchecked(now + 8000); } Hop(i); _host.Launch(i.LaunchId); return;
                }
                var front = _host.Foreground; var mine = front != null && i.Windows.Any(w => w.Handle == front.Handle); var how = Settings.Current.DockClick;
                if (how == "windows" && PreviewRequested != null && _over && i.Windows.Count > 1) { ShowPeek(); return; }
                if (how == "minimize" && mine) { foreach (var w in i.Windows.Where(w => !w.Minimized)) _host.Minimize(w.Handle); return; }
                if (how == "switch" && mine && i.Windows.Count == 1) return;
                if (front == null || !i.Windows.Any(w => w.Handle == front.Handle)) _host.Activate(i.Windows[0].Handle);
                else if (i.Windows.Count == 1) _host.Minimize(front.Handle);
                else _host.Activate(i.Windows.Last(w => w.Handle != front.Handle).Handle);      // least recently used next, so repeated clicks visit them all
            }
            catch (Exception x) { Log.Write("dock: click failed: " + x.Message); }
        }
        void Hop(DockItem i) { if (!Ui.Motion) return; i.Hop.Set(0); i.Hop.To(1, 220); Wake(); }

        internal List<MenuEntry> MenuFor(DockItem i)
        {
            var m = new List<MenuEntry>(); var line = new MenuEntry();
            if (i.Kind == DockKind.Bin) { m.Add(new MenuEntry { Text = "Open", Leaves = true, Run = () => Click(i, false) }); More(m); return m; }
            if (i.Kind == DockKind.Folder) { m.Add(new MenuEntry { Text = FilesApp.OpenText, Leaves = true, Run = () => _host.Open(i.Key) }); m.Add(new MenuEntry { Text = "Remove from dock", Run = () => _host.SaveFolders(_host.Folders().Where(f => !Same(f, i.Key)).ToList()) }); More(m); return m; }
            if (i.Kind == DockKind.Group) { m.Add(new MenuEntry { Text = "Open", Leaves = true, Run = () => Click(i, false) }); m.Add(new MenuEntry { Text = "Ungroup", Run = () => ChangeGroups((p, g) => DockGroups.Dissolve(p, g, i.Key)) }); More(m); return m; }
            if (i.Windows.Count > 1)
            {
                foreach (var w in i.Windows.Take(12)) { var h = w.Handle; m.Add(new MenuEntry { Text = string.IsNullOrWhiteSpace(w.Title) ? i.Title : w.Title, IsWindow = true, Leaves = true, Run = () => _host.Activate(h) }); }
                m.Add(line);
            }
            m.Add(new MenuEntry { Text = i.Windows.Count > 0 ? "New window" : "Open", Leaves = true, Run = () => Click(i, true) });
            if (i.Pinned) m.Add(new MenuEntry { Text = "Remove from dock", Run = () => SetPinned(i, false) });
            else m.Add(new MenuEntry { Text = "Keep in dock", Run = () => SetPinned(i, true) });
            m.Add(new MenuEntry { Text = "Change icon", Leaves = true, Run = () => Dispatcher.BeginInvoke(new Action(() => AppIcons.Ask(i.LaunchId, i.Title))) }); if (AppIcons.Has(i.LaunchId)) m.Add(new MenuEntry { Text = "Use its own icon", Run = () => AppIcons.Reset(i.LaunchId) });
            if (i.Windows.Count > 0)
            {
                var all = i.Windows.Select(w => w.Handle).ToList(); m.Add(line);
                if (ArrangeRequested != null) m.Add(new MenuEntry { Text = "Arrange window", Leaves = true, Run = () => { var at = Above(i); ArrangeRequested(i.Windows[0].Handle, at.X, at.Y); } });
                var stacked = all.FirstOrDefault(WindowStacks.Has); if (stacked != IntPtr.Zero) m.Add(new MenuEntry { Text = "Undo the stack", Leaves = true, Run = () => WindowStacks.Undo(stacked) });
                if (StackRequested != null) m.Add(new MenuEntry { Text = stacked != IntPtr.Zero ? "Change the stack" : "Stack with other windows", Leaves = true, Run = () => StackRequested(stacked != IntPtr.Zero ? stacked : all[0]) });
                if (LinkRequested != null) m.Add(new MenuEntry { Text = "Link with other windows", Leaves = true, Run = () => LinkRequested(all[0]) });
                m.Add(new MenuEntry { Text = all.Count > 1 ? "Close all windows" : "Close window", Run = () => { foreach (var h in all) _host.Close(h); } });
            }
            More(m); return m;
        }
        void More(List<MenuEntry> m) { if (SettingsRequested != null) { m.Add(new MenuEntry()); m.Add(new MenuEntry { Text = "Dock settings", Leaves = true, Run = SettingsRequested }); } if (AddFolderRequested != null) m.Add(new MenuEntry { Text = "Add a folder", Leaves = true, Run = AddFolderRequested }); if (TaskManagerRequested != null) m.Add(new MenuEntry { Text = "Task Manager", Leaves = true, Run = TaskManagerRequested }); }
        /// The pointer is on it or something of it is open.
        internal bool InUse => _over || _menu != null || _drag != null;
        internal DockMenu ShowMenu(DockItem i, bool activate)
        {
            HidePreview(true); _menu?.Dismiss(false); _tipShown.To(0, 0); Wake();
            var m = Native.MonitorAt(_host.Monitor, out var s);
            var menu = new DockMenu(MenuFor(i), m.Left + (i.X + i.W / 2) * s, m.Bottom - (_h - BarTop + 20) * s, activate); _menu = menu;
            menu.Ended += () => { if (_menu == menu) _menu = null; if (_reveal) { _linger.Stop(); _linger.Start(); } };
            menu.Show(); return menu;
        }
        internal Action<string, double, double> GroupRequested; internal Action<IntPtr> LinkRequested, StackRequested;
        internal void ChangeGroups(Action<List<string>, List<DockGroup>> change)
        {
            var p = _pins.ToList(); var g = _host.Groups(); change(p, g); _pins = p; _host.SaveGroups(g); _host.SavePins(p.ToList()); Sync();
        }
        internal void SetPinned(DockItem i, bool on)
        {
            _pins.RemoveAll(p => Same(p, i.Key)); if (on) _pins.Add(i.Key);
            _host.SavePins(_pins.ToList()); Sync();
        }

        // ---- Drag to reorder

        void StartDrag(double x)
        {
            _drag = _pressed; _pressed = null; _tipShown.To(0, 0); _hover = null;
            _grab = DockItem.Rest * _fit.Value / 2; _near.To(0, 120); _drag.Shift.Set(0); Panel.SetZIndex(_drag, 5);
            _pointer = x; if (Mouse.LeftButton == MouseButtonState.Pressed) CaptureMouse();
            DragTo();
        }
        void DragTo()
        {
            Layout(); var pinned = _items.Where(i => i.Pinned && !i.Leaving).ToList();
            var slot = pinned.OrderBy(i => Math.Abs(i.RestX + i.RestW / 2 - _pointer)).First();
            var rel = slot.RestW > 0 ? (_pointer - slot.RestX) / slot.RestW : .5; DockItem onto = null;
            if (slot != _drag && _drag.Kind == DockKind.App)
            {
                // The far edge of an icon means "past it", its middle means "into it".
                var after = _items.IndexOf(slot) > _items.IndexOf(_drag); if (after ? rel >= .12 && rel < .78 : rel > .22 && rel <= .88) { onto = slot; slot = _drag; } else if (after ? rel < .12 : rel > .88) slot = _drag;
            }
            if (onto != _onto) { if (_onto != null) _onto.Target = false; _onto = onto; if (onto != null) onto.Target = true; }
            if (slot != _drag)
            {
                var next = _items.ToList(); int to = next.IndexOf(slot); next.Remove(_drag); next.Insert(to, _drag); Reorder(next);
            }
            Wake();
        }
        DockItem _onto;
        internal void EndDrag(bool save)
        {
            var i = _drag; if (i == null) return; var onto = _onto; _onto = null; if (onto != null) onto.Target = false;
            Layout(); var at = Math.Max(_barX, Math.Min(_barX + _barW - i.W, _pointer - _grab));
            _drag = null; Panel.SetZIndex(i, 0); i.Shift.Set(at - i.X); i.Shift.To(0, 160);
            if (IsMouseCaptured) ReleaseMouseCapture();
            _over = false; _watch.Stop();
            if (save)
            {
                // Pins that are not shown (uninstalled apps) keep their places.
                var order = new Queue<string>(_items.Where(x => x.Pinned && !x.Leaving).Select(x => x.Key)); var shown = new HashSet<string>(order, StringComparer.OrdinalIgnoreCase);
                _pins = _pins.Select(p => shown.Contains(p) ? order.Dequeue() : p).ToList(); _host.SavePins(_pins.ToList());
            }
            if (save && onto != null && !onto.Leaving) ChangeGroups((p, g) => DockGroups.Join(p, g, i.Key, onto.Key));
            if (_syncLater) { _syncLater = false; Sync(); }
            if (_reveal) { _linger.Stop(); _linger.Start(); }
            Wake();
        }

        // ---- For tests in this assembly
        internal IReadOnlyList<DockItem> Items => _items;
        internal Rect Bar => new Rect(_barX, BarTop, _barW, BarH * _fit.Value);
        internal bool Idle => !_hooked;
        internal bool IsAway => _away.Value == 1;
        internal IReadOnlyList<string> Pins => _pins;
        internal void Press(DockItem i) { _pressed = i; _pressedWith = MouseButton.Left; _pressAt = new Point(i.X + i.W / 2, 0); }
    }
}
