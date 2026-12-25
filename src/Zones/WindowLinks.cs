using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Windows that belong together: when one of them comes to the front, the others come along, right behind it. Those are the windows
    /// that fill zones next to each other, and any the user linked by hand. UI thread.
    public static class WindowLinks
    {
        [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        sealed class Link { public Dictionary<IntPtr, uint> Of = new Dictionary<IntPtr, uint>(); }
        static readonly List<Link> Links = new List<Link>(); static IntPtr _last, _before; static DispatcherTimer _again; static bool _on;
        // Replaced in tests.
        internal static Func<List<IntPtr>> Source = () => WindowTracker.Windows.Select(w => w.Handle).ToList(); internal static Func<IntPtr> Front = () => WindowTracker.Foreground?.Handle ?? IntPtr.Zero; internal static Func<List<WindowZones.Screen>> Screens = WindowZones.Screens; internal static Action<IntPtr> Activate = WindowTracker.Activate;

        public static void Start() { if (_on) return; _on = true; Read(); _last = _before = Front(); WindowTracker.Changed += Look; }
        public static void Stop() { if (!_on) return; _on = false; WindowTracker.Changed -= Look; _again?.Stop(); }
        internal static void Look()
        {
            var f = Front(); if (f == _last) return; _last = f; _again?.Stop(); if (f == IntPtr.Zero) return; var before = _before; _before = f;
            if (GameMode.Active || ShowDesktop.Moving) return;
            // Minimizing one window puts its partner in front. That is no reason to bring it straight back.
            Bring(f, Win.IsWindow(before) && Win.IsIconic(before) ? before : IntPtr.Zero);
        }

        // ---- by hand
        static uint Pid(IntPtr h) { uint p; Win.GetWindowThreadProcessId(h, out p); return p; }
        static void Tidy() { foreach (var l in Links) foreach (var h in l.Of.Keys.Where(h => !Win.IsWindow(h) || Pid(h) != l.Of[h]).ToList()) l.Of.Remove(h); Links.RemoveAll(l => l.Of.Count < 2); }
        /// The windows linked with this one, itself included; empty when there are none.
        public static List<IntPtr> LinkedWith(IntPtr h) { Tidy(); return Links.FirstOrDefault(l => l.Of.ContainsKey(h))?.Of.Keys.ToList() ?? new List<IntPtr>(); }
        /// Links exactly these windows. Each window is in one link at most; fewer than two undo it.
        public static void Set(IEnumerable<IntPtr> windows) { var n = windows.Distinct().ToList(); foreach (var l in Links) foreach (var h in n) l.Of.Remove(h); if (n.Count > 1) Links.Add(new Link { Of = n.ToDictionary(h => h, Pid) }); Tidy(); Write(); }
        public static void Undo(IntPtr h) { Links.RemoveAll(l => l.Of.ContainsKey(h)); Write(); }
        // Numbers only: they survive a restart of this app, not of the PC.
        static void Write() { Settings.Current.LinkedWindows = Links.Select(l => string.Join(",", l.Of.Select(x => x.Key.ToInt64() + ":" + x.Value))).ToList(); Settings.Apply(); }
        static void Read()
        {
            Links.Clear(); foreach (var s in Settings.Current.LinkedWindows ?? new List<string>())
                { var l = new Link(); foreach (var p in (s ?? "").Split(',')) { var a = p.Split(':'); long h; uint pid; if (a.Length == 2 && long.TryParse(a[0], out h) && uint.TryParse(a[1], out pid)) l.Of[new IntPtr(h)] = pid; } Links.Add(l); }
            Tidy();
        }

        // ---- zones
        /// The windows in the other zones of the same screen, the topmost of each.
        internal static List<IntPtr> Neighbours(IntPtr f, List<IntPtr> all, Dictionary<IntPtr, int> z)
        {
            var r = new List<IntPtr>(); if (!Settings.Current.ZonesOn || !Settings.Current.ZonesTogether || Win.IsZoomed(f) || Win.IsIconic(f)) return r;
            var m = Native.MonitorFromWindow(f, 2); var s = Screens().FirstOrDefault(x => x.Handle == m); int a, b; if (s == null || s.Zones.Length < 2 || !ZoneMath.Fills(s.Zones, Win.Frame(f), out a, out b)) return r;
            var used = new bool[s.Zones.Length]; for (var i = a; i <= b; i++) used[i] = true;
            foreach (var h in all.Where(h => h != f && z.ContainsKey(h) && !Win.IsIconic(h) && !Win.IsZoomed(h) && Native.MonitorFromWindow(h, 2) == m).OrderBy(h => z[h]))
            {
                if (!ZoneMath.Fills(s.Zones, Win.Frame(h), out a, out b) || Enumerable.Range(a, b - a + 1).Any(i => used[i])) continue; for (var i = a; i <= b; i++) used[i] = true; r.Add(h);
            }
            return r;
        }

        // ---- coming along
        /// Something lies over most of it. A small window on top is left where it is.
        static bool Covered(IntPtr h, IEnumerable<IntPtr> above)
        {
            var r = Win.Frame(h); double area = Math.Max(1.0, (double)r.Width * r.Height); foreach (var x in above)
            {
                if (Win.IsIconic(x)) continue; var o = Win.Frame(x); double w = Math.Min(r.Right, o.Right) - Math.Max(r.Left, o.Left), t = Math.Min(r.Bottom, o.Bottom) - Math.Max(r.Top, o.Top); if (w > 0 && t > 0 && w * t / area > .5) return true;
            }
            return false;
        }
        static bool OnTop(IntPtr h) => (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & 8) != 0;
        static void Bring(IntPtr f, IntPtr leave)
        {
            if (!Win.IsWindow(f) || OnTop(f)) return;
            // Still on its way up from the taskbar: its place counts once it is there.
            if (Win.IsIconic(f)) { var n = 0; var w = _again = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(60) }; w.Tick += (s, e) => { if (Front() != f || ++n > 20) { w.Stop(); return; } if (Win.IsIconic(f)) return; w.Stop(); Bring(f, leave); }; w.Start(); return; }
            var all = Source(); var z = Win.Stack(); var hand = LinkedWith(f); var near = Neighbours(f, all, z);
            var want = hand.Where(h => h != f).Concat(near.Where(h => !hand.Contains(h))).Where(h => h != leave && Win.IsWindow(h) && !OnTop(h) && !Win.IsHungAppWindow(h)).ToList(); if (want.Count == 0) return;
            var family = new HashSet<IntPtr>(want) { f }; var tries = 0;
            bool Step()
            {
                var now = Win.Stack(); var all2 = Source().Where(h => now.ContainsKey(h) && !family.Contains(h)).ToList(); var fine = true;
                foreach (var h in want.Where(Win.IsWindow))
                {
                    int at; if (!now.TryGetValue(h, out at)) continue; if (Win.IsIconic(h)) { fine = false; if (tries == 0) ShowWindowAsync(h, 4); continue; }
                    if (!Covered(h, all2.Where(x => now[x] < at && !OnTop(x)))) continue; fine = false; Native.SetWindowPos(h, f, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4000);
                }
                return fine;
            }
            // Slow apps need a moment, so look again a few times.
            if (Step() && !want.Any(Win.IsIconic)) return; tries++; var t = _again = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(90) };
            t.Tick += (s, e) => { if (++tries > 12 || Front() != f || Step()) t.Stop(); }; t.Start();
        }
    }
}
