using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace GlassDesktop
{
    internal sealed class RemoteState
    {
        /// Ready: the control inside the app was found. Runs without Ready: its window has not been drawn yet.
        public bool SpotifyRuns, SpotifyReady, DiscordRuns, DiscordReady, Muted, Deafened; public int SpotifyLevel;
    }
    internal interface IRemoteService : IPanelService { event Action<RemoteState> Changed; void SetSpotify(int percent); void SetDiscordMuted(bool on); void SetDiscordDeafened(bool on); }

    /// The volume slider inside Spotify and the Mute and Deafen buttons inside Discord, used through the accessibility interface of
    /// Windows, as a screen reader would. Nothing else in those windows is read: they hold private things. No names are ever logged.
    internal sealed class RemoteService : IRemoteService
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, int what);

        static readonly Condition Sliders = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider);
        static readonly Condition Toggles = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.IsTogglePatternAvailableProperty, true));
        readonly Serial _jobs = new Serial("remote"); readonly Timer _timer; int _reading, _misses, _skip; bool _live;
        IntPtr _spotifyWindow, _discordWindow; RangeValuePattern _spotify; TogglePattern _mute, _deafen; readonly object _lock = new object(); int _wanted = -1; bool _setting;
        public event Action<RemoteState> Changed;
        readonly bool _useSpotify, _useDiscord;
        /// Looking for an app costs time, so each panel asks only for the one it shows.
        public RemoteService(bool spotify = true, bool discord = true) { _useSpotify = spotify; _useDiscord = discord; _timer = new Timer(_ => Read()); }

        void Read() { if (Interlocked.Exchange(ref _reading, 1) == 0) _jobs.Post(() => { _reading = 0; Publish(); }); }
        // Asking once at start makes both apps build their accessibility tree, which takes them a moment.
        public void Refresh() => Read();
        public void Start() { _live = true; _misses = _skip = 0; _timer.Change(0, 1000); }
        public void Stop() { _live = false; _timer.Change(Timeout.Infinite, Timeout.Infinite); }

        /// Spotify's slider moves in steps of ten.
        internal static int Snap(int percent) => (int)Math.Round(Math.Max(0, Math.Min(100, percent)) / 10.0) * 10;
        public void SetSpotify(int percent)
        {
            lock (_lock) { _wanted = Snap(percent); if (_setting) return; _setting = true; }
            _jobs.Post(async () =>
            {
                try
                {
                    // Spotify ignores a change that comes while it still handles the one before, so wait until each has arrived.
                    // Each change can make its window flash up for a moment: during a drag, wait for the hand to slow down.
                    for (int seen = -1, n = 0; n < 8; n++) { lock (_lock) { if (_wanted == seen) break; seen = _wanted; } await Task.Delay(110).ConfigureAwait(false); }
                    for (var tries = 0; tries < 6; tries++)
                    {
                        int p; lock (_lock) p = _wanted; if (_spotify == null) FindSpotify(new RemoteState()); if (_spotify == null) break;
                        if (Level() != p) { StayInFront.Begin(_spotifyWindow); _spotify.SetValue(p / 100.0); for (var i = 0; i < 8 && Level() != p; i++) await Task.Delay(60).ConfigureAwait(false); await Task.Delay(120).ConfigureAwait(false); }
                        lock (_lock) if (_wanted == p && Level() == p) break;
                    }
                }
                finally { StayInFront.End(); lock (_lock) { _setting = false; _wanted = -1; } Publish(); }
            });
        }
        int Level() => (int)Math.Round(_spotify.Current.Value * 100);
        public void SetDiscordMuted(bool on) => Press(() => _mute, on);
        public void SetDiscordDeafened(bool on) => Press(() => _deafen, on);
        void Press(Func<TogglePattern> button, bool on) => _jobs.Post(async () =>
        {
            if (button() == null) FindDiscord(new RemoteState()); var b = button();
            // Compare first: pressing blindly would do the opposite when it was changed in Discord a moment ago.
            if (b != null && (b.Current.ToggleState == ToggleState.On) != on) { StayInFront.Begin(_discordWindow); try { b.Toggle(); await Task.Delay(250).ConfigureAwait(false); } finally { StayInFront.End(); } }
            Publish();
        });

        internal static List<AutomationElement> Windows(string process, out bool runs)
        {
            var ids = new HashSet<int>(); foreach (var p in Process.GetProcessesByName(process)) { ids.Add(p.Id); p.Dispose(); }
            runs = ids.Count > 0; var found = new List<AutomationElement>(); if (!runs) return found;
            var handles = new List<IntPtr>(); EnumWindows((h, l) => { int pid; GetWindowThreadProcessId(h, out pid); if (ids.Contains(pid) && GetWindow(h, 4) == IntPtr.Zero) { var s = new StringBuilder(64); GetClassName(h, s, 64); if (s.ToString() == "Chrome_WidgetWin_1") handles.Add(h); } return true; }, IntPtr.Zero);
            foreach (var h in handles) try { found.Add(AutomationElement.FromHandle(h)); } catch (Exception) { }
            return found;
        }
        void FindSpotify(RemoteState s)
        {
            _spotify = null; foreach (var w in Windows("Spotify", out s.SpotifyRuns)) foreach (AutomationElement e in w.FindAll(TreeScope.Descendants, Sliders))
            {
                object o; if (!e.TryGetCurrentPattern(RangeValuePattern.Pattern, out o)) continue;
                var p = (RangeValuePattern)o; if (p.Current.Minimum == 0 && p.Current.Maximum == 1) { _spotify = p; _spotifyWindow = (IntPtr)w.Current.NativeWindowHandle; return; }      // the only slider that goes from 0 to 1; its name depends on the language
            }
        }
        void FindDiscord(RemoteState s)
        {
            _mute = _deafen = null;
            foreach (var process in new[] { "Discord", "DiscordPTB", "DiscordCanary" })
            {
                bool runs; var windows = Windows(process, out runs); s.DiscordRuns |= runs;
                foreach (var w in windows)
                {
                    var found = w.FindAll(TreeScope.Descendants, Toggles).Cast<AutomationElement>().Where(e => e.Current.ClassName.Contains("audioButton")).Take(2).ToList();
                    if (found.Count == 2) { _discordWindow = (IntPtr)w.Current.NativeWindowHandle; _mute = (TogglePattern)found[0].GetCurrentPattern(TogglePattern.Pattern); _deafen = (TogglePattern)found[1].GetCurrentPattern(TogglePattern.Pattern); return; }
                }
            }
        }
        void Publish()
        {
            var s = new RemoteState();
            // Searching the tree costs far more than reading a control already found, so only do it now and then when nothing turns up.
            var search = _skip-- <= 0; int wanted; lock (_lock) wanted = _wanted;
            try { if (_spotify != null) { s.SpotifyLevel = Level(); s.SpotifyRuns = true; } } catch (Exception) { _spotify = null; }
            try { if (_mute != null) { s.Muted = _mute.Current.ToggleState == ToggleState.On; s.Deafened = _deafen.Current.ToggleState == ToggleState.On; s.DiscordRuns = true; } } catch (Exception) { _mute = _deafen = null; }
            if (_useSpotify && _spotify == null) { if (search) { FindSpotify(s); _runsS = s.SpotifyRuns; if (_spotify != null) s.SpotifyLevel = Level(); } else s.SpotifyRuns = _runsS; }
            if (_useDiscord && _mute == null) { if (search) { FindDiscord(s); _runsD = s.DiscordRuns; if (_mute != null) { s.Muted = _mute.Current.ToggleState == ToggleState.On; s.Deafened = _deafen.Current.ToggleState == ToggleState.On; } } else s.DiscordRuns = _runsD; }
            if (search && (_useSpotify && _spotify == null || _useDiscord && _mute == null)) _skip = ++_misses > 3 ? 5 : 0;
            s.SpotifyReady = _spotify != null; s.DiscordReady = _mute != null; if (wanted >= 0) s.SpotifyLevel = wanted;
            Changed?.Invoke(s);
        }
        bool _runsS, _runsD;
    }
}
