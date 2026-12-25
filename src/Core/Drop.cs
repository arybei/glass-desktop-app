using System;
using System.Collections.Generic;
using System.Linq;

namespace GlassDesktop
{
    /// A drop of liquid that swells out of an edge above it, pulls a neck, comes loose and spreads into a pill; and the way back.
    /// Springs move it, and everything near each other melts together. Lengths in DIPs, y = 0 is the edge it hangs from. No drawing in here.
    internal sealed class Drop
    {
        const double Step_ = 1 / 480.0, Cell = 3, Small = 44, Above = 9;
        public readonly double Width, Height, RestX; readonly double _gap, _parentL, _parentR; readonly bool _bar; double _w1, _h1;
        public double RestY { get; private set; } public double PillW => _w1; public double PillH => _h1; public double Round = 20;
        /// The edge above is still there to be drawn into.
        public bool Attached = true;
        double _y, _vy, _w, _vw, _h, _vh, _goo, _t, _ripple, _phase; bool _out, _loose;
        /// 0 to 1: how far the text can be shown.
        public double Shown { get; private set; } public bool Done { get; private set; } public bool Leaving => _out;
        /// DIPs a second, whichever way it moves fastest.
        public double Speed => Done ? 0 : Math.Max(Math.Abs(_vw) / 2, Math.Max(Math.Abs(_vh) / 2, Math.Abs(_vy)));
        public double Pop { get; private set; } double _vpop;

        /// left, right: room for overshoot beside the pill; gap: from the edge above to the pill at rest.
        public Drop(double pillW, double pillH, double left, double right, double gap, double below, bool bar)
        {
            _w1 = pillW; _h1 = pillH; Width = left + pillW + right; Height = gap + pillH + below; RestX = left + pillW / 2; _gap = gap; RestY = gap + pillH / 2; _bar = bar; _parentL = bar ? -500 : left; _parentR = bar ? Width + 500 : left + pillW; Start();
        }
        public void Start() { _y = -14; _vy = 0; _w = _h = 8; _vw = _vh = 0; _goo = 30; _t = _ripple = Shown = Pop = _vpop = 0; _out = _loose = Done = false; }
        public void Rest() { _y = RestY; _w = _w1; _h = _h1; _vy = _vw = _vh = _goo = _ripple = 0; _t = 10; Shown = Pop = 1; _loose = Done = true; _out = false; }
        public void Leave() { if (_out) return; _out = true; Done = false; _t = 0; _ripple = Math.Max(_ripple, .8); }
        /// Another size at rest; it flows there. What is inside comes in again.
        public void Size(double w, double h, double round) { _w1 = w; _h1 = h; Round = round; RestY = _gap + h / 2; if (_loose && !_out) { Done = false; _t = Math.Min(_t, .5); Shown = 0; } }
        /// Something new inside: it shivers.
        public void Poke() { if (_out) return; Done = false; _vh += 160; _vw -= 90; _ripple = 1; Pop = .85; _vpop = 0; }

        static void Spring(ref double x, ref double v, double to, double speed, double damp, double dt) { v += (speed * speed * (to - x) - 2 * damp * speed * v) * dt; x += v * dt; }
        double _left;
        public void Step(double seconds) { _left += Math.Min(.05, seconds); while (_left >= Step_ && !Done) { _left -= Step_; One(Step_); } }
        void One(double dt)
        {
            _t += dt; _phase += dt; _ripple *= Math.Exp(-dt * (_out ? 9 : 5.2));
            if (!_out)
            {
                var spread = _t > .26; Spring(ref _y, ref _vy, _t < .13 ? 7 : RestY, _t < .13 ? 16 : 17, .72, dt);
                Spring(ref _w, ref _vw, spread ? _w1 : Small, spread ? 16 : 24, spread ? .82 : .75, dt); Spring(ref _h, ref _vh, spread ? _h1 - Math.Max(-4, Math.Min(12, _vw * .0045)) : Small, spread ? 21 : 24, spread ? .62 : .75, dt);
                if (spread && !_loose) { _loose = true; _ripple = 1.3; }
                _goo = _loose ? Math.Max(0, _goo - 190 * dt) : _t < .17 ? 30 : Math.Max(17, _goo - 150 * dt); var wide = (_w - Small) / (_w1 - Small); if (wide > .8) Shown = Math.Min(1, Shown + dt / .16); if (wide > .85) { double p = Pop; Spring(ref p, ref _vpop, 1, 21, .68, dt); Pop = p; }
                if (_t > 1.0 && Math.Abs(_vw) < 2 && Math.Abs(_vh) < 2 && Math.Abs(_vy) < 1 && Math.Abs(_w - _w1) < .15 && Math.Abs(_h - _h1) < .15 && _ripple < .06 || _t > 2.5) Rest();
            }
            else
            {
                Shown = Math.Max(0, Shown - dt / .09); Pop = Math.Max(0, Pop - dt / .12); var up = _t > .13; var small = Attached ? 34 : 0;
                Spring(ref _w, ref _vw, small, 21, .92, dt); Spring(ref _h, ref _vh, small + Math.Min(14, -_vw * .004), 21, .7, dt); if (Attached) { _goo = Math.Min(32, _goo + 170 * dt); if (up) Spring(ref _y, ref _vy, -34, 15, .8, dt); }
                _w = Math.Max(0, _w); _h = Math.Max(0, _h); if (_t > .75 || Attached && _y < -26 || !Attached && _w < 2) { Done = true; Shown = 0; }
            }
        }

