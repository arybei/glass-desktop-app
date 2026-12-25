using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GlassDesktop
{
    /// Turns H.264 pictures into pixels with the decoder that comes with Windows (Media Foundation). One stream, one thread at a time.
    /// The decoder is called through its function table: that is far less code than declaring all its interfaces.
    internal sealed unsafe class VideoDecoder : IDisposable
    {
        [DllImport("mfplat")] static extern int MFStartup(int version, int flags); [DllImport("mfplat")] static extern int MFCreateMediaType(out IntPtr t); [DllImport("mfplat")] static extern int MFCreateSample(out IntPtr s); [DllImport("mfplat")] static extern int MFCreateMemoryBuffer(int n, out IntPtr b);
        [DllImport("ole32")] static extern int CoCreateInstance(ref Guid c, IntPtr o, int where, ref Guid i, out IntPtr p);
        [StructLayout(LayoutKind.Sequential)] struct OutInfo { public int Flags, Size, Align; } [StructLayout(LayoutKind.Sequential)] struct OutData { public int Id; public IntPtr Sample; public int Status; public IntPtr Events; }
        const int NeedMore = unchecked((int)0xC00D6D72), Changed = unchecked((int)0xC00D6D61); static readonly bool Ready = MFStartup(0x20070, 1) >= 0;
        static readonly Guid Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), Video = new Guid("73646976-0000-0010-8000-00aa00389b71"), H264 = new Guid("34363248-0000-0010-8000-00aa00389b71"), Nv12 = new Guid("3231564e-0000-0010-8000-00aa00389b71"), Fast = new Guid("9c27891a-ed7a-40e1-88e8-b22727a024ee");
        IntPtr _t; readonly int _w, _h; int _cw, _ch; long _time; bool _out;

        public VideoDecoder(int w, int h)
        {
            if (!Ready) throw new NotSupportedException(); _w = w; _h = h; Guid c = new Guid("62ce7e72-4c71-4d20-b15d-452831a87d9d"), i = new Guid("bf94c121-5b05-4e6f-8000-ba598961414d"); Ok(CoCreateInstance(ref c, IntPtr.Zero, 1, ref i, out _t));
            try
            {
                IntPtr a; if (((delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, int>)F(_t, 8))(_t, out a) >= 0) { Int(a, Fast, 1); Marshal.Release(a); }      // each picture comes out at once
                IntPtr m; Ok(MFCreateMediaType(out m)); try { Id(m, Major, Video); Id(m, Sub, H264); var g = FrameSize; Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, long, int>)F(m, 22))(m, &g, (long)w << 32 | (uint)h)); Ok(((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, int, int>)F(_t, 15))(_t, 0, m, 0)); } finally { Marshal.Release(m); } Output();
            }
            catch { Dispose(); throw; }
        }
        static void* F(IntPtr o, int n) => (*(void***)o)[n]; static void Ok(int r) { if (r < 0) Marshal.ThrowExceptionForHR(r); }
        static void Id(IntPtr a, Guid k, Guid v) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)F(a, 24))(a, &k, &v)); static void Int(IntPtr a, Guid k, int v) { ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, int, int>)F(a, 21))(a, &k, v); }
        void Output()
        {
            for (var n = 0; ; n++)
            {
                IntPtr m; Ok(((delegate* unmanaged[Stdcall]<IntPtr, int, int, out IntPtr, int>)F(_t, 14))(_t, 0, n, out m));
                try { Guid k = Sub, v; Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)F(m, 10))(m, &k, &v)); if (v != Nv12) continue; long size; k = FrameSize; Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, long*, int>)F(m, 8))(m, &k, &size)); _cw = (int)(size >> 32); _ch = (int)size; Ok(((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, int, int>)F(_t, 16))(_t, 0, m, 0)); _out = true; return; } finally { Marshal.Release(m); }
            }
        }
        /// Puts one picture in; true when one came out into pixels (BGRA, w * h * 4).
        public bool Take(byte[] data, byte[] pixels)
        {
            IntPtr s, b; Ok(MFCreateSample(out s)); try { Ok(MFCreateMemoryBuffer(data.Length, out b)); try { byte* p; Ok(((delegate* unmanaged[Stdcall]<IntPtr, byte**, int*, int*, int>)F(b, 3))(b, &p, null, null)); Marshal.Copy(data, 0, (IntPtr)p, data.Length); ((delegate* unmanaged[Stdcall]<IntPtr, int>)F(b, 4))(b); Ok(((delegate* unmanaged[Stdcall]<IntPtr, int, int>)F(b, 6))(b, data.Length)); Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)F(s, 42))(s, b)); } finally { Marshal.Release(b); }
                Ok(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)F(s, 36))(s, _time)); Ok(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)F(s, 38))(s, 333333)); _time += 333333; Ok(((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, int, int>)F(_t, 24))(_t, 0, s, 0)); } finally { Marshal.Release(s); }
            var got = false; while (Pull(pixels)) got = true; return got;
        }
        bool Pull(byte[] pixels)
        {
            for (var tries = 0; tries < 4; tries++)
            {
                if (!_out) Output(); OutInfo i; Ok(((delegate* unmanaged[Stdcall]<IntPtr, int, OutInfo*, int>)F(_t, 7))(_t, 0, &i)); IntPtr s = IntPtr.Zero, b = IntPtr.Zero; var d = new OutData();
                try
                {
                    if ((i.Flags & 0x100) == 0) { Ok(MFCreateSample(out s)); Ok(MFCreateMemoryBuffer(Math.Max(i.Size, _cw * _ch * 3 / 2), out b)); Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)F(s, 42))(s, b)); Marshal.Release(b); b = IntPtr.Zero; d.Sample = s; }
                    int status; var r = ((delegate* unmanaged[Stdcall]<IntPtr, int, int, OutData*, int*, int>)F(_t, 25))(_t, 0, 1, &d, &status); if (d.Events != IntPtr.Zero) Marshal.Release(d.Events); if (s == IntPtr.Zero) s = d.Sample; if (r == NeedMore) return false; if (r == Changed) { _out = false; continue; } Ok(r);
                    Ok(((delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, int>)F(s, 41))(s, out b)); byte* p; int n; Ok(((delegate* unmanaged[Stdcall]<IntPtr, byte**, int*, int*, int>)F(b, 3))(b, &p, null, &n)); try { if (n < _cw * _ch * 3 / 2 || _cw < _w || _ch < _h) throw new InvalidOperationException(); Colour(p, _cw, _ch, pixels, _w, _h); } finally { ((delegate* unmanaged[Stdcall]<IntPtr, int>)F(b, 4))(b); } return true;
                }
                finally { if (b != IntPtr.Zero) Marshal.Release(b); if (s != IntPtr.Zero) Marshal.Release(s); }
            }
            return false;
        }
        /// NV12 as in television (BT.709, 16 to 235) to BGRA.
        static void Colour(byte* from, int stride, int high, byte[] to, int w, int h)
        {
            var f = (IntPtr)from; Parallel.For(0, (h + 15) / 16, new ParallelOptions { MaxDegreeOfParallelism = 4 }, part =>
            {
                fixed (byte* o = to) for (var y = part * 16; y < Math.Min(h, part * 16 + 16); y++)
                {
                    byte* l = (byte*)f + y * stride, c = (byte*)f + (high + y / 2) * stride, q = o + y * w * 4;
                    for (var x = 0; x < w; x++, q += 4) { int Y = 298 * (l[x] - 16) + 128, u = c[x & ~1] - 128, v = c[x | 1] - 128, r = Y + 459 * v >> 8, g = Y - 55 * u - 136 * v >> 8, b = Y + 541 * u >> 8; q[0] = (byte)(b < 0 ? 0 : b > 255 ? 255 : b); q[1] = (byte)(g < 0 ? 0 : g > 255 ? 255 : g); q[2] = (byte)(r < 0 ? 0 : r > 255 ? 255 : r); q[3] = 255; }
                }
            });
        }
        public void Dispose() { if (_t != IntPtr.Zero) { Marshal.Release(_t); _t = IntPtr.Zero; } }
    }
}
