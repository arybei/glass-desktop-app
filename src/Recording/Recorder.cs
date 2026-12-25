using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;

namespace GlassDesktop
{
    /// Records a monitor, a part of it or a window into an MP4 file, 30 pictures a second, on the graphics card.
    internal sealed class Recorder
    {
        const int Fps = 30, Chunk = Loopback.Rate / 50 * Loopback.Align; const int Behind = 80;      // milliseconds the sound may arrive late
        readonly Gpu _gpu; readonly GraphicsCaptureItem _item; readonly Int32Rect _part; readonly bool _window; readonly int _w, _h; readonly Stopwatch _clock = new Stopwatch(); readonly object _lock = new object(); readonly Queue<Gpu.Texture> _free = new Queue<Gpu.Texture>(); readonly List<Gpu.Texture> _all = new List<Gpu.Texture>();
        Direct3D11CaptureFramePool _pool; GraphicsCaptureSession _session; Gpu.Texture _latest; SizeInt32 _size; Loopback _sound; long _frame = -1, _heard; volatile bool _stop, _over; long _stopAt; readonly ManualResetEventSlim _first = new ManualResetEventSlim();
        public string File { get; } public TimeSpan Length => _clock.Elapsed; public Task<bool> Done { get; private set; } internal int W => _w; internal int H => _h; internal int Frames { get; private set; } internal int Came { get; private set; }

