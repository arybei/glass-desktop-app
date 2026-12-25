using System;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// What happens when a new song starts: the history, the heart and the island. UI thread.
    internal static class SongWatch
    {
        static readonly Dispatcher Ui_ = Dispatcher.CurrentDispatcher; static bool _on, _first; static string _key; static DispatcherTimer _wait; public static Island Island; public static Action Open;
        public static void Follow()
        {
            var s = Settings.Current; var on = !GameMode.Active && (s.Island || s.KeepSongs || s.SongLike && s.TopBarSong); if (on == _on) return; _on = on;
            if (on) { _first = true; _key = null; SongService.Shared.Changed += Came; SongService.Shared.Start(false); Look(); } else End();
        }
        public static void Stop() { if (_on) { _on = false; End(); } }
        static void End() { _wait?.Stop(); SongService.Shared.Changed -= Came; SongService.Shared.Stop(false); }
        static void Came() => Ui_.BeginInvoke(new Action(Look));
        static void Look()
        {
            if (!_on) return; var s = SongService.Shared.Current; if (!s.Active) return; SongHistory.Note(s); var key = LyricsService.Key(s); if (key == _key || s.Title.Length == 0) return; _key = key; var quiet = _first; _first = false; SpotifyLike.Shared.Forget();
            // The cover and Spotify's own window follow the title a moment later.
            _wait?.Stop(); var t = _wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) }; t.Tick += (o, e) =>
            {
                t.Stop(); var now = SongService.Shared.Current; if (LyricsService.Key(now) != key) return; if (Settings.Current.SongLike && SongPanel.FromSpotify(now)) SpotifyLike.Shared.Look();
                if (!quiet && now.Playing) Island?.Tell(GlassDesktop.Island.Cover(now.Cover), now.Title, now.Artist, Open);
            }; t.Start();
        }
    }
}
