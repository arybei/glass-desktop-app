using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace GlassDesktop
{
    /// Starting, showing and ending one recording at a time. UI thread.
    public sealed class RecordTool : IDisposable
    {
        [DllImport("user32")] static extern IntPtr WindowFromPoint(Native.POINT p);
        [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint f);
        Recorder _now; RecordPill _pill; readonly Dispatcher _ui = Dispatcher.CurrentDispatcher; Native.RECT _screen;
        public bool IsOn => _now != null; internal TimeSpan Length => _now?.Length ?? TimeSpan.Zero; internal Native.RECT Screen => _screen;
        /// File, or null when it failed.
        public event Action<string> Finished; public event Action Started;

        /// r in desktop pixels, chosen by the user.
        internal void Start(ShotKind kind, Int32Rect r)
        {
            if (IsOn || r.IsEmpty) return; var mid = new Native.POINT { X = r.X + r.Width / 2, Y = r.Y + r.Height / 2 }; var mon = Native.MonitorFromPoint(mid, 2); double s; var m = _screen = Native.Area(mon, out s); var window = IntPtr.Zero;
            if (kind == ShotKind.Window) window = WindowAt(r);
            // One recording comes from one monitor; what reaches over the edge is left out.
            var part = window != IntPtr.Zero || kind == ShotKind.Screen ? Int32Rect.Empty : ScreenshotTool.Meet(new Int32Rect(r.X - m.Left, r.Y - m.Top, r.Width, r.Height), new Int32Rect(0, 0, m.Width, m.Height)); if (kind != ShotKind.Screen && window == IntPtr.Zero && (part.Width < 16 || part.Height < 16)) { Finished?.Invoke(null); return; }
            try { _now = new Recorder(window, mon, part, FreeName(), Settings.Current.RecordSound); } catch (Exception x) { Log.Write("recording not started: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); Finished?.Invoke(null); return; }
            var one = _now; if (_pill == null) _pill = new RecordPill(this); _pill.Open(); Started?.Invoke();
            one.Done.ContinueWith(t => _ui.BeginInvoke(new Action(() => { if (_now == one) _now = null; _pill?.Away(); Finished?.Invoke(t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result ? one.File : null); })));
        }
        public void Stop() { _now?.Stop(); }
        /// The front window that has exactly this frame: then it is recorded even when it moves or something covers it.
        static IntPtr WindowAt(Int32Rect r)
        {
            var stack = Win.Stack(); foreach (var w in WindowTracker.Windows.Where(w => stack.ContainsKey(w.Handle) && !Win.IsIconic(w.Handle)).OrderBy(w => stack[w.Handle])) { double s; var m = Native.Area(Native.MonitorFromWindow(w.Handle, 2), out s); var f = Win.Frame(w.Handle); if (Near(Math.Max(f.Left, m.Left), r.X) && Near(Math.Max(f.Top, m.Top), r.Y) && Near(Math.Min(f.Right, m.Right), r.X + r.Width) && Near(Math.Min(f.Bottom, m.Bottom), r.Y + r.Height)) return w.Handle; }
            return IntPtr.Zero;
        }
        static bool Near(int a, int b) => Math.Abs(a - b) <= 2;
        static string FreeName()
        {
            var dir = Path.Combine(Shell.KnownFolder(new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC")) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Screen recordings"); var name = "Recording " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture); var f = Path.Combine(dir, name + ".mp4"); for (var n = 2; File.Exists(f); n++) f = Path.Combine(dir, name + " (" + n + ").mp4"); return f;
        }
        /// Quitting: the file must be finished properly first.
        public void Dispose() { var n = _now; if (n != null) { n.Stop(); try { n.Done.Wait(4000); } catch (AggregateException) { } } _pill?.Close(); _pill = null; }
    }

    /// Time and a stop button at the top of the recorded screen. Windows leaves it out of the recording.
    internal sealed class RecordPill : ToolWindow
    {
        [DllImport("user32")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        const double Wide = 168, High = 40; readonly RecordTool _tool; readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; TextBlock _time; bool _hidden, _ending;
        public RecordPill(RecordTool tool) : base(false, Elevation.Panel, 20, "Recording") { _tool = tool; _tick.Tick += (s, e) => Show_(); Rebuild(); }
        public void Open() { _ending = false; Rebuild(); new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle(); if (!_hidden) { _hidden = true; foreach (var h in new[] { Hwnd, Backing }) if (!SetWindowDisplayAffinity(h, 0x11)) Log.Write("recording pill stays visible in recordings"); } Appear(); _tick.Start(); Show_(); Say("Recording started"); }
        public void Away() { _tick.Stop(); Vanish(false); }
        void Show_() { if (!_ending) _time.Text = Clock(_tool.Length); }
        internal static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        protected override void Lay() { double s; var m = _tool.Screen; if (m.Width == 0) m = Native.PrimaryMonitor(out s); var work = MonitorAt((m.Left + m.Right) / 2, (m.Top + m.Bottom) / 2, out s).rcWork; Fit(work.Left + (work.Width - Wide * s) / 2, work.Top + 12 * s, Wide, High, s); }
        protected override UIElement Build()
        {
            var t = Theme.Current; var dot = new Ellipse { Width = 10, Height = 10, Fill = Theme.B(Color.FromRgb(214, 60, 58)), Margin = new Thickness(16, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }; _time = Ui.Text("0:00", t.InkB, 14); System.Windows.Documents.Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);
            var stop = new PanelButton(14, "Stop recording") { Height = 28, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 5, 0), Background = t.HoverB, Content = Ui.Text("Stop", t.InkB, 13) }; stop.Click += (s, e) => { _ending = true; _time.Text = "Saving"; _tool.Stop(); };
            DockPanel.SetDock(dot, Dock.Left); DockPanel.SetDock(stop, Dock.Right); return new DockPanel { Children = { dot, stop, _time } };
        }
        protected override void OnClosed(EventArgs e) { _tick.Stop(); base.OnClosed(e); }
    }
}
