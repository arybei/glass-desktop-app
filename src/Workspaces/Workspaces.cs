using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Opens a set of apps and puts each window in its place. UI thread.
    public static class Workspaces
    {
        const int GiveUpMs = 30000, SettleMs = 1500;
        [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        internal static Func<IReadOnlyList<WinInfo>> Open_ = () => WindowTracker.Windows; internal static Action<WorkspaceWindow> Start = Launch; internal static Action<IntPtr> Front = h => WindowTracker.Activate(h);
        sealed class Job { public WorkspaceWindow Want; public IntPtr Window; public long PlacedAt = -1; public bool Done; }
        static List<Job> _jobs; static HashSet<IntPtr> _before; static DispatcherTimer _wait; static Stopwatch _clock;

        public static List<Workspace> All => Settings.Current.Workspaces ?? new List<Workspace>();
        internal static bool Busy => _jobs != null;

        /// Everything that is open and not minimized, as it is now.
        public static Workspace Capture(string name)
        {
            var w = new Workspace { Name = name }; var screens = WindowZones.Screens();
            foreach (var i in Open_())
            {
                if (Win.IsIconic(i.Handle) || !Win.IsWindow(i.Handle) || string.IsNullOrEmpty(i.AppId)) continue; var m = Native.MonitorFromWindow(i.Handle, 2); var s = screens.FirstOrDefault(x => x.Handle == m); if (s == null) continue;
                var e = new WorkspaceWindow { App = i.AppId, Name = string.IsNullOrEmpty(i.AppName) ? "App" : i.AppName, Device = s.Device, Screen = s.Number, Zoomed = Win.IsZoomed(i.Handle), Marks = WorkspaceMath.Marks(i.Title) };
                WorkspaceMath.Place(e, e.Zoomed ? s.Work : Win.Frame(i.Handle), s.Work); w.Windows.Add(e);
            }
            return w;
        }
        public static Workspace SaveOpen()
        {
            var l = All.ToList(); var w = Capture(WorkspaceMath.FreeName(l.Select(x => x.Name))); if (w.Windows.Count == 0) return null; l.Add(w); Settings.Current.Workspaces = l; return w;
        }

        public static void Open(Workspace w)
        {
            if (w == null || w.Windows.Count == 0) return; Stop(); var open = Open_().Where(i => Win.IsWindow(i.Handle)).ToList(); _before = new HashSet<IntPtr>(open.Select(i => i.Handle)); _clock = Stopwatch.StartNew();
            var match = WorkspaceMath.Match(w.Windows, open.Select(i => new KeyValuePair<string, List<int>>(i.AppId, WorkspaceMath.Marks(i.Title))).ToList());
            _jobs = w.Windows.Select((x, k) => new Job { Want = x, Window = match[k] < 0 ? IntPtr.Zero : open[match[k]].Handle }).ToList();
            foreach (var j in _jobs) if (j.Window != IntPtr.Zero) Put(j);
            foreach (var j in _jobs.Where(j => j.Window == IntPtr.Zero)) try { Start(j.Want); } catch (Exception x) { Log.Write("workspace: could not start an app: " + x.GetType().Name); j.Done = true; }
            if (_wait == null) { _wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; _wait.Tick += (s, e) => Look(); }
            _wait.Start(); var first = _jobs[0]; if (first.Window != IntPtr.Zero) Front(first.Window);
        }
        public static void Stop() { _wait?.Stop(); _jobs = null; _before = null; }

        /// Waits for the windows of the apps just started. Many apps go back to a place of their own after opening, so each is put right once more.
        static void Look()
        {
            if (_jobs == null) { _wait.Stop(); return; } var now = _clock.ElapsedMilliseconds;
            foreach (var i in Open_())
            {
                if (_before.Contains(i.Handle) || Win.IsIconic(i.Handle)) continue; var j = _jobs.FirstOrDefault(x => x.Window == IntPtr.Zero && !x.Done && string.Equals(x.Want.App, i.AppId, StringComparison.OrdinalIgnoreCase)); if (j == null) continue;
                _before.Add(i.Handle); j.Window = i.Handle; Put(j);
            }
            foreach (var j in _jobs)
            {
                if (j.Done || j.Window == IntPtr.Zero) continue; if (!Win.IsWindow(j.Window)) { j.Window = IntPtr.Zero; j.PlacedAt = -1; continue; }        // a splash screen: the real window follows
                if (now - j.PlacedAt >= SettleMs) { Put(j); j.Done = true; }
            }
            if (_jobs.All(j => j.Done) || now > GiveUpMs) { var missing = _jobs.Count(j => j.Window == IntPtr.Zero); if (missing > 0) Log.Write("workspace: " + missing + " windows did not open"); Stop(); }
        }
        static void Put(Job j)
        {
            var again = j.PlacedAt >= 0; j.PlacedAt = _clock.ElapsedMilliseconds; var h = j.Window; if (Win.IsHungAppWindow(h)) return;
            var screens = WindowZones.Screens(); var s = screens.FirstOrDefault(x => x.Device == j.Want.Device) ?? screens.FirstOrDefault(x => x.Number == j.Want.Screen) ?? screens.FirstOrDefault(); if (s == null) return;
            if (Win.IsIconic(h)) ShowWindowAsync(h, 4);
            if (j.Want.Zoomed)
            {
                if (Win.IsZoomed(h) && Native.MonitorFromWindow(h, 2) == s.Handle) return; var r = s.Work; int dx = r.Width / 8, dy = r.Height / 8; r.Left += dx; r.Right -= dx; r.Top += dy; r.Bottom -= dy;
                WindowArranger.Put(h, s.Handle, r); ShowWindowAsync(h, 3); return;
            }
            WindowArranger.Put(h, s.Handle, WorkspaceMath.Rect(j.Want, s.Work)); WindowZones.Claim(h, screens);
            if (!again && _before.Contains(h)) Native.SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        static void Launch(WorkspaceWindow w)
        {
            var e = AppCatalog.Find(w.App); var exe = e?.ExePath; if (string.IsNullOrEmpty(exe)) exe = w.App; var page = WorkspaceMath.Web(w.Page);
            if (!WorkspaceMath.IsBrowser(exe) || !System.IO.File.Exists(exe)) { AppCatalog.Launch(w.App); return; }
            var ff = exe.EndsWith("firefox.exe", StringComparison.OrdinalIgnoreCase); using (Process.Start(new ProcessStartInfo(exe, (ff ? "-new-window" : "--new-window") + (page == null ? "" : " \"" + page.Replace("\"", "%22") + "\"")) { UseShellExecute = false })) { }
        }
    }
}