        static double Box(double x, double y, double hw, double hh, double r) { double qx = Math.Abs(x) - hw + r, qy = Math.Abs(y) - hh + r, ax = Math.Max(qx, 0), ay = Math.Max(qy, 0); return Math.Sqrt(ax * ax + ay * ay) + Math.Min(Math.Max(qx, qy), 0) - r; }
        /// The nearer one, rounded where two meet.
        static double Melt(double a, double b, double k) { if (k < .01) return Math.Min(a, b); var h = Math.Max(k - Math.Abs(a - b), 0) / k; return Math.Min(a, b) - h * h * k * .25; }

        /// The outlines now, in DIPs. More than one while drops are loose.
        public List<Outline.P[]> Outlines()
        {
            int nx = (int)Math.Ceiling(Width / Cell) + 3, ny = (int)Math.Ceiling((Height + Above) / Cell) + 2; var f = new double[nx * ny]; var pull = _w < 90 ? Math.Max(-.22, Math.Min(.38, _vy * .0011)) : 0; double hw = _w / 2 * (1 - pull * .5), hh = _h / 2 * (1 + pull), wide = Math.Max(0, Math.Min(1, (_w - Small) / (_w1 - Small))), r = Math.Min(Math.Min(hw, hh), hh + (Round - hh) * wide * wide); if (wide >= 1) r = Math.Min(Round, hh);
            for (var j = 0; j < ny; j++) for (var i = 0; i < nx; i++)
            {
                double x = (i - 1) * Cell, y = j * Cell - Above, v; if (i == 0 || j == 0 || i == nx - 1 || j == ny - 1) { f[j * nx + i] = 1; continue; }
                v = hw < .5 || hh < .5 ? 99 : Box(x - RestX, y - _y, hw, hh, r); if (_ripple > .05 && v < 30) { var d = Math.Abs(x - RestX); v += _ripple * Math.Sin(d * .055 - _phase * 26 + 1.1 * Math.Max(0, Math.Min(1, .5 + (y - _y) / (1.6 * Math.Max(1, hh))))) * Math.Min(1, d / 40 + .25); }
                if (Attached && _goo > 0) { var p = _bar ? y + 1 : Box(x - (_parentL + _parentR) / 2, y + 35, (_parentR - _parentL) / 2, 34, Round); v = Melt(v, p, _goo); }
                f[j * nx + i] = v;
            }
            return Trace(f, nx, ny);
        }
        // Which edges of a cell the outline runs between, by its corners inside. 0 top, 1 right, 2 bottom, 3 left; the liquid is always on the same side.
        static readonly int[][] Runs = { new int[0], new[] { 3, 0 }, new[] { 0, 1 }, new[] { 3, 1 }, new[] { 1, 2 }, new[] { 3, 0, 1, 2 }, new[] { 0, 2 }, new[] { 3, 2 }, new[] { 2, 3 }, new[] { 2, 0 }, new[] { 0, 1, 2, 3 }, new[] { 2, 1 }, new[] { 1, 3 }, new[] { 1, 0 }, new[] { 0, 3 }, new int[0] };
        static List<Outline.P[]> Trace(double[] f, int nx, int ny)
        {
            var next = new Dictionary<int, int>(); int Edge(int i, int j, int e) => e == 0 ? 2 * (j * nx + i) : e == 2 ? 2 * ((j + 1) * nx + i) : e == 3 ? 2 * (j * nx + i) + 1 : 2 * (j * nx + i + 1) + 1;
            for (var j = 0; j + 1 < ny; j++) for (var i = 0; i + 1 < nx; i++) { var k = j * nx + i; var c = (f[k] < 0 ? 1 : 0) | (f[k + 1] < 0 ? 2 : 0) | (f[k + nx + 1] < 0 ? 4 : 0) | (f[k + nx] < 0 ? 8 : 0); var run = Runs[c]; for (var m = 0; m < run.Length; m += 2) next[Edge(i, j, run[m])] = Edge(i, j, run[m + 1]); }
            var all = new List<Outline.P[]>();
            while (next.Count > 0)
            {
                var first = next.Keys.First(); var at = first; var l = new List<Outline.P>(); int to;
                while (next.TryGetValue(at, out to)) { next.Remove(at); int k = at / 2, i = k % nx, j = k / nx, o = (at & 1) == 0 ? k + 1 : k + nx; double a = f[k], b = f[o], s = a / (a - b); l.Add((at & 1) == 0 ? new Outline.P((i - 1 + s) * Cell, j * Cell - Above) : new Outline.P((i - 1) * Cell, (j + s) * Cell - Above)); at = to; if (at == first) break; }
                if (l.Count > 3) all.Add(l.ToArray());
            }
            return all;
        }
    }
}
