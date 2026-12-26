using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace GlassDesktop
{
    /// Shared drawing helpers. One line-icon set, 1 DIP stroke at any size, 24-unit grid.
    public static class Ui
    {
        static readonly Dictionary<string, string> Paths = new Dictionary<string, string>
        {
            { "search", "M4 11a7 7 0 1 0 14 0a7 7 0 1 0 -14 0z M20 20l-4-4" },
            { "vol", "M11 5 6 9H3v6h3l5 4z M15.500 9a4.200 4.200 0 0 1 0 6M18.500 6a8.500 8.500 0 0 1 0 12" },
            { "wifi", "M2 9a15 15 0 0 1 20 0M5.500 12.800a10 10 0 0 1 13 0M9 16.500a5 5 0 0 1 6 0 M12 20h.01" },
            { "phone", "M8 3h8a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-8a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2zM11 18h2" },
            { "bt", "m7 7 10 10-5 5V2l5 5L7 17" },
            { "night", "M20 14.500A8.500 8.500 0 1 1 9.500 4a7 7 0 0 0 10.500 10.500z" },
            { "bell", "M6 9a6 6 0 0 1 12 0c0 6 2.500 7 2.500 7h-17S6 15 6 9M10 20a2.200 2.200 0 0 0 4 0" },
            { "left", "M19 12H5M11 6l-6 6 6 6" },
            { "right", "M5 12h14M13 6l6 6-6 6" },
            { "up", "M12 19V5M6 11l6-6 6 6" },
            { "chev", "m9 6 6 6-6 6" },
            { "down", "m6 9 6 6 6-6" },
            { "home", "m4 11 8-7 8 7v9h-5v-6H9v6H4z" },
            { "desk", "M5 4h14a2 2 0 0 1 2 2v9a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-9a2 2 0 0 1 2 -2z M8 21h8" },
            { "dl", "M12 4v11M7 10.500l5 5 5-5M5 20h14" },
            { "doc", "M6 3h8l4 4v14H6zM14 3v4h4" },
            { "pic", "M5 4h14a2 2 0 0 1 2 2v12a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-12a2 2 0 0 1 2 -2z M3 17l5-5 4 4 3-3 6 5" },
            { "mus", "M4 18a3 3 0 1 0 6 0a3 3 0 1 0 -6 0z M14 16a3 3 0 1 0 6 0a3 3 0 1 0 -6 0z M10 18V6l10-2v12" },
            { "disk", "M5 7h14a2 2 0 0 1 2 2v6a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-6a2 2 0 0 1 2 -2z M16.500 12h.01" },
            { "plus", "M12 5v14M5 12h14" },
            { "sort", "M8 5v14M4.500 15.500 8 19l3.500-3.500M16 19V5M12.500 8.500 16 5l3.500 3.500" },
            { "list", "M4 6h16M4 12h16M4 18h16" },
            { "min", "M5 12h14" },
            { "max", "M7 5.5h10a1.5 1.5 0 0 1 1.5 1.5v10a1.5 1.5 0 0 1 -1.5 1.5h-10a1.5 1.5 0 0 1 -1.5 -1.5v-10a1.5 1.5 0 0 1 1.5 -1.5z" },
            { "x", "m6 6 12 12M18 6 6 18" },
            { "play", "M8 5v14l11-7z" },
            { "pause", "M7 5h3.5v14H7zM13.5 5H17v14h-3.5z" },
            { "prev", "M18 5v14l-9-7zM8 5H5.500v14H8z" },
            { "mic", "M12 3a3 3 0 0 1 3 3v5a3 3 0 0 1 -6 0V6a3 3 0 0 1 3 -3z M5.500 11a6.500 6.500 0 0 0 13 0M12 17.500V21" },
            { "micoff", "M12 3a3 3 0 0 1 3 3v5a3 3 0 0 1 -6 0V6a3 3 0 0 1 3 -3z M5.500 11a6.500 6.500 0 0 0 13 0M12 17.500V21M4 4l16 16" },
            { "call", "M4 14v-2a8 8 0 0 1 16 0v2M4 14h3v6H5.500A1.500 1.500 0 0 1 4 18.500zM20 14h-3v6h1.500a1.500 1.500 0 0 0 1.500 -1.500z" },
            { "headoff", "M4 14v-2a8 8 0 0 1 16 0v2M4 14h3v6H5.500A1.500 1.500 0 0 1 4 18.500zM20 14h-3v6h1.500a1.500 1.500 0 0 0 1.500 -1.500z M4 4l16 16" },
            { "shot", "M4 8V5.500A1.500 1.500 0 0 1 5.500 4H8M16 4h2.500A1.500 1.500 0 0 1 20 5.500V8M20 16v2.500a1.500 1.500 0 0 1 -1.500 1.500H16M8 20H5.500A1.500 1.500 0 0 1 4 18.500V16M9 12a3 3 0 1 0 6 0a3 3 0 1 0 -6 0z" },
            { "check", "m5 12.500 4.500 4.500L19 7.500" },
            { "next", "M6 5v14l9-7zM16 5h2.5v14H16z" },
        };
        public static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        /// Honour the Windows "Animation effects" switch.
        public static bool Motion => Settings.Current.AnimationSpeed != "off" && SystemParameters.ClientAreaAnimation;
        /// A duration at the chosen speed.
        /// How long everything of ours takes to fade away. A little shorter than coming, long enough to be seen.
        public const int Out = 160;
        public static double Ms(double ms) { var s = Settings.Current.AnimationSpeed; return s == "slow" ? ms * 1.8 : s == "fast" ? ms * .55 : ms; }
        /// Slides an element that has just moved from where it was (dx away) to where it is now.
        public static void Glide(FrameworkElement e, double dx, double ms = 220)
        {
            if (!Motion || Math.Abs(dx) < .5) { e.RenderTransform = null; return; } var t = new TranslateTransform(dx, 0); e.RenderTransform = t;
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, Time(ms)) { EasingFunction = Ease });
        }
        public static TimeSpan Time(double ms) => TimeSpan.FromMilliseconds(Ms(ms));
        /// A font size at the chosen text size.
        public static double Pt(double size) => Math.Round(size * Math.Max(90, Math.Min(120, Settings.Current.TextSize)) / 100.0 * 2) / 2;

        public static FrameworkElement Icon(string name, double size, Brush brush, bool filled = false)
        {
            if (name == "pause") return new PauseMark(brush) { Width = size, Height = size };
            var p = new Path { Data = Geometry.Parse(Paths[name]), IsHitTestVisible = false };
            if (filled) p.Fill = brush;
            else { p.Stroke = brush; p.StrokeThickness = 24 / size; p.StrokeStartLineCap = p.StrokeEndLineCap = PenLineCap.Round; p.StrokeLineJoin = PenLineJoin.Round; }
            var c = new Canvas { Width = 24, Height = 24, IsHitTestVisible = false }; c.Children.Add(p);
            return new Viewbox { Width = size, Height = size, Child = c, IsHitTestVisible = false };
        }
        public static TextBlock Text(string s, Brush brush, double size = 14, FontWeight? weight = null) =>
            new TextBlock { Text = s, Foreground = brush, FontSize = Pt(size), FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        /// Glass surface: tint + hairline. Pair with GlassWindow.SetGlass using the same rectangle and radius.
        public static Border Surface(double radius, UIElement child) =>
            new Border { CornerRadius = new CornerRadius(radius), Background = Theme.Current.GlassB, BorderBrush = Theme.Current.EdgeB, BorderThickness = new Thickness(1), Child = child };
    }

    /// Two bars on whole pixels. As a scaled drawing they fall between pixels at small sizes, and one looks thicker than the other.
    sealed class PauseMark : FrameworkElement
    {
        readonly Brush _brush; public PauseMark(Brush b) { _brush = b; IsHitTestVisible = false; UseLayoutRounding = true; HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center; }
        protected override void OnRender(DrawingContext d)
        {
            var k = VisualTreeHelper.GetDpi(this).DpiScaleX; int w = (int)Math.Round(ActualWidth * k), h = (int)Math.Round(ActualHeight * k), bar = Math.Max(2, (int)Math.Round(w * .19)), gap = bar, tall = (int)Math.Round(h * .7);
            if ((w - 2 * bar - gap) % 2 != 0) gap++; if ((h - tall) % 2 != 0) tall++; double x = (w - 2 * bar - gap) / 2, y = (h - tall) / 2;
            var edges = new GuidelineSet(new[] { x / k, (x + bar) / k, (x + bar + gap) / k, (x + 2 * bar + gap) / k }, new[] { y / k, (y + tall) / k }); d.PushGuidelineSet(edges);
            d.DrawRectangle(_brush, null, new Rect(x / k, y / k, bar / k, tall / k)); d.DrawRectangle(_brush, null, new Rect((x + bar + gap) / k, y / k, bar / k, tall / k)); d.Pop();
        }
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); InvalidateVisual(); }
    }
}
