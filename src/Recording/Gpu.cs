using System;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;

namespace GlassDesktop
{
    /// The few Direct3D calls a recording needs: a device, textures, and copying a part of one into another.
    internal sealed unsafe class Gpu : IDisposable
    {
        [DllImport("d3d11")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, uint flags, IntPtr levels, uint n, uint sdk, out IntPtr dev, out int level, out IntPtr ctx);
        [DllImport("d3d11")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr dev);
        [DllImport("d3d11")] static extern int CreateDirect3D11SurfaceFromDXGISurface(IntPtr dxgi, out IntPtr surface);
        [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAccess { IntPtr GetInterface(ref Guid iid); }
        [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IItems { IntPtr CreateForWindow(IntPtr h, ref Guid iid); IntPtr CreateForMonitor(IntPtr m, ref Guid iid); }
        [StructLayout(LayoutKind.Sequential)] struct Desc { public int W, H, Mips, Array, Format, Count, Quality, Usage, Bind, Cpu, Misc; }
        [StructLayout(LayoutKind.Sequential)] struct Init { public IntPtr Data; public int Pitch, Slice; }
        [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, Front, R, B, Back; }
        static Guid Dxgi = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"), Tex = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), Surf = new Guid("cafcb56c-6ac3-4889-bf47-9e23bbd260ec"), Multi = new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0"), Item = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        IntPtr _dev, _ctx; public IntPtr Raw => _dev; public IDirect3DDevice Device { get; private set; }
        static void Ok(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        public Gpu()
        {
            int l; Ok(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20 | 0x800, IntPtr.Zero, 0, 7, out _dev, out l, out _ctx));
            IntPtr p; Ok(Marshal.QueryInterface(_ctx, ref Multi, out p)); ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)(*(void***)p)[5])(p, 1); Marshal.Release(p);
            Ok(Marshal.QueryInterface(_dev, ref Dxgi, out p)); IntPtr d; try { Ok(CreateDirect3D11DeviceFromDXGIDevice(p, out d)); } finally { Marshal.Release(p); } try { Device = (IDirect3DDevice)Marshal.GetObjectForIUnknown(d); } finally { Marshal.Release(d); }
        }
        public sealed class Texture : IDisposable
        {
            internal IntPtr P; public IDirect3DSurface Surface; public int W, H;
            public void Dispose() { if (P == IntPtr.Zero) return; Surface?.Dispose(); Surface = null; Marshal.Release(P); P = IntPtr.Zero; }
        }
        /// Black.
        public Texture Make(int w, int h)
        {
            var zero = Marshal.AllocHGlobal(w * 4 * h); try
            {
                var z = (uint*)zero; for (long i = 0, n = (long)w * h; i < n; i++) z[i] = 0xFF000000; var d = new Desc { W = w, H = h, Mips = 1, Array = 1, Format = 87, Count = 1, Bind = 0x8 | 0x20 }; var init = new Init { Data = zero, Pitch = w * 4 }; IntPtr t;
                Ok(((delegate* unmanaged[Stdcall]<IntPtr, Desc*, Init*, IntPtr*, int>)(*(void***)_dev)[5])(_dev, &d, &init, &t)); var r = new Texture { P = t, W = w, H = h };
                IntPtr s, o; Ok(Marshal.QueryInterface(t, ref Surf, out s)); try { Ok(CreateDirect3D11SurfaceFromDXGISurface(s, out o)); } finally { Marshal.Release(s); } try { r.Surface = (IDirect3DSurface)Marshal.GetObjectForIUnknown(o); } finally { Marshal.Release(o); } return r;
            }
            finally { Marshal.FreeHGlobal(zero); }
        }
        void Copy(IntPtr from, Texture to, int l, int t, int w, int h) => Copy(from, to.P, 0, l, t, w, h);
        public void Copy(Texture from, IntPtr to, uint slice) => Copy(from.P, to, slice, 0, 0, from.W, from.H);
        void Copy(IntPtr from, IntPtr to, uint slice, int l, int t, int w, int h) { var b = new Box { L = l, T = t, Front = 0, R = l + w, B = t + h, Back = 1 }; ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, Box*, void>)(*(void***)_ctx)[46])(_ctx, to, slice, 0, 0, 0, from, 0, &b); }
        public void Copy(IDirect3DSurface from, Texture to, int l, int t, int w, int h) { var p = ((IAccess)from).GetInterface(ref Tex); try { Copy(p, to, l, t, w, h); } finally { Marshal.Release(p); } }

        public static GraphicsCaptureItem For(IntPtr window, IntPtr monitor)
        {
            var f = (IItems)System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem)); var p = window != IntPtr.Zero ? f.CreateForWindow(window, ref Item) : f.CreateForMonitor(monitor, ref Item); try { return (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(p); } finally { Marshal.Release(p); }
        }
        public void Dispose() { Device?.Dispose(); Device = null; if (_ctx != IntPtr.Zero) Marshal.Release(_ctx); if (_dev != IntPtr.Zero) Marshal.Release(_dev); _ctx = _dev = IntPtr.Zero; }
    }
}
