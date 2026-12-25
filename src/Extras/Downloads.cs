using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GlassDesktop
{
    /// Sees browsers downloading: they write under a temporary name and rename the file when it is complete. Events come on any thread.
    internal sealed class Downloads : IDisposable
    {
        static readonly string[] Unfinished = { ".crdownload", ".part", ".opdownload" }; readonly HashSet<string> _open = new HashSet<string>(StringComparer.OrdinalIgnoreCase); FileSystemWatcher _w;
        public static string Folder { get; } = Shell.KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B"));
        public event Action<bool> Busy; public event Action<string> Finished;
        public Downloads()
        {
            if (Folder == null || !Directory.Exists(Folder)) return;
            try
            {
                _w = new FileSystemWatcher(Folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite }; _w.Created += (s, e) => Seen(e.FullPath); _w.Changed += (s, e) => Seen(e.FullPath); _w.Deleted += (s, e) => Gone(e.FullPath);
                _w.Renamed += (s, e) => { var was = Is(e.OldFullPath); Gone(e.OldFullPath); if (Is(e.FullPath)) Seen(e.FullPath); else if (was) Finished?.Invoke(e.FullPath); }; _w.EnableRaisingEvents = true;
            }
            catch (Exception x) { Log.Write("downloads not watched: " + x.GetType().Name); }
        }
        static bool Is(string p) => Unfinished.Any(x => p.EndsWith(x, StringComparison.OrdinalIgnoreCase));
        void Seen(string p) { if (!Is(p)) return; bool first; lock (_open) { if (!File.Exists(p)) return; first = _open.Add(p) && _open.Count == 1; } if (first) Busy?.Invoke(true); }
        void Gone(string p) { bool last; lock (_open) last = _open.Remove(p) && _open.Count == 0; if (last) Busy?.Invoke(false); }
        public void Dispose() { _w?.Dispose(); _w = null; }
    }

    /// Turning the wheel over an icon in the dock changes the volume of that app alone. UI thread.
    internal sealed class DockVolume
    {
        readonly MixService _mix = new MixService(); readonly RemoteService _spotify = new RemoteService(true, false); readonly System.Windows.Threading.Dispatcher _ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        MixState _state; RemoteState _far; int _read, _steps; string _exe, _name; Action<string> _tell; bool _asked;
        public DockVolume() { _mix.Changed += s => _ui.BeginInvoke(new Action(() => { _state = s; Arrived(); })); _spotify.Changed += s => _ui.BeginInvoke(new Action(() => { _far = s; if (_exe != null && IsSpotify(_exe)) Arrived(); })); }
        static bool IsSpotify(string exe) => string.Equals(Path.GetFileNameWithoutExtension(exe), "Spotify", StringComparison.OrdinalIgnoreCase);
        public void Turn(string exe, string name, int steps, Action<string> tell)
        {
            if (exe == null) return; if (exe != _exe) { _exe = exe; _steps = 0; _read = Environment.TickCount - 100000; } _name = name; _tell = tell; _steps += steps;
            if (unchecked(Environment.TickCount - _read) < 2500) { Act(); return; } if (_asked) return; _asked = true; if (IsSpotify(exe)) _spotify.Refresh(); else _mix.Refresh();
        }
        void Arrived() { if (!_asked) return; _asked = false; _read = Environment.TickCount; Act(); }
        void Act()
        {
            if (_steps == 0 || _exe == null) return; _read = Environment.TickCount; var n = _steps; _steps = 0;
            if (IsSpotify(_exe) && _far != null && _far.SpotifyReady) { var to = Math.Max(0, Math.Min(100, _far.SpotifyLevel + 10 * Math.Sign(n))); if (to != _far.SpotifyLevel) { _far.SpotifyLevel = to; _spotify.SetSpotify(to); } _tell(_name + " " + to + "%"); return; }
            var a = _state?.Apps.FirstOrDefault(x => string.Equals(x.Key, _exe, StringComparison.OrdinalIgnoreCase)); if (a == null) { _tell(_name + " makes no sound now"); return; }
            var v = Math.Max(0, Math.Min(100, (a.Muted ? 0 : a.Level) + 5 * n)); a.Level = v; a.Muted = false; _mix.SetAppLevel(a.Key, v); _tell(_name + " " + v + "%");
        }
    }
}
