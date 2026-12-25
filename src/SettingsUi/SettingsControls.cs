using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GlassDesktop
{
    /// Styles for the settings window. Colours are resource references ("Ink", "Accent", ...) that the window replaces on
    /// Theme.Changed, so no control is ever rebuilt and a drag, the focus and the page survive a restyle.
    internal static class SettingsLook
    {
        public static void Colours(ResourceDictionary r, Theme t)
        {
            r["Ink"] = t.InkB; r["Sub"] = t.SubB; r["Line"] = t.LineB; r["Edge"] = t.EdgeB; r["Hover"] = t.HoverB; r["Accent"] = t.AccentB; r["Knob"] = t.KnobB; r["Key"] = t.KeyB;
        }
        public static TextBlock Text(string s, string colour, double size = 14, FontWeight? weight = null)
        {
            var t = Ui.Text(s, null, size, weight); t.SetResourceReference(TextBlock.ForegroundProperty, colour); return t;
        }
        public static FrameworkElement Icon(string data, double size, string colour)
        {
            var p = new Path { Data = Geometry.Parse(data), StrokeThickness = 24 / size, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            p.SetResourceReference(Shape.StrokeProperty, colour);
            var c = new Canvas { Width = 24, Height = 24 }; c.Children.Add(p); return new Viewbox { Width = size, Height = size, Child = c, IsHitTestVisible = false };
        }
        static Style Ring(double radius, double outside)
        {
            var r = new FrameworkElementFactory(typeof(Rectangle));
            r.SetResourceReference(Shape.StrokeProperty, "Accent"); r.SetValue(Shape.StrokeThicknessProperty, 2.0); r.SetValue(FrameworkElement.MarginProperty, new Thickness(-outside));
            r.SetValue(Rectangle.RadiusXProperty, radius + outside); r.SetValue(Rectangle.RadiusYProperty, radius + outside);
            var s = new Style(typeof(Control)); s.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = r })); return s;
        }
        public static void Focus(Control c, double radius, double outside = 0) => c.FocusVisualStyle = Ring(radius, outside);

        /// Rounded surface with a hover layer above its own background.
        static ControlTemplate Template(Type type, double radius)
        {
            var host = new FrameworkElementFactory(typeof(Border), "back");
            host.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            host.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            host.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty)); host.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            var over = new FrameworkElementFactory(typeof(Border), "over"); over.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius)); over.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty)); content.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            over.AppendChild(content); host.AppendChild(over);
            var t = new ControlTemplate(type) { VisualTree = host };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Hover"), "over")); t.Triggers.Add(hover);
            return t;
        }
        public static void Button(ButtonBase b, double radius, string name)
        {
            b.Style = new Style(b.GetType()); b.Template = Template(typeof(ButtonBase), radius); b.Background = Brushes.Transparent; b.BorderThickness = new Thickness(0);
            b.VerticalContentAlignment = VerticalAlignment.Center; b.HorizontalContentAlignment = HorizontalAlignment.Center;
            Focus(b, radius); KeyboardNavigation.SetAcceptsReturn(b, true); AutomationProperties.SetName(b, name);
        }
        public static void Raised(Button b)
        {
            b.Height = 32; b.MinWidth = 88; b.Padding = new Thickness(14, 0, 14, 0); b.BorderThickness = new Thickness(1);
            b.SetResourceReference(Control.BackgroundProperty, "Key"); b.SetResourceReference(Control.BorderBrushProperty, "Edge");
        }

        /// One Tab stop; the arrow keys choose.
        public static ListBox List(string name, bool sideways, Style item)
        {
            var l = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), FocusVisualStyle = null, ItemContainerStyle = item, Style = new Style(typeof(ListBox)) };
            var panel = new FrameworkElementFactory(typeof(StackPanel)); panel.SetValue(StackPanel.OrientationProperty, sideways ? Orientation.Horizontal : Orientation.Vertical);
            l.ItemsPanel = new ItemsPanelTemplate(panel); l.Template = new ControlTemplate(typeof(ListBox)) { VisualTree = new FrameworkElementFactory(typeof(ItemsPresenter)) };
            KeyboardNavigation.SetTabNavigation(l, KeyboardNavigationMode.Once); KeyboardNavigation.SetDirectionalNavigation(l, KeyboardNavigationMode.Contained);
            AutomationProperties.SetName(l, name); return l;
        }
        public static Style Item(double radius, string selectedBack, string selectedText, string selectedBorder, double ringOutside)
        {
            var s = new Style(typeof(ListBoxItem));
            void Set(DependencyProperty p, object v) => s.Setters.Add(new Setter(p, v));
            Set(Control.TemplateProperty, Template(typeof(ListBoxItem), radius)); Set(Control.BackgroundProperty, Brushes.Transparent); Set(Control.BorderBrushProperty, Brushes.Transparent);
            Set(Control.BorderThicknessProperty, new Thickness(selectedBorder == null ? 0 : 2)); Set(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            Set(Control.ForegroundProperty, new DynamicResourceExtension("Ink")); Set(FrameworkElement.FocusVisualStyleProperty, Ring(radius, ringOutside));
            var on = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            if (selectedBack != null) on.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(selectedBack)));
            if (selectedText != null) on.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(selectedText)));
            if (selectedBorder != null) on.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension(selectedBorder)));
            s.Triggers.Add(on); return s;
        }
    }

    /// Same drawing as the volume slider, for any whole-number range.
    internal sealed class SettingSlider : RangeBase
    {
        const double Thumb = 16, Track = 8;
        public SettingSlider(string name, int min, int max)
        {
            Maximum = max; Minimum = min; SmallChange = 1; LargeChange = 10; Width = 200; Height = 32; Focusable = true; Template = null;
            SettingsLook.Focus(this, 6, 4); AutomationProperties.SetName(this, name);
            ValueChanged += (s, e) => InvalidateVisual(); IsEnabledChanged += (s, e) => InvalidateVisual();
        }
        public void Go(double to) => SetCurrentValue(ValueProperty, Math.Round(Math.Max(Minimum, Math.Min(Maximum, to))));
        internal double ValueAt(double x, double width) => width <= Thumb ? Minimum : Math.Round(Minimum + Math.Max(0, Math.Min(1, (x - Thumb / 2) / (width - Thumb))) * (Maximum - Minimum));

        protected override void OnRender(DrawingContext d)
        {
            var t = Theme.Current; double w = ActualWidth, y = ActualHeight / 2, x = Thumb / 2 + Math.Max(0, w - Thumb) * (Value - Minimum) / (Maximum - Minimum);
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            d.DrawRoundedRectangle(t.LineB, new Pen(t.OffB, 1), new Rect(.5, y - Track / 2 + .5, Math.Max(0, w - 1), Track - 1), (Track - 1) / 2, (Track - 1) / 2);
            if (!IsEnabled) return;
            d.DrawRoundedRectangle(t.AccentB, null, new Rect(0, y - Track / 2, x, Track), Track / 2, Track / 2);
            d.DrawEllipse(t.AccentB, null, new Point(x, y), Thumb / 2, Thumb / 2);
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); if (CaptureMouse()) Go(ValueAt(e.GetPosition(this).X, ActualWidth)); e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (IsMouseCaptured) Go(ValueAt(e.GetPosition(this).X, ActualWidth)); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (IsMouseCaptured) ReleaseMouseCapture(); e.Handled = true; }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None) e.Handled = Press(e.Key); }
        internal bool Press(Key k)
        {
            switch (k)
            {
                case Key.Left: case Key.Down: Go(Value - SmallChange); return true;
                case Key.Right: case Key.Up: Go(Value + SmallChange); return true;
                case Key.PageDown: Go(Value - LargeChange); return true;
                case Key.PageUp: Go(Value + LargeChange); return true;
                case Key.Home: Go(Minimum); return true;
                case Key.End: Go(Maximum); return true;
                default: return false;
            }
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        sealed class Peer : RangeBaseAutomationPeer
        {
            public Peer(SettingSlider s) : base(s) { }
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
            protected override string GetClassNameCore() => "Slider";
            protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.Horizontal;
        }
    }

    /// A whole row that acts as one switch: Space, Enter, click and the Toggle pattern.
    internal sealed class SettingSwitch : ToggleButton
    {
        public readonly SwitchMark Mark = new SwitchMark(); bool _applying;
        public event Action<bool> Flipped;
        public SettingSwitch(string label, string helper)
        {
            SettingsLook.Button(this, 6, label); HorizontalContentAlignment = HorizontalAlignment.Stretch; Padding = new Thickness(12, 0, 12, 0);
            if (helper != null) AutomationProperties.SetHelpText(this, helper);
            Checked += (s, e) => Changed(true); Unchecked += (s, e) => Changed(false);
        }
        void Changed(bool on) { Mark.Set(on, true); if (!_applying) Flipped?.Invoke(on); }
        /// Shows a value without reporting it as a change by the user.
        public void Apply(bool on) { _applying = true; IsChecked = on; _applying = false; }
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        sealed class Peer : ToggleButtonAutomationPeer
        {
            public Peer(SettingSwitch r) : base(r) { }
            protected override string GetLocalizedControlTypeCore() => "switch";
        }
    }

    /// One accent colour, in the shade the current theme uses.
    internal sealed class AccentDot : FrameworkElement
    {
        readonly string _name;
        public AccentDot(string name) { _name = name; Width = Height = 18; }
        protected override void OnRender(DrawingContext d) => d.DrawEllipse(Theme.B(Theme.AccentFor(_name, Theme.Current.IsDark)), null, new Point(9, 9), 9, 9);
    }

    /// Turns key presses into the text form Hotkey understands.
    internal static class Shortcut
    {
        public enum Result { Waiting, Done, Refused }
        /// Waiting = only modifiers so far. Refused = why says what to do instead.
        public static Result Read(Key k, ModifierKeys m, out string combo, out string why)
        {
            combo = why = null;
            if (IsModifier(k)) return Result.Waiting;
            var name = Name(k);
            var c = ((m & ModifierKeys.Control) != 0 ? "Ctrl+" : "") + ((m & ModifierKeys.Alt) != 0 ? "Alt+" : "") + ((m & ModifierKeys.Shift) != 0 ? "Shift+" : "") + ((m & ModifierKeys.Windows) != 0 ? "Win+" : "") + name;
            if (name == null) { why = "That key cannot be used"; return Result.Refused; }
            if ((m & ~ModifierKeys.Shift) == 0) { why = "Hold Ctrl, Alt or the Windows key with it"; return Result.Refused; }     // would swallow ordinary typing
            if (!Hotkey.TryParse(c, out _, out _)) { why = "That key cannot be used"; return Result.Refused; }
            if ((m == ModifierKeys.Control && ((k >= Key.A && k <= Key.Z) || k == Key.Escape)) || (m == ModifierKeys.Alt && (k == Key.F4 || k == Key.Tab || k == Key.Escape))) { why = "Windows and apps need that one"; return Result.Refused; }
            combo = c; return Result.Done;
        }
        public static bool IsModifier(Key k) => k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LeftShift || k == Key.RightShift || k == Key.LWin || k == Key.RWin;
        static string Name(Key k)
        {
            if (k >= Key.A && k <= Key.Z) return k.ToString();
            if (k >= Key.D0 && k <= Key.D9) return ((char)('0' + (k - Key.D0))).ToString();
            if (k >= Key.F1 && k <= Key.F24) return "F" + (k - Key.F1 + 1);
            switch (k)
            {
                case Key.Space: return "Space"; case Key.Return: return "Enter"; case Key.Tab: return "Tab"; case Key.Escape: return "Esc"; case Key.Back: return "Backspace";
                case Key.Insert: return "Insert"; case Key.Delete: return "Delete"; case Key.Home: return "Home"; case Key.End: return "End"; case Key.PageUp: return "PageUp"; case Key.PageDown: return "PageDown";
                case Key.Left: return "Left"; case Key.Up: return "Up"; case Key.Right: return "Right"; case Key.Down: return "Down"; case Key.Pause: return "Pause";
                default: return null;
            }
        }
        public static string Show(string combo) => string.IsNullOrWhiteSpace(combo) ? "Not set" : combo.Replace("+", " + ");
    }
}
