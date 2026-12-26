using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using static GlassDesktop.Mf;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Storage.Streams;

namespace GlassDesktop
{
    /// Keeps the last moments of one whole monitor ready, whatever is on it. Everything stays in memory until a clip is saved.
    /// The picture is encoded in pieces of five seconds that follow each other to the frame; a clip is made of them without encoding again.
    internal sealed class Replay : IDisposable
    {
        const int Piece = 5; const double Lead = .7;      // seconds; the encoder of the next piece needs a moment to get ready
        /// A stretch of the recording. First and End count frames since the start; End is not part of it.
        internal sealed class Part { public long First, End = long.MaxValue; public InMemoryRandomAccessStream Data = new InMemoryRandomAccessStream(); public Task<bool> Done; }
        readonly IntPtr _monitor; readonly int _fps, _keep, _w, _h; readonly Gpu _gpu; readonly GraphicsCaptureItem _item; readonly SizeInt32 _size; readonly Direct3D11CaptureFramePool _pool; readonly GraphicsCaptureSession _session; readonly Gpu.Texture _latest;
        readonly object _lock = new object(), _parts = new object(); readonly Stopwatch _clock = Stopwatch.StartNew(); readonly ManualResetEventSlim _first = new ManualResetEventSlim();
        readonly List<Part> _list = new List<Part>(); readonly Loopback _sound, _mic; readonly Task _run; volatile bool _over, _saving; int _broken;
        public IntPtr Monitor => _monitor; internal int W => _w; internal int H => _h; internal int Late;
        /// The monitor changed or the encoder gave up: make a new one. Once, any thread.
        public event Action Broke;

