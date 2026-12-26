using System;
using System.Linq;
using System.Runtime.InteropServices;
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
    /// A panel that hangs from the top bar. Opens, moves and closes like QuickPanelWindow. Create it once and keep it: nothing is built before the first opening.
    public abstract class BarPanel : GlassWindow
    {
        internal const double Radius = 14, PadLeft = 8, PadTop = 8, PadRight = 12, PadBottom = 12, Rise = 8;
        const int ReopenGuardMs = 300;
        static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(BarPanel), new PropertyMetadata(0.0, (d, e) => ((BarPanel)d).ApplyShown()));

        readonly double _width, _max; readonly TranslateTransform _move = new TranslateTransform(); readonly Grid _root = new Grid(); Border _surface;
        double _scale = 1, _right, _top; int _guardUntil; bool _guarded, _dirty = true, _closing;

        public bool IsOpen { get; private set; }
        public event Action<bool> OpenChanged;

        protected BarPanel(string name, double width, double max) : base(true)
        {
            _width = width; _max = max; Shadow = Elevation.Panel; Title = name; AutomationProperties.SetName(this, name);
            _root.RenderTransform = _move; _root.Opacity = 0; Content = _root;
            Theme.Changed += OnTheme; SystemEvents.DisplaySettingsChanged += OnDisplay; ClickAway.Watch(this, LostFocusTo);
        }

        /// The content, in the current theme. Called before the first opening and after a change of theme.
        protected abstract UIElement Build(Theme t);
        /// Start reading; the window is about to show.
        protected abstract void Opening();
        /// Stop everything.
        protected abstract void Closing_();
        protected virtual void FocusFirst() { }

        /// Opens or closes. Physical pixels: the panel ends 12 DIP left of rightPx and starts 8 DIP below topPx.
        public void Toggle(double rightPx, double topPx)
        {
            if (IsOpen) { Dismiss(); return; }
            // A click that took the focus away has already closed the panel: that same click must not reopen it.
            if (_guarded && unchecked(Environment.TickCount - _guardUntil) < 0) { _guarded = false; return; }
            _guarded = false; _right = rightPx; _top = topPx;
            foreach (var p in Application.Current.Windows.OfType<BarPanel>().ToList()) if (p != this) p.Close(false);
            FocusReturn.Remember();
            new WindowInteropHelper(this).EnsureHandle();
            if (_dirty) Rebuild();
            IsOpen = true; _root.IsHitTestVisible = true; Opening();
            Position(); Show(); Position();
            if (ShowActivated) { if (!FocusReturn.Take(Hwnd)) Log.Write("bar panel could not take the keyboard"); Activate(); FocusFirst(); }
            Animate(1, 160);
            OpenChanged?.Invoke(true);
        }
        public void Dismiss() => Close(true);

        void Close(bool restoreFocus)
        {
            if (!IsOpen) return;
            IsOpen = false; _root.IsHitTestVisible = false; Closing_();
            if (restoreFocus) FocusReturn.Now();
            Animate(0, Ui.Out);
            OpenChanged?.Invoke(false);
        }
        protected override void OnDeactivated(EventArgs e) { base.OnDeactivated(e); if (!StayInFront.Active) LostFocusTo(); }     // while we move something in Spotify, ClickAway decides
        internal void LostFocusTo() { if (!IsOpen) return; _guarded = true; _guardUntil = unchecked(Environment.TickCount + ReopenGuardMs); Close(false); }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } base.OnPreviewKeyDown(e); }
        protected override void OnMouseDown(MouseButtonEventArgs e) { base.OnMouseDown(e); if (!_surface.IsMouseOver) Dismiss(); }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { if (IsOpen) Close(false); base.OnClosing(e); }
        protected override void OnClosed(EventArgs e) { _closing = true; Theme.Changed -= OnTheme; SystemEvents.DisplaySettingsChanged -= OnDisplay; base.OnClosed(e); }
        void OnDisplay(object s, EventArgs e) => Post(Dismiss);     // the item it hangs from has moved
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); if (IsOpen) Post(Position); }
        void OnTheme() { _dirty = true; if (IsOpen) { var focused = IsKeyboardFocusWithin; Rebuild(); Position(); if (focused) FocusFirst(); } }
        /// For news that arrives on other threads.
        protected void Post(Action a) { if (!_closing && !Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => { if (!_closing) a(); })); }

        /// Build again before the next opening shows.
        protected void Redo() { if (_surface != null) { Rebuild(); } }
        void Rebuild()
        {
            _dirty = false; var t = Theme.Current; var content = Build(t); KeyboardNavigation.SetTabNavigation(content, KeyboardNavigationMode.Cycle);
            _surface = Ui.Surface(Radius, new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }); _surface.MaxHeight = _max;
            if (!HasBlur) _surface.Background = Theme.B(t.Solid);
            _surface.SizeChanged += (s, e) => ApplyShown();
            _root.Children.Clear();
            _root.Children.Add(new AdornerDecorator { Child = _surface, Width = _width, Margin = new Thickness(PadLeft, PadTop, PadRight, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
        }
        void Position()
        {
            var m = Native.MonitorFromPoint(new Native.POINT { X = (int)_right - 1, Y = (int)_top }, 2); uint x, y;
            _scale = Native.GetDpiForMonitor(m, 0, out x, out y) == 0 ? x / 96.0 : 1;
            var i = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(m, ref i);
            double w = (PadLeft + _width + PadRight) * _scale, left = Math.Max(_right - w, i.rcMonitor.Left + (PadRight - PadLeft) * _scale);
            Place(left, _top, w, (PadTop + _max + PadBottom) * _scale);
            // On a small screen the panel scrolls instead of running off the bottom.
            _surface.MaxHeight = Math.Max(200, Math.Min(_max, (i.rcMonitor.Bottom - _top) / _scale - PadTop - PadBottom)); _surface.UpdateLayout();
            ApplyShown();
        }
        void Animate(double to, int ms)
        {
            if (!Ui.Motion) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, to); ApplyShown(); if (!IsOpen) Hide(); return; }
            var a = new DoubleAnimation(to, Ui.Time(ms)) { EasingFunction = Ui.Ease };
            a.Completed += (s, e) => { if (!IsOpen && !_closing) Hide(); };
            BeginAnimation(ShownProperty, a);
        }
        void ApplyShown()
        {
            if (_surface == null) return;
            double p = (double)GetValue(ShownProperty);
            _root.Opacity = p; _move.Y = Rise * (1 - p); SetGlassOpacity(p);
            SetGlass(PadLeft * _scale, (PadTop + _move.Y) * _scale, _width * _scale, _surface.ActualHeight * _scale, Radius * _scale);
        }
        protected static Border Line(Theme t, double above, double below) => new Border { Height = 1, Margin = new Thickness(0, above, 0, below), Background = t.LineB };
        protected static TextBlock Digits(TextBlock b) { Typography.SetNumeralAlignment(b, FontNumeralAlignment.Tabular); return b; }

        internal double PanelHeightForTest => _surface.ActualHeight; internal IntPtr HandleForTest => Hwnd; internal void ExpireGuardForTest() => _guarded = false;
    }
}
