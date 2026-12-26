using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace GlassDesktop
{
    /// The few calls of Media Foundation that a recording needs, without wrappers.
    internal static unsafe class Mf
    {
        [DllImport("mfplat")] public static extern int MFStartup(uint version, uint flags); [DllImport("mfplat")] public static extern int MFShutdown(); [DllImport("mfplat")] public static extern int MFCreateMediaType(out IntPtr t); [DllImport("mfplat")] public static extern int MFCreateSample(out IntPtr s); [DllImport("mfplat")] public static extern int MFCreateMemoryBuffer(int n, out IntPtr b); [DllImport("mfplat")] public static extern int MFCreateAttributes(out IntPtr a, int n);
        [DllImport("mfplat")] public static extern int MFCreateMFByteStreamOnStreamEx([MarshalAs(UnmanagedType.IUnknown)] object stream, out IntPtr b); [DllImport("mfplat")] public static extern int MFCreateDXGIDeviceManager(out uint token, out IntPtr m); [DllImport("mfplat")] public static extern int MFCreateVideoSampleAllocatorEx(ref Guid iid, out IntPtr a);
        [DllImport("mfreadwrite")] public static extern int MFCreateSourceReaderFromByteStream(IntPtr b, IntPtr a, out IntPtr r); [DllImport("mfreadwrite", CharSet = CharSet.Unicode)] public static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr a, out IntPtr w);
        static Guid Sort(uint n) => new Guid((int)n, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);
        public static readonly Guid Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), Audio = Sort(0x73647561), Video = Sort(0x73646976), Aac = Sort(0x1610), Pcm = Sort(1), H264 = Sort(0x34363248), Argb = Sort(0x15);
        static readonly Guid Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), PerSecond = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), Bytes = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731"), Block = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d"), Bits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        public static void Ok(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); } public static void** T(IntPtr p) => *(void***)p; public static void Drop(ref IntPtr p) { if (p != IntPtr.Zero) Marshal.Release(p); p = IntPtr.Zero; }
        public static void Put(IntPtr a, Guid k, uint v) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)T(a)[21])(a, &k, v));
        public static void Put(IntPtr a, Guid k, ulong v) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)T(a)[22])(a, &k, v));
        public static void Put(IntPtr a, Guid k, Guid v) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)T(a)[24])(a, &k, &v));
        public static void Put(IntPtr a, Guid k, IntPtr unknown) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr, int>)T(a)[27])(a, &k, unknown));
        public static void Time(IntPtr s, long at) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)T(s)[36])(s, at)); public static void Lasts(IntPtr s, long d) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)T(s)[38])(s, d));
        // a sink writer
        public static uint Stream(IntPtr sink, IntPtr made, IntPtr given) { uint i; Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)T(sink)[3])(sink, made, &i)); Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)T(sink)[4])(sink, i, given, IntPtr.Zero)); return i; }
        public static void Begin(IntPtr sink) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, int>)T(sink)[5])(sink)); public static void Write(IntPtr sink, uint stream, IntPtr s) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)T(sink)[6])(sink, stream, s)); public static void End(IntPtr sink) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, int>)T(sink)[11])(sink));
        public static uint SoundStream(IntPtr sink) { IntPtr a = SoundType(false), b = IntPtr.Zero; try { b = SoundType(true); return Stream(sink, a, b); } finally { Drop(ref a); Drop(ref b); } }
        static IntPtr SoundType(bool raw)
        {
            IntPtr t; Ok(MFCreateMediaType(out t)); Put(t, Major, Audio); Put(t, Sub, raw ? Pcm : Aac); Put(t, Channels, 2u); Put(t, PerSecond, (uint)Loopback.Rate); Put(t, Bits, 16u); Put(t, Bytes, raw ? (uint)(Loopback.Rate * Loopback.Align) : 24000u); if (raw) Put(t, Block, (uint)Loopback.Align); return t;
        }
        /// 16-bit stereo; at and length in units of 100 ns.
        public static void Sound(IntPtr sink, uint stream, byte[] b, long at)
        {
            IntPtr m = IntPtr.Zero, s = IntPtr.Zero; try
            {
                Ok(MFCreateMemoryBuffer(b.Length, out m)); byte* p; Ok(((delegate* unmanaged[Stdcall]<IntPtr, byte**, int*, int*, int>)T(m)[3])(m, &p, null, null)); Marshal.Copy(b, 0, (IntPtr)p, b.Length); ((delegate* unmanaged[Stdcall]<IntPtr, int>)T(m)[4])(m); Ok(((delegate* unmanaged[Stdcall]<IntPtr, int, int>)T(m)[6])(m, b.Length));
                Ok(MFCreateSample(out s)); Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)T(s)[42])(s, m)); Time(s, at); Lasts(s, b.Length / Loopback.Align * 10000000L / Loopback.Rate); Write(sink, stream, s);
            }
            finally { Drop(ref s); Drop(ref m); }
        }
    }

    /// Pictures of the graphics card, and sound if wanted, into an MP4. Everything happens on the device the pictures live on: handed to another one, some of them arrive black.
    internal sealed unsafe class Encoder : IDisposable
    {
        static readonly Guid Manager = new Guid("ec822da2-e1e9-4b29-a0d8-563c719f5269"), Hardware = new Guid("a634a91c-822b-41b9-a494-4de4643612b0"), Freely = new Guid("08b845d8-2b74-4afe-9d53-be16d2d5ae4f"), Container = new Guid("150ff23f-4abc-478b-ac4f-e1916fba1cca"), Mp4 = new Guid("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a"),
            Rate = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), Size = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), Speed = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), Aspect = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Profile = new Guid("ad76a80b-2d5c-4e0b-b375-64e520137036"), Spacing = new Guid("c16eb52b-73a1-476f-8d62-839d6a020652"),
            Matrix = new Guid("3e23d450-2c75-4d25-a00e-b91670d12327"), Primaries = new Guid("dbfbe4d7-0740-4ee0-8192-850ab0e21935"), Transfer = new Guid("5fb0fce9-be5c-4935-a811-ec838f8eed93"), Range = new Guid("c21b8ee5-b956-4071-8daf-325edf5cab11"), Bind = new Guid("eacf97ad-065c-4408-bee3-fdcbfd128be2");
        static Guid Allocator = new Guid("545b3a48-3283-4f62-866f-a62d8f598f9f"), DxgiBuffer = new Guid("e7174cfa-1c9e-48b1-8866-626226bfc258"), Texture = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        readonly Gpu _gpu; readonly int _fps; IntPtr _manager, _sink, _pool, _bytes; uint _pic, _snd; bool _started;
        /// to: a path, or a stream of Windows in memory.
        internal static bool SoftForTest;
        public static Encoder For(Gpu gpu, int w, int h, int fps, uint bits, object to, bool sound)
        {
            // For PCs whose graphics card has none.
            if (SoftForTest) return new Encoder(gpu, w, h, fps, bits, to, sound, false); try { return new Encoder(gpu, w, h, fps, bits, to, sound, true); } catch (Exception x) { Log.Write("encoder of the graphics card: 0x" + x.HResult.ToString("X8") + ", trying the one of Windows"); return new Encoder(gpu, w, h, fps, bits, to, sound, false); }
        }
        Encoder(Gpu gpu, int w, int h, int fps, uint bits, object to, bool sound, bool card)
        {
            _gpu = gpu; _fps = fps; Mf.Ok(Mf.MFStartup(0x20070, 0)); _started = true; IntPtr a = IntPtr.Zero, o = IntPtr.Zero, i = IntPtr.Zero; try
            {
                uint token; Mf.Ok(Mf.MFCreateDXGIDeviceManager(out token, out _manager)); Mf.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int>)Mf.T(_manager)[7])(_manager, gpu.Raw, token));
                Mf.Ok(Mf.MFCreateAttributes(out a, 4)); if (card) Mf.Put(a, Manager, _manager); Mf.Put(a, Hardware, card ? 1u : 0u); Mf.Put(a, Freely, 1u); Mf.Put(a, Container, Mp4); var file = to as string; if (file == null) Mf.Ok(Mf.MFCreateMFByteStreamOnStreamEx(to, out _bytes)); Mf.Ok(Mf.MFCreateSinkWriterFromURL(file, _bytes, a, out _sink)); Mf.Drop(ref a);
                o = Type(Mf.H264, w, h); Mf.Put(o, Rate, bits); Mf.Put(o, Profile, 100u); Mf.Put(o, Spacing, (uint)fps); Mf.Put(o, Range, 2u); i = Type(Mf.Argb, w, h); Mf.Put(i, Range, 1u); _pic = Mf.Stream(_sink, o, i); if (sound) _snd = Mf.SoundStream(_sink);
                Mf.Ok(Mf.MFCreateVideoSampleAllocatorEx(ref Allocator, out _pool)); Mf.Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Mf.T(_pool)[3])(_pool, _manager)); Mf.Ok(Mf.MFCreateAttributes(out a, 1)); Mf.Put(a, Bind, 0x28u); Mf.Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr, IntPtr, int>)Mf.T(_pool)[7])(_pool, 3, 12, a, i)); Mf.Begin(_sink);
            }
            catch { Dispose(); throw; }
            finally { Mf.Drop(ref a); Mf.Drop(ref o); Mf.Drop(ref i); }
        }
        IntPtr Type(Guid what, int w, int h)
        {
            IntPtr t; Mf.Ok(Mf.MFCreateMediaType(out t)); Mf.Put(t, Mf.Major, Mf.Video); Mf.Put(t, Mf.Sub, what); Mf.Put(t, Interlace, 2u); Mf.Put(t, Size, (ulong)w << 32 | (uint)h); Mf.Put(t, Speed, (ulong)_fps << 32 | 1); Mf.Put(t, Aspect, 1UL << 32 | 1); Mf.Put(t, Matrix, 1u); Mf.Put(t, Primaries, 2u); Mf.Put(t, Transfer, 5u); return t;
        }
        /// copy gets the texture to fill and the slice in it. False: the encoder is behind, this picture is left out.
        public bool Picture(Action<IntPtr, uint> copy, long at)
        {
            IntPtr s = IntPtr.Zero, b = IntPtr.Zero, d = IntPtr.Zero, t = IntPtr.Zero; try
            {
                if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Mf.T(_pool)[6])(_pool, &s) < 0) { s = IntPtr.Zero; return false; }
                Mf.Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Mf.T(s)[40])(s, 0, &b)); Mf.Ok(Marshal.QueryInterface(b, ref DxgiBuffer, out d)); var id = Texture; uint slice; Mf.Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Mf.T(d)[3])(d, &id, &t)); Mf.Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Mf.T(d)[4])(d, &slice)); copy(t, slice);
                int n; Mf.Ok(((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Mf.T(b)[7])(b, &n)); Mf.Ok(((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Mf.T(b)[6])(b, n)); Mf.Time(s, at); Mf.Lasts(s, 10000000L / _fps); Mf.Write(_sink, _pic, s); return true;
            }
            finally { Mf.Drop(ref t); Mf.Drop(ref d); Mf.Drop(ref b); Mf.Drop(ref s); }
        }
        public void Sound(byte[] b, long at) => Mf.Sound(_sink, _snd, b, at);
        public void Finish() => Mf.End(_sink);
        public void Dispose() { Mf.Drop(ref _sink); Mf.Drop(ref _pool); Mf.Drop(ref _bytes); Mf.Drop(ref _manager); if (_started) Mf.MFShutdown(); _started = false; }

        public static uint Bits(int w, int h, int fps) => (uint)Math.Max(3000000, Math.Min(40000000, w * (double)h * fps * .09));
    }

    /// Waits to the millisecond; the ordinary timers of Windows only wake every 16.
    internal sealed class Pause : IDisposable
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWaitableTimerEx(IntPtr a, string n, uint flags, uint access); [DllImport("kernel32")] static extern bool SetWaitableTimer(IntPtr h, ref long due, int period, IntPtr f, IntPtr a, bool wake); [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr h, uint ms); [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        IntPtr _h = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x1F0003);
        public void For(TimeSpan t) { if (t.Ticks < 2000) return; var due = -t.Ticks; if (_h == IntPtr.Zero || !SetWaitableTimer(_h, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) Thread.Sleep(t); else WaitForSingleObject(_h, (uint)t.TotalMilliseconds + 100); }
        public void Dispose() { if (_h != IntPtr.Zero) CloseHandle(_h); _h = IntPtr.Zero; }
    }
}
