using System;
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
            IsVisibleChanged += (s, e) => { ShowWindow(Backing, IsVisible ? 8 : 0); if (IsVisible && GlassDesktop.Shadow.Lost()) foreach (var w in Live) w.Cast(); if (IsVisible && Topmost && Kept.Any) SetTopmost(true); };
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
            v.Brush = _brush; Live.Add(this);
            v.Clip = _comp.CreateGeometricClip(_geo);
            _root = _comp.CreateContainerVisual(); _root.RelativeSizeAdjustment = Vector2.One;
            if (Shadow != Elevation.None) { _cast = _comp.CreateSpriteVisual(); _cast.Opacity = (float)(_strength * Level); _root.Children.InsertAtTop(_cast); }
            _root.Children.InsertAtTop(v);
            _target.Root = _root; _blur = v;
        }

        /// Places the blurred rounded rectangle inside the window, in physical pixels relative to the window.
        protected void SetGlass(double x, double y, double w, double h, double radius)
        {
            if (_blur == null) return;
            _gx = x; _gy = y; _gw = Math.Max(0, w); _gh = Math.Max(0, h); _gr = radius;
            _blur.Offset = new Vector3((float)x + _out, (float)y + _out, 0);
            _blur.Size = new Vector2((float)_gw, (float)_gh);
            _geo.Size = _blur.Size; _geo.CornerRadius = new Vector2((float)radius, (float)radius);
            Cast();
        }
        double _gx, _gy, _gw, _gh, _gr, _dpi = 1; int _out;
        void Cast()
        {
            if (_cast == null) return;
            var b = GlassDesktop.Shadow.Brush(_comp, (int)Math.Round(_gw), (int)Math.Round(_gh), _gr, Shadow, _dpi); if (_cast.Brush != b) _cast.Brush = b;
            _cast.Offset = new Vector3((float)_gx, (float)_gy, 0); _cast.Size = new Vector2((float)_gw + 2 * _out, (float)_gh + 2 * _out);
        }
        /// The backing window is larger than this one by the reach of the shadow. It never takes a click, so neither does the shadow.
        protected void PlaceBacking(int x, int y, int w, int h)
        {
            if (Shadow != Elevation.None)
            {
                uint dx, dy; var s = Native.GetDpiForMonitor(Native.MonitorFromPoint(new Native.POINT { X = x + w / 2, Y = y + h / 2 }, 2), 0, out dx, out dy) == 0 ? dx / 96.0 : 1;
                if (s != _dpi || _out == 0) { _dpi = s; _out = GlassDesktop.Shadow.Reach(Shadow, s); SetGlass(_gx, _gy, _gw, _gh, _gr); }
            }
            Native.SetWindowPos(Backing, IntPtr.Zero, x - _out, y - _out, w + 2 * _out, h + 2 * _out, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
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
        protected void SetGlassOpacity(double o) { if (_blur != null) _root.Opacity = (float)Math.Max(0, Math.Min(1, o)); }
        /// Moves and sizes the window in physical pixels without activating it.
        protected void Place(double x, double y, double w, double h)
        {
            int X = (int)Math.Round(x), Y = (int)Math.Round(y), W = (int)Math.Round(w), H = (int)Math.Round(h);
            const uint f = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE;
            PlaceBacking(X, Y, W, H); Native.SetWindowPos(Hwnd, IntPtr.Zero, X, Y, W, H, f);
        }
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
        protected override void OnClosed(EventArgs e) { _blur = null; Live.Remove(this); if (_target != null) { _target.Root = null; _target.Dispose(); _target = null; } DestroyWindow(Backing); base.OnClosed(e); }
    }
}
