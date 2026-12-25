using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GlassDesktop
{
    /// The bar's own icons: 24-unit grid, 1.5-unit stroke, exactly as the mockup draws them (1 DIP wide at 16 DIP).
    internal static class BarIcons
    {
        const string Speaker = "M11 5 6 9H3v6h3l5 4z";
        static readonly Dictionary<string, Geometry> G = new Dictionary<string, Geometry>
        {
            { "search", P("M4 11a7 7 0 1 0 14 0a7 7 0 1 0 -14 0zM20 20l-4-4") },
            { "wifi", P("M2 9a15 15 0 0 1 20 0M5.5 12.8a10 10 0 0 1 13 0M9 16.5a5 5 0 0 1 6 0M12 20h.01") },
            { "wired", P("M4 5h16v11h-4v3H8v-3H4z M9.500 8.500v3M14.500 8.500v3") },
            { "offline", P("M2 9a15 15 0 0 1 20 0M5.500 12.800a10 10 0 0 1 7.500-2.300M9 16.500a5 5 0 0 1 3-1M12 20h.01M16 14.500l5 5M21 14.500l-5 5") },
            { "vol2", P(Speaker + "M15.5 9a4.2 4.2 0 0 1 0 6M18.5 6a8.5 8.5 0 0 1 0 12") },
            { "vol1", P(Speaker + "M15.5 9a4.2 4.2 0 0 1 0 6") },
            { "vol0", P(Speaker + "M16 9.5l5 5M21 9.5l-5 5") },
            { "battery", P("M4 7.5h14a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2zM22.500 11v2") },
            { "check", P("M5 12.500l4.500 4.500L19 7.500") },
        };
        static Geometry P(string d)
        {
            var g = Geometry.Parse(d); g.Freeze(); return g;
        }
        public static FrameworkElement Make(string name, double size, Brush brush, double level = -1)
        {
            var c = new Canvas { Width = 24, Height = 24, IsHitTestVisible = false };
            c.Children.Add(new Path { Data = G[name], Stroke = brush, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });
            if (level >= 0) c.Children.Add(new Path { Data = new RectangleGeometry(new Rect(4.5, 10, Math.Max(1, 13 * Math.Min(1, level)), 4)), Fill = brush });
            return new Viewbox { Width = size, Height = size, Child = c, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        }
    }

    /// A button without the system look: the whole area is clickable, `Chip` is the part that lights up.
    internal sealed class BarButton : Button
    {
        static readonly ControlTemplate Bare = MakeTemplate();
        public readonly Border Chip;
        bool _on;
        public BarButton(UIElement content, double chipHeight, Thickness padding, bool focusable, Action click)
        {
            Template = Bare; Focusable = focusable; FocusVisualStyle = null;
            Chip = new Border { Child = content, Height = chipHeight, Padding = padding, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            Content = Chip; Click += (s, e) => click?.Invoke();
        }
        public bool On { get { return _on; } set { _on = value; Paint(); } }
        void Paint() => Chip.Background = _on || IsMouseOver || IsPressed || IsKeyboardFocused ? Theme.Current.HoverB : Brushes.Transparent;
        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (Chip != null && (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty || e.Property == IsKeyboardFocusedProperty)) Paint();
        }
        static ControlTemplate MakeTemplate()
        {
            var g = new FrameworkElementFactory(typeof(Grid)); g.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            g.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var t = new ControlTemplate(typeof(Button)) { VisualTree = g }; t.Seal(); return t;
        }
    }

    /// One value eased towards a target. Hooks the render loop only while it moves.
    internal sealed class BarTween
    {
        readonly Action<double> _apply; readonly Stopwatch _clock = new Stopwatch();
        double _from, _to; int _ms; Action _done; bool _hooked;
        public double Value { get; private set; }
        public BarTween(double start, Action<double> apply) { Value = _to = start; _apply = apply; }
        public void To(double target, int ms, Action done = null)
        {
            Stop(); _from = Value; _to = target; _ms = (int)Ui.Ms(ms); _done = done;
            if (!Ui.Motion || ms <= 0 || _from == _to) { Finish(); return; }
            _clock.Restart(); CompositionTarget.Rendering += Frame; _hooked = true;
        }
        public void Stop() { if (_hooked) { CompositionTarget.Rendering -= Frame; _hooked = false; } _done = null; }
        void Frame(object s, EventArgs e)
        {
            var t = _clock.ElapsedMilliseconds / (double)_ms;
            if (t >= 1) { Finish(); return; }
            Value = _from + (_to - _from) * Ui.Ease.Ease(t); _apply(Value);
        }
        void Finish() { var d = _done; Stop(); Value = _to; _apply(Value); d?.Invoke(); }
    }
}