        /// Throws when Windows refuses.
        public Replay(IntPtr monitor, int seconds, int fps, bool sound, bool mic)
        {
            _monitor = monitor; _keep = seconds; _fps = fps; _item = Gpu.For(IntPtr.Zero, monitor); _size = _item.Size; _w = _size.Width & ~1; _h = _size.Height & ~1; _gpu = new Gpu(); _latest = _gpu.Make(_w, _h);
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_gpu.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size); _pool.FrameArrived += Arrived; _session = _pool.CreateCaptureSession(_item); try { _session.IsBorderRequired = false; } catch (Exception) { }
            _item.Closed += (s, e) => Break("monitor gone"); _session.StartCapture(); if (sound) _sound = new Loopback(_clock, seconds + 15); if (mic) _mic = new Loopback(_clock, seconds + 15, true); _run = Task.Run(Run);
        }
        long Now => (long)(_clock.Elapsed.TotalSeconds * _fps);
        void Break(string why) { if (_over || Interlocked.Exchange(ref _broken, 1) != 0) return; Log.Write("clips: " + why); ThreadPool.QueueUserWorkItem(o => Broke?.Invoke()); }
        void Arrived(Direct3D11CaptureFramePool pool, object _)
        {
            try
            {
                lock (_lock) { if (_over) return; using (var f = pool.TryGetNextFrame()) { if (f == null) return; var s = f.ContentSize; if (s.Width != _size.Width || s.Height != _size.Height) { if (s.Width > 0 && s.Height > 0) Break("other resolution"); return; } _gpu.Copy(f.Surface, _latest, 0, 0, _w, _h); } }
                _first.Set();
            }
            catch (Exception x) { if (!_over) Break("picture: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
        }
        async Task Run()
        {
            _first.Wait(3000); lock (_parts) Begin(Now + (long)(Lead * _fps));
            while (!_over)
            {
                await Task.Delay(100).ConfigureAwait(false); lock (_parts) { if (_over) return; var l = _list[_list.Count - 1]; if (Now >= l.First + Piece * _fps - (long)(Lead * _fps)) Cut(l.First + Piece * _fps); Prune(); }
            }
        }
        void Begin(long first) { var p = new Part { First = first }; _list.Add(p); p.Done = Task.Factory.StartNew(() => Encode(p), TaskCreationOptions.LongRunning); }
        void Cut(long at) { at = Math.Max(at, Now + 2); _list[_list.Count - 1].End = at; Begin(at); }
        void Prune()
        {
            if (_saving) return; var old = Now - (long)(_keep + Lead + 1) * _fps; while (_list.Count > 1 && _list[0].End < old && _list[0].Done.IsCompleted) { _list[0].Data.Dispose(); _list.RemoveAt(0); }
        }
        bool Encode(Part p)
        {
            try
            {
                using (var wait = new Pause()) using (var e = Encoder.For(_gpu, _w, _h, _fps, Encoder.Bits(_w, _h, _fps), p.Data, false))
                {
                    for (var n = p.First; ; n = Math.Max(n + 1, Now)) { wait.For(TimeSpan.FromSeconds((double)n / _fps) - _clock.Elapsed); if (_over) return false; if (n >= p.End) break; if (!e.Picture((t, slice) => { lock (_lock) if (!_over) _gpu.Copy(_latest, t, slice); }, (n - p.First) * TimeSpan.TicksPerSecond / _fps)) Late++; }
                    e.Finish(); return true;
                }
            }
            catch (Exception x) { Break("encoder: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); return false; }
        }
        /// Writes the last moments into a file. "ended" is called as soon as nothing more gets into the clip. False when it did not work.
        public async Task<bool> Save(string file, Action ended = null)
        {
            if (_saving || _over) return false; _saving = true; try
            {
                Part last; long end; lock (_parts) { if (_list.Count == 0) return false; var l = _list[_list.Count - 1]; if (l.First <= Now) Cut(Now + (long)(Lead * _fps)); if (_list.Count < 2) return false; last = _list[_list.Count - 2]; end = last.End; }
                var left = TimeSpan.FromSeconds((double)end / _fps) - _clock.Elapsed; if (left > TimeSpan.Zero) await Task.Delay(left).ConfigureAwait(false); ended?.Invoke(); await Task.Delay(150).ConfigureAwait(false);       // the sound comes a little later
                await Task.WhenAny(last.Done, Task.Delay(8000)).ConfigureAwait(false); var from = end - (long)_keep * _fps; List<Part> parts; lock (_parts) parts = _list.Where(p => p.End <= end && p.End > from).ToList();
                parts = parts.AsEnumerable().Reverse().TakeWhile(p => p.Done.IsCompleted && p.Done.Result && p.Data.Size > 0).Reverse().ToList(); if (parts.Count == 0) return false;
                await Task.Run(() => ClipFile.Write(file, parts, from, end, _fps, _sound == null && _mic == null ? null : new[] { _sound, _mic }.Where(s => s != null).ToArray())).ConfigureAwait(false); return true;
            }
            catch (Exception x) { Log.Write("clip failed: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); try { System.IO.File.Delete(file); } catch (Exception) { } return false; }
            finally { _saving = false; }
        }
        public void Dispose()
        {
            lock (_lock) { if (_over) return; _over = true; } Part[] all; lock (_parts) all = _list.ToArray(); try { _pool.FrameArrived -= Arrived; _session.Dispose(); _pool.Dispose(); } catch (Exception x) { Log.Write("clips end: " + x.GetType().Name); } _sound?.Dispose(); _mic?.Dispose();
            // The encoders end at their next question; only then the pictures they work on may go.
            Task.WhenAny(Task.WhenAll(all.Select(p => p.Done)), Task.Delay(4000)).ContinueWith(t => { foreach (var p in all) if (p.Done.IsCompleted && !_saving) p.Data.Dispose(); lock (_lock) { _latest.Dispose(); _gpu.Dispose(); } });
        }

    }

    /// The parts of a recording and its sound in one MP4. The picture is taken over as it is; only the sound is encoded here.
    internal static unsafe class ClipFile
    {
        static readonly Guid Clean = new Guid("9cdf01d8-a0f0-43ba-b077-eaa06cbd728d"), Decode = new Guid("73a954d4-09e2-4861-befc-94bd97c08e6e");
        const uint Video = 0xFFFFFFFC;
        static bool Key(IntPtr s) { var k = Clean; uint v; return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint*, int>)T(s)[7])(s, &k, &v) >= 0 && v != 0; }
        static void Shift(IntPtr s, long at, long by)
        {
            Ok(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)T(s)[36])(s, at)); var k = Decode; ulong d; if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong*, int>)T(s)[8])(s, &k, &d) >= 0) ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)T(s)[22])(s, &k, (ulong)((long)d + by));
        }
        /// from and end in frames of the recording. Starts at the last full picture before "from".
        public static void Write(string file, List<Replay.Part> parts, long from, long end, int fps, Loopback[] sounds)
        {
            IntPtr sink = IntPtr.Zero; uint pic = 0, snd = 0; long zero = -1, heard = 0; var held = new List<KeyValuePair<IntPtr, long>>(); long At(long frame) => frame * TimeSpan.TicksPerSecond / fps; var start = At(from); var stop = At(end); Ok(MFStartup(0x20070, 0));
            void Hear(long till)
            {
                // One buffer of 20 ms after the other, up to the picture just written.
                const int n = Loopback.Rate / 50; if (sounds == null) return; while (heard * 200000 < till)
                {
                    Sound(sink, snd, Loopback.Mix(sounds.Select(l => l.Read((zero * (Loopback.Rate / 100) / 100000 + heard * n) * Loopback.Align, n * Loopback.Align)).ToArray()), heard * 200000); heard++;
                }
            }
            void Picture(IntPtr s, long at) { if (zero < 0) zero = at; Shift(s, at - zero, _by - zero); Mf.Write(sink, pic, s); Hear(at - zero); }
            try
            {
                foreach (var part in parts)
                {
                    IntPtr bytes = IntPtr.Zero, reader = IntPtr.Zero; _by = At(part.First); part.Data.Seek(0); Ok(MFCreateMFByteStreamOnStreamEx(part.Data, out bytes)); try
                    {
                        Ok(MFCreateSourceReaderFromByteStream(bytes, IntPtr.Zero, out reader));
                        if (sink == IntPtr.Zero)
                        {
                            Ok(MFCreateSinkWriterFromURL(file, IntPtr.Zero, IntPtr.Zero, out sink)); IntPtr t = IntPtr.Zero; try { Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, int>)T(reader)[5])(reader, Video, 0, &t)); pic = Stream(sink, t, t); if (sounds != null) snd = SoundStream(sink); } finally { Drop(ref t); } Begin(sink);
                        }
                        while (true)
                        {
                            uint n, flags; long at; IntPtr s = IntPtr.Zero; Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)T(reader)[9])(reader, Video, 0, &n, &flags, &at, &s)); if ((flags & 2) != 0) { Drop(ref s); break; } if (s == IntPtr.Zero) continue; at += _by;
                            // Until the clip begins only the pictures since the last full one matter: the others build on it.
                            if (zero < 0) { if (Key(s) && at <= start) { foreach (var h in held) Marshal.Release(h.Key); held.Clear(); } held.Add(new KeyValuePair<IntPtr, long>(s, at)); if (at < start) continue; foreach (var h in held) Picture(h.Key, h.Value); foreach (var h in held) Marshal.Release(h.Key); held.Clear(); continue; }
                            try { Picture(s, at); } finally { Drop(ref s); }
                        }
                    }
                    finally { Drop(ref reader); Drop(ref bytes); }
                }
                foreach (var h in held) Picture(h.Key, h.Value); Hear(stop - zero); End(sink);
            }
            finally { foreach (var h in held) Marshal.Release(h.Key); Drop(ref sink); MFShutdown(); }
        }
        [ThreadStatic] static long _by;
    }
}
