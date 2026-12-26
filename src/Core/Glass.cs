using System;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace GlassDesktop
{
    /// Two windows act as one: a click-through "backing" window draws the blur, and this WPF window (its owned window, so
    /// always directly above it) draws the content with per-pixel alpha. Fully transparent pixels let clicks through.
    /// Keep the window at its largest size and animate SetGlass + WPF content inside it rather than resizing the window.
    /// Borderless topmost window whose background is a real blur of whatever is behind it, clipped to a rounded rectangle.
    /// Subclasses put WPF content on top and paint Theme.Current.GlassB + a 1px EdgeB border themselves.
    /// All geometry passed in is in physical pixels unless a name says Dip.
    public class GlassWindow : Window
    {
        [StructLayout(LayoutKind.Sequential)] struct DispatcherQueueOptions { public int Size, ThreadType, ApartmentType; }
        [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(DispatcherQueueOptions o, out IntPtr c);
        [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICompositorDesktopInterop { void CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out IntPtr target); }
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
        [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int cmd);
        static IntPtr _queue; static Compositor _comp;
        static CompositionEffectFactory _factory; static CompositionBrush _brush; static readonly System.Collections.Generic.List<GlassWindow> Live = new System.Collections.Generic.List<GlassWindow>();
        /// True when the colour filter works; the theme then paints almost no tint of its own on top.
        public static bool Filtered { get; private set; }

        /// UI thread, before the first window.
        internal static void Init(bool dark, double clear, double vivid)
        {
            try
            {
                if (_comp == null)
                {
                    if (_queue == IntPtr.Zero) Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(new DispatcherQueueOptions { Size = 12, ThreadType = 2, ApartmentType = 0 }, out _queue));
                    _comp = new Compositor();
                }
            }
            catch (Exception x) { Log.Write("glass unavailable: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); return; }
            CompositionBrush next;
            try
            {
                var f = _comp.CreateEffectFactory(new ColorMatrixEffect(new CompositionEffectSourceParameter("behind"), GlassFilter.Matrix(dark, clear, vivid)));
                var b = f.CreateBrush(); b.SetSourceParameter("behind", _comp.CreateHostBackdropBrush()); next = b; _factory = f; Filtered = true;
            }
            catch (Exception x) { Log.Write("glass filter unavailable: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); next = _comp.CreateHostBackdropBrush(); Filtered = false; }
            var old = _brush; _brush = next;
            foreach (var w in Live) if (w._blur != null) w._blur.Brush = next;
            old?.Dispose();
        }

        // ---- liquid glass: a second layer in the same window, above the frosted one, which shows whenever the liquid one cannot
        Liquid.Pane _pane; double _opacity = 1; int _bx, _by;
        /// True for a surface without text on it: it may be much clearer.
        protected virtual bool IconsOnly => false;
        /// Look and theme changed. UI thread.
        internal static void SetLiquid(Liquid.Look look) { Liquid.Use(look); foreach (var w in Live.ToArray()) w.Watch(); }
        void Watch()
        {
            if (_blur == null) return; var on = Liquid.On && IsVisible && _opacity > 0 && _gw > 3 && _gh > 3;
            if (on && _pane == null) _pane = new Liquid.Pane(Backing, IconsOnly, lit => { if (_blur != null) _blur.IsVisible = !lit; });
            if (_pane == null) return; _pane.Cut = _cut; _pane.Edge = _edge; _pane.Want(on); if (on) { _pane.Set(_bx, _by, _gx + _out, _gy + _out, _gw, _gh, _gr, _dpi); _pane.Opacity(_opacity); }
        }
        internal bool Clear => _pane != null && _pane.Lit; internal IntPtr[] Behind => _pane == null ? new IntPtr[0] : _pane.Order;      // for the tests

        readonly bool _activates;
        /// True: Discord, OBS and others offer this window when the user shares one, and hear the sound of this program with it.
        internal virtual bool Shareable => false;
        DesktopWindowTarget _target; SpriteVisual _blur; CompositionRoundedRectangleGeometry _geo; SpriteVisual _cast; Windows.UI.Composition.ContainerVisual _root;
        /// Set in the constructor.
        protected Elevation Shadow;
        protected IntPtr Backing { get; private set; }
        protected IntPtr Hwnd { get; private set; }
        /// False when composition is unavailable: subclasses should paint a more opaque glass.
        public bool HasBlur => _blur != null;

        protected GlassWindow(bool activates)
        {
            _activates = activates;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
            ShowActivated = activates; WindowStartupLocation = WindowStartupLocation.Manual; Background = Brushes.Transparent; AllowsTransparency = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = Ui.Pt(14); UseLayoutRounding = true; SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
            // NOREDIRECTIONBITMAP | NOACTIVATE | TOOLWINDOW | TRANSPARENT | TOPMOST | LAYERED, WS_POPUP
            Backing = CreateWindowEx(0x00200000 | 0x08000000 | 0x80 | 0x20 | 8 | 0x80000, "Static", "Glass backing", unchecked((int)0x80000000), 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            new WindowInteropHelper(this).Owner = Backing;
            IsVisibleChanged += (s, e) => { ShowWindow(Backing, IsVisible ? 8 : 0); if (IsVisible && GlassDesktop.Shadow.Lost()) { foreach (var w in Live) w.Cast(); Liquid.LoadWallpaper(); } if (IsVisible && Topmost && Kept.Any) SetTopmost(true); Watch(); };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Hwnd = new WindowInteropHelper(this).Handle;
            var ex = Native.GetWindowLong(Hwnd, Native.GWL_EXSTYLE) & ~(Native.WS_EX_TOOLWINDOW | Native.WS_EX_APPWINDOW) | (Shareable ? Native.WS_EX_APPWINDOW : Native.WS_EX_TOOLWINDOW);
            if (!_activates) ex |= Native.WS_EX_NOACTIVATE;
            Native.SetWindowLong(Hwnd, Native.GWL_EXSTYLE, ex);
            int on = 1;
            Native.DwmSetWindowAttribute(Backing, 17, ref on, 4);      // allow the host backdrop brush
            try { StartBlur(); } catch (Exception x) { System.Diagnostics.Trace.WriteLine("Glass unavailable: " + x); _blur = null; }
        }

        void StartBlur()
        {
            if (_comp == null) throw new InvalidOperationException("no compositor");
            IntPtr p; ((ICompositorDesktopInterop)(object)_comp).CreateDesktopWindowTarget(Backing, false, out p);
            _target = (DesktopWindowTarget)Marshal.GetObjectForIUnknown(p); Marshal.Release(p);
            _geo = _comp.CreateRoundedRectangleGeometry();
            var v = _comp.CreateSpriteVisual();
            v.Brush = _brush; Live.Add(this); Liquid.Ours(Live.SelectMany(w => new[] { w.Backing, w.Hwnd }));
            v.Clip = _comp.CreateGeometricClip(_geo);
            _root = _comp.CreateContainerVisual(); _root.RelativeSizeAdjustment = Vector2.One;
            if (Shadow != Elevation.None) { _cast = _comp.CreateSpriteVisual(); _cast.Opacity = (float)(_strength * Level); _root.Children.InsertAtTop(_cast); }
            _root.Children.InsertAtTop(v);
            _target.Root = _root; _blur = v;
        }

        /// Places the blurred rounded rectangle inside the window, in physical pixels relative to the window.
        protected void SetGlass(double x, double y, double w, double h, double radius)
        {
            if (_blur == null) return; if (_cut != null) { _blur.Clip = _comp.CreateGeometricClip(_geo); _soft = false; _cut = null; if (_cast != null) _cast.IsVisible = true; }
            _qx = x; _qy = y; _qw = Math.Max(0, w); _qh = Math.Max(0, h); _qr = radius; Paint();
        }
        /// The glass and what is on it, as far as it has come.
        void Paint()
        {
            double x = _qx, y = _qy, w = _qw, h = _qh, radius = _qr;
            if (_flow.Moving)
            {
                // Never past the edge of the window, where it would be cut off.
                double cx = _flow.AtX * w, cy = _flow.AtY * h, sx = Fits(_flow.X, x, cx, w, _ww), sy = Fits(_flow.Y, y, cy, h, _wh); radius += (Math.Max(radius, Math.Min(Math.Min(w, h) / 2, radius + 18 * _dots)) - radius) * _flow.Round;
                if (_face != null) { _face.RenderTransform = new ScaleTransform(sx, sy, (x + cx) / _dots, (y + cy) / _dots); _face.Clip = Squircle.Shape(new Rect(x / _dots, y / _dots, w / _dots, h / _dots), radius * 2 / (sx + sy) / _dots); }
                x += cx * (1 - sx); y += cy * (1 - sy); w *= sx; h *= sy;
            }
            _gx = x; _gy = y; _gw = w; _gh = h; _gr = radius;
            _blur.Offset = new Vector3((float)x + _out, (float)y + _out, 0);
            _blur.Size = new Vector2((float)_gw, (float)_gh);
            Corners(_gw, _gh, radius);
            Cast(); Watch();
        }
        CompositionPathGeometry _bends; bool _soft; double _sw, _sh, _sr;
        void Corners(double w, double h, double r)
        {
            if (r <= 0 || w < 2 || h < 2) { _geo.Size = _blur.Size; _geo.CornerRadius = Vector2.Zero; if (_soft) { _soft = false; _blur.Clip = _comp.CreateGeometricClip(_geo); } return; }
            if (_bends == null || w != _sw || h != _sh || r != _sr) { _sw = w; _sh = h; _sr = r; var p = new CompositionPath(new Outline(new[] { Squircle.Loop(w, h, r) })); if (_bends == null) _bends = _comp.CreatePathGeometry(p); else _bends.Path = p; }
            if (!_soft) { _soft = true; _blur.Clip = _comp.CreateGeometricClip(_bends); }
        }
        static double Fits(double k, double at, double c, double size, double window) => k <= 1 ? k : Math.Max(1, Math.Min(k, Math.Min(c < 1 ? k : (at + c) / c, size - c < 1 ? k : (window - at - c) / (size - c))));
        double _qx, _qy, _qw, _qh, _qr, _ww, _wh, _dots = 1; readonly Flow _flow = new Flow(); UIElement _face; bool _flows; TimeSpan _frame;
        /// False: it does not swell and settle when it is faded in and out, because it has a motion of its own or shows live pictures of windows.
        internal virtual bool Flows => true; internal Flow FlowForTest => _flow;
        /// Follows the fade: more = it comes, less = it goes.
        void Fade(double was, double now)
        {
            if (now <= 0) { if (_flow.Moving) Settle(); return; } if (!Flows || !Ui.Motion || now == was || _qw < 2 || _qh < 2) return; var goes = now < was; if (goes ? _flow.Leaving : was > 0 && !_flow.Leaving) return;
            uint dx, dy; _dots = Native.GetDpiForMonitor(Native.MonitorFromPoint(new Native.POINT { X = _bx + _out + (int)(_ww / 2), Y = _by + _out + (int)(_wh / 2) }, 2), 0, out dx, out dy) == 0 ? dx / 96.0 : 1; _face = VisualTreeHelper.GetChildrenCount(this) > 0 ? VisualTreeHelper.GetChild(this, 0) as UIElement : null;
            if (goes) _flow.Go(_qw / _dots, _qh / _dots); else { if (!_flow.Leaving) From(); _flow.Come(_qw / _dots, _qh / _dots); } if (!_flows) { _flows = true; _frame = TimeSpan.Zero; System.Windows.Media.CompositionTarget.Rendering += Flowing; } Paint();
        }
        /// It grows from the pointer when that is what opened it, else from the nearest edge of the screen, else from its middle.
        void From()
        {
            Native.POINT p; double l = _bx + _out + _qx, t = _by + _out + _qy, near = 70 * _dots; var m = Native.Area(Native.MonitorFromPoint(new Native.POINT { X = (int)(l + _qw / 2), Y = (int)(t + _qh / 2) }, 2), out _); _flow.AtX = .5; _flow.AtY = t - m.Top < 70 * _dots ? 0 : m.Bottom - t - _qh < 110 * _dots ? 1 : .5;
            if (_qw < 700 * _dots && Native.GetCursorPos(out p) && p.X > l - near && p.X < l + _qw + near && p.Y > t - near && p.Y < t + _qh + near) { _flow.AtX = Math.Max(0, Math.Min(1, (p.X - l) / _qw)); _flow.AtY = Math.Max(0, Math.Min(1, (p.Y - t) / _qh)); }
        }
        void Flowing(object s, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime; if (now == _frame) return; var d = _frame == TimeSpan.Zero ? 0 : (now - _frame).TotalSeconds; _frame = now; _flow.Step(d / Ui.Ms(1)); if (_flow.Moving) Paint(); else Settle();
        }
        void Settle() { if (_flows) { _flows = false; System.Windows.Media.CompositionTarget.Rendering -= Flowing; } _flow.Rest(); if (_face != null) { _face.RenderTransform = null; _face.Clip = null; _face = null; } if (_blur != null) Paint(); }
        Outline _cut; CompositionPathGeometry _path;
        /// Any shape instead of the rounded rectangle, for as long as something flows: physical pixels in a window of that size. Without shadow and bent edges. SetGlass ends it.
        internal void SetGlassShape(System.Collections.Generic.IEnumerable<Outline.P[]> loops, double w, double h)
        {
            if (_blur == null) return; Outline cut; try { cut = new Outline(loops); } catch (Exception x) { Log.Write("glass shape: " + x.GetType().Name); return; }
            var p = new CompositionPath(cut); if (_path == null) _path = _comp.CreatePathGeometry(p); else _path.Path = p; if (_cut == null) { _blur.Clip = _comp.CreateGeometricClip(_path); if (_cast != null) _cast.IsVisible = false; }
            _cut = cut; _gx = _gy = 0; _gw = w; _gh = h; _blur.Offset = new Vector3(_out, _out, 0); _blur.Size = new Vector2((float)w, (float)h); Watch();
        }
        /// 0 to 1: how far the edges of the liquid glass are bent and lit, to let them come back softly after a shape.
        protected void SetGlassEdge(double k) { if (_pane != null) _pane.Edge = k; _edge = k; if (_cast != null) { _cast.StopAnimation("Opacity"); _cast.Opacity = (float)(_strength * Level * k); } Watch(); } double _edge = 1;
        double _gx, _gy, _gw, _gh, _gr, _dpi = 1; int _out;
        void Cast()
        {
            if (_cast == null) return;
            var b = GlassDesktop.Shadow.Brush(_comp, (int)Math.Round(_flow.Moving ? _qw : _gw), (int)Math.Round(_flow.Moving ? _qh : _gh), _flow.Moving ? _qr : _gr, Shadow, _dpi); if (_cast.Brush != b) _cast.Brush = b;
            _cast.Offset = new Vector3((float)_gx, (float)_gy, 0); _cast.Size = new Vector2((float)_gw + 2 * _out, (float)_gh + 2 * _out);
        }
        /// The backing window is larger than this one by the reach of the shadow. It never takes a click, so neither does the shadow.
        protected void PlaceBacking(int x, int y, int w, int h)
        {
            _ww = w; _wh = h;
            if (Shadow != Elevation.None)
            {
                uint dx, dy; var s = Native.GetDpiForMonitor(Native.MonitorFromPoint(new Native.POINT { X = x + w / 2, Y = y + h / 2 }, 2), 0, out dx, out dy) == 0 ? dx / 96.0 : 1;
                if (s != _dpi || _out == 0) { _dpi = s; _out = GlassDesktop.Shadow.Reach(Shadow, s); SetGlass(_qx, _qy, _qw, _qh, _qr); }
            }
            Native.SetWindowPos(Backing, IntPtr.Zero, x - _out, y - _out, w + 2 * _out, h + 2 * _out, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); _bx = x - _out; _by = y - _out; Watch();
        }
        /// 1 = in use; less for a window that stays open behind others, as on a Mac.
        protected void SetShadowStrength(double to)
        {
            _strength = to; if (_cast == null) return; to *= Level;
            if (!Ui.Motion) { _cast.StopAnimation("Opacity"); _cast.Opacity = (float)to; return; }
            var a = _comp.CreateScalarKeyFrameAnimation(); a.InsertKeyFrame(1, (float)to); a.Duration = Ui.Time(150); _cast.StartAnimation("Opacity", a);
        }
        double _strength = 1; static double Level => Math.Max(0, Math.Min(100, Settings.Current.ShadowStrength)) / 100.0;
        internal static void ShadowsChanged() { foreach (var w in Live) if (w._cast != null) { w._cast.StopAnimation("Opacity"); w._cast.Opacity = (float)(w._strength * Level); } }
        /// Fades the blur (0..1). Fade the WPF content to match.
        protected void SetGlassOpacity(double o) { if (_blur == null) return; var before = _opacity; var was = before > 0; _opacity = o; Fade(before, o); _root.Opacity = (float)Math.Max(0, Math.Min(1, o)); if (was != o > 0) Watch(); else _pane?.Opacity(o); }
        /// Moves and sizes the window in physical pixels without activating it.
        protected void Place(double x, double y, double w, double h)
        {
            int X = (int)Math.Round(x), Y = (int)Math.Round(y), W = (int)Math.Round(w), H = (int)Math.Round(h);
            const uint f = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE;
            PlaceBacking(X, Y, W, H); Native.SetWindowPos(Hwnd, IntPtr.Zero, X, Y, W, H, f);
            // Coming from a screen with another scale, WPF resizes the window once more by itself: what would lie outside is not drawn and takes no clicks.
            Native.RECT r; if (Native.GetWindowRect(Hwnd, out r) && (r.Width != W || r.Height != H || r.Left != X || r.Top != Y)) Native.SetWindowPos(Hwnd, IntPtr.Zero, X, Y, W, H, f);
        }
        /// For a window that is fading away: a click goes to whatever lies under it.
        protected void LetClicksThrough() { IsHitTestVisible = false; if (Hwnd != IntPtr.Zero) Native.SetWindowLong(Hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(Hwnd, Native.GWL_EXSTYLE) | 0x20); }
        internal IntPtr Screen => Native.MonitorFromWindow(Hwnd, 2);
        /// False puts it behind everything else, for a full-screen app.
        internal void KeepInFront(bool on)
        {
            if (Hwnd == IntPtr.Zero) return; if (on) { SetTopmost(true); return; }
            const uint f = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE; SetTopmost(false); Native.SetWindowPos(Hwnd, (IntPtr)1, 0, 0, 0, 0, f); Native.SetWindowPos(Backing, (IntPtr)1, 0, 0, 0, 0, f);
        }
        /// Topmost on/off for both windows (used to get out of the way of full-screen apps).
        protected void SetTopmost(bool on)
        {
            const uint f = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE;
            var z = on ? Native.HWND_TOPMOST : Native.HWND_NOTOPMOST;
            Native.SetWindowPos(Backing, z, 0, 0, 0, 0, f); Native.SetWindowPos(Hwnd, z, 0, 0, 0, 0, f);
        }
        protected override void OnClosed(EventArgs e) { if (_flows) { _flows = false; System.Windows.Media.CompositionTarget.Rendering -= Flowing; } _pane?.Close(); _pane = null; _blur = null; Live.Remove(this); Liquid.Ours(Live.SelectMany(w => new[] { w.Backing, w.Hwnd })); if (_target != null) { _target.Root = null; _target.Dispose(); _target = null; } DestroyWindow(Backing); base.OnClosed(e); }
    }
}
