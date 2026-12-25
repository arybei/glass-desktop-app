using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// One key: J7, Axiom and Discord go to their places and every other app is silent. The key again gives the sound back. The places are the
    /// workspace called "Trading", which can be changed like any other. UI thread.
    internal static class TradingMode
    {
        internal const string Name = "Trading"; static MixService _mix; static DispatcherTimer _again; static readonly HashSet<string> Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); static List<string> _keep = new List<string>();
        public static bool On { get; private set; } public static Action<Workspace> Open; public static Action<bool> Turned;
        static MixService Mix { get { if (_mix == null) { var ui = Dispatcher.CurrentDispatcher; _mix = new MixService(); _mix.Changed += s => ui.BeginInvoke(new Action(() => Hush(s))); } return _mix; } }
        /// After a start: whatever the last run left silent.
        public static void Begin() { if ((Settings.Current.TradingMuted?.Count ?? 0) > 0) Loud(); }
        public static void Toggle()
        {
            if (On) { Off(); return; } var w = Workspaces.All.FirstOrDefault(x => string.Equals(x.Name, Name, StringComparison.CurrentCultureIgnoreCase)); if (w == null) { w = Make(); Settings.Current.Workspaces = Workspaces.All.Concat(new[] { w }).ToList(); Settings.Apply(); }
            Find(w); On = true; Seen.Clear(); _keep = w.Windows.Select(x => AppCatalog.Find(x.App)?.ExePath ?? x.App).ToList(); Open(w); Mix.Refresh();
            if (_again == null) { _again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; _again.Tick += (s, e) => Mix.Refresh(); } _again.Start(); Turned?.Invoke(true);
        }
        static void Off() { On = false; _again?.Stop(); Loud(); Turned?.Invoke(false); }
        static void Loud() { foreach (var k in Settings.Current.TradingMuted ?? new List<string>()) Mix.SetAppMuted(k, false); Settings.Current.TradingMuted = null; Settings.Apply(); }
        public static void Stop() { if (!On) return; On = false; _again?.Stop(); Loud(); System.Threading.Thread.Sleep(300); }
        /// Each app once: whoever turns one back on meant it.
        static void Hush(MixState s)
        {
            if (!On) return; var l = Settings.Current.TradingMuted ?? new List<string>(); var more = false;
            foreach (var a in s.Apps) { if (a.Key.IndexOf('\\') < 0 || a.Muted || Stays(a.Key) || !Seen.Add(a.Key)) continue; Mix.SetAppMuted(a.Key, true); if (!l.Contains(a.Key)) l.Add(a.Key); more = true; } if (more) { Settings.Current.TradingMuted = l; Settings.Apply(); }
        }
        static bool Stays(string exe) => WorkspaceMath.IsBrowser(exe) || string.Equals(Path.GetFileNameWithoutExtension(exe), "Discord", StringComparison.OrdinalIgnoreCase) || _keep.Contains(exe, StringComparer.OrdinalIgnoreCase);

        static string Word(string page) => page.IndexOf("j7tracker", StringComparison.OrdinalIgnoreCase) >= 0 ? "j7" : page.IndexOf("axiom.trade", StringComparison.OrdinalIgnoreCase) >= 0 ? "axiom" : null;
        static WinInfo Showing(string word) => WindowTracker.Windows.FirstOrDefault(w => WorkspaceMath.IsBrowser(w.ExePath) && (w.Title ?? "").IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
        /// Their titles change with every coin, so the open window is looked for by its site's name each time.
        static void Find(Workspace w) { foreach (var x in w.Windows) { var word = Word(x.Page ?? ""); if (word == null) continue; var open = Showing(word); if (open == null) continue; x.App = open.AppId; x.Name = open.AppName; x.Marks = WorkspaceMath.Marks(open.Title); } }
        static Workspace Make()
        {
            var w = new Workspace { Name = Name }; var screens = WindowZones.Screens(); var main = screens[0]; var z = main.Zones.Length > 1 ? main.Zones : ZoneMath.Split(main.Work, new[] { .25, .75 });
            void Add(string app, string name, string page, WindowZones.Screen s, Native.RECT r) { var e = new WorkspaceWindow { App = app, Name = name, Page = page, Device = s.Device, Screen = s.Number, Marks = WorkspaceMath.Marks(Word(page)) }; WorkspaceMath.Place(e, r, s.Work); w.Windows.Add(e); }
            var open = WindowTracker.Windows.FirstOrDefault(x => WorkspaceMath.IsBrowser(x.ExePath)); var known = AppCatalog.All.FirstOrDefault(a => WorkspaceMath.IsBrowser(a.ExePath)); var browser = open?.AppId ?? known?.Id; var called = open?.AppName ?? known?.Name;
            if (browser != null) { Add(browser, called, "https://axiom.trade/pulse", main, ZoneMath.Join(z[1], z[z.Length - 1])); Add(browser, called, "https://j7tracker.io", main, z[0]); }
            var d = AppCatalog.All.FirstOrDefault(a => a.Name == "Discord"); var there = WindowTracker.Windows.FirstOrDefault(x => x.AppName == "Discord"); var id = there?.AppId ?? d?.Id; if (id != null) { var s = screens.Count > 1 ? screens[1] : main; Add(id, "Discord", "", s, screens.Count > 1 ? s.Zones[s.Zones.Length - 1] : z[z.Length - 1]); }
            return w;
        }
    }
}
