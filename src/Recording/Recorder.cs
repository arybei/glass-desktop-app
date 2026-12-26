using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace GlassDesktop
{
    /// Records a monitor, a part of it or a window into an MP4 file, 30 pictures a second, on the graphics card.
    internal sealed class Recorder
    {
        const int Fps = 30, Chunk = Loopback.Rate / 50 * Loopback.Align; const int Behind = 80, LeastW = 160, LeastH = 128;      // milliseconds the sound may arrive late
        readonly Gpu _gpu; readonly GraphicsCaptureItem _item; readonly Int32Rect _part; readonly bool _window; readonly int _w, _h; readonly Stopwatch _clock = new Stopwatch(); readonly object _lock = new object();
        Direct3D11CaptureFramePool _pool; GraphicsCaptureSession _session; Gpu.Texture _latest; SizeInt32 _size; Loopback _sound; volatile bool _stop, _over; long _stopAt; readonly ManualResetEventSlim _first = new ManualResetEventSlim();
        public string File { get; } public TimeSpan Length => _clock.Elapsed; public Task<bool> Done { get; private set; } internal int W => _w; internal int H => _h; internal int Frames { get; private set; } internal int Came { get; private set; }

        /// `part` in pixels of the monitor, empty for all of it. Throws when Windows refuses.
        public Recorder(IntPtr window, IntPtr monitor, Int32Rect part, string file, bool sound)
        {
            File = file; _window = window != IntPtr.Zero; _item = Gpu.For(window, monitor); _size = _item.Size; if (part.IsEmpty) part = new Int32Rect(0, 0, _size.Width, _size.Height); _part = part; _w = Math.Max(2, Math.Min(part.Width, _size.Width - part.X) & ~1); _h = Math.Max(2, Math.Min(part.Height, _size.Height - part.Y) & ~1);
            _gpu = new Gpu(); _latest = _gpu.Make(_w = Math.Max(LeastW, _w), _h = Math.Max(LeastH, _h)); _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_gpu.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size); _pool.FrameArrived += Arrived; _session = _pool.CreateCaptureSession(_item);
            try { _session.IsBorderRequired = false; } catch (Exception) { }        // older Windows, or not allowed: a yellow frame shows then
            _item.Closed += (s, e) => Stop(); _session.StartCapture(); if (sound) _sound = new Loopback(_clock); Done = Task.Factory.StartNew(() => Write(sound), TaskCreationOptions.LongRunning);
        }
        void Arrived(Direct3D11CaptureFramePool pool, object _)
        {
            try
            {
                lock (_lock)
                {
                    if (_over) return; using (var f = pool.TryGetNextFrame())
                    {
                        if (f == null) return; Came++; var s = f.ContentSize; var other = s.Width > 0 && s.Height > 0 && (s.Width != _size.Width || s.Height != _size.Height); if (other && _window) { _latest.Dispose(); _latest = _gpu.Make(_w, _h); }
                        // The picture of a resized window comes first in the old size. It counts all the same: a window that stands still sends no other.
                        int w = Math.Min(Math.Min(_w, _part.Width), Math.Min(_size.Width, s.Width) - _part.X), h = Math.Min(Math.Min(_h, _part.Height), Math.Min(_size.Height, s.Height) - _part.Y); if (w > 0 && h > 0) _gpu.Copy(f.Surface, _latest, _part.X, _part.Y, w, h);
                        if (other) { _size = s; pool.Recreate(_gpu.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, s); }
                    }
                }
                _first.Set();
            }
            catch (Exception x) { if (!_over) Log.Write("recording picture: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
        }
        bool Write(bool sound)
        {
            var ok = false; try
            {
                _first.Wait(1500); Directory.CreateDirectory(Path.GetDirectoryName(File)); long heard = 0; using (var wait = new Pause()) using (var e = Encoder.For(_gpu, _w, _h, Fps, Encoder.Bits(_w, _h, Fps * 2), File, sound))
                {
                    void Hear(TimeSpan till) { if (sound) for (TimeSpan at; (at = TimeSpan.FromTicks(heard / Loopback.Align * TimeSpan.TicksPerSecond / Loopback.Rate)) < till; heard += Chunk) e.Sound(_sound.Read(heard, Chunk), at.Ticks); }
                    _clock.Start(); for (long n = 0; ; n = Math.Max(n + 1, (long)(_clock.Elapsed.TotalSeconds * Fps)))        // the next picture, or when the encoder is slow the one for now
                    {
                        var at = TimeSpan.FromTicks(n * TimeSpan.TicksPerSecond / Fps); wait.For(at - _clock.Elapsed); if (_stop && at.Ticks >= Interlocked.Read(ref _stopAt)) break; if (e.Picture((t, slice) => { lock (_lock) _gpu.Copy(_latest, t, slice); }, at.Ticks)) Frames++; Hear(at - TimeSpan.FromMilliseconds(Behind + 20));
                    }
                    if (sound) Thread.Sleep(Behind + 20); Hear(TimeSpan.FromTicks(Interlocked.Read(ref _stopAt))); e.Finish(); ok = true;
                }
            }
            catch (Exception x) { Log.Write("recording failed: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
            finally { Close(); if (!ok) try { if (System.IO.File.Exists(File) && new FileInfo(File).Length == 0) System.IO.File.Delete(File); } catch (IOException) { } }
            return ok;
        }
        public void Stop() { if (_stop) return; Interlocked.Exchange(ref _stopAt, _clock.Elapsed.Ticks); _stop = true; }
        void Close()
        {
            _stop = true; lock (_lock) { if (_over) return; _over = true; } try { _pool.FrameArrived -= Arrived; _session.Dispose(); _pool.Dispose(); } catch (Exception x) { Log.Write("recording end: " + x.GetType().Name); } _clock.Stop(); _sound?.Dispose(); lock (_lock) { _latest.Dispose(); _gpu.Dispose(); }
        }
    }
}
