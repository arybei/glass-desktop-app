using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// "Save the last 30 seconds." Always the whole screen the user chose, never a game or a window. UI thread.
    internal static class Clips
    {
        public const string Icon = "M4 7a2 2 0 0 1 2 -2h12a2 2 0 0 1 2 2v10a2 2 0 0 1 -2 2h-12a2 2 0 0 1 -2 -2zM10 9l5 3l-5 3z"; public static readonly int[] Lengths = { 15, 30, 60, 120 };
        static readonly List<Replay> All = new List<Replay>(); static string _made = ""; static int _fails; static DateTime _since; static Dispatcher _ui; static DispatcherTimer _again; static bool _busy;
        /// Nothing more gets into the clip. / File, or null when it failed.
        public static event Action Caught; public static event Action<string> Finished; public static bool On => All.Count > 0;
        static string Key(Settings s) => !s.Clips ? "" : s.ClipSeconds + "|" + s.ClipScreen + "|" + s.ClipFps + "|" + s.RecordSound + "|" + s.ClipMic + "|" + string.Join(",", Native.Monitors().Select(m => m.ToString()));
        /// After every change of the settings or the monitors.
        public static void Follow()
        {
            if (_ui == null) { _ui = Dispatcher.CurrentDispatcher; Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (o, e) => _ui.BeginInvoke(new Action(() => Later(2))); }
            var s = Settings.Current; var key = Key(s); if (key == _made || _busy) return; End(); _made = key; if (key == "") return; _again?.Stop();
            var monitors = Native.Monitors(); int n; var want = s.ClipScreen == "all" ? monitors.ToList() : new List<IntPtr> { int.TryParse(s.ClipScreen, out n) && n > 0 && n < monitors.Count ? monitors[n] : monitors[0] }; _since = DateTime.UtcNow;
            foreach (var m in want) try { var r = new Replay(m, Math.Max(5, Math.Min(300, s.ClipSeconds)), s.ClipFps == 30 ? 30 : 60, s.RecordSound, s.ClipMic); r.Broke += () => _ui.BeginInvoke(new Action(() => { if (All.Contains(r)) Fail(); })); All.Add(r); } catch (Exception x) { Log.Write("clips not started: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); Fail(); break; }
        }
        /// Tries again, each time a little later; after a while without trouble it counts from the start.
        static void Fail() { if ((DateTime.UtcNow - _since).TotalMinutes > 2) _fails = 0; End(); Later(Math.Min(300, 3 << Math.Min(7, _fails++))); }
        static void Later(int seconds) { if (_again == null) { _again = new DispatcherTimer(); _again.Tick += (s, e) => { _again.Stop(); Follow(); }; } _again.Interval = TimeSpan.FromSeconds(seconds); _again.Stop(); _again.Start(); }
        static void End() { foreach (var r in All) r.Dispose(); All.Clear(); _made = ""; }
        public static void Stop() { _again?.Stop(); End(); }
        /// With several screens recorded, the one with the pointer.
        public static async void Save()
        {
            if (_busy || All.Count == 0) return; _busy = true; Native.POINT p; Native.GetCursorPos(out p); var on = Native.MonitorFromPoint(p, 2); var one = All.FirstOrDefault(r => r.Monitor == on) ?? All[0]; string file = null;
            try { file = FreeName(); if (!await one.Save(file, () => _ui.BeginInvoke(new Action(() => Caught?.Invoke())))) file = null; } catch (Exception x) { Log.Write("clip failed: " + x.GetType().Name); file = null; }
            _busy = false; Finished?.Invoke(file); Follow();
        }
        static string FreeName()
        {
            var dir = Path.Combine(Shell.KnownFolder(new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC")) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Gloop clips"); Directory.CreateDirectory(dir);
            var name = "Clip " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture); var f = Path.Combine(dir, name + ".mp4"); for (var n = 2; File.Exists(f); n++) f = Path.Combine(dir, name + " (" + n + ").mp4"); return f;
        }
    }
}
