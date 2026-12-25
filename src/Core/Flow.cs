using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace GlassDesktop
{
    /// How a window of glass comes and goes: it swells out of the point it belongs to and settles softly, and draws back a little when it leaves. Two springs, no drawing in here.
    internal sealed class Flow
    {
        const double Step_ = 1 / 480.0; double _vx, _vy, _tx = 1, _ty = 1, _left;
        public double X { get; private set; } = 1; public double Y { get; private set; } = 1;
        /// Where it grows from, 0 to 1 across the glass.
        public double AtX = .5, AtY = .5;
        public bool Moving { get; private set; } public bool Leaving { get; private set; }
        /// 1 at the start, 0 at rest: how much rounder than usual the corners are.
        public double Round => Leaving ? 0 : Math.Max(0, Math.Min(1, (1 - Y) / .16));

        /// w, h in DIPs: a big window moves by less of itself.
        public void Come(double w, double h)
        {
            if (!Leaving) { X = 1 - Math.Min(.14, 40 / Math.Max(1, w)); Y = 1 - Math.Min(.24, 64 / Math.Max(1, h)); _vx = _vy = 0; } _tx = _ty = 1; Leaving = false; Moving = true;
        }
        public void Go(double w, double h) { Leaving = Moving = true; _tx = 1 - Math.Min(.05, 16 / Math.Max(1, w)); _ty = 1 - Math.Min(.1, 28 / Math.Max(1, h)); }
        public void Rest() { X = Y = _tx = _ty = 1; _vx = _vy = _left = 0; Moving = Leaving = false; }
        public void Step(double seconds)
        {
            for (_left += Math.Min(.05, seconds); _left >= Step_; _left -= Step_)
            {
                double sx = Leaving ? 26 : 19, dx = Leaving ? 1 : .8, sy = Leaving ? 26 : 21, dy = Leaving ? 1 : .64;
                _vx += (sx * sx * (_tx - X) - 2 * dx * sx * _vx) * Step_; X += _vx * Step_; _vy += (sy * sy * (_ty - Y) - 2 * dy * sy * _vy) * Step_; Y += _vy * Step_;
            }
            if (!Leaving && Math.Abs(1 - X) < .0004 && Math.Abs(1 - Y) < .0004 && Math.Abs(_vx) < .01 && Math.Abs(_vy) < .01) Rest();
        }
    }
    /// An ease that goes a little too far (about 4 %) and comes back.
    internal sealed class SoftEase : EasingFunctionBase
    {
        public static readonly SoftEase One = new SoftEase { EasingMode = EasingMode.EaseIn };
        public static double At(double t) => t >= 1 ? 1 : 1 - Math.Exp(-6.4 * t) * (Math.Cos(6.2 * t) + 6.4 / 6.2 * Math.Sin(6.2 * t));
        protected override double EaseInCore(double t) => At(t);
        protected override Freezable CreateInstanceCore() => new SoftEase();
    }
}