        /// `part` in pixels of the monitor, empty for all of it. Throws when Windows refuses.
        public Recorder(IntPtr window, IntPtr monitor, Int32Rect part, string file, bool sound)
        {
            File = file; _window = window != IntPtr.Zero; _item = Gpu.For(window, monitor); _size = _item.Size; if (part.IsEmpty) part = new Int32Rect(0, 0, _size.Width, _size.Height); _part = part; _w = Math.Max(2, Math.Min(part.Width, _size.Width - part.X) & ~1); _h = Math.Max(2, Math.Min(part.Height, _size.Height - part.Y) & ~1);
            _gpu = new Gpu(); _latest = _gpu.Make(_w, _h); _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_gpu.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size); _pool.FrameArrived += Arrived; _session = _pool.CreateCaptureSession(_item);
            try { _session.IsBorderRequired = false; } catch (Exception) { }        // older Windows, or not allowed: a yellow frame shows then
            _item.Closed += (s, e) => Stop(); _session.StartCapture(); if (sound) _sound = new Loopback(_clock); Done = Task.Run(() => Write(sound));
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
                        int w = Math.Min(_w, Math.Min(_size.Width, s.Width) - _part.X), h = Math.Min(_h, Math.Min(_size.Height, s.Height) - _part.Y); if (w > 0 && h > 0) _gpu.Copy(f.Surface, _latest, _part.X, _part.Y, w, h);
                        if (other) { _size = s; pool.Recreate(_gpu.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, s); }
                    }
                }
                _first.Set();
            }
            catch (Exception x) { if (!_over) Log.Write("recording picture: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
        }
        async Task<bool> Write(bool sound)
        {
            var ok = false; try
            {
                _first.Wait(1500); var v = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)_w, (uint)_h); v.FrameRate.Numerator = Fps; v.FrameRate.Denominator = 1; var video = new VideoStreamDescriptor(v); var audio = sound ? new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(Loopback.Rate, 2, 16)) : null;
                var source = sound ? new MediaStreamSource(video, audio) : new MediaStreamSource(video); source.BufferTime = TimeSpan.Zero; source.IsLive = true; source.Starting += (s, e) => { _clock.Start(); e.Request.SetActualStartPosition(TimeSpan.Zero); }; source.SampleRequested += Wanted;
                var p = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p); p.Video.Width = (uint)_w; p.Video.Height = (uint)_h; p.Video.FrameRate.Numerator = Fps; p.Video.FrameRate.Denominator = 1; p.Video.PixelAspectRatio.Numerator = p.Video.PixelAspectRatio.Denominator = 1; p.Video.Bitrate = (uint)Math.Max(2000000, Math.Min(30000000, (long)_w * _h * 5)); if (!sound) p.Audio = null;
                Directory.CreateDirectory(Path.GetDirectoryName(File)); using (var file = new FileStream(File, FileMode.CreateNew, FileAccess.ReadWrite)) using (var stream = file.AsRandomAccessStream())
                {
                    var t = new MediaTranscoder { HardwareAccelerationEnabled = true }; var ready = await t.PrepareMediaStreamSourceTranscodeAsync(source, stream, p).AsTask().ConfigureAwait(false); if (!ready.CanTranscode) { Log.Write("recording refused: " + ready.FailureReason); return false; }
                    await ready.TranscodeAsync().AsTask().ConfigureAwait(false); ok = true;
                }
            }
            catch (Exception x) { Log.Write("recording failed: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
            finally { Close(); if (!ok) try { if (System.IO.File.Exists(File) && new FileInfo(File).Length == 0) System.IO.File.Delete(File); } catch (IOException) { } }
            return ok;
        }
        async void Wanted(MediaStreamSource s, MediaStreamSourceSampleRequestedEventArgs e)
        {
            var r = e.Request; var wait = r.GetDeferral(); try
            {
                if (r.StreamDescriptor is VideoStreamDescriptor)
                {
                    // The next picture, or when the encoder is slow the one for now.
                    var next = Math.Max(_frame + 1, (long)(_clock.Elapsed.TotalSeconds * Fps)); if (_frame < 0) next = 0; var at = TimeSpan.FromTicks(next * TimeSpan.TicksPerSecond / Fps); var left = at - _clock.Elapsed; if (left > TimeSpan.Zero) await Task.Delay(left).ConfigureAwait(false);
                    if (_stop && at.Ticks >= Interlocked.Read(ref _stopAt)) return; _frame = next; Gpu.Texture t = null; lock (_lock) { if (_over) return; if (_free.Count > 0) t = _free.Dequeue(); else { t = _gpu.Make(_w, _h); _all.Add(t); } _gpu.Copy(_latest, t); }
                    var one = MediaStreamSample.CreateFromDirect3D11Surface(t.Surface, at); one.Duration = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / Fps); one.Processed += (a, b) => { lock (_lock) if (!_over) _free.Enqueue(t); }; Frames++; r.Sample = one;
                }
                else
                {
                    var from = _heard; var at = TimeSpan.FromTicks(from / Loopback.Align * TimeSpan.TicksPerSecond / Loopback.Rate); if (_stop && at.Ticks >= Interlocked.Read(ref _stopAt)) return; var ready = at + TimeSpan.FromMilliseconds(20 + Behind) - _clock.Elapsed; if (ready > TimeSpan.Zero) await Task.Delay(ready).ConfigureAwait(false);
                    var b = _sound.Read(from, Chunk); _heard += Chunk; var one = MediaStreamSample.CreateFromBuffer(b.AsBuffer(), at); one.Duration = TimeSpan.FromMilliseconds(20); r.Sample = one;
                }
            }
            catch (Exception x) { if (!_over) Log.Write("recording sample: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
            finally { wait.Complete(); }
        }
        public void Stop() { if (_stop) return; Interlocked.Exchange(ref _stopAt, _clock.Elapsed.Ticks); _stop = true; }
        void Close()
        {
            _stop = true; lock (_lock) { if (_over) return; _over = true; } try { _pool.FrameArrived -= Arrived; _session.Dispose(); _pool.Dispose(); } catch (Exception x) { Log.Write("recording end: " + x.GetType().Name); } _clock.Stop(); _sound?.Dispose(); lock (_lock) { _latest.Dispose(); foreach (var t in _all) t.Dispose(); _gpu.Dispose(); }
        }
    }
}
