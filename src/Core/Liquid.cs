using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace GlassDesktop
{
    /// Clear glass that bends what is behind it at the rim. The optics (squircle edge, Snell's law, frost, rim and hairline) are a port of
    /// assets/glass.ts from github.com/sougata-github/earned-ui-skills, MIT, (c) 2026 Sougata; see THIRD-PARTY.md.
    /// That one draws over a picture the page owns. Here the picture is made of the windows behind the glass: Windows hands over a live view
    /// of each, as it does for the previews of the taskbar, and they are stacked again under the glass. Everything is drawn by the graphics
    /// card; this program never sees a pixel and only says where the windows are. Our own windows are simply not in the stack.
    internal static class Liquid
    {
        /// What the user chose. Never changed after it was made.
        internal sealed class Look { public bool Dark; public double Clear, Vivid, Frost, Bend; }

        // ---- the optics

        internal const double Bezel = 16, Thickness = 42, Ior = 1.22, Specular = .6; static readonly double[] Cuts = { 0, .4, 1 };      // the rim is drawn in strips, each stretched so that together they follow the curve
        static double Height(double x) => Math.Pow(1 - Math.Pow(1 - x, 4), .25);
        static double Slope(double x) { const double e = .002; return (Height(Math.Min(x + e, 1)) - Height(Math.Max(x - e, 0))) / (2 * e); }
        /// How far inwards a ray lands that looks straight down at x (0 = rim, 1 = where the flat middle begins).
        internal static double Shift(double x, double thickness, double bezel)
        {
            if (thickness < .5) return 0; double s = Math.Min(Slope(x), 24) * thickness / bezel, l = Math.Sqrt(s * s + 1), nx = s / l, nz = 1 / l, eta = 1 / Ior;
            double k = Math.Sqrt(Math.Max(0, 1 - eta * eta * (1 - nz * nz))) - eta * nz, rx = k * nx, rz = eta + k * nz;
            return rx * (Height(x) * thickness + thickness * .35) / Math.Max(rz, .05);
        }
        /// Frost is there for text; a surface with only icons stays clear. Pixels, standard deviation.
        internal static double Blur(Look l, bool icons, double dpi) => l.Frost * dpi * (icons ? .1 : .62);
        /// Keeps the light and dark of what is behind but never leaves the range in which text can be read.
        internal static float[] Tone(Look l, bool icons)
        {
            double room = .865 * (icons ? .46 + .45 * l.Clear : .24 + .30 * l.Clear), colour = room * (.35 + l.Vivid);
            return l.Dark ? GlassFilter.Matrix(room, .045, colour * 1.7, true) : GlassFilter.Matrix(.92 * room, .9586 - .92 * room, colour, false);
        }

        // ---- the compositor of the glass

        [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDesktopInterop { void CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out IntPtr target); }
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeFn(IntPtr self, IntPtr device, IntPtr callback, ref Guid iid, out IntPtr made);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CommitFn(IntPtr self);
        static T Slot<T>(IntPtr o, int i) => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), i * IntPtr.Size));
        static Compositor _comp; static IntPtr _device; static CommitFn _commit; static Look _look; static bool _failed; static Dispatcher _ui;
        static readonly List<Pane> Panes = new List<Pane>();
        public static bool On => _look != null && !_failed;
        /// Where a full-screen program or a chosen game is in front the glass rests. Set by the program; screen handle in, true = leave it alone.
        internal static Func<IntPtr, bool> Quiet = m => false;

        static void Commit() { if (_commit != null) _commit(_device); }
        static DispatcherTimer _again; static int _nudge;
        /// After other windows were put under the glass: now and then Windows keeps drawing the old ones for a second or two unless the stack is touched again.
        static void Again()
        {
            if (_again == null) { _again = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) }; _again.Tick += (s, e) => { if (++_nudge % 3 == 0) _again.Stop(); foreach (var p in Panes) p.Nudge(_nudge); Commit(); }; }
            _nudge = 0; _again.Stop(); _again.Start();
        }
        /// UI thread, after the other compositor was made. Null switches it off.
        public static void Use(Look look)
        {
            _look = look; if (look == null || _failed) { Need(); return; }
            try
            {
                if (_comp == null)
                {
                    _ui = Dispatcher.CurrentDispatcher; const string n = "Windows.UI.Composition.Compositor"; IntPtr name, factory, made; Marshal.ThrowExceptionForHR(WindowsCreateString(n, n.Length, out name));
                    var partner = new Guid("22118ADF-23F1-4801-BCFA-66CBF48CC51B"); var iid = new Guid("E7894C70-AF56-4F52-B382-4B3CD263DC6F"); var device = new Guid("5F4633FE-1E08-4CB8-8C75-CE24333F5602");
                    try { Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, ref partner, out factory)); } finally { WindowsDeleteString(name); }
                    Marshal.ThrowExceptionForHR(Slot<MakeFn>(factory, 6)(factory, IntPtr.Zero, IntPtr.Zero, ref iid, out made)); Marshal.ThrowExceptionForHR(Marshal.QueryInterface(made, ref device, out _device));
                    _commit = Slot<CommitFn>(_device, 3); _comp = (Compositor)Marshal.GetObjectForIUnknown(made); Marshal.Release(made); Marshal.Release(factory);
                    Microsoft.Win32.SystemEvents.UserPreferenceChanged += (s, e) => { if (e.Category == Microsoft.Win32.UserPreferenceCategory.Desktop) LoadWallpaper(); }; LoadWallpaper();
                }
                foreach (var p in Panes) p.Restyle(); Need(); Commit();
            }
            catch (Exception x) { Fail("start", x); }
        }
        static void Fail(string what, Exception x)
        {
            if (_failed) return; _failed = true; Log.Write("liquid glass unavailable, " + what + ": " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); foreach (var p in Panes.ToArray()) p.Rest(); Need();
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => Theme.Restyle()));
        }

        // ---- the wallpaper, for screens where the desktop window has no live view

        sealed class Paper { public Native.RECT At; public byte[] Px; public int W, H; public CompositionSurfaceBrush Brush; }
        static List<Paper> _papers = new List<Paper>();
        internal static void LoadWallpaper()
        {
            if (_comp == null) return;
            ThreadPool.QueueUserWorkItem(o =>
            {
                var l = new List<Paper>();
                try
                {
                    var d = (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"))); uint n; d.GetMonitorDevicePathCount(out n);
                    for (uint i = 0; i < n; i++)
                    {
                        string id, file; Native.RECT r; d.GetMonitorDevicePathAt(i, out id); if (string.IsNullOrEmpty(id) || d.GetMonitorRECT(id, out r) != 0 || r.Width < 1) continue; var p = new Paper { At = r, W = 1, H = 1 };
                        if (d.GetWallpaper(id, out file) == 0 && System.IO.File.Exists(file)) try
                        {
                            var b = new System.Windows.Media.Imaging.BitmapImage(); b.BeginInit(); b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; b.DecodePixelWidth = r.Width; b.UriSource = new Uri(file); b.EndInit(); b.Freeze();
                            if (b.PixelHeight <= 8000) { var c = new System.Windows.Media.Imaging.FormatConvertedBitmap(b, System.Windows.Media.PixelFormats.Pbgra32, null, 0); p.Px = new byte[c.PixelWidth * c.PixelHeight * 4]; c.CopyPixels(p.Px, c.PixelWidth * 4, 0); p.W = c.PixelWidth; p.H = c.PixelHeight; }
                        }
                        catch { p.Px = null; }
                        if (p.Px == null) { uint rgb; d.GetBackgroundColor(out rgb); p.Px = new byte[] { (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255 }; p.W = p.H = 1; }
                        l.Add(p);
                    }
                }
                catch (Exception x) { Log.Write("wallpaper for the glass: " + x.GetType().Name); }
                _ui.BeginInvoke(new Action(() =>
                {
                    try { foreach (var p in l) { p.Brush = _comp.CreateSurfaceBrush(Shadow.Paint(_comp, p.Px, p.W, p.H)); p.Brush.Stretch = CompositionStretch.UniformToFill; p.Px = null; } _papers = l; foreach (var p in Panes) p.Hang(); Commit(); }
                    catch (Exception x) { Log.Write("wallpaper for the glass: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
                }));
            });
        }
        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDesktopWallpaper
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string file); [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] out string file);
            void GetMonitorDevicePathAt(uint i, [MarshalAs(UnmanagedType.LPWStr)] out string id); void GetMonitorDevicePathCount(out uint n); [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string id, out Native.RECT r);
            void SetBackgroundColor(uint c); void GetBackgroundColor(out uint c);
        }

        // ---- one glass surface

        /// A window behind the glass, as it was last seen.
        internal struct Seen { public IntPtr H; public Native.RECT At; public bool Solid, Desk; /* 1 dark, 2 light: what to put under it */ public byte Fill; /* where a live wallpaper repeats the main screen */ public Native.RECT[] Copies; }
        sealed class View { public IntPtr Thumb; public ContainerVisual Pic; /* ours, holding the view of Windows */ public int W, H, SW, SH; public bool Used; public SpriteVisual Under; public byte Fill; }

        internal sealed class Pane
        {
            readonly IntPtr _window; readonly bool _icons; readonly Action<bool> _turned; DesktopWindowTarget _target; ContainerVisual _root, _glass, _stage, _world, _papersAt, _views; SpriteVisual _filtered; CompositionVisualSurface _picture;
            ShapeVisual _light; readonly List<CompositionSpriteShape> _strokes = new List<CompositionSpriteShape>();
            RectangleClip _round; readonly List<SpriteVisual> _cells = new List<SpriteVisual>();
            readonly Dictionary<IntPtr, View> _shown = new Dictionary<IntPtr, View>(); IntPtr[] _order = new IntPtr[0]; int _x, _y, _w, _h; double _r, _dpi = 1, _bend = -1; bool _on;
            /// Wanted: visible and big enough. Lit: the liquid glass is what one sees.
            public bool Wanted { get; private set; } public bool Lit => _on; internal IntPtr[] Order => _order;      // for the tests
           

            /// A free shape to cut the glass with; null = the rounded rectangle.
            public Outline Cut; public double Edge = 1; Outline _was; double _edge = 1; CompositionPathGeometry _path;
            public Pane(IntPtr window, bool icons, Action<bool> turned) { _window = window; _icons = icons; _turned = turned; Panes.Add(this); }

            void Build()
            {
                IntPtr t; ((IDesktopInterop)(object)_comp).CreateDesktopWindowTarget(_window, true, out t); _target = (DesktopWindowTarget)Marshal.GetObjectForIUnknown(t); Marshal.Release(t);
                _root = _comp.CreateContainerVisual(); _root.RelativeSizeAdjustment = Vector2.One; _root.IsVisible = false; _glass = _comp.CreateContainerVisual(); _root.Children.InsertAtTop(_glass);
                // the windows behind, in screen coordinates; not on screen themselves, only through a surface
                _stage = _comp.CreateContainerVisual(); var floor = _comp.CreateSpriteVisual(); floor.RelativeSizeAdjustment = Vector2.One; floor.Brush = _comp.CreateColorBrush(Windows.UI.Color.FromArgb(255, 72, 78, 84)); _stage.Children.InsertAtTop(floor);       // never a hole, whatever happens
                _world = _comp.CreateContainerVisual(); _papersAt = _comp.CreateContainerVisual(); _views = _comp.CreateContainerVisual(); _stage.Children.InsertAtTop(_world); _world.Children.InsertAtTop(_papersAt); _world.Children.InsertAtTop(_views);
                // The middle is the windows themselves. Only the strips along the edges go through a surface: every use of one makes Windows draw it all again.
                _glass.Children.InsertAtTop(_stage);
                _filtered = _comp.CreateSpriteVisual(); _stage.Children.InsertAtTop(_filtered); _picture = _comp.CreateVisualSurface(); _picture.SourceVisual = _stage;
                _round = _comp.CreateRectangleClip(); _glass.Clip = _round;
                _light = _comp.CreateShapeVisual(); _glass.Children.InsertAtTop(_light);
                Hang(); _target.Root = _root; Restyle();
            }
            /// The wallpaper under everything.
            internal void Hang() { if (_papersAt == null) return; _papersAt.Children.RemoveAll(); foreach (var p in _papers) { var v = _comp.CreateSpriteVisual(); v.Brush = p.Brush; v.Offset = new Vector3(p.At.Left, p.At.Top, 0); v.Size = new Vector2(p.At.Width, p.At.Height); _papersAt.Children.InsertAtBottom(v); } }
            internal void Restyle()
            {
                if (_filtered == null || _look == null) return;
                var b = _comp.CreateEffectFactory(new ColorMatrixEffect(Blur(_look, _icons, _dpi) < .6 ? (Windows.Graphics.Effects.IGraphicsEffectSource)new CompositionEffectSourceParameter("behind") : new GaussEffect(new CompositionEffectSourceParameter("behind"), (float)Blur(_look, _icons, _dpi)), Tone(_look, _icons))).CreateBrush();
                b.SetSourceParameter("behind", _comp.CreateBackdropBrush()); _filtered.Brush = b;
                if (_bend != _look.Bend && _w > 0) Shape();
            }

            /// Place and size of the glass on the screen, and where it sits in its window.
            public void Set(int windowX, int windowY, double x, double y, double w, double h, double radius, double dpi)
            {
                int W = (int)Math.Round(w), H = (int)Math.Round(h); bool shape = Cut != _was || Edge != _edge || W != _w || H != _h || radius != _r || dpi != _dpi, scale = dpi != _dpi; _x = windowX + (int)Math.Round(x); _y = windowY + (int)Math.Round(y); _w = W; _h = H; _r = radius; _dpi = dpi; if (!Wanted) return;
                try { if (_root == null) Build(); else if (scale) Restyle(); _glass.Offset = new Vector3((float)x, (float)y, 0); _world.Offset = new Vector3(-_x, -_y, 0); if (shape || _bend != _look.Bend) Shape(); Fill(); Commit(); } catch (Exception e) { Fail("glass", e); }
            }
            public void Want(bool on)
            {
                on &= On; if (on == Wanted) return; Wanted = on; _bend = -1; if (!on) Rest(); Need(); if (on) Ask();
            }
            public void Opacity(double o) { if (_root == null) return; _root.Opacity = (float)Math.Max(0, Math.Min(1, o)); Commit(); }
            /// Lets go of every window; the frosted glass shows again.
            internal void Rest()
            {
                if (_root == null) return; try { _views.Children.RemoveAll(); foreach (var v in _shown.Values) DwmUnregisterThumbnail(v.Thumb); _shown.Clear(); _order = new IntPtr[0]; Turn(false); Commit(); } catch { }
            }
            public void Close() { Wanted = false; Rest(); Panes.Remove(this); Need(); if (_target != null) { _target.Root = null; _target.Dispose(); _target = null; _root = null; Commit(); } }
            void Turn(bool on) { if (_on == on) return; _on = on; _root.IsVisible = on; _turned(on); }

            /// Cuts the glass into a flat middle and narrow strips along the edges. Each strip shows a wider part of the picture than it covers, which is what thick glass does.
            void Shape()
            {
                if (Cut != null) { var p = new CompositionPath(Cut); if (_path == null) _path = _comp.CreatePathGeometry(p); else _path.Path = p; if (_was == null) _glass.Clip = _comp.CreateGeometricClip(_path); } else if (_was != null) { _glass.Clip = _round; _soft = false; } _was = Cut; _edge = Edge;
                _bend = _look.Bend; bool bar = _r <= 0; double least = Math.Min(_w, _h), bezel = Math.Round(Math.Max(3, Math.Min(Bezel * _dpi, least * .42))), thick = (Cut != null ? 0 : _edge) * Thickness * _dpi * _bend * (bezel / (Bezel * _dpi)), r = Math.Min(_r, least / 2), most = least * .4; var size = new Vector2(_w, _h);
                _glass.Size = _stage.Size = _filtered.Size = _light.Size = _picture.SourceSize = size; _round.Right = _w; _round.Bottom = _h; _round.TopLeftRadius = _round.TopRightRadius = _round.BottomLeftRadius = _round.BottomRightRadius = new Vector2((float)r);
                if (Cut == null) { if (r > 0) { Line(ref _bends, 0, r); if (!_soft) { _soft = true; _glass.Clip = _comp.CreateGeometricClip(_bends); } } else if (_soft) { _soft = false; _glass.Clip = _round; } }
                double[] at = Cuts.Select(c => Math.Round(c * bezel)).ToArray(), from = at.Select((d, i) => d + Math.Min(most, i == at.Length - 1 ? 0 : Shift(Math.Max(.03, Cuts[i]), thick, bezel))).ToArray(); int used = 0;
                // Top and bottom strips run the whole width, the sides fill the height between them. The bar shows its lower edge only as light.
                if (!bar && thick >= .5) for (var i = 0; i + 1 < at.Length; i++)
                {
                    double d = at[i], t = at[i + 1] - d, a = from[i], b = from[i + 1], inner = at[at.Length - 1]; if (t <= 0) continue; if (Math.Abs(b - a) < .5) b = a + .5; double k = t / (b - a);
                    Strip(used++, 0, d, _w, t, 1, k, 0, -a * k); Strip(used++, 0, _h - d - t, _w, t, 1, k, 0, t - (_h - a) * k);
                    Strip(used++, d, inner, t, _h - 2 * inner, k, 1, -a * k, -inner); Strip(used++, _w - d - t, inner, t, _h - 2 * inner, k, 1, t - (_w - a) * k, -inner);
                }
                for (; used < _cells.Count; used++) _cells[used].IsVisible = false; _light.IsVisible = Cut == null; if (Cut != null) return; _light.Opacity = (float)_edge; Lights(bar, r);
            }
            CompositionPathGeometry _bends; bool _soft; readonly CompositionPathGeometry[] _lines = new CompositionPathGeometry[4];
            void Line(ref CompositionPathGeometry g, double d, double r) { var p = new CompositionPath(new Outline(new[] { Squircle.Loop(_w, _h, r, d) })); if (g == null) g = _comp.CreatePathGeometry(p); else g.Path = p; }
            void Strip(int i, double x, double y, double w, double h, double kx, double ky, double dx, double dy)
            {
                if (i == _cells.Count) { var n = _comp.CreateSpriteVisual(); var b = _comp.CreateSurfaceBrush(_picture); b.Stretch = CompositionStretch.None; b.HorizontalAlignmentRatio = b.VerticalAlignmentRatio = 0; n.Brush = b; _cells.Add(n); _glass.Children.InsertBelow(n, _light); }
                var c = _cells[i]; c.IsVisible = w > 0 && h > 0; c.Offset = new Vector3((float)x, (float)y, 0); c.Size = new Vector2((float)Math.Max(0, w), (float)Math.Max(0, h)); ((CompositionSurfaceBrush)c.Brush).TransformMatrix = new Matrix3x2((float)kx, 0, 0, (float)ky, (float)dx, (float)dy);
            }
            /// Light from the upper left: a hairline on the edge and a soft band inside it.
            void Lights(bool bar, double r)
            {
                if (_strokes.Count == 0)
                    for (var i = 0; i < 4; i++)
                    {
                        var g = _comp.CreateLinearGradientBrush(); g.StartPoint = Vector2.Zero; g.EndPoint = Vector2.One; double k = i == 0 ? Specular * .5 : Specular * .22 * Math.Pow(1 - i / 4.5, 2);
                        double[] a = bar ? new[] { k * .8, k * .8, k * .8 } : new[] { k, k * (i == 0 ? .35 : .12), k * (i == 0 ? .72 : .45) }; for (var j = 0; j < 3; j++) g.ColorStops.Add(_comp.CreateColorGradientStop(j / 2f, Windows.UI.Color.FromArgb((byte)(255 * a[j]), 255, 255, 255)));
                        var s = _comp.CreateSpriteShape(_comp.CreateRoundedRectangleGeometry()); s.StrokeBrush = g; _strokes.Add(s); _light.Shapes.Add(s);
                    }
                for (var i = 0; i < _strokes.Count; i++)
                {
                    var t = i == 0 ? Math.Max(1, _dpi) : 1.5 * _dpi; double d = i == 0 ? t / 2 : (i * 1.5 - .25) * _dpi; _strokes[i].StrokeThickness = (float)t;
                    if (bar) { var g = _strokes[i].Geometry as CompositionRoundedRectangleGeometry; if (g == null) _strokes[i].Geometry = g = _comp.CreateRoundedRectangleGeometry(); g.Offset = new Vector2(-20, -20); g.Size = new Vector2(_w + 40, (float)(_h + 20 - d)); g.CornerRadius = Vector2.Zero; }
                    else { Line(ref _lines[i], d, r); if (_strokes[i].Geometry != _lines[i]) _strokes[i].Geometry = _lines[i]; }
                }
            }

            /// The same windows in the same order once more, moved by less than anyone can see.
            internal void Nudge(int n) { if (!_on) return; _world.Offset = new Vector3(-_x + (n % 3 == 0 ? 0 : .002f), -_y, 0); Stack(); }
            void Stack() { _views.Children.RemoveAll(); foreach (var o in _order) _views.Children.InsertAtBottom(_shown[o].Pic); }
            /// Puts the windows behind this glass in their places.
            internal void Fill()
            {
                if (!Wanted || _root == null || _w < 4 || _h < 4) return; var all = _seen; if (all == null) return;
                if (Quiet(Native.MonitorFromPoint(new Native.POINT { X = _x + _w / 2, Y = _y + _h / 2 }, 2))) { if (_on) Rest(); return; }
                var at = Array.FindIndex(all, o => o.H == _window); if (at < 0) return; var list = new List<Seen>();
                for (var i = at + 1; i < all.Length; i++)
                {
                    var o = all[i].At; if (all[i].H == IntPtr.Zero || o.Left >= _x + _w || o.Top >= _y + _h || o.Right <= _x || o.Bottom <= _y || Mine.Contains(all[i].H)) continue;
                    list.Add(all[i]); if (all[i].Solid && o.Left <= _x && o.Top <= _y && o.Right >= _x + _w && o.Bottom >= _y + _h) break;       // nothing further down can be seen
                }
                foreach (var v in _shown.Values) v.Used = false;
                foreach (var o in list)
                {
                    View v; Extent s; int w = o.At.Width, h = o.At.Height, dx = 0, dy = 0; var grow = 1f; var known = _shown.TryGetValue(o.H, out v); IntPtr probe = known ? v.Thumb : IntPtr.Zero;
                    if (!known && DwmRegisterThumbnail(_window, o.H, out probe) != 0) continue; var sized = DwmQueryThumbnailSourceSize(probe, out s) == 0 && s.W > 0 && s.H > 0; if (!known) DwmUnregisterThumbnail(probe); if (!sized) { if (known) v.Used = true; continue; }
                    if (o.Desk) { w = s.W; h = s.H; if (w != o.At.Width) { dx = -o.At.Left; dy = -o.At.Top; foreach (var c in o.Copies ?? new Native.RECT[0]) if (Within(c, _x + _w / 2, _y + _h / 2) && !Within(new Native.RECT { Right = w, Bottom = h }, _x + _w / 2, _y + _h / 2)) { grow = Math.Max(c.Width / (float)w, c.Height / (float)h); dx += c.Left + (int)((c.Width - w * grow) / 2); dy += c.Top + (int)((c.Height - h * grow) / 2); break; } } }       // a live wallpaper covers the main screen only, which starts at 0,0
                    else if (Math.Abs(s.W - w) <= 4 && Math.Abs(s.H - h) <= 4) { dx = (w - s.W) / 2; w = s.W; h = s.H; }       // Windows leaves out the frame line
                    if (!known || v.W != w || v.H != h || v.SW != s.W || v.SH != s.H)
                    {
                        // Without the source rectangle the picture shifts as soon as its window moves, and a view cannot be changed once it was made.
                        var p = new Placing { Flags = 1 | 2 | 4 | 8, Dest = new Native.RECT { Right = w, Bottom = h }, Source = new Native.RECT { Right = s.W, Bottom = s.H }, Opacity = 255, Visible = 1 }; IntPtr pic, thumb; if (CreateView(_window, o.H, 2, ref p, _device, out pic, out thumb) != 0) { if (known) v.Used = true; continue; }
                        if (!known) _shown[o.H] = v = new View { Pic = _comp.CreateContainerVisual() }; else { v.Pic.Children.RemoveAll(); DwmUnregisterThumbnail(v.Thumb); }
                        v.Thumb = thumb; v.W = w; v.H = h; v.SW = s.W; v.SH = s.H; v.Pic.Children.InsertAtTop((Visual)Marshal.GetObjectForIUnknown(pic)); Marshal.Release(pic);
                    }
                    // Many windows leave their background to Windows (Mica). The live view has a hole there, through which one would see what is behind that window.
                    if (o.Fill != 0 && v.Under == null) v.Under = _comp.CreateSpriteVisual(); if (v.Under != null && v.Under.Parent == null) v.Pic.Children.InsertAtBottom(v.Under);
                    if (v.Under != null) { v.Under.Size = new Vector2(w, h); if (v.Fill != o.Fill) { v.Fill = o.Fill; var g = (byte)(o.Fill == 1 ? 32 : 243); v.Under.IsVisible = o.Fill != 0; v.Under.Brush = _comp.CreateColorBrush(Windows.UI.Color.FromArgb(255, g, g, g)); } }
                    v.Used = true; v.Pic.Scale = new Vector3(grow, grow, 1); v.Pic.Offset = new Vector3(o.At.Left + dx, o.At.Top + dy, 0);
                }
                foreach (var gone in _shown.Where(k => !k.Value.Used).ToList()) { _views.Children.Remove(gone.Value.Pic); DwmUnregisterThumbnail(gone.Value.Thumb); _shown.Remove(gone.Key); }
                var order = list.Select(o => o.H).Where(_shown.ContainsKey).ToArray(); if (!order.SequenceEqual(_order)) { _order = order; Stack(); Again(); }
                Turn(true);
            }
        }

        // ---- where the windows are, watched from a thread of its own

        static volatile Seen[] _seen; static HashSet<IntPtr> Mine = new HashSet<IntPtr>(); static volatile bool _needed; static bool _watching; static readonly AutoResetEvent Wake = new AutoResetEvent(false); static volatile bool _dirty, _asked; static int _posted; const int Every = 200;      // Windows does not announce every change of order
        /// Windows of this program that are never shown through glass.
        internal static void Ours(IEnumerable<IntPtr> all) => Mine = new HashSet<IntPtr>(all.Where(h => h != IntPtr.Zero));
        static void Need()
        {
            _needed = On && Panes.Any(p => p.Wanted); if (_needed && !_watching) { _watching = true; new Thread(Watch) { IsBackground = true, Name = "Behind the glass" }.Start(); }
        }
        internal static void Ask() { _asked = _dirty = true; Wake.Set(); }
        static void Watch()
        {
            try
            {
                Event e = (hook, ev, h, obj, child, thread, time) => { if (obj == 0 && child == 0 || ev < 0x8000 || ev == 0x8004) _dirty = true;       // a new order is told about the desktop, not the window
                 };
                foreach (var r in new uint[] { 3, 3, 0x16, 0x17, 0x8001, 0x8004, 0x800B, 0x800B, 0x8017, 0x8018 }.Select((v, i) => new { v, i }).GroupBy(o => o.i / 2)) SetWinEventHook(r.First().v, r.Last().v, IntPtr.Zero, e, 0, 0, 0);
                var handle = new[] { Wake.SafeWaitHandle.DangerousGetHandle() }; var clock = Stopwatch.StartNew(); long last = -100, told = -1000; Seen[] before = null;
                while (true)
                {
                    var wait = !_needed ? 60000 : _dirty ? Math.Max(0, 4 - (clock.ElapsedMilliseconds - last)) : Math.Max(1, Every - (clock.ElapsedMilliseconds - last));
                    MsgWaitForMultipleObjectsEx(1, handle, (uint)wait, 0x4FF, 4); Msg m; while (PeekMessage(out m, IntPtr.Zero, 0, 0, 1)) DispatchMessage(ref m);
                    var past = clock.ElapsedMilliseconds - last; if (!_needed || (_dirty ? past < 4 : past < Every)) continue;
                    var slow = _asked || clock.ElapsedMilliseconds - told >= 1000; _asked = _dirty = false; last = clock.ElapsedMilliseconds; var now = Survey(); if (!slow && before != null && Same(now, before)) continue; before = now; _seen = now; told = last;
                    if (Interlocked.Exchange(ref _posted, 1) == 0) _ui.BeginInvoke(DispatcherPriority.Send, new Action(() => { _posted = 0; try { foreach (var p in Panes.ToArray()) p.Fill(); Commit(); } catch (Exception x) { Fail("windows", x); } }));
                }
            }
            catch (Exception x) { _ui.BeginInvoke(new Action(() => Fail("watching", x))); }
        }
        static bool Same(Seen[] a, Seen[] b) { if (a.Length != b.Length) return false; for (var i = 0; i < a.Length; i++) if (a[i].H != b[i].H || a[i].Fill != b[i].Fill || a[i].Solid != b[i].Solid || a[i].At.Left != b[i].At.Left || a[i].At.Top != b[i].At.Top || a[i].At.Right != b[i].At.Right || a[i].At.Bottom != b[i].At.Bottom) return false; return true; }
        static bool Within(Native.RECT r, int x, int y) => x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
        /// Wallpaper Engine can repeat the picture of the main screen on the others. Windows has no live view of those, but the main one, scaled, is the same picture.
        static Native.RECT[] Copies(IntPtr desk)
        {
            var l = new List<Native.RECT>(); foreach (var on in new[] { desk, FindWindowEx(desk, IntPtr.Zero, "WorkerW", null) })
                for (var h = IntPtr.Zero; on != IntPtr.Zero && l.Count < 16 && (h = FindWindowEx(on, h, "WPECloneView", null)) != IntPtr.Zero;) { Native.RECT r; if (IsWindowVisible(h) && Native.GetWindowRect(h, out r) && r.Width > 1 && r.Height > 1) l.Add(r); }
            return l.ToArray();
        }
        /// Every visible window from front to back.
        static Seen[] Survey()
        {
            var l = new List<Seen>(); var name = new System.Text.StringBuilder(32);
            EnumWindows((h, p) =>
            {
                if (!IsWindowVisible(h) || IsIconic(h)) return true; int cloaked; if (DwmGetInt(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                Native.RECT r; if (DwmGetRect(h, 9, out r, 16) != 0 && !Native.GetWindowRect(h, out r)) return true; if (r.Width < 2 || r.Height < 2) return true;
                // Someone who hides a window from recordings does not want it to appear in our glass there.
                uint hidden; if (GetWindowDisplayAffinity(h, out hidden) && hidden != 0) return true;
                var ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE); GetClassName(h, name, 32); var c = name.ToString(); byte fill = 0; int v;
                if ((ex & 0x80020) == 0 && ((Native.GetWindowLong(h, -16) & 0x40000) != 0 || DwmGetInt(h, 38, out v, 4) == 0 && v > 1)) fill = (byte)(DwmGetInt(h, 20, out v, 4) == 0 && v != 0 ? 1 : 2);
                l.Add(new Seen { H = h, At = r, Solid = (ex & 0x280000) == 0, Desk = c == "Progman" || c == "WorkerW", Fill = fill, Copies = c == "Progman" || c == "WorkerW" ? Copies(h) : null }); return true;
            }, IntPtr.Zero); return l.ToArray();
        }

        [StructLayout(LayoutKind.Sequential)] struct Extent { public int W, H; }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct Placing { public uint Flags; public Native.RECT Dest, Source; public byte Opacity; public int Visible, ClientOnly; }
        /// The live view behind the previews of the taskbar, as something the compositor can draw. Not documented; without it the glass stays frosted.
        [DllImport("dwmapi", EntryPoint = "#147")] static extern int CreateView(IntPtr window, IntPtr source, uint flags, ref Placing p, IntPtr device, out IntPtr visual, out IntPtr thumb);
        [DllImport("dwmapi")] static extern int DwmRegisterThumbnail(IntPtr window, IntPtr source, out IntPtr t); [DllImport("dwmapi")] static extern int DwmUnregisterThumbnail(IntPtr t); [DllImport("dwmapi")] static extern int DwmQueryThumbnailSourceSize(IntPtr t, out Extent s);
        [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmGetInt(IntPtr h, int a, out int v, int n); [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmGetRect(IntPtr h, int a, out Native.RECT v, int n);
        [DllImport("combase")] static extern int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr f); [DllImport("combase", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int n, out IntPtr h); [DllImport("combase")] static extern int WindowsDeleteString(IntPtr h);
        delegate bool Each(IntPtr h, IntPtr p); [DllImport("user32")] static extern bool EnumWindows(Each e, IntPtr p); [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h); [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string c, string t); [DllImport("user32")] static extern bool GetWindowDisplayAffinity(IntPtr h, out uint a); [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        delegate void Event(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time); [DllImport("user32")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, Event p, uint pid, uint tid, uint flags);
        [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr H; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; public uint Extra; }
        [DllImport("user32")] static extern uint MsgWaitForMultipleObjectsEx(uint n, IntPtr[] h, uint ms, uint mask, uint flags); [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool PeekMessage(out Msg m, IntPtr h, uint a, uint b, uint remove); [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DispatchMessage(ref Msg m);
    }
}
