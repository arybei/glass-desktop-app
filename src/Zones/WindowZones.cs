using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Shift while dragging a window puts it into a column of the screen. Each window's place is remembered for that very window and
    /// its own screen, never for the program, so two windows of one browser cannot swap places. UI thread.
    public static class WindowZones
    {
        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr module, WinEventProc p, uint pid, uint tid, uint flags);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32")] static extern short GetAsyncKeyState(int k);
        [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint how);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
        static HashSet<IntPtr> Square => Win.Flat;
        internal static bool Running => _hook != IntPtr.Zero;
        /// Rounded corners and the thin see-through border let the desktop through where windows meet.
        internal static void Corners(IntPtr h, bool square) { if (square ? !Square.Add(h) : !Square.Remove(h)) return; var v = square ? 1 : 0; if (!Win.IsWindow(h)) return; var r = DwmSetWindowAttribute(h, 33, ref v, 4); var line = unchecked((int)(square ? 0xFFFFFFFE : 0xFFFFFFFF)); DwmSetWindowAttribute(h, 34, ref line, 4); if (r != 0 && !_said) { _said = true; Log.Write("zones: corners refused 0x" + r.ToString("X8")); } }
        static bool _said;
        static void Straighten() { foreach (var h in Known.Keys.ToList()) Corners(h, true); foreach (var h in Square.Where(x => !Known.ContainsKey(x) && !WindowStacks.Has(x) && !WindowArranger.Stands(x)).ToList()) Corners(h, false); }
        /// Some programs answer a move late with a size of their own, above all on a screen with another scale. Look again until it fits.
        static void Settle(IntPtr h, Screen s, int first, int last)
        {
            var to = ZoneMath.Join(s.Zones[first], s.Zones[last]); var n = 0; var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            t.Tick += (o, e) =>
            {
                Kept k = null; if (++n > 6 || WindowStacks.Has(h) || _drag == h || !Win.IsWindow(h) || Win.IsIconic(h) || Win.IsZoomed(h) || (Settings.Current.ZonesKeep && !Known.TryGetValue(h, out k))) { t.Stop(); return; }
                if (!Near(Win.Frame(h), to)) { WindowArranger.Put(h, s.Handle, to); if (k != null) k.Set = Win.Frame(h); }
            }; t.Start();
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MONITORINFOEX { public int Size; public Native.RECT Monitor, Work; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
        [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfoEx(IntPtr m, ref MONITORINFOEX i);

        internal sealed class Screen { public int Number; public IntPtr Handle; public string Device; public Native.RECT Area, Work; public Native.RECT[] Zones; }
        internal sealed class Kept { public uint Pid; public string Device; public int First, Last, Out, Again; public Native.RECT Set; public bool Waiting; }
        internal static readonly Dictionary<IntPtr, Kept> Known = new Dictionary<IntPtr, Kept>();
        static readonly WinEventProc Proc = OnEvent; static IntPtr _hook, _drag; static DispatcherTimer _follow, _look; static ZoneOverlay _overlay; static Screen _on; static int _first, _last, _quiet, _started; static string _signature; static bool _resizing;

        internal static List<Screen> Screens()
        {
            var l = new List<Screen>(); var all = Native.Monitors();
            for (var k = 0; k < all.Count; k++)
            {
                var i = new MONITORINFOEX { Size = Marshal.SizeOf(typeof(MONITORINFOEX)) }; if (!GetMonitorInfoEx(all[k], ref i)) continue;
                l.Add(new Screen { Number = k, Handle = all[k], Device = i.Device, Area = i.Monitor, Work = i.Work, Zones = ZoneMath.Split(i.Work, ZoneMath.Parse(ZoneMath.Of(k))) });
            }
            return l;
        }

        /// After the settings or game mode changed.
        public static void Update()
        {
            var on = Settings.Current.ZonesOn && !GameMode.Active;
            if (on && _hook == IntPtr.Zero)
            {
                _hook = SetWinEventHook(0x000A, 0x000B, IntPtr.Zero, Proc, 0, 0, 2); if (_hook == IntPtr.Zero) { Log.Write("zones: no news about moved windows"); return; }      // move or size: start, end
                if (_look == null)
                {
                    _look = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1200) }; _look.Tick += (s, e) => Look();
                    _follow = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) }; _follow.Tick += (s, e) => Follow();
                }
                if (Known.Count == 0) _started = 4; _look.Start();
            }
            else if (!on && _hook != IntPtr.Zero) { UnhookWinEvent(_hook); _hook = IntPtr.Zero; _look.Stop(); Drop(); if (!Settings.Current.ZonesOn) Known.Clear(); }
            if (!Settings.Current.ZonesKeep) Known.Clear(); Straighten();
        }
        public static void Stop() { if (_hook != IntPtr.Zero) UnhookWinEvent(_hook); _hook = IntPtr.Zero; _look?.Stop(); _follow?.Stop(); _overlay?.Close(); _overlay = null; foreach (var h in Square.ToList()) Corners(h, false); }

        // ---- dragging
        static void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
        {
            if (obj != 0 || h == IntPtr.Zero || GetAncestor(h, 2) != h) return;
            if (ev == 0x000A) { Drop(); _drag = h; _resizing = !Win.IsZoomed(h) && AtEdge(h); if (!_resizing) _follow.Start(); return; }
            if (h != _drag) return; var to = _on; int a = _first, b = _last; Drop(); Known.Remove(h); if (to == null) return;
            // The window finishes its own move first.
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) }; t.Tick += (s, e) => { t.Stop(); Snap(h, to, a, b); }; t.Start();
        }
        static void Drop() { _drag = IntPtr.Zero; _on = null; _follow?.Stop(); _overlay?.Away(); }
        static bool AtEdge(IntPtr h) { Native.POINT p; var f = Win.Frame(h); return Native.GetCursorPos(out p) && (p.X < f.Left + 2 || p.X > f.Right - 3 || p.Y > f.Bottom - 3 || p.Y < f.Top + 4); }
        static void Follow()
        {
            if (_drag == IntPtr.Zero || !Win.IsWindow(_drag)) { Drop(); return; }
            Native.POINT p; if (GetAsyncKeyState(0x10) >= 0 || !WindowArranger.Resizable(_drag) || !Native.GetCursorPos(out p)) { _on = null; _overlay?.Away(); return; }
            var m = Native.MonitorFromPoint(p, 2); if (_on == null || _on.Handle != m) _on = Screens().FirstOrDefault(s => s.Handle == m); if (_on == null) return;
            double scale; Native.Area(m, out scale); ZoneMath.Under(_on.Zones, p.X, (int)(40 * scale), out _first, out _last);
            if (_overlay == null) _overlay = new ZoneOverlay(); _overlay.ShowOn(_on.Work, scale, _on.Zones, _first, _last);
        }
        internal static bool Snap(IntPtr h, Screen s, int first, int last)
        {
            if (!Win.IsWindow(h) || Win.IsHungAppWindow(h)) return false; Corners(h, true); if (!WindowArranger.Put(h, s.Handle, ZoneMath.Join(s.Zones[first], s.Zones[last]))) { Straighten(); return false; }
            uint pid; Win.GetWindowThreadProcessId(h, out pid); if (Settings.Current.ZonesKeep) Known[h] = new Kept { Pid = pid, Device = s.Device, First = first, Last = last, Set = Win.Frame(h), Again = 1 };
            Straighten(); Settle(h, s, first, last); return true;
        }

        // ---- keeping them there
        /// A workspace has placed this window: from now on it belongs there, if that is a zone.
        internal static void Claim(IntPtr h, List<Screen> screens) { Known.Remove(h); if (Settings.Current.ZonesOn && Settings.Current.ZonesKeep && !GameMode.Active) { Adopt(new[] { h }, screens); Kept k; if (Known.TryGetValue(h, out k)) k.Waiting = true; } }
        /// Once after the start: windows that fill a column belong to it.
        internal static void Adopt(IEnumerable<IntPtr> windows, List<Screen> screens, bool exact = false)
        {
            foreach (var h in windows)
            {
                if (Known.ContainsKey(h) || WindowStacks.Has(h) || Win.IsIconic(h) || Win.IsZoomed(h) || !WindowArranger.Resizable(h)) continue; var m = Native.MonitorFromWindow(h, 2); var s = screens.FirstOrDefault(x => x.Handle == m); if (s == null) continue;
                int a, b; var f = Win.Frame(h); if (!ZoneMath.Fills(s.Zones, f, out a, out b) || exact && !Near(f, ZoneMath.Join(s.Zones[a], s.Zones[b]))) continue; uint pid; Win.GetWindowThreadProcessId(h, out pid); Known[h] = new Kept { Pid = pid, Device = s.Device, First = a, Last = b, Set = f, Waiting = true };      // Windows may have nudged it: line it up
            }
        }
        static string Sign(List<Screen> s) => string.Join(";", s.Select(x => x.Device + x.Work.Left + "," + x.Work.Top + "," + x.Work.Right + "," + x.Work.Bottom + ":" + string.Join(",", x.Zones.Select(z => z.Right))));
        static bool Near(Native.RECT a, Native.RECT b) => Math.Abs(a.Left - b.Left) <= 2 && Math.Abs(a.Top - b.Top) <= 2 && Math.Abs(a.Right - b.Right) <= 2 && Math.Abs(a.Bottom - b.Bottom) <= 2;
        internal static void Look()
        {
            if (_drag != IntPtr.Zero) return; if (!Settings.Current.ZonesKeep) { Straighten(); return; } foreach (var h in Known.Keys.Where(WindowStacks.Has).ToList()) Known.Remove(h); Straighten(); var screens = Screens(); var sign = Sign(screens);
            if (sign != _signature) { _signature = sign; _quiet = 1; foreach (var k in Known.Values) k.Waiting = true; return; }      // screens and other windows are still settling
            if (_quiet > 0) { _quiet--; return; }
            if (_started > 0) { if (--_started == 0) Adopt(WindowTracker.Windows.Select(w => w.Handle), screens); } else Adopt(WindowTracker.Windows.Select(w => w.Handle), screens, true);      // also those that were minimized at the start
            foreach (var h in Known.Keys.ToList())
            {
                var k = Known[h]; uint pid; Win.GetWindowThreadProcessId(h, out pid); if (!Win.IsWindow(h) || pid != k.Pid) { Known.Remove(h); continue; }
                if (Win.IsIconic(h) || Win.IsZoomed(h) || Win.IsHungAppWindow(h)) { k.Out = 0; continue; }
                var f = Win.Frame(h);
                if (k.Waiting || k.Again > 0)
                {
                    var s = screens.FirstOrDefault(x => x.Device == k.Device); if (s == null) continue;         // its screen is off: it goes back when that returns
                    if (k.Last >= s.Zones.Length) { Known.Remove(h); continue; }
                    if (f.Width >= s.Area.Width && f.Height >= s.Area.Height) continue;                         // full screen
                    var first = k.Waiting; k.Waiting = false; k.Again = first ? 1 : 0; k.Out = 0; Corners(h, true); WindowArranger.Put(h, s.Handle, ZoneMath.Join(s.Zones[k.First], s.Zones[k.Last])); k.Set = Win.Frame(h); continue;
                }
                // Moved by the user or by the program itself, while the screens stayed as they are: respect that.
                if (Near(f, k.Set)) k.Out = 0; else if (++k.Out >= 2) Known.Remove(h);
            }
        }
    }
}
