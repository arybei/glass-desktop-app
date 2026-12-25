using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Automation;

namespace GlassDesktop
{
    /// The lyrics view inside Spotify, read through the accessibility interface of Windows, as a screen reader would. It is only there while the
    /// user has it open in Spotify. Spotify does not say which line is being sung, but keeps that one in the middle. Kept in memory only, never logged.
    internal sealed class SpotifyWords
    {
        public static readonly SpotifyWords Shared = new SpotifyWords();
        /// Live lyrics, or null while Spotify shows none. Now is the line being sung, or -1 when that can't be told.
        public Lyrics Lines { get; private set; }
        public int Now { get; private set; } = -1;
        /// Spotify has a Lyrics button that can be pressed.
        public bool CanOpen { get; private set; }
        /// Any thread.
        public event Action Changed;

        // Its button has no other mark than its name, which depends on the language.
        static readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Lyrics", "Songtext", "Songtexte", "Låttexter", "Låttext", "Paroles", "Letra", "Letras", "Testi", "Testo", "Songtekst", "Songteksten", "Sangtekst", "Sanoitukset", "Tekst", "Teksty", "Tekst utworu" };
        static readonly Condition Texts = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text);
        static readonly Condition Toggles = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.IsTogglePatternAvailableProperty, true));
        readonly Serial _jobs = new Serial("spotify lyrics"); readonly Timer _timer; readonly object _lock = new object(); int _users, _reading, _next; AutomationElement _list, _view;
        SpotifyWords() { _timer = new Timer(_ => { if (GameMode.Active || Interlocked.Exchange(ref _reading, 1) != 0) return; _jobs.Post(() => { try { Read(); } finally { _reading = 0; } }); }); }

        /// Counted: every Start needs one Stop.
        public void Start() { lock (_lock) if (++_users == 1) { _next = Environment.TickCount; _timer.Change(0, 300); } }
        public void Stop() { lock (_lock) if (--_users == 0) { _timer.Change(Timeout.Infinite, Timeout.Infinite); _jobs.Post(() => { _list = null; Tell(null, -1, CanOpen); }); } }
        /// Presses the button in Spotify, if its lyrics are not open already.
        public void Open() => _jobs.Post(async () =>
        {
            IntPtr window; var b = Button(out window); if (b == null) return; var t = (TogglePattern)b.GetCurrentPattern(TogglePattern.Pattern);
            if (t.Current.ToggleState == ToggleState.Off) { StayInFront.Begin(window); try { t.Toggle(); await System.Threading.Tasks.Task.Delay(500).ConfigureAwait(false); } finally { StayInFront.End(); } }
            _next = Environment.TickCount;
        });

        static AutomationElement Button(out IntPtr window)
        {
            bool runs; window = IntPtr.Zero;
            foreach (var w in RemoteService.Windows("Spotify", out runs)) foreach (AutomationElement b in w.FindAll(TreeScope.Descendants, Toggles)) if (Names.Contains(b.Current.Name) && b.Current.IsEnabled) { window = (IntPtr)w.Current.NativeWindowHandle; return b; }
            return null;
        }
        void Read()
        {
            if (_list != null) try { Follow(); return; } catch (Exception) { _list = null; }
            if (unchecked(Environment.TickCount - _next) < 0) { if (Lines != null) Tell(null, -1, CanOpen); return; }
            _next = unchecked(Environment.TickCount + 2000); IntPtr h; var button = Button(out h) != null; if (button) Find();
            if (_list != null) try { Follow(); return; } catch (Exception) { _list = null; }
            Tell(null, -1, button);
        }
        /// Every line is a text in a group in a group that can be pressed (it jumps there), and those stand side by side in one group.
        void Find()
        {
            bool runs; var walk = TreeWalker.RawViewWalker;
            foreach (var w in RemoteService.Windows("Spotify", out runs))
            {
                var seen = new List<Tuple<AutomationElement, int[]>>();
                foreach (AutomationElement x in w.FindAll(TreeScope.Descendants, Texts))
                {
                    var line = walk.GetParent(x); line = line == null ? null : walk.GetParent(line); object o; if (line == null || line.Current.ControlType != ControlType.Group || !line.TryGetCurrentPattern(InvokePattern.Pattern, out o)) continue;
                    var list = walk.GetParent(line); if (list == null || list.Current.ControlType != ControlType.Group) continue;
                    var had = seen.FirstOrDefault(s => s.Item1 == list); if (had == null) seen.Add(had = Tuple.Create(list, new int[1])); if (++had.Item2[0] >= 4) { _list = list; _view = list; object s; while (_view != null && !_view.TryGetCurrentPattern(ScrollPattern.Pattern, out s)) _view = walk.GetParent(_view); if (_view == null) _list = null; return; }
                }
            }
        }
        void Follow()
        {
            var ask = new CacheRequest { AutomationElementMode = AutomationElementMode.None }; ask.Add(AutomationElement.NameProperty); ask.Add(AutomationElement.BoundingRectangleProperty);
            var words = new List<string>(); var middles = new List<double>(); var view = _view.Current.BoundingRectangle; var far = ((ScrollPattern)_view.GetCurrentPattern(ScrollPattern.Pattern)).Current.VerticalScrollPercent;
            using (ask.Activate()) foreach (AutomationElement x in _list.FindAll(TreeScope.Descendants, Texts)) { var r = x.Cached.BoundingRectangle; words.Add((x.Cached.Name ?? "").Trim()); middles.Add(r.IsEmpty ? double.NaN : r.Top + r.Height / 2); }
            if (words.Count < 4 || view.IsEmpty) { _list = null; Tell(null, -1, CanOpen); return; }
            Tell(words, At(middles, view.Top + view.Height / 2, far <= 0 || far >= 100), true);
        }
        /// Scrolled to either end, the line being sung is not in the middle, so nothing can be said.
        internal static int At(IList<double> middles, double middle, bool end)
        {
            if (end) return -1; var best = -1; for (var i = 0; i < middles.Count; i++) if (!double.IsNaN(middles[i]) && (best < 0 || Math.Abs(middles[i] - middle) < Math.Abs(middles[best] - middle))) best = i; return best;
        }
        void Tell(List<string> words, int now, bool canOpen)
        {
            var same = words == null ? Lines == null : Lines != null && Lines.Lines.Select(l => l.Text).SequenceEqual(words); if (same && now == Now && canOpen == CanOpen) return;
            if (!same) Lines = words == null ? null : new Lyrics { Timed = true, Live = true, Lines = words.Select((w, i) => new LyricLine { At = i, Text = w.Trim('\u266A', ' ') }).ToList() };
            Now = now; CanOpen = canOpen; Changed?.Invoke();
        }
    }

    /// The one line of the current song that is being sung, for the bars. Looks the song up once, when it starts. UI thread.
    internal sealed class LineNow
    {
        static LineNow _shared; public static LineNow Shared => _shared ?? (_shared = new LineNow(SongService.Shared));
        readonly ISongService _songs; readonly System.Windows.Threading.DispatcherTimer _beat; int _users, _ask; string _key; Lyrics _lyrics; bool _none, _spotify;
        /// Empty while nothing is sung or nobody knows the words.
        public string Text { get; private set; } = "";
        public event Action Changed;
        internal LineNow(ISongService songs) { _songs = songs; _beat = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(150) }; _beat.Tick += (s, e) => Beat(); }
        public void Start() { if (++_users == 1) { _songs.Start(true); _beat.Start(); } }
        public void Stop() { if (--_users > 0) return; _songs.Stop(true); _beat.Stop(); _ask++; _key = null; _lyrics = null; _none = false; Spotify(false); Say(""); }

        void Beat()
        {
            var s = _songs.Current; if (!s.Active || GameMode.Active) { Spotify(false); Say(""); return; }
            var key = LyricsService.Key(s); if (key != _key) { _key = key; _lyrics = null; _none = false; Say(""); Look(s); }
            Spotify(_none && s.Playing && SongPanel.FromSpotify(s)); if (!s.Playing) return;      // paused: the line stays
            var from = _spotify ? SpotifyWords.Shared : null; var l = from != null ? from.Lines : _lyrics;
            if (l == null || !l.Timed) { Say(""); return; }
            var n = from != null ? from.Now : LyricsService.Now(l.Lines, s.PositionAt(DateTime.UtcNow).TotalSeconds + .15); Say(n >= 0 && n < l.Lines.Count ? l.Lines[n].Text : "");
        }
        async void Look(SongState s)
        {
            var ask = ++_ask; await System.Threading.Tasks.Task.Delay(400); if (ask != _ask) return; Lyrics l = null;
            try { l = await SongPanel.FindWords(s.Title, s.Artist, _songs.Current.Length.TotalSeconds); } catch (Exception x) { Log.Write("lyrics: " + x.GetType().Name); }
            if (ask != _ask) return; _lyrics = l; _none = l == null || !l.Timed && !l.Instrumental;
        }
        void Spotify(bool on) { if (on == _spotify) return; _spotify = on; if (on) SpotifyWords.Shared.Start(); else SpotifyWords.Shared.Stop(); }
        void Say(string s) { if (s == Text) return; Text = s; Changed?.Invoke(); }
    }
}
