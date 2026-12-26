using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassDesktop
{
    internal sealed class MenuEntry { public string Text; public Action Run; public bool IsWindow, Leaves, Off, Ticked, Sub, Strong; public ImageSource Picture; }      // Text null = separator

    /// Glass context menu above a dock icon. Closes on Escape, on a choice, or when another window is activated.
    internal sealed class DockMenu : GlassWindow
    {
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        readonly double _centre, _bottom; readonly StackPanel _rows = new StackPanel(); readonly Border _surface;
        readonly Tween _fade = new Tween(); readonly IntPtr _before = Native.GetForegroundWindow();
        bool _closing, _pictures; readonly bool _takesKeys;
        internal Int32Rect Bounds;
        /// Opens downwards from "bottom" instead of upwards, for the top bar.
        internal bool Below;

        /// centre and bottom in physical screen pixels. activate:false is for tests, so they do not take the focus.
        public DockMenu(IList<MenuEntry> entries, double centre, double bottom, bool activate = true) : base(activate)
        {
            Shadow = Elevation.Panel; _takesKeys = activate; // Taking the keyboard would close the app menu this one stands for.
            _centre = centre; _bottom = bottom; Title = "Dock menu"; Opacity = 0;
            KeyboardNavigation.SetDirectionalNavigation(_rows, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetTabNavigation(_rows, KeyboardNavigationMode.Cycle);
            foreach (var e in entries) _pictures |= e.Picture != null; foreach (var e in entries) _rows.Children.Add(e.Text == null ? Separator() : Row(e));
            _surface = Ui.Surface(14, _rows); _surface.Padding = new Thickness(7); _surface.MinWidth = 200; _surface.MaxWidth = 340; _surface.HorizontalAlignment = HorizontalAlignment.Left; _surface.VerticalAlignment = VerticalAlignment.Top;
            Content = _surface;
            Theme.Changed += Dismiss; Deactivated += (s, e) => Dismiss(); ClickAway.Watch(this, Dismiss);
        }
        static UIElement Separator() => new Border { Height = 1, Margin = new Thickness(8, 7, 8, 7), Background = Theme.Current.LineB };

        Button Row(MenuEntry e)
        {
            var text = Ui.Text(e.Text, Theme.Current.InkB); if (e.Strong) text.FontWeight = FontWeights.SemiBold; FrameworkElement label = text; if (_pictures) { text.VerticalAlignment = VerticalAlignment.Center; var pic = new Image { Source = e.Picture, Width = 16, Height = 16, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }; RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality); DockPanel.SetDock(pic, Dock.Left); label = new DockPanel { Children = { pic, text } }; }
            FrameworkElement mark = e.Sub ? StartIcons.Draw("M9 6l6 6-6 6", 14, Theme.Current.SubB) : e.Ticked ? Ui.Icon("check", 16, Theme.Current.InkB) : null; if (e.Off) label.Opacity = .45; if (mark != null) { mark.Margin = new Thickness(16, 0, 0, 0); label.VerticalAlignment = VerticalAlignment.Center; }
            var b = new Button { IsEnabled = !e.Off, Content = mark == null ? (UIElement)label : WidgetParts.Pair(label, mark), Height = 32, Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch, FocusVisualStyle = null, Template = RowTemplate };
            AutomationProperties.SetName(b, e.Text);
            b.MouseEnter += (s, a) => { if (_takesKeys) b.Focus(); Point_(_rows.Children.IndexOf(b)); };
            b.GotKeyboardFocus += (s, a) => b.Background = Theme.Current.HoverB;
            b.LostKeyboardFocus += (s, a) => b.Background = Brushes.Transparent;
            b.Click += (s, a) => { if (_closing) return; Dismiss(!e.Leaves); e.Run(); };
            return b;
        }
        /// A click that was caught before Windows saw it, in screen pixels.
        internal void Press(Native.POINT at)
        {
            if (_closing) return; var d = InputHitTest(PointFromScreen(new Point(at.X, at.Y))) as DependencyObject; while (d != null && !(d is Button)) d = VisualTreeHelper.GetParent(d);
            if (d is Button b && b.IsEnabled) b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));
        }
        /// Marks a row while another window has the keyboard.
        internal void Point_(int row) { for (var i = 0; i < _rows.Children.Count; i++) { var b = _rows.Children[i] as Button; if (b != null) b.Background = i == row && b.IsEnabled ? Theme.Current.HoverB : Brushes.Transparent; } }
        static readonly ControlTemplate RowTemplate = MakeTemplate();
        static ControlTemplate MakeTemplate()
        {
            var b = new FrameworkElementFactory(typeof(Border));
            b.SetValue(Border.CornerRadiusProperty, new CornerRadius(6)); b.SetValue(Border.PaddingProperty, new Thickness(12, 0, 12, 0));
            b.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            var c = new FrameworkElementFactory(typeof(ContentPresenter)); c.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center); b.AppendChild(c);
            return new ControlTemplate(typeof(Button)) { VisualTree = b };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            if (!HasBlur) { var c = Theme.Current.Glass; c.A = 240; _surface.Background = Theme.B(c); }
            double s; var m = Native.Area(Native.MonitorFromPoint(new Native.POINT { X = (int)_centre, Y = (int)_bottom }, 2), out s);
            _surface.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = Math.Ceiling(_surface.DesiredSize.Width * s), h = Math.Ceiling(_surface.DesiredSize.Height * s);
            var x = Math.Round(Math.Max(m.Left + 8 * s, Math.Min(m.Right - 8 * s - w, _centre - w / 2))); var y = Math.Round(Below ? _bottom : Math.Max(m.Top + 8 * s, _bottom - h));
            _surface.Width = w / s; _surface.Height = h / s;
            Place(x, y, w, h); SetGlass(0, 0, w, h, 14 * s); SetGlassOpacity(0); Bounds = new Int32Rect((int)x, (int)y, (int)w, (int)h);
            _fade.To(1, 120); CompositionTarget.Rendering += Tick;
        }
        protected override void OnContentRendered(EventArgs e) { base.OnContentRendered(e); if (IsActive) (_rows.Children[0] as Button)?.Focus(); }
        void Tick(object s, EventArgs e)
        {
            _fade.Step(((RenderingEventArgs)e).RenderingTime); Opacity = _fade.Value; SetGlassOpacity(_fade.Value); if (_fade.Active) return;
            CompositionTarget.Rendering -= Tick; if (_closing) Close();
        }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (_closing) { e.Handled = true; return; } if (e.Key == Key.Escape) { e.Handled = true; Dismiss(true); } base.OnPreviewKeyDown(e); }

        void Dismiss() => Dismiss(false);
        /// The menu is no longer in use; it may still be fading. Raised once, before the chosen row runs.
        internal event Action Ended; bool _left; void Leave() { if (_left) return; _left = true; Ended?.Invoke(); }
        /// Closes the menu; after Escape the window that had the focus gets it back.
        internal void Dismiss(bool restore)
        {
            if (_closing) return; _closing = true;
            if (restore && _before != IntPtr.Zero && Native.GetForegroundWindow() == Hwnd) SetForegroundWindow(_before);
            Leave(); if (!Ui.Motion || !IsVisible) { Close(); return; }
            LetClicksThrough(); _fade.To(0, Ui.Out); CompositionTarget.Rendering -= Tick; CompositionTarget.Rendering += Tick;
        }
        protected override void OnClosed(EventArgs e) { _closing = true; CompositionTarget.Rendering -= Tick; Theme.Changed -= Dismiss; Leave(); base.OnClosed(e); }
    }
}
