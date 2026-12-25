using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Windows.Graphics.DirectX;
using Windows.UI.Composition;

namespace GlassDesktop
{
    /// How high a window floats. As on a Mac, bigger things float higher and so cast a wider, lower shadow.
    public enum Elevation { None, Dock, Panel, Window }

    /// Shadows the way the macOS window server makes them: computed once from the outline of the window, in two layers (a tight one that
    /// draws the edge, a wide one that falls downwards), cut out under the window itself so nothing darkens the glass, then reused as a picture.
    internal static class Shadow
    {
        struct Look { public double Wide, Drop, WideAlpha, Tight, TightAlpha; }
        /// DIPs; Wide and Tight are the standard deviation of the blur.
        static Look For(Elevation e) => e == Elevation.Window ? new Look { Wide = 20, Drop = 16, WideAlpha = .46, Tight = 1.6, TightAlpha = .26 }
            : e == Elevation.Panel ? new Look { Wide = 13, Drop = 9, WideAlpha = .36, Tight = 1.3, TightAlpha = .24 } : new Look { Wide = 8, Drop = 4, WideAlpha = .24, Tight = 1.2, TightAlpha = .2 };
        /// Pixels the shadow needs around the window.
        public static int Reach(Elevation e, double scale) { var l = For(e); return e == Elevation.None ? 0 : (int)Math.Ceiling((l.Wide * 3 + l.Drop) * scale); }

        // ---- the picture

        /// Alpha 0..1 of the shadow of a w x h rounded rectangle, with `reach` pixels around it.
        internal static float[] Draw(int w, int h, double radius, int reach, Elevation e, double scale)
        {
            var l = For(e); int W = w + 2 * reach, H = h + 2 * reach; var shape = new float[W * H];
            double r = Math.Min(radius, Math.Min(w, h) / 2.0), cx = W / 2.0, cy = H / 2.0, q = Squircle.Real(w, h, r), soft = q * Squircle.Reach + 2; var bend = r <= 0 ? null : Bend(w, h, r);
            for (var y = 0; y < H; y++) for (var x = 0; x < W; x++)
            {
                double u = w / 2.0 - Math.Abs(x + .5 - cx), v = h / 2.0 - Math.Abs(y + .5 - cy), d = bend == null || u > soft || v > soft ? -Math.Min(u, v) : u < -2 || v < -2 ? 9 : Off(bend, u, v);
                shape[y * W + x] = (float)Math.Max(0, Math.Min(1, .5 - d));
            }
            var wide = Blur(shape, W, H, l.Wide * scale); var tight = Blur(shape, W, H, l.Tight * scale); var drop = (int)Math.Round(l.Drop * scale); var res = new float[W * H];
            for (var y = 0; y < H; y++) for (var x = 0; x < W; x++)
            {
                int i = y * W + x; double a = y >= drop ? wide[i - drop * W] * l.WideAlpha : 0, b = tight[i] * l.TightAlpha;
                res[i] = (float)((a + b - a * b) * (1 - shape[i]));
            }
            return res;
        }
        /// One corner: distances from the side and from the top, from the upper edge to the side.
        internal static Outline.P[] Bend(double w, double h, double r) { var l = Squircle.Loop(w, h, r); var n = l.Length / 4; var o = new Outline.P[n + 2]; for (var i = 0; i < n; i++) o[i + 1] = new Outline.P(w - l[n + i].X, l[n + i].Y); o[0] = new Outline.P(1e4, 0); o[n + 1] = new Outline.P(0, 1e4); return o; }
        /// Distance to that line, less than nothing inside.
        internal static double Off(Outline.P[] l, double u, double v)
        {
            var best = 1e9; var inside = false;
            for (var i = 0; i + 1 < l.Length; i++)
            {
                double ax = l[i].X, ay = l[i].Y, bx = l[i + 1].X - ax, by = l[i + 1].Y - ay, q = bx * bx + by * by, t = q <= 0 ? 0 : Math.Max(0, Math.Min(1, ((u - ax) * bx + (v - ay) * by) / q)), dx = u - ax - bx * t, dy = v - ay - by * t; best = Math.Min(best, dx * dx + dy * dy);
                if (v >= ay && v < ay + by && u > ax + bx * (v - ay) / by) inside = true;
            }
            return inside ? -Math.Sqrt(best) : Math.Sqrt(best);
        }
        /// Three box blurs, which is a Gaussian to the eye, in time that does not depend on its width.
        static float[] Blur(float[] src, int w, int h, double sigma)
        {
            var a = (float[])src.Clone(); var b = new float[a.Length]; int n = Math.Max(0, (int)Math.Round((Math.Sqrt(4 * sigma * sigma + 1) - 1) / 2));
            for (var pass = 0; pass < 3; pass++) { Box(a, b, w, h, 1, w, n); Box(b, a, h, w, w, 1, n); }
            return a;
        }
        static void Box(float[] src, float[] dst, int length, int lines, int step, int next, int n)
        {
            double k = 1.0 / (2 * n + 1);
            for (var j = 0; j < lines; j++)
            {
                int o = j * next; double sum = 0; for (var i = 0; i <= n && i < length; i++) sum += src[o + i * step];
                for (var i = 0; i < length; i++)
                {
                    dst[o + i * step] = (float)(sum * k);
                    if (i + n + 1 < length) sum += src[o + (i + n + 1) * step]; if (i - n >= 0) sum -= src[o + (i - n) * step];
                }
            }
        }

