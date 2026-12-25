using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassDesktop
{
    /// A value that eases to its target. Time comes from the render loop; the clock starts on the first frame after To().
    internal sealed class Tween
    {
        double _from, _to, _ms; TimeSpan? _start;
        readonly bool _linear; bool _soft;
        public Tween(double v = 0, bool linear = false) { Value = _to = v; _linear = linear; }
        public double Value { get; private set; }
        public double Target => _to;
        public bool Active { get; private set; }
        public void Set(double v) { Value = _to = v; Active = false; }
        /// soft: a little too far and back.
        public void To(double v, double ms, bool soft = false)
        {
            if (v == _to && (Active || Value == v)) return;
            if (!Ui.Motion || ms <= 0) { Set(v); return; }
            _from = Value; _to = v; _ms = Ui.Ms(ms); _start = null; Active = true; _soft = soft;
        }
        public void Step(TimeSpan now)
        {
            if (!Active) return;
            if (_start == null) _start = now;
            var t = Math.Min(1, (now - _start.Value).TotalMilliseconds / _ms);
            Value = t >= 1 ? _to : _from + (_to - _from) * (_linear ? t : _soft ? SoftEase.At(t) : Ui.Ease.Ease(t));
            if (t >= 1) Active = false;
        }
    }

    internal enum DockKind { App, Separator, Bin, Start, Folder, Group }

    /// One place in the dock. Draws itself at the resting size; the dock moves and scales it with Matrix, so no layout runs per frame.
    internal sealed class DockItem : FrameworkElement
    {
        public const double Rest = 44;
        public readonly DockKind Kind; public readonly string Key;
        public string LaunchId, Title;
        public bool Pinned, Leaving, Ready; public int LaunchedAt;
        public List<WinInfo> Windows = new List<WinInfo>();
        public readonly Tween Presence = new Tween(), Shift = new Tween(), Hop = new Tween(0, true);
        public double RestX, RestW, X, W;       // DIPs in the window, written by the layout pass
        public readonly System.Windows.Shapes.Rectangle Line;       // "running" mark, not scaled
        public readonly TranslateTransform LineAt = new TranslateTransform();
        readonly MatrixTransform _at = new MatrixTransform();
        static readonly Brush Pane = Theme.B(Color.FromRgb(0, 120, 212));
        ImageSource _icon; double _fit = 1; bool _tile;
        internal Action Invoked;
        int _badge;
        /// Unread messages; 0 = none.
        public int Badge { get => _badge; set { if (_badge == value) return; _badge = value; InvalidateVisual(); AutomationProperties.SetItemStatus(this, value > 0 ? value + " unread" : ""); } }
        static readonly Brush Unread = Theme.B(Color.FromRgb(214, 60, 58));
        void DrawBadge(DrawingContext dc)
        {
            var f = new FormattedText(_badge > 99 ? "99+" : _badge.ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 11, Brushes.White, 1.25);
            var w = Math.Max(17, f.Width + 9); var r = new Rect(Rest - w + 2, -2, w, 17); dc.DrawRoundedRectangle(Unread, null, r, 8.5, 8.5); dc.DrawText(f, new Point(r.X + (w - f.Width) / 2, r.Y + (17 - f.Height) / 2));
        }

        public DockItem(DockKind kind, string key, string title)
        {
            Kind = kind; Key = key; Title = title; RenderTransform = _at; IsHitTestVisible = false;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(this, title ?? "");
            Width = kind == DockKind.Separator ? 1 : Rest; Height = Rest; UseLayoutRounding = false; SnapsToDevicePixels = false;
            Line = new System.Windows.Shapes.Rectangle { IsHitTestVisible = false, RenderTransform = LineAt, UseLayoutRounding = false, Visibility = Visibility.Collapsed };
        }
        public bool Moving => Presence.Active || Shift.Active || Hop.Active;
        /// Hops on until a window has come or the time is up.
        public int WaitFrom = -1, WaitTill;
        public void Step(TimeSpan t)
        {
            Presence.Step(t); Shift.Step(t); Hop.Step(t); if (Hop.Active) return; if (Hop.Value != 0) Hop.Set(0);
            if (WaitFrom >= 0) { if (Windows.Count > WaitFrom || unchecked(Environment.TickCount - WaitTill) > 0) WaitFrom = -1; else Hop.To(1, 460); }
        }
        internal static readonly Brush Amber = Theme.B(Color.FromRgb(240, 160, 48)); bool _wants;
        /// One of its windows asks for the user.
        public bool Wants { get => _wants; set { if (_wants == value) return; _wants = value; AutomationProperties.SetHelpText(this, value ? "Wants your attention" : ""); } }
        public void Move(double scale, double x, double y) => _at.Matrix = new Matrix(scale, 0, 0, scale, x, y);
        public void SetIcon(ImageSource s, double fit, bool tile) { _icon = s; _fit = fit; _tile = tile; Ready = true; InvalidateVisual(); }

        /// Letting go now would put the dragged icon in here.
        public bool Target { get => _target; set { if (_target == value) return; _target = value; InvalidateVisual(); } } bool _target; public string Content = "";
        protected override void OnRender(DrawingContext dc) { if (_target) dc.DrawRoundedRectangle(Theme.Current.HoverB, new Pen(Theme.Current.AccentB, 2), new Rect(-1, -1, Rest + 2, Rest + 2), 12, 12); DrawIcon(dc); if (_busy && Ready) DrawRing(dc); if (_badge > 0 && Ready) DrawBadge(dc); }
        bool _busy; System.Windows.Threading.DispatcherTimer _spin; double _angle;
        /// Something is being downloaded. How much is left only the browser knows, so the ring turns instead of filling.
        public bool Busy
        {
            get => _busy; set
            {
                if (_busy == value) return; _busy = value; if (value && Ui.Motion) { _spin = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) }; _spin.Tick += (s, e) => { _angle = (_angle + 14) % 360; InvalidateVisual(); }; _spin.Start(); } else { _spin?.Stop(); _spin = null; } InvalidateVisual();
            }
        }
        void DrawRing(DrawingContext dc)
        {
            var c = new Point(Rest - 8, Rest - 8); dc.DrawEllipse(Theme.B(Theme.Current.Solid), null, c, 10, 10); dc.DrawEllipse(null, new Pen(Theme.Current.OffB, 2.5), c, 6.5, 6.5); Point At(double a) => new Point(c.X + 6.5 * Math.Sin(a * Math.PI / 180), c.Y - 6.5 * Math.Cos(a * Math.PI / 180));
            var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(At(_angle), false, false); x.ArcTo(At(_angle + 100), new Size(6.5, 6.5), 0, false, SweepDirection.Clockwise, true, false); } dc.DrawGeometry(null, new Pen(Theme.Current.AccentB, 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
        void DrawIcon(DrawingContext dc)
        {
            if (Kind == DockKind.Separator) { dc.DrawRectangle(Theme.Current.EdgeB, null, new Rect(0, 0, 1, Rest)); return; }
            if (Kind == DockKind.Start)
            {
                const double a = 6, q = 15.25, g = 1.5;      // four panes, as wide as the other icons look
                foreach (var x in new[] { a, a + q + g }) foreach (var y in new[] { a, a + q + g }) dc.DrawRoundedRectangle(Pane, null, new Rect(x, y, q, q), 1.5, 1.5);
                return;
            }
            if (!Ready) return;
            if (_icon != null) 
            {
                var s = Rest * _fit; var r = new Rect((Rest - s) / 2, (Rest - s) / 2, s, s);
                if (_tile) { const double t = Rest * Tile; dc.PushClip(new RectangleGeometry(new Rect((Rest - t) / 2, (Rest - t) / 2, t, t), t * .23, t * .23)); }
                dc.DrawImage(_icon, r); if (_tile) dc.Pop(); return;
            }
            // An app without any icon: its initial on a plain tile.
            dc.DrawRoundedRectangle(Theme.Current.HoverB, new Pen(Theme.Current.EdgeB, 1), new Rect(2.5, 2.5, Rest - 5, Rest - 5), 9, 9);
            var f = new FormattedText(string.IsNullOrEmpty(Title) ? "?" : Title.Substring(0, 1).ToUpper(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 18, Theme.Current.SubB, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(f, new Point((Rest - f.Width) / 2, (Rest - f.Height) / 2));
        }

        /// Icons come with very different margins. Returns the scale that makes them look the same size, as in the mockup:
        /// 94% for shaped icons, 90% with rounded corners for full squares (tile), 100% for wide ones such as the folder. Any thread.
        const double Tile = .9;
        public static double Fit(ImageSource s, out bool tile)
        {
            tile = false;
            if (!(s is BitmapSource b)) return .94;
            var f = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
            int w = f.PixelWidth, h = f.PixelHeight, l = w, t = h, r = -1, bt = -1, solid = 0; var p = new byte[w * h * 4]; f.CopyPixels(p, w * 4, 0);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                if (p[(y * w + x) * 4 + 3] > 40) { solid++; if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > bt) bt = y; }
            if (r < 0) return .94;
            double bw = r - l + 1, bh = bt - t + 1, wide = bh / bw;
            tile = solid > .97 * bw * bh && wide > .95 && wide < 1.05;
            var want = tile ? Tile : wide < .87 ? 1 : .94;
            return Math.Max(.8, Math.Min(1.4, want * Math.Max(w, h) / Math.Max(bw, bh)));
        }

        protected override AutomationPeer OnCreateAutomationPeer() => Kind == DockKind.Separator ? null : new Peer(this);
        sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            public Peer(DockItem o) : base(o) { }
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
            protected override string GetClassNameCore() => "DockItem";
            public override object GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
            public void Invoke() => ((DockItem)Owner).Dispatcher.BeginInvoke(new Action(() => ((DockItem)Owner).Invoked?.Invoke()));
        }
    }

    /// The glass tint and hairline. The geometry is changed in place, so resizing it costs no layout or redraw.
    internal sealed class DockSurface : FrameworkElement
    {
        readonly RectangleGeometry _g = new RectangleGeometry(), _under = new RectangleGeometry();
        // Nearly invisible, but it catches the pointer when it is pushed to the bottom edge of the screen below the bar.
        static readonly Brush Catch = Theme.B(Color.FromArgb(1, 0, 0, 0));
        double _pen = 1; public bool Opaque;
        public DockSurface() { IsHitTestVisible = false; UseLayoutRounding = false; }
        public void Redraw(double pen) { _pen = pen; InvalidateVisual(); }
        public void Set(double x, double y, double w, double h, double r, double below)
        {
            var i = _pen / 2; _g.Rect = new Rect(x + i, y + i, Math.Max(0, w - _pen), Math.Max(0, h - _pen)); _g.RadiusX = _g.RadiusY = r - i;
            _under.Rect = new Rect(x, y + h, w, below);
        }
        protected override void OnRender(DrawingContext dc)
        {
            var t = Theme.Current; var c = t.Glass; if (Opaque) c.A = 240;
            dc.DrawGeometry(Catch, null, _under);
            dc.DrawGeometry(Theme.B(c), new Pen(t.EdgeB, _pen), _g);
        }
    }
}
