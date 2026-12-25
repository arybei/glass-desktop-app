using System;
using System.Collections.Generic;
using System.Windows.Automation;

namespace GlassDesktop
{
    /// The heart beside the song: presses "Add to Liked Songs" in Spotify's own player. Read only when a song starts or the pointer comes near.
    internal sealed class SpotifyLike
    {
        public static readonly SpotifyLike Shared = new SpotifyLike(); readonly Serial _jobs = new Serial("spotify like");
        /// Null: Spotify has not said.
        public bool? Liked { get; private set; }
        /// Any thread.
        public event Action Changed;
        static readonly HashSet<string> Add = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Add to Liked Songs", "Save to Your Library", "Zu Lieblingssongs hinzufügen", "Lägg till i Gillade låtar", "Føj til Sange, du kan lide", "Legg til i Likte sanger", "Añadir a Canciones que te gustan", "Ajouter à Titres likés" };
        static readonly HashSet<string> Have = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Add to playlist", "Add to Playlist", "Zu Playlist hinzufügen", "Lägg till i spellista", "Remove from Your Library" };
        static readonly Condition Buttons = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
        public void Forget() { Liked = null; Changed?.Invoke(); }
        public void Look() => _jobs.Post(() => { AutomationElement b; IntPtr w; Say(Find(out b, out w)); });
        void Say(bool? to) { if (to == Liked) return; Liked = to; Changed?.Invoke(); }
        /// Only ever adds: taking a song out again is left to Spotify itself.
        public void Press() => _jobs.Post(async () =>
        {
            AutomationElement b; IntPtr w; if (Find(out b, out w) != false) return; StayInFront.Begin(w);
            try { ((InvokePattern)b.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); await System.Threading.Tasks.Task.Delay(500).ConfigureAwait(false); } finally { StayInFront.End(); } Say(Find(out b, out w));
        });
        /// The button in the player at the lower left; others of that name belong to other songs.
        static bool? Find(out AutomationElement button, out IntPtr window)
        {
            bool runs; button = null; window = IntPtr.Zero;
            foreach (var w in RemoteService.Windows("Spotify", out runs))
            {
                var r = w.Current.BoundingRectangle; if (r.IsEmpty) continue; window = (IntPtr)w.Current.NativeWindowHandle; var high = 110 * Win.Scale(Native.MonitorFromWindow(window, 2)); var ask = new CacheRequest(); ask.Add(AutomationElement.NameProperty); ask.Add(AutomationElement.BoundingRectangleProperty); ask.Add(InvokePattern.Pattern);
                using (ask.Activate()) foreach (AutomationElement b in w.FindAll(TreeScope.Descendants, Buttons))
                {
                    var at = b.Cached.BoundingRectangle; if (at.IsEmpty || at.Top < r.Bottom - high || at.Bottom > r.Bottom + 2 || at.Left < r.Left || at.Left > r.Left + r.Width * .45) continue;
                    var n = b.Cached.Name ?? ""; if (Add.Contains(n)) { button = b; return false; } if (Have.Contains(n)) return true;
                }
            }
            return null;
        }
    }
}