        // ---- as a brush that stretches

        [ComImport, Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512330"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICompositorInterop { void ForHandle(IntPtr h, out IntPtr s); void ForSwapChain(IntPtr c, out IntPtr s); void CreateGraphicsDevice(IntPtr dev, out IntPtr g); }
        [ComImport, Guid("FD04E6E3-FE0C-4C3C-AB19-A07601A576EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISurfaceInterop { void BeginDraw(IntPtr rect, ref Guid iid, out IntPtr obj, out Native.POINT offset); void EndDraw(); }
        [DllImport("d3d11")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, uint flags, IntPtr levels, int n, int sdk, out IntPtr dev, out int level, out IntPtr ctx);
        [StructLayout(LayoutKind.Sequential)] struct Box3 { public int Left, Top, Front, Right, Bottom, Back; }
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void UpdateSubresource(IntPtr ctx, IntPtr res, uint sub, ref Box3 box, byte[] data, int row, int depth);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int RemovedReason(IntPtr dev);
        static T Slot<T>(IntPtr o, int i) => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), i * IntPtr.Size));

        static IntPtr _dev, _ctx; static CompositionGraphicsDevice _gfx; static UpdateSubresource _update; static RemovedReason _removed; static bool _broken;
        static readonly Dictionary<string, CompositionBrush> Made = new Dictionary<string, CompositionBrush>();

        /// Forgets everything when the graphics driver was restarted. True: ask for the brushes again.
        public static bool Lost()
        {
            if (_dev == IntPtr.Zero || _removed(_dev) == 0) return false;
            Made.Clear(); _gfx = _other = null; Marshal.Release(_ctx); Marshal.Release(_dev); _dev = _ctx = IntPtr.Zero; return true;
        }
        static void Device(Compositor comp)
        {
            Open(); if (_gfx == null) _gfx = Gfx(comp);
        }
        static CompositionGraphicsDevice Gfx(Compositor comp) { IntPtr g; ((ICompositorInterop)(object)comp).CreateGraphicsDevice(_dev, out g); try { return (CompositionGraphicsDevice)Marshal.GetObjectForIUnknown(g); } finally { Marshal.Release(g); } }
        static void Open()
        {
            if (_dev != IntPtr.Zero) return;
            int level; if (D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out _dev, out level, out _ctx) < 0) Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, 5, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out _dev, out level, out _ctx));
            _update = Slot<UpdateSubresource>(_ctx, 48); _removed = Slot<RemovedReason>(_dev, 39);
        }
        static CompositionGraphicsDevice _other;
        /// Puts a picture (blue first) on a new surface of another compositor. UI thread.
        public static CompositionDrawingSurface Paint(Compositor comp, byte[] px, int w, int h)
        {
            Lost(); Open(); if (_other == null) _other = Gfx(comp); var s = _other.CreateDrawingSurface(new Windows.Foundation.Size(w, h), DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied); Put(s, px, w, h); return s;
        }
        static void Put(CompositionDrawingSurface s, byte[] px, int w, int h)
        {
            var io = (ISurfaceInterop)(object)s; var iid = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C"); IntPtr tex; Native.POINT at; io.BeginDraw(IntPtr.Zero, ref iid, out tex, out at);
            try { var box = new Box3 { Left = at.X, Top = at.Y, Right = at.X + w, Bottom = at.Y + h, Back = 1 }; _update(_ctx, tex, 0, ref box, px, w * 4, 0); } finally { Marshal.Release(tex); io.EndDraw(); }
        }
        /// For a window of w x h pixels; stretch it over the window plus Reach on every side. Null when it cannot be made.
        public static CompositionBrush Brush(Compositor comp, int w, int h, double radius, Elevation e, double scale)
        {
            if (_broken || w < 2 || h < 2) return null;
            try
            {
                Lost(); int reach = Reach(e, scale), slice = 2 * (int)Math.Ceiling(radius * 1.25 * Squircle.Reach + For(e).Wide * 3 * scale + For(e).Drop * scale) + 1;
                w = Math.Min(w, slice); h = Math.Min(h, slice);       // beyond this the edges are straight and can be stretched
                var key = w + "|" + h + "|" + (int)radius + "|" + e + "|" + scale; CompositionBrush made; if (Made.TryGetValue(key, out made)) return made;
                Device(comp); int W = w + 2 * reach, H = h + 2 * reach; var a = Draw(w, h, radius, reach, e, scale); var px = new byte[a.Length * 4];
                for (var i = 0; i < a.Length; i++) px[i * 4 + 3] = (byte)(a[i] * 255 + .5f);
                var s = _gfx.CreateDrawingSurface(new Windows.Foundation.Size(W, H), DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied);
                Put(s, px, W, H);
                var sb = comp.CreateSurfaceBrush(s); sb.Stretch = CompositionStretch.Fill;
                var nine = comp.CreateNineGridBrush(); nine.Source = sb; nine.IsCenterHollow = true; nine.SetInsets((W - 1) / 2, (H - 1) / 2, W - 1 - (W - 1) / 2, H - 1 - (H - 1) / 2);
                if (Made.Count > 40) Made.Clear();      // sizes seen while something was being resized
                return Made[key] = nine;
            }
            catch (Exception x) { _broken = true; Log.Write("shadow unavailable: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); return null; }
        }
    }
}
