using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GlassDesktop
{
    /// A pill of glass that comes out of the bar as a drop and is drawn back into it. Messages and the island are such pills.
    internal abstract class DropWindow : GlassWindow
    {
        internal override bool Flows => false;
        protected readonly Drop _drop; protected double _s = 1; protected readonly Border _inside = new Border(); double _edge = 1; TimeSpan _last; bool _runs;
        readonly System.Windows.Shapes.Path _skin = new System.Windows.Shapes.Path { StrokeThickness = 1 }; readonly Canvas _all = new Canvas { UseLayoutRounding = false }; SolidColorBrush _line;
        /// Inside the pill: the picture pops in, the rest fades in.
        protected FrameworkElement Face, Words, Extra; internal Drop DropForTest => _drop;
        protected DropWindow(Drop drop) : base(false) { _drop = drop; Shadow = Elevation.Panel; _all.Children.Add(_skin); _all.Children.Add(_inside); Content = _all; }
        /// It is gone from the screen.
        protected abstract void Gone();
        protected void Come(Action place) { _drop.Start(); if (!Ui.Motion) _drop.Rest(); _edge = Ui.Motion ? 0 : 1; place(); Draw(); Show(); place(); SetTopmost(true); Run(true); }
        /// Already there, with something new inside.
        protected void Shake() { if (Ui.Motion) { _drop.Poke(); _edge = 0; } else _drop.Rest(); Draw(); Run(true); }

        // ---- one frame after the other, only while something moves
        protected void Run(bool on) { if (on == _runs) return; _runs = on; if (on) { _last = TimeSpan.Zero; CompositionTarget.Rendering += Frame; } else CompositionTarget.Rendering -= Frame; }
        void Frame(object s, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime; if (now == _last) return; var dt = _last == TimeSpan.Zero ? .001 : (now - _last).TotalSeconds; _last = now; var was = _drop.Done; _drop.Step(dt / Ui.Ms(1));
            if (_drop.Done && _drop.Leaving) { Gone(); return; } if (was) _edge = Math.Min(1, _edge + dt / .22); Draw(); if (_drop.Done && _edge >= 1) Run(false);
        }
        internal void Draw()
        {
            var t = Theme.Current; _skin.Fill = HasBlur ? t.GlassB : Theme.B(t.Solid); if (_line == null || _line.Color != ((SolidColorBrush)t.EdgeB).Color) _skin.Stroke = _line = new SolidColorBrush(((SolidColorBrush)t.EdgeB).Color); _line.Opacity = Math.Max(0, 1 - _drop.Speed / 260); /* the glass is a frame ahead of WPF; at speed a line would show that */ double w = _drop.PillW, h = _drop.PillH, r = Math.Min(_drop.Round, h / 2), x = _drop.RestX - w / 2, y = _drop.RestY - h / 2; _inside.Width = w; _inside.Height = h; Canvas.SetLeft(_inside, x); Canvas.SetTop(_inside, y);
            if (_drop.Done && !_drop.Leaving) { _skin.Data = new RectangleGeometry(new Rect(x + .5, y + .5, w - 1, h - 1), r - .5, r - .5); SetGlass(x * _s, y * _s, w * _s, h * _s, r * _s); SetGlassEdge(_edge); }
            else
            {
                var loops = _drop.Outlines(); var g = new StreamGeometry { FillRule = FillRule.Nonzero }; using (var c = g.Open()) foreach (var l in loops) { c.BeginFigure(new Point(l[0].X, l[0].Y), true, true); c.PolyLineTo(l.Skip(1).Select(p => new Point(p.X, p.Y)).ToList(), true, true); } g.Freeze(); _skin.Data = g;
                SetGlassShape(loops.Select(l => l.Select(p => new Outline.P(p.X * _s, Math.Max(0, p.Y) * _s)).ToArray()), _drop.Width * _s, _drop.Height * _s);
            }
            var k = _drop.Shown; _inside.IsHitTestVisible = k > .5; if (Words == null) return; Words.Opacity = k; if (Extra != null) Extra.Opacity = k; Words.RenderTransform = new TranslateTransform(_drop.Leaving ? 0 : 16 * (1 - k), 0); var z = Math.Max(0, _drop.Pop); Face.Opacity = Math.Min(1, z * 1.6); Face.RenderTransformOrigin = new Point(.45, .45); Face.RenderTransform = new ScaleTransform(z, z);
        }
        protected override void OnClosed(EventArgs e) { Run(false); base.OnClosed(e); }
    }
}
