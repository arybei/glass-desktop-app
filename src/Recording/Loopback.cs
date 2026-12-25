using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace GlassDesktop
{
    /// What the PC plays, as 48 kHz 16-bit stereo on one timeline with the picture. While nothing plays Windows delivers nothing: that is silence here.
    internal sealed class Loopback : IDisposable
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Devices { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevices { void A(); [PreserveSig] int Default(int flow, int role, out IDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevice { void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient { void Initialize(int share, uint flags, long buffer, long period, ref Format f, IntPtr session); void BufferSize(out uint n); void Latency(out long l); void Padding(out uint n); [PreserveSig] int Supported(int s, ref Format f, out IntPtr c); void MixFormat(out IntPtr f); void Period(out long a, out long b); void Start(); void Stop(); void Reset(); void Event(IntPtr h); void Service(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ICapture { [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong pos, out ulong time); [PreserveSig] int Release(uint frames); [PreserveSig] int Next(out uint frames); }
        [StructLayout(LayoutKind.Sequential, Pack = 2)] struct Format { public short Tag, Channels; public int Rate, Bytes; public short Align, Bits, Extra; }
        public const int Rate = 48000, Align = 4; const int Ring = Rate * Align * 4;      // four seconds
        readonly byte[] _ring = new byte[Ring]; readonly object _lock = new object(); readonly Stopwatch _clock; readonly Thread _thread; volatile bool _stop; long _end;

        public Loopback(Stopwatch clock) { _clock = clock; _thread = new Thread(Run) { IsBackground = true, Name = "Recording sound", Priority = ThreadPriority.AboveNormal }; _thread.Start(); }
        void Run()
        {
            while (!_stop) { try { Listen(); } catch (Exception x) { Log.Write("recording sound: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); } if (!_stop) Thread.Sleep(500); }      // the device was changed or is gone: try the next one
        }
        void Listen()
        {
            IDevice d; if (((IDevices)new Devices()).Default(0, 0, out d) != 0) return; Guid a = typeof(IClient).GUID, b = typeof(ICapture).GUID; object o; d.Activate(ref a, 23, IntPtr.Zero, out o); var c = (IClient)o;
            var f = new Format { Tag = 1, Channels = 2, Rate = Rate, Bytes = Rate * Align, Align = Align, Bits = 16 }; c.Initialize(0, 0x20000u | 0x80000000u | 0x08000000u, 10000000, 0, ref f, IntPtr.Zero); c.Service(ref b, out o); var cap = (ICapture)o; c.Start();
            try
            {
                while (!_stop)
                {
                    uint n, flags; IntPtr p; ulong x, y; int hr;
                    while ((hr = cap.GetBuffer(out p, out n, out flags, out x, out y)) == 0) { Put(p, (int)n * Align, (flags & 2) != 0); cap.Release(n); }
                    if (hr < 0) return; Thread.Sleep(8);
                }
            }
            finally { try { c.Stop(); } catch (COMException) { } Marshal.ReleaseComObject(cap); Marshal.ReleaseComObject(c); }
        }
        void Put(IntPtr p, int bytes, bool silent) { var b = new byte[bytes]; if (!silent) Marshal.Copy(p, b, 0, bytes); lock (_lock) Put(b, (long)(_clock.Elapsed.TotalSeconds * Rate) * Align); }
        /// now: the position on the timeline when the sound arrived.
        internal void Put(byte[] b, long now)
        {
            // After silence, or when the two clocks have drifted apart, go on where the clock is.
            var at = now - b.Length; if (at > _end + Rate * Align / 10 || at < _end - Rate * Align / 4) { at = Math.Max(0, at); for (var i = _end; i < at && i < _end + Ring; i++) _ring[i % Ring] = 0; _end = at; }
            for (var i = 0; i < b.Length; i++) _ring[(_end + i) % Ring] = b[i]; _end += b.Length;
        }
        /// Silence where nothing arrived.
        public byte[] Read(long from, int bytes)
        {
            var r = new byte[bytes]; lock (_lock) { for (var i = 0; i < bytes; i++) { var p = from + i; if (p < _end && p >= _end - Ring) r[i] = _ring[p % Ring]; } } return r;
        }
        public void Dispose() { _stop = true; if (Thread.CurrentThread != _thread) _thread.Join(1000); }
        internal Loopback(bool test) { _clock = Stopwatch.StartNew(); }
    }
}
