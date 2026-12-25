using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace GlassDesktop
{
    /// Corners as Apple draws them: the bend begins earlier than on a circle and grows slowly, so there is no point where straight turns into round.
    /// The numbers are those of the "continuous" corner of iOS. Where a shape is too small for the longer bend it passes smoothly into a circle, so pills stay pills.
    internal static class Squircle
    {
        internal const double Reach = 1.528665;
        // One corner, from the upper edge to the right one: distance from the right and from the top in radii. A start and three curves.
        static readonly double[] Soft = { Reach, 0, 1.08849323, 0, .86840689, 0, .63149399, .07491100, .37282392, .16905899, .16905899, .37282392, .07491100, .63149399, 0, .86840689, 0, 1.08849323, 0, Reach };
        static readonly double[] Round_ = Circle();
        static double[] Circle()
        {
            var l = new List<double> { 1, 0 }; double[] at = { 0, 21.7, 68.3, 90 }; double Rad(double a) => a * Math.PI / 180;
            for (var i = 0; i < 3; i++)
            {
                double a = Rad(at[i]), b = Rad(at[i + 1]), k = 4.0 / 3 * Math.Tan((b - a) / 4); double X(double t) => 1 - Math.Sin(t); double Y(double t) => 1 - Math.Cos(t);
                l.AddRange(new[] { X(a) - k * Math.Cos(a), Y(a) + k * Math.Sin(a), X(b) + k * Math.Cos(b), Y(b) - k * Math.Sin(b), X(b), Y(b) });
            }
            return l.ToArray();
        }
        /// The softer bend cuts less off a corner, so at the same radius it would look like a smaller one. A quarter more where there is room, never into a pill.
        internal static double Real(double w, double h, double r) => r <= 0 ? 0 : Math.Max(r, Math.Min(r * 1.25, Math.Min(w, h) / 2 / Reach));
        /// How much of the soft bend there is room for: 0 = circle, 1 = all of it.
        internal static double Share(double w, double h, double r) => r <= 0 ? 0 : Math.Max(0, Math.Min(1, (Math.Min(w, h) / 2 / r - 1) / (Reach - 1)));

        /// Clockwise from the upper left: 4 corners of 10 points, each a start and three curves.
        internal static Point[] Corners(double x, double y, double w, double h, double r)
        {
            r = Math.Max(0, Math.Min(r, Math.Min(w, h) / 2)); var k = Share(w, h, r); var o = new Point[40];
            for (var i = 0; i < 10; i++)
            {
                double u = r * (Round_[2 * i] + (Soft[2 * i] - Round_[2 * i]) * k), v = r * (Round_[2 * i + 1] + (Soft[2 * i + 1] - Round_[2 * i + 1]) * k);
                o[i] = new Point(x + v, y + u); o[10 + i] = new Point(x + w - u, y + v); o[20 + i] = new Point(x + w - v, y + h - u); o[30 + i] = new Point(x + u, y + h - v);
            }
            return o;
        }
        /// For WPF.
        internal static StreamGeometry Shape(Rect a, double r)
        {
            var g = new StreamGeometry { FillRule = FillRule.EvenOdd }; using (var c = g.Open()) Add(c, a, a.IsEmpty ? 0 : Real(a.Width, a.Height, r)); g.Freeze(); return g;
        }
        /// Changes a geometry in place, which costs no redraw.
        internal static void Into(StreamGeometry g, Rect a, double r) { using (var c = g.Open()) Add(c, a, Real(a.Width, a.Height, r)); }
        static void Add(StreamGeometryContext c, Rect a, double r)
        {
            if (a.IsEmpty || a.Width <= 0 || a.Height <= 0) return; var p = Corners(a.X, a.Y, a.Width, a.Height, r); c.BeginFigure(p[0], true, true);
            for (var k = 0; k < 4; k++) { if (k > 0) c.LineTo(p[k * 10], true, true); for (var i = 1; i < 10; i += 3) c.BezierTo(p[k * 10 + i], p[k * 10 + i + 1], p[k * 10 + i + 2], true, true); }
        }
        /// Like DrawingContext.DrawRoundedRectangle.
        internal static void DrawSquircle(this DrawingContext d, Brush fill, Pen line, Rect a, double r) { if (a.Width > 0 && a.Height > 0) d.DrawGeometry(fill, line, Shape(a, r)); }
        /// For the compositor, "inside" pixels within a shape of w x h: short straight pieces, finer than a pixel can show.
        internal static Outline.P[] Loop(double w, double h, double r, double inside = 0)
        {
            r = Math.Max(0, Real(w, h, r) - inside); var p = Corners(inside, inside, Math.Max(1, w - 2 * inside), Math.Max(1, h - 2 * inside), r); var n = r < 12 ? 5 : r < 40 ? 8 : 12; var o = new Outline.P[4 * (1 + 3 * n)]; var j = 0;
            for (var k = 0; k < 4; k++)
            {
                o[j++] = new Outline.P(p[k * 10].X, p[k * 10].Y);
                for (var i = 0; i < 9; i += 3) for (var s = 1; s <= n; s++)
                {
                    double t = (double)s / n, u = 1 - t, a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, e = t * t * t; Point A = p[k * 10 + i], B = p[k * 10 + i + 1], C = p[k * 10 + i + 2], D = p[k * 10 + i + 3];
                    o[j++] = new Outline.P(a * A.X + b * B.X + c * C.X + e * D.X, a * A.Y + b * B.Y + c * C.Y + e * D.Y);
                }
            }
            return o;
        }
        /// A ring as thick as "line" inside the rectangle.
        internal static StreamGeometry Ring(Rect a, double r, double line)
        {
            var g = new StreamGeometry { FillRule = FillRule.EvenOdd }; r = Real(a.Width, a.Height, r); using (var c = g.Open()) { Add(c, a, r); if (a.Width > 2 * line && a.Height > 2 * line) Add(c, new Rect(a.X + line, a.Y + line, a.Width - 2 * line, a.Height - 2 * line), Math.Max(0, r - line)); } g.Freeze(); return g;
        }
    }

    /// Stands in for the Border of WPF everywhere in this program, since it lies in the same namespace: the same, with such corners.
    public class Border : System.Windows.Controls.Border
    {
        Geometry _fill, _ring; Size _for; double _r = -1, _l = -1;
        protected override void OnRender(DrawingContext d)
        {
            var c = CornerRadius; var t = BorderThickness; double w = RenderSize.Width, h = RenderSize.Height, r = c.TopLeft;
            if (r <= 0 || c.TopRight != r || c.BottomLeft != r || c.BottomRight != r || t.Left != t.Right || t.Left != t.Top || t.Left != t.Bottom || w <= 0 || h <= 0 || Squircle.Share(w, h, r) <= 0) { base.OnRender(d); return; }
            var l = BorderBrush == null ? 0 : t.Left; if (l > 0 && UseLayoutRounding) { var k = VisualTreeHelper.GetDpi(this).DpiScaleX; l = Math.Max(1, Math.Round(l * k)) / k; }
            if (_fill == null || _for != RenderSize || _r != r || _l != l) { _for = RenderSize; _r = r; _l = l; var all = new Rect(0, 0, w, h); _fill = Squircle.Shape(all, r); _ring = l > 0 ? Squircle.Ring(all, r, l) : null; }
            if (Background != null) d.DrawGeometry(Background, null, _fill); if (_ring != null) d.DrawGeometry(BorderBrush, null, _ring);
        }
    }
}
