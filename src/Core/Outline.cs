using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Windows.Graphics;

namespace GlassDesktop
{
    /// Closed lines the compositor can cut glass with. Made with Direct2D, which is the only kind it takes.
    [ComVisible(true)]
    internal sealed class Outline : IGeometrySource2D, IGeometrySource2DInterop, IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] public struct P { public float X, Y; public P(double x, double y) { X = (float)x; Y = (float)y; } }
        [DllImport("d2d1")] static extern int D2D1CreateFactory(int type, ref Guid iid, IntPtr options, out IntPtr factory);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeFn(IntPtr self, out IntPtr made);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void ModeFn(IntPtr self, int mode);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void BeginFn(IntPtr self, P at, int filled);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void LinesFn(IntPtr self, [In] P[] to, int n);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CloseFn(IntPtr self);
        static T Slot<T>(IntPtr o, int i) => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), i * IntPtr.Size));
        static IntPtr _factory; static MakeFn _make; IntPtr _shape;

        public Outline(IEnumerable<P[]> loops)
        {
            if (_factory == IntPtr.Zero) { var iid = new Guid("06152247-6f50-465a-9245-118bfd3b6007"); Marshal.ThrowExceptionForHR(D2D1CreateFactory(1, ref iid, IntPtr.Zero, out _factory)); _make = Slot<MakeFn>(_factory, 10); }
            Marshal.ThrowExceptionForHR(_make(_factory, out _shape)); IntPtr sink; Marshal.ThrowExceptionForHR(Slot<MakeFn>(_shape, 17)(_shape, out sink));
            try
            {
                Slot<ModeFn>(sink, 3)(sink, 1); var begin = Slot<BeginFn>(sink, 5); var lines = Slot<LinesFn>(sink, 6); var end = Slot<ModeFn>(sink, 8);
                foreach (var l in loops) { if (l.Length < 3) continue; begin(sink, l[0], 0); lines(sink, l, l.Length); end(sink, 1); }
                Marshal.ThrowExceptionForHR(Slot<CloseFn>(sink, 9)(sink));
            }
            finally { Marshal.Release(sink); }
        }
        int IGeometrySource2DInterop.GetGeometry(out IntPtr g) { g = _shape; if (g != IntPtr.Zero) Marshal.AddRef(g); return 0; }
        int IGeometrySource2DInterop.TryGetGeometryUsingFactory(IntPtr factory, out IntPtr g) { g = IntPtr.Zero; return 0; }
        public void Dispose() { if (_shape != IntPtr.Zero) Marshal.Release(_shape); _shape = IntPtr.Zero; GC.SuppressFinalize(this); }
        ~Outline() { Dispose(); }
    }
    [ComImport, Guid("0657AF73-53FD-47CF-84FF-C8492D2A80A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGeometrySource2DInterop { [PreserveSig] int GetGeometry(out IntPtr g); [PreserveSig] int TryGetGeometryUsingFactory(IntPtr factory, out IntPtr g); }
}
