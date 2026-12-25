using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Win+D: puts every window away, and the next press brings every one of them back where it was. Windows forgets them
    /// as soon as anything else opens or changes; this list is ours, so it does not. UI thread.
    internal static class ShowDesktop
    {
        sealed class Away { public IntPtr Handle; public bool Zoomed; public Native.RECT Place; }
        [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
        const uint Async = 0x4000; const int Settle = 600;
        static List<Away> _away = new List<Away>();         // the front one first
        static readonly HashSet<IntPtr> _stuck = new HashSet<IntPtr>();     // run as administrator, or hanging: they do not listen to us
        static DispatcherTimer _after; static bool _down; static IntPtr _front;
        [DllImport("user32")] static extern short GetAsyncKeyState(int vk);

        // Replaced in tests, which touch no window of the user and never take the focus.
        internal static Func<List<IntPtr>> Source = () => WindowTracker.Windows.Select(w => w.Handle).ToList(); internal static Action<IntPtr> Front = WindowTracker.Activate; internal static Action Desktop = () => WindowTracker.Activate(FindWindow("Progman", null));
        internal static Func<IntPtr, bool> InFront = h => Native.GetForegroundWindow() == h; internal static Func<bool> Busy = () => GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0 || GetAsyncKeyState(9) < 0; internal static bool IsDown => _down; internal static bool Moving => _after != null && _after.IsEnabled; internal static void Forget() { _after?.Stop(); _away.Clear(); _stuck.Clear(); _down = false; }

        public static void Toggle()
        {
            var all = Source().Where(h => Win.IsWindow(h) && Win.IsWindowVisible(h)).ToList(); _stuck.RemoveWhere(h => !Win.IsWindow(h) || Win.IsIconic(h));
            // Right after a press the windows are still on their way, so what was asked counts and not what is seen.
            var moving = _after != null && _after.IsEnabled; _after?.Stop();
            var open = moving ? _down ? new List<IntPtr>() : all.Where(h => !_stuck.Contains(h)).ToList() : all.Where(h => !Win.IsIconic(h) && !_stuck.Contains(h)).ToList();
            if (open.Count > 0) Hide(open, moving); else Back(all);
        }
        static void Hide(List<IntPtr> open, bool moving)
        {
            var z = Win.Stack(); int At(IntPtr h) { int n; return z.TryGetValue(h, out n) ? n : int.MaxValue; }
            // Those put away earlier and not looked at since stay on the list, behind the new ones.
            var before = _away.Where(a => Win.IsWindow(a.Handle)).ToList(); if (moving) open = open.Where(h => !Win.IsIconic(h) || before.Any(a => a.Handle == h)).ToList();
            var now = new List<Away>(); foreach (var h in open.OrderBy(At)) { var old = moving ? before.FirstOrDefault(a => a.Handle == h) : null; if (old != null) { now.Add(old); continue; } Native.RECT r; Native.GetWindowRect(h, out r); now.Add(new Away { Handle = h, Zoomed = Win.IsZoomed(h), Place = r }); }
            _away = (moving ? before.Concat(now.Where(n => before.All(b => b.Handle != n.Handle))) : now.Concat(before.Where(b => now.All(n => n.Handle != b.Handle)))).ToList(); _down = true;
            if (!moving) { var f = Native.GetForegroundWindow(); _front = open.Contains(f) ? f : IntPtr.Zero; }
            foreach (var h in open) ShowWindowAsync(h, 7);       // minimized, without waking the next one
            Desktop(); After(() => { foreach (var h in open) if (Win.IsWindow(h) && !Win.IsIconic(h)) { _stuck.Add(h); _away.RemoveAll(a => a.Handle == h); } });
        }
        static void Back(List<IntPtr> all)
        {
            // Nothing on the list, for instance after a restart: then whatever is minimized.
            var list = _away.Where(a => Win.IsWindow(a.Handle) && Win.IsWindowVisible(a.Handle)).ToList(); if (list.Count == 0) list = all.Where(h => Win.IsIconic(h)).Select(h => new Away { Handle = h }).ToList();
            _down = false; if (list.Count == 0) return; // Without the focus, or each of them would grab it and jump to the front. Only a maximized one has to be restored the usual way.
            foreach (var a in Enumerable.Reverse(list)) ShowWindowAsync(a.Handle, a.Zoomed || WasZoomed(a.Handle) ? 9 : 4);
            // A window that is always on top may be first in the list without being the one that was used.
            var front = list.Any(a => a.Handle == _front) ? _front : (list.FirstOrDefault(a => !OnTop(a.Handle)) ?? list[0]).Handle;
            // Every app wakes in its own time and then jumps to the front, so this looks again until all are back and in order.
            var clock = Stopwatch.StartNew(); int calm = 0; var fronted = false;
            var t = _after = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(60) };
            t.Tick += (s, e) =>
            {
                // From the moment the user picks a window, the order is theirs.
                if (Busy()) { End(); return; }
                var here = list.Where(a => Win.IsWindow(a.Handle)).ToList(); var up = here.Where(a => !Win.IsIconic(a.Handle)).Select(a => a.Handle).ToList(); var whole = up.Count == here.Count;
                if (!fronted && up.Contains(front) && (whole || clock.ElapsedMilliseconds > 400)) { fronted = true; Front(front); }
                var fine = Sort(up.Where(h => !OnTop(h)).ToList(), front) & Sort(up.Where(OnTop).ToList(), front);
                calm = fine && whole && fronted ? calm + 1 : 0; if (calm == 1 && up.Contains(front) && !InFront(front)) { calm = 0; if (clock.ElapsedMilliseconds < 1200) Front(front); else calm = 1; }
                if (calm >= 6 || clock.ElapsedMilliseconds > 3000) { if (calm < 6) Log.Write("desktop: order not settled, " + up.Count + " of " + here.Count + " back"); End(); }
            };
            void End() { t.Stop(); foreach (var a in list) Settled(a); if (_after == t) _away.Clear(); }
            t.Start();
        }
        /// Puts each window right behind the one before it. "To the top" is ignored when it comes from another program; "behind that one" is not.
        /// True when they already were in order.
        static bool Sort(List<IntPtr> want, IntPtr front)
        {
            if (want.Remove(front)) want.Insert(0, front); var z = Win.Stack(); var ok = true;
            for (var i = 1; i < want.Count; i++) { int one, two; if (z.TryGetValue(want[i - 1], out one) && z.TryGetValue(want[i], out two) && one > two) ok = false; }
            if (!ok) for (var i = 1; i < want.Count; i++) Native.SetWindowPos(want[i], want[i - 1], 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Async); return ok;
        }
        static bool WasZoomed(IntPtr h) { var p = new Win.Placement { Length = Marshal.SizeOf(typeof(Win.Placement)) }; return Win.GetWindowPlacement(h, ref p) && (p.Flags & 2) != 0; }
        static bool OnTop(IntPtr h) => (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & 8) != 0;
        /// Back to the very place, should the app or Windows have put it elsewhere.
        static void Settled(Away a)
        {
            Native.RECT r; if (!Win.IsWindow(a.Handle) || Win.IsIconic(a.Handle)) return;
            if (a.Zoomed) { if (!Win.IsZoomed(a.Handle)) ShowWindowAsync(a.Handle, 3); return; }
            if (a.Place.Width > 0 && !Win.IsZoomed(a.Handle) && Native.GetWindowRect(a.Handle, out r) && (r.Left != a.Place.Left || r.Top != a.Place.Top || r.Width != a.Place.Width || r.Height != a.Place.Height)) Native.SetWindowPos(a.Handle, IntPtr.Zero, a.Place.Left, a.Place.Top, a.Place.Width, a.Place.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Async);
        }
        static void After(Action done)
        {
            var t = _after = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(Settle) }; t.Tick += (s, e) => { t.Stop(); done(); }; t.Start();
        }
    }
}
