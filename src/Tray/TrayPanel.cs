using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The icons of running background apps, in a small panel under the arrow in the top bar. A click does what it does on the taskbar.
    public sealed class TrayPanel : GlassWindow
    {
        internal const double Cell = 40, Pad = 8, Radius = 14, Rise = 6; const int MaxRows = 6; int _columns = 6;
        static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(TrayPanel), new PropertyMetadata(0.0, (d, e) => ((TrayPanel)d).Apply()));
        readonly Func<List<TrayIcon>> _icons; readonly Action<TrayIcon, TrayHost.Click> _send; readonly TranslateTransform _move = new TranslateTransform(); readonly Grid _root = new Grid();
        Border _surface; WrapPanel _grid; TextBlock _none; double _right, _top, _scale = 1; bool _closed; int _until; bool _guard;
        public bool IsOpen { get; private set; }
        public event Action<bool> OpenChanged;
        public event Action TaskManagerRequested;
        double Wide => _columns * Cell + 2 * Pad + 2;      // 2: the hairline on both sides
        /// The width that leaves the fewest empty places in the last row; six across when it makes no difference.
        internal static int ColumnsFor(int icons)
        {
            if (icons <= 4) return 4; var best = 6;
            foreach (var c in new[] { 6, 5, 7, 4 }) if ((icons + c - 1) / c <= MaxRows && (c - icons % c) % c < (best - icons % best) % best) best = c;
            return best;
        }

        public TrayPanel() : this(TrayHost.Current, TrayHost.Send) { }
        internal TrayPanel(Func<List<TrayIcon>> icons, Action<TrayIcon, TrayHost.Click> send) : base(true)
        {
            _icons = icons; _send = send; Shadow = Elevation.Panel; Title = "Background apps"; AutomationProperties.SetName(this, Title);
            _root.RenderTransform = _move; _root.Opacity = 0; Content = _root; Build();
            Theme.Changed += Build; TrayHost.Changed += Refresh; ClickAway.Watch(this, () => Close_(false)); Deactivated += (s, e) => { if (IsOpen) { _guard = true; _until = Environment.TickCount + 300; Close_(false); } };
            Closed += (s, e) => { _closed = true; Theme.Changed -= Build; TrayHost.Changed -= Refresh; };
        }
        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); if (!HasBlur) Build(); }
        public void Toggle(double rightPx, double topPx)
        {
            if (IsOpen) { Dismiss(); return; }
            if (_guard && unchecked(Environment.TickCount - _until) < 0) { _guard = false; return; }      // the click that closed it
            _guard = false; _right = rightPx; _top = topPx; FocusReturn.Remember(); new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            IsOpen = true; _root.IsHitTestVisible = true; Refresh(); Position(); Show(); Position();
            if (ShowActivated) { FocusReturn.Take(Hwnd); Activate(); (_grid.Children.Cast<UIElement>().FirstOrDefault() ?? _surface).Focus(); }
            Animate(1, 160); OpenChanged?.Invoke(true);
        }
        public void Dismiss() => Close_(true);
        void Close_(bool back) { if (!IsOpen) return; IsOpen = false; _root.IsHitTestVisible = false; if (back) FocusReturn.Now(); Animate(0, Ui.Out); OpenChanged?.Invoke(false); }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } base.OnPreviewKeyDown(e); }

        void Position()
        {
            var m = Native.MonitorFromPoint(new Native.POINT { X = (int)_right - 1, Y = (int)_top }, 2); uint x, y; _scale = Native.GetDpiForMonitor(m, 0, out x, out y) == 0 ? x / 96.0 : 1;
            Place(_right - (Wide + 20) * _scale, _top, (Wide + 20) * _scale, (MaxRows * Cell + 100) * _scale); _surface.UpdateLayout(); Apply();
        }
        void Apply() { var p = (double)GetValue(ShownProperty); _root.Opacity = p; _move.Y = Rise * (1 - p); SetGlassOpacity(p); SetGlass(8 * _scale, (8 + _move.Y) * _scale, Wide * _scale, _surface.ActualHeight * _scale, Radius * _scale); }
        void Animate(double to, int ms)
        {
            if (!Ui.Motion) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, to); Apply(); if (!IsOpen) Hide(); return; }
            var a = new DoubleAnimation(to, Ui.Time(ms)) { EasingFunction = Ui.Ease }; a.Completed += (s, e) => { if (!IsOpen && !_closed) Hide(); }; BeginAnimation(ShownProperty, a);
        }
        void Build()
        {
            var t = Theme.Current; _grid = new WrapPanel(); _none = Ui.Text("No background apps", t.SubB, 13); _none.Margin = new Thickness(8, 12, 8, 12);
            var tasks = PanelRow.Link("list", "Task Manager"); AutomationProperties.SetName(tasks, "Task Manager"); tasks.Margin = new Thickness(0); tasks.Height = 40; tasks.Click += (s, e) => { Close_(false); TaskManagerRequested?.Invoke(); };
            var stack = new StackPanel { Margin = new Thickness(Pad), Children = { _none, new ScrollViewer { Content = _grid, MaxHeight = MaxRows * Cell, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }, new Border { Height = 1, Background = t.LineB, Margin = new Thickness(-Pad, Pad, -Pad, Pad) }, tasks } };
            _surface = Ui.Surface(Radius, stack); _surface.Focusable = true; _surface.FocusVisualStyle = null; if (!HasBlur && Hwnd != IntPtr.Zero) { var c = t.Glass; c.A = 245; _surface.Background = Theme.B(c); }
            _surface.SizeChanged += (s, e) => Apply(); KeyboardNavigation.SetDirectionalNavigation(_grid, KeyboardNavigationMode.Contained);
            _root.Children.Clear(); _root.Children.Add(new AdornerDecorator { Child = _surface, Width = Wide, Margin = new Thickness(8, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }); if (IsOpen) Refresh();
        }
        void Refresh()
        {
            if (!IsOpen) return;
            var now = _icons(); var old = _grid.Children.Cast<Cell_>().ToDictionary(c => c.Icon.Key);
            if (!now.Select(i => i.Key).SequenceEqual(_grid.Children.Cast<Cell_>().Select(c => c.Icon.Key))) { _grid.Children.Clear(); foreach (var i in now) { Cell_ c; _grid.Children.Add(old.TryGetValue(i.Key, out c) ? c : new Cell_(this, i)); } }
            var columns = ColumnsFor(now.Count); if (columns != _columns) { _columns = columns; ((FrameworkElement)_root.Children[0]).Width = Wide; Position(); }
            foreach (Cell_ c in _grid.Children) c.Show(now.First(i => i.Key == c.Icon.Key));
            _none.Visibility = now.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        internal void Pressed(TrayIcon i, TrayHost.Click c) { Close_(false); _send(i, c); }
        internal void RefreshForTest() => Refresh(); internal Panel GridForTest => _grid; internal double HeightForTest => _surface.ActualHeight; internal double ScaleForTest => _scale;

        internal sealed class Cell_ : Button
        {
            public TrayIcon Icon; readonly Image _image = new Image { Width = 20, Height = 20 }; readonly TrayPanel _p;
            public Cell_(TrayPanel p, TrayIcon i)
            {
                _p = p; PanelChrome.Apply(this, 8); Width = Height = TrayPanel.Cell; HorizontalContentAlignment = HorizontalAlignment.Center; Content = _image; RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality); Show(i);
                Click += (s, e) => _p.Pressed(Icon, TrayHost.Click.Left);
            }
            public void Show(TrayIcon i) { Icon = i; _image.Source = i.Image; var name = string.IsNullOrWhiteSpace(i.Tip) ? "Background app" : i.Tip; ToolTip = name; AutomationProperties.SetName(this, name); }
            protected override void OnMouseUp(MouseButtonEventArgs e)
            {
                base.OnMouseUp(e); if (e.ChangedButton == MouseButton.Right || e.ChangedButton == MouseButton.Middle) { e.Handled = true; _p.Pressed(Icon, e.ChangedButton == MouseButton.Right ? TrayHost.Click.Right : TrayHost.Click.Middle); }
            }
            protected override void OnKeyDown(KeyEventArgs e) { if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) { e.Handled = true; _p.Pressed(Icon, TrayHost.Click.Right); } base.OnKeyDown(e); }
        }
    }
}
