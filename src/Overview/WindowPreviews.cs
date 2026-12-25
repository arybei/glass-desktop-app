using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// Live pictures of the windows of one app, above its dock icon. Never takes the keyboard. Create once and keep; closed it costs nothing.
    /// The window is as wide as the monitor and the glass glides inside it from icon to icon. The pictures are drawn into the backing
    /// window: above the glass, below the WPF content, so the close button can sit on a picture.
    public sealed class WindowPreviews : GlassWindow
    {
        internal override bool Flows => false;
        const double Radius = 16;
        sealed class Card { public WinInfo Info; public bool Minimized; public Thumbnail Picture; public Layouts.Cell At; public Grid Box; public Image Icon; }

        readonly Canvas _root = new Canvas(); readonly Border _surface; readonly Canvas _cards = new Canvas { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        readonly DispatcherTimer _grace = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        readonly Tween _shown = new Tween(), _glide = new Tween(1), _fresh = new Tween(1);
        readonly List<Card> _list = new List<Card>();
        List<WinInfo> _windows = new List<WinInfo>(); double _centre, _bottom, _s = 1; int _more;
        Rect _from, _to, _now;      // the glass, physical pixels on the screen
        Native.RECT _place; int _ox, _oy; bool _hooked, _closed;

        public bool IsOpen { get; private set; }
        /// The popup was dismissed, by whatever.
        public event Action Closed_;

        public WindowPreviews() : base(false)
        {
            Shadow = Elevation.Panel; Title = "Window previews"; AutomationProperties.SetName(this, "Window previews");
            _surface = Ui.Surface(Radius, _cards); _surface.ClipToBounds = true; _surface.UseLayoutRounding = false; _root.Children.Add(_surface); _root.Opacity = 0; Content = _root;
            _surface.MouseEnter += (s, e) => _grace.Stop(); _surface.MouseLeave += (s, e) => HideSoon();
            _grace.Tick += (s, e) => { _grace.Stop(); if (!PointerInside()) Dismiss(); };
            Theme.Changed += Recolour; WindowTracker.Changed += Refresh; SystemEvents.DisplaySettingsChanged += DisplayChanged;
            ClickAway.Watch(this, Dismiss);
        }

        /// Centre and bottom edge in physical screen pixels. Call again with another app's windows to move the same popup there.
        public void ShowFor(IList<WinInfo> windows, double centreXpx, double bottomYpx)
        {
            if (_closed) return; _grace.Stop();
            var list = windows == null ? new List<WinInfo>() : windows.Where(w => Win.IsWindow(w.Handle)).ToList();
            if (list.Count == 0) { Dismiss(); return; }
            var same = IsOpen && centreXpx == _centre && bottomYpx == _bottom && list.Select(w => w.Handle).SequenceEqual(_windows.Select(w => w.Handle));
            if (same && !Stale()) return;
            _windows = list; _centre = centreXpx; _bottom = bottomYpx; Build();
        }
        /// Closes after a short while, unless the pointer arrives in the popup or ShowFor is called first.
        public void HideSoon() { if (!IsOpen) return; _grace.Stop(); _grace.Start(); }
        public void Dismiss()
        {
            _grace.Stop(); if (!IsOpen) return; IsOpen = false;
            _shown.To(0, 120); Wake(); Closed_?.Invoke();
        }
        bool PointerInside() { Native.POINT p; return IsOpen && Native.GetCursorPos(out p) && _to.Contains(p.X, p.Y); }

        // ---- content

        void Build()
        {
            var mon = Native.MonitorFromPoint(new Native.POINT { X = (int)_centre, Y = (int)_bottom - 1 }, 2); var m = Win.Monitor(mon).rcMonitor; _s = Win.Scale(mon);
            int w, h; var edge = 8 * _s; var cells = Layouts.Previews(_windows.Select(x => Win.RestingRect(x.Handle)).ToList(), m.Width - 2 * edge, Math.Max(80 * _s, _bottom - m.Top - edge), _s, out w, out h);
            var x0 = Math.Round(Math.Max(m.Left + edge, Math.Min(m.Right - edge - w, _centre - w / 2.0))); var y0 = Math.Round(_bottom) - h;
            _more = _windows.Count - cells.Length;

            new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            var place = new Native.RECT { Left = m.Left, Right = m.Right, Top = (int)y0, Bottom = (int)y0 + h };
            // Stay as tall as the tallest while open: growing is rare and shrinking would only cause a flicker.
            if (IsVisible && place.Left == _place.Left && place.Right == _place.Right && place.Bottom == _place.Bottom && _place.Top < place.Top) place.Top = _place.Top;
            var moved = place.Left != _place.Left || place.Top != _place.Top || place.Right != _place.Right || place.Bottom != _place.Bottom; var other = place.Left != _place.Left || place.Bottom != _place.Bottom;
            if (moved) { _place = place; Place(place.Left, place.Top, place.Width, place.Height); }
            Native.RECT b; Native.GetWindowRect(Backing, out b); _ox = place.Left - b.Left; _oy = place.Top - b.Top;

            Clear(); var t = Theme.Current; _surface.Background = HasBlur ? t.GlassB : Theme.B(t.Solid); _surface.BorderBrush = t.EdgeB;
            var next = new Rect(x0, y0, w, h);
            for (var i = 0; i < cells.Length; i++) { var c = cells[i]; Move(ref c.Box, x0, y0); Move(ref c.Thumb, x0, y0); _list.Add(Make(_windows[i], c)); }
            Icons();

            var reuse = IsVisible && IsOpen && !other; _from = reuse ? _now : next; _to = next;
            if (reuse) { _glide.Set(0); _glide.To(1, 160); _fresh.Set(0); _fresh.To(1, 160); } else { _glide.Set(1); _fresh.Set(1); }
            IsOpen = true; Draw();
            if (!IsVisible) { _shown.Set(0); Draw(); Show(); }
            _shown.To(1, 120); if (!Ui.Motion) Draw(); Wake();
        }
        static void Move(ref Native.RECT r, double x, double y) { r.Left += (int)x; r.Right += (int)x; r.Top += (int)y; r.Bottom += (int)y; }

        Card Make(WinInfo w, Layouts.Cell at)
        {
            var t = Theme.Current; var c = new Card { Info = w, At = at, Minimized = Win.IsIconic(w.Handle) };
            if (!c.Minimized) c.Picture = Thumbnail.Create(Backing, w.Handle);
            var back = new Border { CornerRadius = new CornerRadius(10), Background = Brushes.Transparent };
            var title = Ui.Text(w.Title ?? "", t.InkB, 12.5); title.VerticalAlignment = VerticalAlignment.Bottom; title.HorizontalAlignment = HorizontalAlignment.Center; title.Margin = new Thickness(8, 0, 8, 6); title.IsHitTestVisible = false;
            var open = new Button { Focusable = false, Template = Bare, Background = Brushes.Transparent }; AutomationProperties.SetName(open, w.Title ?? "");
            open.Click += (s, e) => { Dismiss(); Win.Activate(w.Handle); };
            var round = new Border { CornerRadius = new CornerRadius(11), Background = Theme.B(t.Solid), BorderBrush = t.EdgeB, BorderThickness = new Thickness(1), Child = Ui.Icon("x", 12, t.InkB) };
            var close = new Button { Focusable = false, Template = Bare, Content = round, Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 4, 0), Opacity = 0 };
            AutomationProperties.SetName(close, "Close window"); close.Click += (s, e) => WindowTracker.Close(w.Handle);
            close.MouseEnter += (s, e) => round.Background = Theme.B(Blend(t.Solid, t.Ink, .12)); close.MouseLeave += (s, e) => round.Background = Theme.B(t.Solid);
            c.Box = new Grid { Width = at.Box.Width / _s, Height = at.Box.Height / _s, Children = { back } };
            if (c.Picture == null)
            {
                c.Icon = new Image { Width = 44, Height = 44, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 20), IsHitTestVisible = false };
                RenderOptions.SetBitmapScalingMode(c.Icon, BitmapScalingMode.HighQuality); c.Box.Children.Add(c.Icon);
            }
            c.Box.Children.Add(title); c.Box.Children.Add(open); c.Box.Children.Add(close);
            c.Box.MouseEnter += (s, e) => { back.Background = t.HoverB; close.Opacity = 1; }; c.Box.MouseLeave += (s, e) => { back.Background = Brushes.Transparent; close.Opacity = 0; };
            c.Box.MouseUp += (s, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; WindowTracker.Close(w.Handle); } };
            _cards.Children.Add(c.Box); return c;
        }
        static Color Blend(Color a, Color b, double k) => Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        internal static readonly ControlTemplate Bare = MakeBare();
        static ControlTemplate MakeBare()
        {
            var b = new FrameworkElementFactory(typeof(Border)); b.SetValue(Border.BackgroundProperty, Brushes.Transparent); b.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            return new ControlTemplate(typeof(Button)) { VisualTree = b };
        }
        async void Icons()
        {
            int px = (int)Math.Ceiling(44 * _s);
            foreach (var c in _list.Where(c => c.Icon != null).ToList())
                try { var id = c.Info.AppId; var icon = await Task.Run(() => AppCatalog.GetIcon(id, px)); if (c.Icon != null) c.Icon.Source = icon; } catch (Exception x) { Log.Write("preview icon: " + x.GetType().Name); }
        }

        /// A window of the list was closed, minimized or brought back.
        bool Stale() => _windows.Any(w => !Win.IsWindow(w.Handle) || !Win.IsWindowVisible(w.Handle)) || _list.Any(c => c.Minimized != Win.IsIconic(c.Info.Handle));
        internal void Refresh()
        {
            if (!IsOpen) return;
            var fresh = WindowTracker.Windows.ToDictionary(w => w.Handle); var names = _list.Any(c => { WinInfo f; return fresh.TryGetValue(c.Info.Handle, out f) && f.Title != c.Info.Title; });
            if (!Stale() && !names) return;
            _windows = _windows.Where(w => Win.IsWindow(w.Handle) && Win.IsWindowVisible(w.Handle)).Select(w => { WinInfo f; return fresh.TryGetValue(w.Handle, out f) ? f : w; }).ToList();
            if (_windows.Count == 0) { Dismiss(); return; }
            Build();
        }
        void Recolour() { if (IsOpen) Build(); }
        void DisplayChanged(object s, EventArgs e) => Dispatcher.BeginInvoke(new Action(Dismiss));
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Dispatcher.BeginInvoke(new Action(() => { if (!IsOpen) return; _place = default(Native.RECT); Build(); })); }

        // ---- frames, only while something moves

        void Wake() { if (_hooked || _closed) return; _hooked = true; CompositionTarget.Rendering += Frame; }
        void Unhook() { if (_hooked) { _hooked = false; CompositionTarget.Rendering -= Frame; } }
        void Frame(object s, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime; _shown.Step(now); _glide.Step(now); _fresh.Step(now); Draw();
            if (_shown.Active || _glide.Active || _fresh.Active) return;
            Unhook(); if (!IsOpen) { Hide(); Clear(); }
        }
        static double Mix(double a, double b, double k) => a + (b - a) * k;
        void Draw()
        {
            double k = _glide.Value, o = _shown.Value;
            _now = new Rect(Mix(_from.X, _to.X, k), Mix(_from.Y, _to.Y, k), Mix(_from.Width, _to.Width, k), Mix(_from.Height, _to.Height, k));
            _surface.Width = _now.Width / _s; _surface.Height = _now.Height / _s; Canvas.SetLeft(_surface, (_now.X - _place.Left) / _s); Canvas.SetTop(_surface, (_now.Y - _place.Top) / _s);
            SetGlass(_now.X - _place.Left, _now.Y - _place.Top, _now.Width, _now.Height, Radius * _s); SetGlassOpacity(o);
            _root.Opacity = o; _cards.Opacity = _fresh.Value;
            foreach (var c in _list)
            {
                // Inside the border of the surface, hence the 1.
                Canvas.SetLeft(c.Box, (c.At.Box.Left - _now.X) / _s - 1); Canvas.SetTop(c.Box, (c.At.Box.Top - _now.Y) / _s - 1);
                var r = c.At.Thumb; Move(ref r, _ox - _place.Left, _oy - _place.Top); c.Picture?.Set(r, o * _fresh.Value);
            }
        }
        void Clear() { foreach (var c in _list) { c.Picture?.Dispose(); c.Icon = null; } _list.Clear(); _cards.Children.Clear(); }
        protected override void OnClosed(EventArgs e)
        {
            _closed = true; IsOpen = false; _grace.Stop(); Unhook(); Clear();
            Theme.Changed -= Recolour; WindowTracker.Changed -= Refresh; SystemEvents.DisplaySettingsChanged -= DisplayChanged; base.OnClosed(e);
        }

        // ---- for tests
        internal Native.RECT GlassNow => new Native.RECT { Left = (int)_to.Left, Top = (int)_to.Top, Right = (int)_to.Right, Bottom = (int)_to.Bottom };
        internal IList<Native.RECT> Thumbs => _list.Select(c => c.At.Thumb).ToList();
        internal int NotShown => _more;
        internal IntPtr HandleForTest => Hwnd;
        internal Button Part(int card, bool close) => _list[card].Box.Children.OfType<Button>().ElementAt(close ? 1 : 0);
        internal void HoverForTest(int card) => _list[card].Box.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
        internal void MiddleForTest(int card) => _list[card].Box.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Middle) { RoutedEvent = MouseUpEvent });
    }
}
