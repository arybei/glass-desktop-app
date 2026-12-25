using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace GlassDesktop
{
    /// Never log title or artist.
    internal sealed class SongState
    {
        public bool Active, Playing, CanPlayPause, CanNext, CanPrevious, CanSeek; public string Title = "", Artist = "", /* which player */ Source = ""; public ImageSource Cover;
        public TimeSpan Length; public SongClock Clock;
        public TimeSpan PositionAt(DateTime utc) { var p = Clock.At(utc); return p < TimeSpan.Zero ? TimeSpan.Zero : Length > TimeSpan.Zero && p > Length ? Length : p; }
    }
    /// Players report the position only now and then, together with the time it was true. This works out what lies between.
    internal struct SongClock
    {
        TimeSpan _reported, _pos; DateTime _reportedAt, _at; double _rate; bool _playing;
        public TimeSpan At(DateTime utc) => _playing && utc > _at ? _pos + TimeSpan.FromTicks((long)((utc - _at).Ticks * _rate)) : _pos;
        public SongClock Report(TimeSpan position, DateTime at, bool playing, double rate, DateTime now)
        {
            var c = this;
            if (position != _reported || at != _reportedAt) { c._reported = position; c._reportedAt = at; c._pos = position; c._at = at.Year < 2000 || at > now ? now : at; }
            else if (playing != _playing || rate != _rate) { c._pos = At(now); c._at = now; }     // paused or resumed without a new position
            c._playing = playing; c._rate = rate; return c;
        }
        public SongClock Moved(TimeSpan to, DateTime now) { var c = this; c._pos = to; c._at = now; return c; }
    }
    internal interface ISongService
    {
        /// Any thread.
        event Action Changed;
        SongState Current { get; }
        /// Counted: every Start needs one Stop. `timeline` also follows the position, which some players report often; only for an open panel.
        void Start(bool timeline); void Stop(bool timeline);
        void PlayPause(); void Next(); void Previous(); void Seek(TimeSpan to);
    }

    /// Like MediaService, with artist, position and seeking, and shared by everything that shows the song.
    internal sealed class SongService : ISongService
    {
        public static readonly SongService Shared = new SongService();
        readonly Serial _jobs = new Serial("song"); GlobalSystemMediaTransportControlsSessionManager _manager; GlobalSystemMediaTransportControlsSession _session;
        SongState _track = new SongState(); SongClock _clock; TimeSpan _start, _min, _max; int _users, _followers; bool _bound, _following; int _trackQueued, _stateQueued;
        volatile SongState _current = new SongState();
        public SongState Current => _current;
        public event Action Changed;

        public void Start(bool timeline) => _jobs.Post(async () =>
        {
            _users++; if (timeline) _followers++;
            if (!_bound)
            {
                if (_manager == null) _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
                _manager.CurrentSessionChanged += OnSession; _bound = true; await Rebind().ConfigureAwait(false);
            }
            else if (timeline) { Follow(); Publish(); }
        });
        public void Stop(bool timeline) => _jobs.Post(() =>
        {
            _users--; if (timeline) _followers--;
            if (_users == 0 && _bound) { _bound = false; _manager.CurrentSessionChanged -= OnSession; Unbind(); _track = new SongState(); _current = _track; } else Follow();
        });
        public void PlayPause() => _jobs.Post(async () => { var s = _session; if (s != null) await s.TryTogglePlayPauseAsync().AsTask().ConfigureAwait(false); });
        public void Next() => _jobs.Post(async () => { var s = _session; if (s != null) await s.TrySkipNextAsync().AsTask().ConfigureAwait(false); });
        public void Previous() => _jobs.Post(async () => { var s = _session; if (s != null) await s.TrySkipPreviousAsync().AsTask().ConfigureAwait(false); });
        public void Seek(TimeSpan to) => _jobs.Post(async () =>
        {
            var s = _session; if (s == null) return;
            var t = _start + to; if (t > _max) t = _max; if (t < _min) t = _min;
            if (await s.TryChangePlaybackPositionAsync(t.Ticks).AsTask().ConfigureAwait(false)) _clock = _clock.Moved(t - _start, DateTime.UtcNow);
            Publish();      // also after a refusal, so the line goes back to the truth
        });

        void OnSession(GlobalSystemMediaTransportControlsSessionManager m, CurrentSessionChangedEventArgs e) => _jobs.Post(async () => { if (_bound) await Rebind().ConfigureAwait(false); });
        // Players raise these in bursts, so repeats that are still waiting are dropped.
        void OnTrack(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) { if (Interlocked.Exchange(ref _trackQueued, 1) == 0) _jobs.Post(async () => { _trackQueued = 0; if (_bound) { await ReadTrack().ConfigureAwait(false); Publish(); } }); }
        void OnState(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => StateNews();
        void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e) => StateNews();
        void StateNews() { if (Interlocked.Exchange(ref _stateQueued, 1) == 0) _jobs.Post(() => { _stateQueued = 0; if (_bound) Publish(); }); }

        void Follow()
        {
            var on = _followers > 0 && _session != null; if (on == _following || _session == null) return;
            if (on) _session.TimelinePropertiesChanged += OnTimeline; else _session.TimelinePropertiesChanged -= OnTimeline; _following = on;
        }
        void Unbind()
        {
            var s = _session; _session = null; if (s == null) return;
            s.MediaPropertiesChanged -= OnTrack; s.PlaybackInfoChanged -= OnState; if (_following) { s.TimelinePropertiesChanged -= OnTimeline; _following = false; }
        }
        async Task Rebind()
        {
            Unbind(); _track = new SongState(); _clock = new SongClock();
            try
            {
                _session = _manager.GetCurrentSession(); if (_session == null) return;
                _session.MediaPropertiesChanged += OnTrack; _session.PlaybackInfoChanged += OnState; Follow();
                await ReadTrack().ConfigureAwait(false);
            }
            finally { Publish(); }
        }
        async Task ReadTrack()
        {
            if (_session == null) return;
            var p = await _session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            _track = new SongState { Title = p?.Title ?? "", Artist = p?.Artist ?? "", Cover = await Cover(p?.Thumbnail).ConfigureAwait(false) };
        }
        void Publish()
        {
            var s = new SongState { Source = _session?.SourceAppUserModelId ?? "", Title = _track.Title, Artist = _track.Artist, Cover = _track.Cover };
            try
            {
                var p = _session?.GetPlaybackInfo(); if (p == null) return;
                s.Playing = p.PlaybackStatus == Status.Playing;
                s.Active = s.Title.Length > 0 && (s.Playing || p.PlaybackStatus == Status.Paused || p.PlaybackStatus == Status.Changing);     // paused stays, so it can be resumed from here
                var c = p.Controls; s.CanPlayPause = c.IsPlayPauseToggleEnabled || (s.Playing ? c.IsPauseEnabled : c.IsPlayEnabled); s.CanNext = c.IsNextEnabled; s.CanPrevious = c.IsPreviousEnabled;
                var l = _session.GetTimelineProperties(); _start = l.StartTime; _min = l.MinSeekTime; _max = l.MaxSeekTime > l.MinSeekTime ? l.MaxSeekTime : l.EndTime;
                s.Length = l.EndTime - l.StartTime; if (s.Length < TimeSpan.Zero) s.Length = TimeSpan.Zero;
                s.CanSeek = c.IsPlaybackPositionEnabled && s.Length > TimeSpan.Zero;
                _clock = _clock.Report(l.Position - l.StartTime, l.LastUpdatedTime.UtcDateTime, s.Playing, p.PlaybackRate ?? 1, DateTime.UtcNow); s.Clock = _clock;
            }
            finally { _current = s; Changed?.Invoke(); }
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
                    // On the one icon thread, for the reason given in MediaService.
                    return AppCatalog.OnIconThread<ImageSource>(() => { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelHeight = 144; b.StreamSource = m; b.EndInit(); b.Freeze(); return b; });
                }
            }
            catch (Exception x) { Log.Write("song, cover: 0x" + x.HResult.ToString("X8")); return null; }
        }
    }
}
