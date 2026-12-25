using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace GlassDesktop
{
    // What the panel needs from Windows. The real versions are in AudioService, RadioService and MediaService; tests use fakes.
    // Changed may be raised on any thread. Every call returns at once and does its work in the background.

    internal sealed class VolumeState { public bool Available, Muted; public int Level; public string Device = "", DeviceFull = ""; }
    internal enum RadioId { WiFi, Bluetooth }
    internal sealed class RadioInfo { public bool Available, On; /* Network name when connected. Never log it. */ public string Detail; }
    internal sealed class MediaInfo { public bool Active, Playing, CanPlayPause, CanNext, CanPrevious; public string Title = "", Source = ""; public ImageSource Cover; }

    internal interface IPanelService
    {
        /// Reads once and raises Changed, without subscribing to anything.
        void Refresh();
        /// Reads, then keeps raising Changed until Stop.
        void Start();
        void Stop();
    }
    internal interface IVolumeService : IPanelService { event Action<VolumeState> Changed; void SetLevel(int percent); void SetMuted(bool muted); }
    internal interface IRadioService : IPanelService { event Action<RadioId, RadioInfo> Changed; void Set(RadioId id, bool on); }
    internal interface IMediaService : IPanelService { event Action<MediaInfo> Changed; void PlayPause(); void Next(); void Previous(); }

    /// Runs jobs one after another on the thread pool (MTA, so COM objects can be shared between jobs).
    internal sealed class Serial
    {
        readonly object _lock = new object(); readonly string _name; Task _tail = Task.CompletedTask;
        public Serial(string name) { _name = name; }
        public void Post(Action job) => Post(() => { job(); return Task.CompletedTask; });
        public void Post(Func<Task> job)
        {
            lock (_lock) _tail = _tail.ContinueWith(_ => Run(job), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
        async Task Run(Func<Task> job)
        {
            // Type and code only: messages could carry device, network or track names.
            // A hung player must not block everything behind it.
            try { var t = job(); if (await Task.WhenAny(t, Task.Delay(8000)).ConfigureAwait(false) != t) { Log.Write("quick panel, " + _name + ": timed out"); return; } await t.ConfigureAwait(false); } catch (Exception x) { Log.Write("quick panel, " + _name + ": " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
        }
    }
}
