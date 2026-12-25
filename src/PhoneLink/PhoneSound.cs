using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GlassDesktop
{
    /// Plays the sound of the phone on the default output of Windows, about a tenth of a second behind. One thread at a time.
    internal sealed class PhoneSound : IDisposable
    {
        [DllImport("winmm")] static extern int waveOutOpen(out IntPtr h, int device, ref Format f, IntPtr call, IntPtr data, int flags); [DllImport("winmm")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr b, int size); [DllImport("winmm")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr b, int size); [DllImport("winmm")] static extern int waveOutWrite(IntPtr h, IntPtr b, int size); [DllImport("winmm")] static extern int waveOutReset(IntPtr h); [DllImport("winmm")] static extern int waveOutClose(IntPtr h);
        [StructLayout(LayoutKind.Sequential, Pack = 2)] struct Format { public short Tag, Channels; public int Rate, PerSecond; public short Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)] struct Block { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
        static readonly int Head = Marshal.SizeOf(typeof(Block)); internal const int Ahead = 80, Most = 260, Back = 130;
        IntPtr _h; int _rate, _channels, _queued, _failedAt; bool _failed, _catch; readonly Queue<IntPtr> _blocks = new Queue<IntPtr>();
        /// Milliseconds that wait to be played.
        internal int Waiting { get { Clean(); return _rate == 0 ? 0 : (int)(_queued * 1000L / (_rate * _channels * 2)); } }

        public void Play(byte[] b, int rate, int channels)
        {
            if (rate < 8000 || rate > 96000 || channels < 1 || channels > 2 || b.Length == 0 || b.Length % (channels * 2) != 0) return; if (_h != IntPtr.Zero && (rate != _rate || channels != _channels)) Close();
            if (_h == IntPtr.Zero)
            {
                // No output, or it was just unplugged: try again every two seconds.
                if (_failed && unchecked(Environment.TickCount - _failedAt) < 2000) return; var f = new Format { Tag = 1, Channels = (short)channels, Rate = rate, PerSecond = rate * channels * 2, Align = (short)(channels * 2), Bits = 16 }; var r = waveOutOpen(out _h, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0); if (r != 0) { _h = IntPtr.Zero; Failed(r); return; } _failed = false; _rate = rate; _channels = channels;
            }
            // Too far behind after a hiccup of the network: skip until it is close again. Ran dry: a little silence first, so that the next hiccup is not heard.
            var wait = Waiting; if (wait > Most) _catch = true; else if (wait < Back) _catch = false; if (_catch) return; if (wait == 0) Write(new byte[rate * Ahead / 1000 * channels * 2]); Write(Louder(b, Settings.Current.PhoneVolume));
        }
        /// The ear hears steps, not differences: half way sounds half as loud. A copy, others also hear it this loud.
        internal static byte[] Louder(byte[] b, int volume)
        {
            if (volume >= 100) return b; var v = Math.Max(0, volume) / 100.0; var k = (int)(v * v * 65536); var r = new byte[b.Length]; for (var i = 0; i + 1 < b.Length; i += 2) { var x = (short)(b[i] | b[i + 1] << 8) * k >> 16; r[i] = (byte)x; r[i + 1] = (byte)(x >> 8); } return r;
        }
        void Failed(int r) { if (!_failed) Log.Write("phone sound: " + r); _failed = true; _failedAt = Environment.TickCount; }
        void Write(byte[] b)
        {
            if (_h == IntPtr.Zero) return; var p = Marshal.AllocHGlobal(Head + b.Length); Marshal.StructureToPtr(new Block { Data = p + Head, Length = b.Length }, p, false); Marshal.Copy(b, 0, p + Head, b.Length); var r = waveOutPrepareHeader(_h, p, Head); if (r == 0) { r = waveOutWrite(_h, p, Head); if (r != 0) waveOutUnprepareHeader(_h, p, Head); }
            if (r != 0) { Marshal.FreeHGlobal(p); Close(); Failed(r); return; } _blocks.Enqueue(p); _queued += b.Length;
        }
        void Clean() { while (_blocks.Count > 0) { var b = (Block)Marshal.PtrToStructure(_blocks.Peek(), typeof(Block)); if ((b.Flags & 1) == 0) return; Free(_blocks.Dequeue(), b.Length); } }
        void Free(IntPtr p, int n) { waveOutUnprepareHeader(_h, p, Head); Marshal.FreeHGlobal(p); _queued -= n; }
        void Close() { if (_h == IntPtr.Zero) return; waveOutReset(_h); Clean(); waveOutClose(_h); _h = IntPtr.Zero; _blocks.Clear(); _queued = 0; _catch = false; }
        /// Stops at once. The next sound opens it again.
        public void Dispose() => Close();
    }
}
