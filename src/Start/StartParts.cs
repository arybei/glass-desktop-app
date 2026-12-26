using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace GlassDesktop
{
    /// Icons Ui does not have, drawn the same way.
    internal static class StartIcons
    {
        public const string Gear = "M10.325 4.317c.426-1.756 2.924-1.756 3.350 0a1.724 1.724 0 0 0 2.573 1.066c1.543-.940 3.310.826 2.370 2.370a1.724 1.724 0 0 0 1.065 2.572c1.756.426 1.756 2.924 0 3.350a1.724 1.724 0 0 0-1.066 2.573c.940 1.543-.826 3.310-2.370 2.370a1.724 1.724 0 0 0-2.572 1.065c-.426 1.756-2.924 1.756-3.350 0a1.724 1.724 0 0 0-2.573-1.066c-1.543.940-3.310-.826-2.370-2.370a1.724 1.724 0 0 0-1.065-2.572c-1.756-.426-1.756-2.924 0-3.350a1.724 1.724 0 0 0 1.066-2.573c-.940-1.543.826-3.310 2.370-2.370c1 .608 2.296.070 2.572-1.065zM9 12a3 3 0 1 0 6 0a3 3 0 0 0-6 0", Lock = "M7 11h10a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2zM8 11V7.500a4 4 0 0 1 8 0V11", Power = "M12 3v9M6.300 7.200a8 8 0 1 0 11.400 0", Settings = "M4 8h8M16 8h4M4 16h4M12 16h8 M12 8a2 2 0 1 0 4 0a2 2 0 1 0 -4 0z M8 16a2 2 0 1 0 4 0a2 2 0 1 0 -4 0z", User = "M8 8a4 4 0 1 0 8 0a4 4 0 1 0 -8 0z M4.500 20c.8-3.800 3.800-5.500 7.500-5.500s6.700 1.700 7.500 5.500";
        public static FrameworkElement Draw(string data, double size, Brush brush)
        {
            var p = new Path { Data = Geometry.Parse(data), Stroke = brush, StrokeThickness = 24 / size, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            var c = new Canvas { Width = 24, Height = 24 }; c.Children.Add(p); return new Viewbox { Width = size, Height = size, Child = c, IsHitTestVisible = false };
        }
        public static Image Picture(double size)
        {
            var i = new Image { Width = size, Height = size, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); return i;
        }
    }

    /// A pinned app: icon with its name below.
    internal sealed class PinTile : Button
    {
        public const double High = 98;
        public readonly string Id; readonly Image _image = StartIcons.Picture(40);
        double _x = double.NaN, _y;
        public PinTile(string id, string name)
        {
            Id = id; PanelChrome.Apply(this, 10); Height = High; HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Top;
            AutomationProperties.SetName(this, name); AutomationProperties.SetHelpText(this, "Pinned app");
            var text = Ui.Text(name, Theme.Current.InkB, 12); text.TextWrapping = TextWrapping.Wrap; text.TextAlignment = TextAlignment.Center;
            text.LineHeight = 16; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; text.MaxHeight = 32; text.Margin = new Thickness(4, 6, 4, 0);
            _image.Margin = new Thickness(0, 10, 0, 0);
            Content = new StackPanel { Children = { _image, text }, IsHitTestVisible = false };
        }
        public ImageSource Icon { get => _image.Source; set => _image.Source = value; }
        public Point At => new Point(_x, _y);
        public void MoveTo(double x, double y, bool animate)
        {
            if (x == _x && y == _y) return;
            animate &= Ui.Motion && !double.IsNaN(_x); _x = x; _y = y;
            Go(Canvas.LeftProperty, x, animate); Go(Canvas.TopProperty, y, animate);
        }
        void Go(DependencyProperty p, double to, bool animate)
        {
            if (animate) BeginAnimation(p, new DoubleAnimation(to, Ui.Time(160)) { EasingFunction = Ui.Ease });
            else { BeginAnimation(p, null); SetValue(p, to); }
        }
    }

    /// A line of "All apps". The list reuses these while scrolling, so a row may turn from an app into a letter.
    internal sealed class AppRow : Button
    {
        public const double High = 40;
        readonly Image _image = StartIcons.Picture(24); readonly TextBlock _name, _letter;
        public StartLine Line { get; private set; }
        public AppRow()
        {
            PanelChrome.Apply(this, 6); Height = High; Padding = new Thickness(10, 0, 10, 0); HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _name = Ui.Text("", Theme.Current.InkB); _name.Margin = new Thickness(12, 0, 0, 0); _letter = Ui.Text("", Theme.Current.SubB, 13, FontWeights.SemiBold);
            DockPanel.SetDock(_image, Dock.Left);
            Content = new Grid { IsHitTestVisible = false, Children = { _letter, new DockPanel { Children = { _image, _name } } } };
        }
        public void Set(StartLine line, Action<string, Action<ImageSource>> icon)
        {
            Line = line; var app = line?.App; Focusable = IsHitTestVisible = app != null;
            _letter.Text = line?.Letter ?? ""; _name.Text = app?.Name ?? ""; _image.Source = null;
            AutomationProperties.SetName(this, app?.Name ?? line?.Letter ?? "");
            if (app != null) icon(app.Id, i => { if (Line == line) _image.Source = i; });
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        sealed class Peer : ButtonAutomationPeer
        {
            public Peer(AppRow r) : base(r) { }
            protected override AutomationControlType GetAutomationControlTypeCore() => ((AppRow)Owner).Line?.App == null ? AutomationControlType.Header : AutomationControlType.Button;
        }
    }

    /// Only the rows in view exist. All rows are equally high, which keeps the scroll position exact.
    internal sealed class AppList : ItemsControl
    {
        readonly Action<AppRow> _made; readonly Action<string, Action<ImageSource>> _icon;
        public ScrollViewer Scroll { get; private set; }
        public AppList(Action<AppRow> made, Action<string, Action<ImageSource>> icon)
        {
            _made = made; _icon = icon; Focusable = false; AutomationProperties.SetName(this, "All apps");
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
            VirtualizingPanel.SetIsVirtualizing(this, true); VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel); VirtualizingPanel.SetCacheLengthUnit(this, VirtualizationCacheLengthUnit.Page); VirtualizingPanel.SetCacheLength(this, new VirtualizationCacheLength(1));
            var v = new FrameworkElementFactory(typeof(ScrollViewer), "scroll");
            v.SetValue(ScrollViewer.CanContentScrollProperty, true); v.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden); v.SetValue(FocusableProperty, false);
            v.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = v }; ApplyTemplate(); Scroll = (ScrollViewer)Template.FindName("scroll", this);
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        }
        protected override DependencyObject GetContainerForItemOverride() { var r = new AppRow(); _made(r); return r; }
        protected override void PrepareContainerForItemOverride(DependencyObject e, object item) => ((AppRow)e).Set((StartLine)item, _icon);
        protected override void ClearContainerForItemOverride(DependencyObject e, object item) => ((AppRow)e).Set(null, _icon);
        public AppRow Row(int index)
        {
            if (index < 0 || index >= Items.Count) return null;
            var top = index * AppRow.High; UpdateLayout();
            // Keep the letter above the first app of a group in view.
            if (top - AppRow.High < Scroll.VerticalOffset) Scroll.ScrollToVerticalOffset(top - AppRow.High); else if (top + AppRow.High > Scroll.VerticalOffset + Scroll.ViewportHeight) Scroll.ScrollToVerticalOffset(top + AppRow.High - Scroll.ViewportHeight);
            UpdateLayout(); return ItemContainerGenerator.ContainerFromIndex(index) as AppRow;
        }
    }

    /// Thin scroll handle beside a page. Nothing is drawn when everything fits.
    internal sealed class ScrollHandle : FrameworkElement
    {
        readonly ScrollViewer _view; double _grab;
        public ScrollHandle(ScrollViewer view)
        {
            _view = view; Width = 12; HorizontalAlignment = HorizontalAlignment.Right;
            view.ScrollChanged += (s, e) => InvalidateVisual(); MouseEnter += (s, e) => InvalidateVisual(); MouseLeave += (s, e) => InvalidateVisual();
        }
        double Length => Math.Max(28, ActualHeight * _view.ViewportHeight / Math.Max(1, _view.ExtentHeight));
        double Top_ => _view.ScrollableHeight <= 0 ? 0 : (ActualHeight - Length) * _view.VerticalOffset / _view.ScrollableHeight;
        protected override void OnRender(DrawingContext d)
        {
            if (_view.ScrollableHeight < 1) return;
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            var w = IsMouseOver || IsMouseCaptured ? 6 : 3; d.DrawRoundedRectangle(Theme.Current.OffB, null, new Rect(9 - w, Top_, w, Length), w / 2.0, w / 2.0);
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { var y = e.GetPosition(this).Y; _grab = y >= Top_ && y <= Top_ + Length ? y - Top_ : Length / 2; CaptureMouse(); Drag(y); e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Drag(e.GetPosition(this).Y); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); e.Handled = true; }
        protected override void OnLostMouseCapture(MouseEventArgs e) => InvalidateVisual();
        protected override void OnMouseWheel(MouseWheelEventArgs e) { _view.ScrollToVerticalOffset(_view.VerticalOffset - e.Delta * .4); e.Handled = true; }
        void Drag(double y) { if (ActualHeight > Length) _view.ScrollToVerticalOffset((y - _grab) / (ActualHeight - Length) * _view.ScrollableHeight); }
    }

    /// Text null = separator. Confirm: the text after the first click; only a second click runs it.
    internal sealed class StartChoice { public string Text, Confirm; public Action Run; }

    /// Menu inside the Start window. A window of its own would take the focus and close the one it belongs to.
    internal sealed class StartMenuLayer : Canvas
    {
        const int ConfirmPauseMs = 400;
        Border _card; StackPanel _rows; IInputElement _back; Button _armed; StartChoice _armedChoice; int _armedAt;
        readonly Action<UIElement> _focus; public bool IsOpen => _card != null;
        public StartMenuLayer(Action<UIElement> focus)
        {
            _focus = focus; Visibility = Visibility.Collapsed; Background = Brushes.Transparent;
            MouseDown += (s, e) => { if (_card != null && !_card.IsMouseOver) { e.Handled = true; Close(true); } };
        }
        /// place: gets the size of the card and says where its top left corner should be.
        public void Open(string name, IEnumerable<StartChoice> choices, Func<Size, Point> place, IInputElement back)
        {
            Close(false); Background = Brushes.Transparent; _back = back; _rows = new StackPanel();
            foreach (var c in choices) _rows.Children.Add(c.Text == null ? new Border { Height = 1, Margin = new Thickness(8, 6, 8, 6), Background = Theme.Current.LineB } : (UIElement)Row(c));
            KeyboardNavigation.SetTabNavigation(_rows, KeyboardNavigationMode.Cycle); AutomationProperties.SetName(this, name);
            _card = new Border { CornerRadius = new CornerRadius(12), Background = Theme.B(Theme.Current.Solid), BorderBrush = Theme.Current.EdgeB, BorderThickness = new Thickness(1), Padding = new Thickness(6), MinWidth = 188, Child = _rows };
            Children.Add(_card); Visibility = Visibility.Visible; UpdateLayout();
            _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); var size = _card.DesiredSize; var at = place(size);
            _card.Width = size.Width;       // the confirming text must not resize the menu
            SetLeft(_card, Math.Max(8, Math.Min(ActualWidth - size.Width - 8, at.X))); SetTop(_card, Math.Max(8, Math.Min(ActualHeight - size.Height - 8, at.Y)));
            if (Ui.Motion) _card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ui.Time(120)) { EasingFunction = Ui.Ease });
            _focus(Buttons[0]);
        }
        public List<Button> Buttons => _rows == null ? new List<Button>() : _rows.Children.OfType<Button>().ToList();
        Button Row(StartChoice c)
        {
            var b = new PanelButton(6, c.Text) { Height = 32, Padding = new Thickness(10, 0, 10, 0), HorizontalContentAlignment = HorizontalAlignment.Left, Content = Ui.Text(c.Text, Theme.Current.InkB) };
            b.Click += (s, e) => { if (Buttons.Contains(b)) Choose(b, c); };
            return b;
        }
        void Choose(Button b, StartChoice c)
        {
            if (c.Confirm != null && _armed != b)
            {
                Disarm(); _armed = b; _armedChoice = c; _armedAt = Environment.TickCount;
                b.Content = Ui.Text(c.Confirm, Theme.Current.AccentB, 14, FontWeights.SemiBold); AutomationProperties.SetName(b, c.Confirm);
                if (AutomationPeer.ListenerExists(AutomationEvents.Notification)) UIElementAutomationPeer.CreatePeerForElement(b)?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, c.Confirm, "start-confirm");
                return;
            }
            if (c.Confirm != null && unchecked(Environment.TickCount - _armedAt) < ConfirmPauseMs) return;      // the second half of a double-click is not an answer
            Close(false); c.Run();
        }
        void Disarm() { if (_armed == null) return; _armed.Content = Ui.Text(_armedChoice.Text, Theme.Current.InkB); AutomationProperties.SetName(_armed, _armedChoice.Text); _armed = null; }
        public void Step(IInputElement from, int by)
        {
            var all = Buttons; if (all.Count == 0) return; var i = all.IndexOf(from as Button); Disarm();
            _focus(all[i < 0 ? 0 : (i + by + all.Count) % all.Count]);
        }
        public void Close(bool focusBack)
        {
            if (_card == null) return;
            var old = _card; _card = null; _rows = null; _armed = null; Background = null;
            if (!Ui.Motion || !IsVisible) { Children.Clear(); Visibility = Visibility.Collapsed; }
            else { old.IsHitTestVisible = false; var fade = new DoubleAnimation(0, Ui.Time(Ui.Out)) { EasingFunction = Ui.Ease }; fade.Completed += (s, e) => { Children.Remove(old); if (_card == null) Visibility = Visibility.Collapsed; }; old.BeginAnimation(OpacityProperty, fade); }
            if (focusBack && _back is UIElement b && b.IsVisible) _focus(b);
            _back = null;
        }
    }
}
