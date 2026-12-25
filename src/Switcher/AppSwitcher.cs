using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Alt+Tab in glass, with live pictures of the windows, the last used first. It never takes the keyboard: the keys come from KeyTaps.
    public sealed class AppSwitcher : GlassWindow
    {
        internal override bool Flows => false;
        internal const int Delay = 90; const double Radius = 18, Pad = 14, Gap = 8, Inner = 10, Title_ = 34;
        sealed class Card { public WinInfo Info; public Thumbnail Picture; public Native.RECT Box, Thumb; public Border Back; public FrameworkElement Whole; public PanelButton Shut; public Image Icon, Big; }
        readonly Canvas _root = new Canvas(); Border _surface; Canvas _cards; readonly List<Card> _list = new List<Card>(); List<WinInfo> _windows = new List<WinInfo>(); readonly DispatcherTimer _wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Delay) };
        readonly Tween _shown = new Tween(); int _at; double _s = 1; bool _hooked, _closed; Native.RECT _place;
        internal Func<IEnumerable<WinInfo>> Source = () => WindowTracker.Windows; internal Action<IntPtr> Go = WindowTracker.Activate; internal bool ShowForTest = true;
        public bool IsOpen { get; private set; } internal int At => _at; internal int Count => _windows.Count; internal FrameworkElement SurfaceForTest => _surface;

        public AppSwitcher() : base(false)
        {
            Shadow = Elevation.Panel; Title = "Window switcher"; AutomationProperties.SetName(this, Title); _root.Opacity = 0; Content = _root;
            _wait.Tick += (s, e) => { _wait.Stop(); if (IsOpen) Reveal(); }; Theme.Changed += Recolour; WindowTracker.Changed += Refresh;
        }
        /// Tab: opens with the window before this one chosen, then goes on. A quick tap switches without anything appearing.
        public void Step(int by)
        {
            if (_closed) return;
            if (!IsOpen)
            {
                _windows = Source().Where(w => Win.IsWindow(w.Handle)).ToList(); if (_windows.Count == 0) { KeyTaps.SwitchOver(); return; }
                var front = Native.GetForegroundWindow(); var here = _windows.FindIndex(w => w.Handle == front); IsOpen = true;
                // With the desktop in front the first window is the one to go to.
                _at = here < 0 && by > 0 ? 0 : Turn(Math.Max(0, here) + by); _wait.Stop(); _wait.Start(); return;
            }
            Choose(Turn(_at + by));
        }
        int Turn(int i) => ((i % _windows.Count) + _windows.Count) % _windows.Count;
        public void Move_(int dx, int dy) { if (!IsOpen) return; if (_list.Count == 0) { if (dx != 0) Step(dx); return; } if (dy == 0) { Choose(Turn(_at + dx)); return; } Choose(Layouts.Next(_list.Select(c => c.Box).ToList(), _at, 0, dy)); }
        public void End(bool take)
        {
            if (!IsOpen) return; IsOpen = false; _wait.Stop(); KeyTaps.SwitchOver(); var to = take && _at >= 0 && _at < _windows.Count ? _windows[_at].Handle : IntPtr.Zero;
            _shown.To(0, 90); if (_hooked || IsVisible) Wake(); if (to != IntPtr.Zero) Go(to);
        }
        /// Closes the chosen window; the list goes on without it.
        public void CloseChosen() { if (IsOpen && _at < _windows.Count) WindowTracker.Close(_windows[_at].Handle); }
        void Refresh()
        {
            if (!IsOpen) return; var left = _windows.Where(w => Win.IsWindow(w.Handle) && Win.IsWindowVisible(w.Handle)).ToList(); if (left.Count == _windows.Count) return;
            var chosen = _at < _windows.Count ? _windows[_at].Handle : IntPtr.Zero; _windows = left; if (left.Count == 0) { End(false); return; } var still = left.FindIndex(w => w.Handle == chosen); _at = still >= 0 ? still : Math.Min(_at, left.Count - 1); if (IsVisible) Reveal();
        }
        void Recolour() { if (IsOpen && IsVisible) Reveal(); }

        // ---- picture
        internal static Layouts.Cell[] Arrange_(IList<Native.RECT> win, double maxW, double maxH, double s, out int width, out int height)
        {
            for (var f = 1.0; ; f -= .07)
            {
                double pad = Pad * s, gap = Gap * s, inner = Inner * s, head = Title_ * s, tall = 190 * f * s, wide = 360 * f * s, min = Math.Max(110, 170 * f) * s, card = Math.Round(head + tall + inner), x = pad, y = pad, right = 0; var res = new List<Layouts.Cell>(); var rows = new List<int> { 0 }; var last = f < .3;
                foreach (var r in win)
                {
                    double w = Math.Max(1, r.Width), h = Math.Max(1, r.Height), k = Math.Min(1, Math.Min(wide / w, tall / h)), pw = Math.Max(8, w * k), ph = Math.Max(8, h * k), cw = Math.Round(Math.Max(min, pw + 2 * inner));
                    if (x > pad && x + cw + pad > maxW) { x = pad; y += card + gap; rows.Add(res.Count); } double tx = Math.Round(x + (cw - pw) / 2), ty = Math.Round(y + head + (tall - ph) / 2);
                    res.Add(new Layouts.Cell { Box = new Native.RECT { Left = (int)x, Top = (int)y, Right = (int)(x + cw), Bottom = (int)(y + card) }, Thumb = new Native.RECT { Left = (int)tx, Top = (int)ty, Right = (int)(tx + pw), Bottom = (int)(ty + ph) } }); x += cw + gap; right = Math.Max(right, x - gap);
                }
                if (!last && y + card + pad > maxH) continue; width = (int)Math.Ceiling(right + pad); height = (int)Math.Ceiling(y + card + pad);
                for (var j = 0; j < rows.Count; j++) { int a = rows[j], b = j + 1 < rows.Count ? rows[j + 1] : res.Count; var shift = (int)((right - res[b - 1].Box.Right) / 2); for (var i = a; i < b; i++) { var c = res[i]; c.Box.Left += shift; c.Box.Right += shift; c.Thumb.Left += shift; c.Thumb.Right += shift; res[i] = c; } }
                return res.ToArray();
            }
        }
        void Reveal()
        {
            var m = Native.PrimaryMonitor(out _s); // always the main screen, wherever the active window is
            int w, h; var cells = Arrange_(_windows.Select(x => Win.RestingRect(x.Handle)).ToList(), m.Width * .86, m.Height * .84, _s, out w, out h);
            new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle(); h = Math.Min(h, m.Height); _place = new Native.RECT { Left = m.Left + (m.Width - w) / 2, Top = m.Top + (m.Height - h) / 2 }; _place.Right = _place.Left + w; _place.Bottom = _place.Top + h; Place(_place.Left, _place.Top, w, h);
            Clear(); var t = Theme.Current; _cards = new Canvas { Width = w / _s, Height = h / _s }; _surface = Ui.Surface(Radius, _cards); _surface.Width = w / _s; _surface.Height = h / _s; if (!HasBlur) _surface.Background = Theme.B(t.Solid); _root.Children.Clear(); _root.Children.Add(_surface);
            for (var i = 0; i < cells.Length; i++) _list.Add(Make(_windows[i], cells[i], i)); Paint(); Icons(); Draw(); if (!IsVisible && ShowForTest) { _shown.Set(0); Draw(); Show(); Place(_place.Left, _place.Top, w, h); } _shown.To(1, 110); Draw(); Wake(); Announce();
        }
        Card Make(WinInfo w, Layouts.Cell at, int i)
        {
            var t = Theme.Current; var c = new Card { Info = w, Box = at.Box, Thumb = at.Thumb }; if (!Win.IsIconic(w.Handle)) c.Picture = Thumbnail.Create(Backing, w.Handle);
            c.Icon = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0) }; RenderOptions.SetBitmapScalingMode(c.Icon, BitmapScalingMode.HighQuality); DockPanel.SetDock(c.Icon, Dock.Left);
            var head = new DockPanel { Height = Title_, Margin = new Thickness(Inner + 2, 0, Inner + 2, 0), VerticalAlignment = VerticalAlignment.Top, Children = { c.Icon, Ui.Text(string.IsNullOrEmpty(w.Title) ? w.AppName ?? "" : w.Title, t.InkB, 13) } };
            // On the card in hand and on the one under the pointer. Its place is kept, so the title does not move.
            c.Shut = ToolButton.Make("m7 7 10 10M17 7 7 17", "Close " + (w.AppName ?? "window"), () => WindowTracker.Close(w.Handle), 26); c.Shut.Focusable = false; c.Shut.Margin = new Thickness(6, 0, -4, 0); c.Shut.VerticalAlignment = VerticalAlignment.Center; c.Shut.Visibility = Visibility.Hidden; DockPanel.SetDock(c.Shut, Dock.Right); head.Children.Insert(1, c.Shut);
            c.Back = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent }; var g = new Grid { Width = at.Box.Width / _s, Height = at.Box.Height / _s, Background = Brushes.Transparent, Children = { c.Back, head } };
            if (c.Picture == null) { c.Big = new Image { Width = 48, Height = 48, Margin = new Thickness(0, Title_ - Inner, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; RenderOptions.SetBitmapScalingMode(c.Big, BitmapScalingMode.HighQuality); g.Children.Add(c.Big); }
            g.MouseEnter += (s, e) => { c.Shut.Visibility = Visibility.Visible; if (c.Back.Background == Brushes.Transparent) c.Back.Background = Theme.Current.HoverB; }; g.MouseLeave += (s, e) => Paint(); g.MouseLeftButtonUp += (s, e) => { _at = i; End(true); }; g.MouseUp += (s, e) => { if (e.ChangedButton == MouseButton.Middle) WindowTracker.Close(w.Handle); };
            c.Whole = g; Canvas.SetLeft(g, at.Box.Left / _s - 1); Canvas.SetTop(g, at.Box.Top / _s - 1); _cards.Children.Add(g); return c;
        }
        void Choose(int i) { if (i < 0 || i == _at) return; _at = i; Paint(); Announce(); }
        void Paint() { for (var i = 0; i < _list.Count; i++) { var on = i == _at; _list[i].Back.BorderBrush = on ? Theme.Current.AccentB : Brushes.Transparent; _list[i].Back.Background = on ? Theme.Current.HoverB : Brushes.Transparent; _list[i].Shut.Visibility = on || _list[i].Whole.IsMouseOver ? Visibility.Visible : Visibility.Hidden; } }
        void Announce() { if (!AutomationPeer.ListenerExists(AutomationEvents.Notification) || _at >= _windows.Count) return; UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, _windows[_at].Title ?? "", "switch"); }
        async void Icons()
        {
            int small = (int)Math.Ceiling(18 * _s), big = (int)Math.Ceiling(48 * _s);
            foreach (var c in _list.ToList())
            {
                ImageSource a = null, b = null; try { a = await Task.Run(() => AppCatalog.GetIcon(c.Info.AppId, small)); if (c.Big != null) b = await Task.Run(() => AppCatalog.GetIcon(c.Info.AppId, big)); } catch (Exception x) { Log.Write("switcher icon: " + x.GetType().Name); }
                c.Icon.Source = a; if (c.Big != null) c.Big.Source = b;
            }
        }
        void Wake() { if (_hooked || _closed) return; _hooked = true; CompositionTarget.Rendering += Frame; }
        void Frame(object s, EventArgs e)
        {
            _shown.Step(((RenderingEventArgs)e).RenderingTime); Draw(); if (_shown.Active) return; _hooked = false; CompositionTarget.Rendering -= Frame; if (!IsOpen) { Hide(); Clear(); }
        }
        void Draw()
        {
            var o = _shown.Value; _root.Opacity = o; SetGlass(0, 0, _place.Width, _place.Height, Radius * _s); SetGlassOpacity(o); Native.RECT b; Native.GetWindowRect(Backing, out b); int ox = _place.Left - b.Left, oy = _place.Top - b.Top;
            foreach (var c in _list) { var r = c.Thumb; r.Left += ox; r.Right += ox; r.Top += oy; r.Bottom += oy; c.Picture?.Set(r, o); }
        }
        void Clear() { foreach (var c in _list) c.Picture?.Dispose(); _list.Clear(); _cards?.Children.Clear(); }
        protected override void OnClosed(EventArgs e) { _closed = true; IsOpen = false; _wait.Stop(); if (_hooked) CompositionTarget.Rendering -= Frame; Clear(); Theme.Changed -= Recolour; WindowTracker.Changed -= Refresh; base.OnClosed(e); }
    }
}
