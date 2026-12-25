using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace GlassDesktop
{
    /// What is playing, through the Windows media session API (the one behind the volume flyout).
    internal sealed class MediaService : IMediaService
    {
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem { void BindToHandler(IntPtr bc, ref Guid h, ref Guid i, out IntPtr p); void GetParent(out IShellItem p); void GetDisplayName(uint kind, out IntPtr name); }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid iid, out IShellItem item);

        readonly Serial _jobs = new Serial("media"); GlobalSystemMediaTransportControlsSessionManager _manager; GlobalSystemMediaTransportControlsSession _session;
        MediaInfo _track = new MediaInfo(); string _appId, _appName = ""; bool _live; int _trackQueued, _stateQueued;
        public event Action<MediaInfo> Changed;

        public void Refresh() => _jobs.Post(async () => { if (!_live) { await Rebind().ConfigureAwait(false); _session = null; } });
        public void Start() => _jobs.Post(async () =>
        {
            if (_live) return;
            _live = true;
            await Manager().ConfigureAwait(false);
            _manager.CurrentSessionChanged += OnSession;
            await Rebind().ConfigureAwait(false);
        });
        public void Stop() => _jobs.Post(() =>
        {
            if (!_live) return;
            _live = false; Unbind();
            if (_manager != null) _manager.CurrentSessionChanged -= OnSession;
        });
        public void PlayPause() => _jobs.Post(async () => { var s = _session; if (s != null) await s.TryTogglePlayPauseAsync().AsTask().ConfigureAwait(false); PublishState(); });
        public void Next() => _jobs.Post(async () => { var s = _session; if (s != null) await s.TrySkipNextAsync().AsTask().ConfigureAwait(false); });

        public void Previous() => _jobs.Post(async () => { var s = _session; if (s != null) await s.TrySkipPreviousAsync().AsTask().ConfigureAwait(false); });

        async Task Manager() { if (_manager == null) _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false); }
        void OnSession(GlobalSystemMediaTransportControlsSessionManager m, CurrentSessionChangedEventArgs e) => _jobs.Post(async () => { if (_live) await Rebind().ConfigureAwait(false); });
        // Players raise these in bursts, so repeats that are still waiting are dropped.
        void OnTrack(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e)
        {
            if (Interlocked.Exchange(ref _trackQueued, 1) == 0) _jobs.Post(async () => { _trackQueued = 0; if (_live) { await ReadTrack().ConfigureAwait(false); PublishState(); } });
        }
        void OnState(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e)
        {
            if (Interlocked.Exchange(ref _stateQueued, 1) == 0) _jobs.Post(() => { _stateQueued = 0; if (_live) PublishState(); });
        }
        void Unbind()
        {
            var s = _session; _session = null;
            if (s != null) { s.MediaPropertiesChanged -= OnTrack; s.PlaybackInfoChanged -= OnState; }
        }
        async Task Rebind()
        {
            Unbind(); _track = new MediaInfo();
            try
            {
                await Manager().ConfigureAwait(false);
                _session = _manager.GetCurrentSession();
                if (_session != null && _live) { _session.MediaPropertiesChanged += OnTrack; _session.PlaybackInfoChanged += OnState; }
                await ReadTrack().ConfigureAwait(false);
            }
            finally { PublishState(); }
        }
        async Task ReadTrack()
        {
            if (_session == null) return;
            var p = await _session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            var app = AppName(_session.SourceAppUserModelId); var artist = p?.Artist ?? "";
            _track = new MediaInfo { Title = p?.Title ?? "", Source = app.Length == 0 ? artist : artist.Length == 0 ? app : app + ", " + artist, Cover = await Cover(p?.Thumbnail).ConfigureAwait(false) };
        }
        void PublishState()
        {
            var t = _track; var s = new MediaInfo { Title = t.Title, Source = t.Source, Cover = t.Cover };
            try
            {
                var p = _session?.GetPlaybackInfo();
                if (p != null)
                {
                    s.Playing = p.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    // Paused media stays so it can be resumed from here; stopped and closed sessions go away.
                    s.Active = s.Title.Length > 0 && (s.Playing || p.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused || p.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing);
                    var c = p.Controls; s.CanPlayPause = c.IsPlayPauseToggleEnabled || (s.Playing ? c.IsPauseEnabled : c.IsPlayEnabled); s.CanNext = c.IsNextEnabled; s.CanPrevious = c.IsPreviousEnabled;
                }
            }
            finally { Changed?.Invoke(s); }
        }
        static async Task<ImageSource> Cover(IRandomAccessStreamReference r)
        {
            if (r == null) return null;
            try
            {
                using (var s = await r.OpenReadAsync().AsTask().ConfigureAwait(false))
                using (var m = new MemoryStream())
                {
                    await s.AsStreamForRead().CopyToAsync(m).ConfigureAwait(false); m.Position = 0;
                    // Always on the one icon thread: WPF images leave a hidden window class behind on every thread that makes one.
                    return AppCatalog.OnIconThread<ImageSource>(() => { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelHeight = 144; b.StreamSource = m; b.EndInit(); b.Freeze(); return b; });
                }
            }
            catch (Exception x) { Log.Write("quick panel, cover: 0x" + x.HResult.ToString("X8")); return null; }
        }
        string AppName(string id)
        {
            if (id == _appId) return _appName;
            _appId = id; _appName = "";
            if (string.IsNullOrEmpty(id)) return "";
            IShellItem item; var iid = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName("shell:AppsFolder\\" + id, IntPtr.Zero, ref iid, out item) == 0 && item != null)
            {
                IntPtr s; item.GetDisplayName(0, out s);
                try { _appName = Marshal.PtrToStringUni(s) ?? ""; } finally { Marshal.FreeCoTaskMem(s); }
            }
            else if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) _appName = Path.GetFileNameWithoutExtension(id);
            return _appName;
        }
    }
}
