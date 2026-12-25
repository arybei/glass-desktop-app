using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace GlassDesktop
{
    /// Flat hover surface and focus ring shared by every button in the panel.
    internal static class PanelChrome
    {
        public static void Apply(ButtonBase b, double radius)
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            border.AppendChild(content);
            b.Template = new ControlTemplate(typeof(ButtonBase)) { VisualTree = border };
            b.Background = Brushes.Transparent; b.VerticalContentAlignment = VerticalAlignment.Center; b.FocusVisualStyle = Ring(new Thickness(0), radius);
            KeyboardNavigation.SetAcceptsReturn(b, true);
            void Hover() => b.Background = b.IsMouseOver && b.IsEnabled ? Theme.Current.HoverB : Brushes.Transparent;
            b.MouseEnter += (s, e) => Hover(); b.MouseLeave += (s, e) => Hover(); b.IsEnabledChanged += (s, e) => Hover();
        }
        public static Style Ring(Thickness margin, double radius)
        {
            var r = new FrameworkElementFactory(typeof(Rectangle));
            r.SetValue(Shape.StrokeProperty, Theme.Current.AccentB); r.SetValue(Shape.StrokeThicknessProperty, 2.0); r.SetValue(FrameworkElement.MarginProperty, margin);
            r.SetValue(Rectangle.RadiusXProperty, radius); r.SetValue(Rectangle.RadiusYProperty, radius);
            var s = new Style(typeof(Control)); s.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = r })); return s;
        }
        /// Speaker with a cross: Ui has no muted icon.
        public static FrameworkElement MutedIcon(double size, Brush brush)
        {
            var p = new Path { Data = Geometry.Parse("M11 5 6 9H3v6h3l5 4z M16 9.500l5 5M21 9.500l-5 5"), Stroke = brush, StrokeThickness = 1.5 * 24 / size, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            var c = new Canvas { Width = 24, Height = 24 }; c.Children.Add(p); return new Viewbox { Width = size, Height = size, Child = c, IsHitTestVisible = false };
        }
    }

    internal sealed class PanelButton : Button
    {
        public PanelButton(double radius, string name) { PanelChrome.Apply(this, radius); AutomationProperties.SetName(this, name); }
    }

    /// 0-100 slider. ValueChanged comes from RangeBase for mouse, keys and UI Automation alike.
    internal sealed class VolumeSlider : RangeBase
    {
        const double Thumb = 16, Track = 8;
        public static readonly DependencyProperty DimmedProperty = DependencyProperty.Register("Dimmed", typeof(bool), typeof(VolumeSlider), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        /// Muted: the level stays readable but no longer looks active.
        public bool Dimmed { get => (bool)GetValue(DimmedProperty); set => SetValue(DimmedProperty, value); }

        public VolumeSlider()
        {
            Minimum = 0; Maximum = 100; SmallChange = 2; LargeChange = 10; Height = 44; Focusable = true; Template = null;
            FocusVisualStyle = PanelChrome.Ring(new Thickness(-4, 10, -4, 10), 6); AutomationProperties.SetName(this, "Volume");
            ValueChanged += (s, e) => InvalidateVisual(); IsEnabledChanged += (s, e) => InvalidateVisual();
        }
        public void Step(double by) => SetCurrentValue(ValueProperty, Math.Max(Minimum, Math.Min(Maximum, Value + by)));
        internal static double ValueAt(double x, double width) => width <= Thumb ? 0 : Math.Round(Math.Max(0, Math.Min(1, (x - Thumb / 2) / (width - Thumb))) * 100);

        protected override void OnRender(DrawingContext d)
        {
            var t = Theme.Current; double w = ActualWidth, y = ActualHeight / 2, x = Thumb / 2 + Math.Max(0, w - Thumb) * Value / 100;
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            var fill = Dimmed || !IsEnabled ? t.OffB : t.AccentB;
            d.DrawRoundedRectangle(t.LineB, new Pen(t.OffB, 1), new Rect(.5, y - Track / 2 + .5, Math.Max(0, w - 1), Track - 1), (Track - 1) / 2, (Track - 1) / 2);
            if (!IsEnabled) return;
            d.DrawRoundedRectangle(fill, null, new Rect(0, y - Track / 2, x, Track), Track / 2, Track / 2);
            d.DrawEllipse(fill, null, new Point(x, y), Thumb / 2, Thumb / 2);
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); if (CaptureMouse()) SetCurrentValue(ValueProperty, ValueAt(e.GetPosition(this).X, ActualWidth)); e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (IsMouseCaptured) SetCurrentValue(ValueProperty, ValueAt(e.GetPosition(this).X, ActualWidth)); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (IsMouseCaptured) ReleaseMouseCapture(); e.Handled = true; }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None) e.Handled = Press(e.Key); }
        internal bool Press(Key k)
        {
            switch (k)
            {
                case Key.Left: case Key.Down: Step(-SmallChange); return true;
                case Key.Right: case Key.Up: Step(SmallChange); return true;
                case Key.PageDown: Step(-LargeChange); return true;
                case Key.PageUp: Step(LargeChange); return true;
                case Key.Home: Step(-100); return true;
                case Key.End: Step(100); return true;
                default: return false;
            }
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        sealed class Peer : RangeBaseAutomationPeer
        {
            public Peer(VolumeSlider s) : base(s) { }
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
            protected override string GetClassNameCore() => "Slider";
            protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.Horizontal;
        }
    }

    /// The 36x20 switch picture. The row around it takes the input.
    internal sealed class SwitchMark : FrameworkElement
    {
        static readonly DependencyProperty KnobAtProperty = DependencyProperty.Register("KnobAt", typeof(double), typeof(SwitchMark), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        bool _on;
        public SwitchMark() { Width = 36; Height = 20; IsHitTestVisible = false; }
        public void Set(bool on, bool animate)
        {
            _on = on; double to = on ? 1 : 0;
            if (animate && Ui.Motion && IsVisible) BeginAnimation(KnobAtProperty, new DoubleAnimation(to, Ui.Time(320)) { EasingFunction = SoftEase.One });
            else { BeginAnimation(KnobAtProperty, null); SetValue(KnobAtProperty, to); }
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext d)
        {
            var t = Theme.Current;
            d.DrawRoundedRectangle(_on ? t.AccentB : Brushes.Transparent, new Pen(_on ? t.AccentB : t.OffB, 1), new Rect(.5, .5, 35, 19), 9.5, 9.5);
            // stretched on the way, like a drop
            double at = (double)GetValue(KnobAtProperty), k = 4 * Math.Max(0, Math.Min(1, at)) * (1 - Math.Max(0, Math.Min(1, at)));
            d.DrawEllipse(_on ? t.KnobB : t.OffB, null, new Point(10 + 16 * at, 10), 6 + 1.8 * k, 6 - .8 * k);
        }
    }

    /// Icon, label, state text, switch. A ToggleButton, so Space, Enter and the Toggle pattern work.
    internal sealed class SwitchRow : ToggleButton
    {
        readonly TextBlock _label, _state; readonly SwitchMark _mark = new SwitchMark(); bool _applying;
        /// The user (or UI Automation) flipped it.
        public event Action<bool> Flipped;
        public string StateText => _state.Text;

        public SwitchRow(string icon, string label)
        {
            PanelChrome.Apply(this, 6); HorizontalContentAlignment = HorizontalAlignment.Stretch; AutomationProperties.SetName(this, label);
            _label = Ui.Text(label, Theme.Current.InkB); _state = Ui.Text("", Theme.Current.SubB, 13);
            Content = PanelRow.Layout(icon, _label, _state, _mark); PanelRow.Size(this);
            Checked += (s, e) => Changed(true); Unchecked += (s, e) => Changed(false);
        }
        void Changed(bool on)
        {
            _mark.Set(on, true);
            if (_applying) return;
            SetText(on ? "On" : "Off"); Flipped?.Invoke(on);
        }
        public void Apply(bool available, bool on, string text)
        {
            _applying = true; IsEnabled = available; IsChecked = available && on; _applying = false;
            _mark.Opacity = available ? 1 : .45; _label.Foreground = available ? Theme.Current.InkB : Theme.Current.MuteB; SetText(text);
        }
        void SetText(string s) { _state.Text = s; AutomationProperties.SetItemStatus(this, s); }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        sealed class Peer : ToggleButtonAutomationPeer
        {
            public Peer(SwitchRow r) : base(r) { }
            protected override string GetLocalizedControlTypeCore() => "switch";
        }
    }

    /// One app in the mixer: its icon (a click mutes it), a slider and the level.
    internal sealed class AppSoundRow : DockPanel
    {
        public readonly string Key; readonly string _name; readonly PanelButton _mute; readonly VolumeSlider _slider = new VolumeSlider { Height = 40 }; readonly TextBlock _value; readonly Image _icon; bool _applying, _muted;
        public event Action<string, int> LevelChosen; public event Action<string, bool> MuteChosen;
        internal VolumeSlider Slider => _slider; internal Button MuteButton => _mute;
        public AppSoundRow(AppSound a, string glyph = "mus")
        {
            Key = a.Key; _name = a.Name; Height = 40; Margin = new Thickness(16, 0, 16, 0); Background = Brushes.Transparent;
            _icon = new Image { Source = a.Icon, Width = 20, Height = 20 }; RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
            _mute = new PanelButton(6, "Mute " + _name) { Width = 34, Height = 34, Margin = new Thickness(-8, 0, 4, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
            _mute.Content = a.Icon != null ? (object)_icon : Ui.Icon(glyph, 18, Theme.Current.SubB);
            _mute.Click += (s, e) => { _muted = !_muted; Paint(); MuteChosen?.Invoke(Key, _muted); };
            _value = Ui.Text("", Theme.Current.InkB, 13); _value.Width = 24; _value.TextAlignment = TextAlignment.Right; _value.TextTrimming = TextTrimming.None; _value.Margin = new Thickness(12, 0, 0, 0); System.Windows.Documents.Typography.SetNumeralAlignment(_value, FontNumeralAlignment.Tabular);
            _slider.FocusVisualStyle = PanelChrome.Ring(new Thickness(-4, 8, -4, 8), 6); AutomationProperties.SetName(_slider, _name + " volume");
            _slider.ValueChanged += (s, e) => { if (_applying) return; _muted = false; Paint(); LevelChosen?.Invoke(Key, (int)Math.Round(e.NewValue)); };
            SetDock(_mute, Dock.Left); SetDock(_value, Dock.Right); Children.Add(_mute); Children.Add(_value); Children.Add(_slider);
        }
        public void Show(AppSound a)
        {
            if (_slider.IsMouseCaptured) return;        // never pull the thumb out of the hand
            _applying = true; _slider.Value = a.Level; _applying = false; _muted = a.Muted; Paint();
        }
        void Paint()
        {
            var t = Theme.Current; _slider.Dimmed = _muted; _icon.Opacity = _muted ? .4 : 1; _value.Text = _muted ? "Off" : Math.Round(_slider.Value).ToString(); _value.Foreground = _muted ? t.MuteB : t.InkB;
            ToolTip = _name + (_muted ? ", muted" : ""); AutomationProperties.SetName(_mute, (_muted ? "Unmute " : "Mute ") + _name);
        }
    }

    /// Discord's two buttons, as they look in Discord: a crossed-out microphone and crossed-out headphones.
    internal sealed class CallRow : Grid
    {
        readonly TextBlock _state; readonly PanelButton _mute, _deafen; bool _muted, _deafened;
        public event Action<bool> MuteChosen, DeafenChosen;
        internal Button MuteButton => _mute; internal Button DeafenButton => _deafen; internal string StateText => _state.Text;
        public CallRow()
        {
            Height = 44; Margin = new Thickness(16, 0, 8, 0); _state = Ui.Text("", Theme.Current.SubB, 13);
            _mute = Make(); _deafen = Make(); _mute.Click += (s, e) => { Apply(true, !_muted, _deafened); MuteChosen?.Invoke(_muted); }; _deafen.Click += (s, e) => { Apply(true, _muted, !_deafened); DeafenChosen?.Invoke(_deafened); };
            Children.Add(PanelRow.Layout("call", Ui.Text("Discord", Theme.Current.InkB), _state, new StackPanel { Orientation = Orientation.Horizontal, Children = { _mute, _deafen } }));
        }
        static PanelButton Make() => new PanelButton(6, "") { Width = 36, Height = 36, HorizontalContentAlignment = HorizontalAlignment.Center };
        public void Apply(bool ready, bool muted, bool deafened)
        {
            var t = Theme.Current; _muted = muted; _deafened = deafened; _mute.IsEnabled = _deafen.IsEnabled = ready; _mute.Opacity = _deafen.Opacity = ready ? 1 : .45;
            _state.Text = !ready ? "Open Discord once" : deafened ? "Deafened" : muted ? "Muted" : "";
            _mute.Content = Ui.Icon(muted || deafened ? "micoff" : "mic", 18, muted || deafened ? t.AccentB : t.InkB); _deafen.Content = Ui.Icon(deafened ? "headoff" : "call", 18, deafened ? t.AccentB : t.InkB);
            _mute.ToolTip = muted ? "Unmute" : "Mute"; _deafen.ToolTip = deafened ? "Undeafen" : "Deafen"; AutomationProperties.SetName(_mute, (muted ? "Unmute" : "Mute") + " in Discord"); AutomationProperties.SetName(_deafen, (deafened ? "Undeafen" : "Deafen") + " in Discord");
        }
    }

    internal static class PanelRow
    {
        public static void Size(ButtonBase b) { b.Height = 44; b.Margin = new Thickness(8, 0, 8, 0); b.Padding = new Thickness(8, 0, 8, 0); }
        public static Grid Layout(string icon, TextBlock label, TextBlock state, FrameworkElement end)
        {
            var g = new Grid();
            foreach (var w in new[] { new GridLength(30), GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            var i = Ui.Icon(icon, 18, Theme.Current.SubB); i.HorizontalAlignment = HorizontalAlignment.Left; end.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(i); Grid.SetColumn(label, 1); g.Children.Add(label); Grid.SetColumn(end, 3); g.Children.Add(end);
            if (state != null) { state.HorizontalAlignment = HorizontalAlignment.Right; state.Margin = new Thickness(12, 0, 12, 0); Grid.SetColumn(state, 2); g.Children.Add(state); }
            return g;
        }
        /// Row that opens a Windows Settings page.
        public static PanelButton Link(string icon, string label)
        {
            var chevron = Ui.Icon("chev", 14, Theme.Current.SubB); chevron.Margin = new Thickness(0, 0, -4, 0);     // the glyph has side bearing; line its edge up with the switches
            var b = new PanelButton(6, label + ", opens Windows settings") { HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = Layout(icon, Ui.Text(label, Theme.Current.InkB), null, chevron) };
            Size(b); return b;
        }
    }
}
