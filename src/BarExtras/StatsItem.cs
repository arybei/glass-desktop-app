using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GlassDesktop
{
    /// Cpu is -1 until two readings exist.
    internal sealed class StatsSample { public int Cpu = -1, Memory, Gpu = -1, Heat; public double Down, Up; /* bytes a second */ }

    /// CPU, memory and network every two seconds, for as long as somebody watches. Runs on a pool thread.
    internal sealed class StatsSampler
    {
        [StructLayout(LayoutKind.Sequential)] struct MEMORY { public int Size, Load; public long a, b, c, d, e, f, g; }
        [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref MEMORY m);
        [DllImport("iphlpapi")] static extern int GetIfTable2(out IntPtr table);
        [DllImport("iphlpapi")] static extern void FreeMibTable(IntPtr table);
        // MIB_IF_ROW2, x64
        const int Row = 1352, First = 8, TypeAt = 1128, FlagsAt = 1152, OperAt = 1156, InAt = 1208, OutAt = 1280;

        public static readonly StatsSampler Shared = new StatsSampler();
        /// Pool thread.
        public event Action<StatsSample> Changed;
        readonly object _lock = new object(); Timer _timer; int _users; long _idle, _total, _at; Dictionary<long, long[]> _net = new Dictionary<long, long[]>();
        internal bool RunningForTest { get { lock (_lock) return _timer != null; } }

        public void Start() { lock (_lock) if (_users++ == 0) { _idle = _total = _at = 0; _net.Clear(); _timer = new Timer(Tick, null, 0, Timeout.Infinite); } }
        public void Stop() { lock (_lock) if (--_users == 0) { _timer.Dispose(); _timer = null; _gpu.Dispose(); } }
        readonly GpuReader _gpu = new GpuReader();
        void Tick(object _)
        {
            StatsSample s; lock (_lock) { if (_timer == null) return; var first = _at == 0; s = Read(); _timer.Change(first ? 1000 : 2000, Timeout.Infinite); }
            Changed?.Invoke(s);
        }
        internal StatsSample Read()
        {
            var s = new StatsSample(); long idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                var total = kernel + user; if (_total > 0) s.Cpu = Busy(idle - _idle, total - _total); _idle = idle; _total = total;       // kernel time includes idle time
            }
            var m = new MEMORY { Size = Marshal.SizeOf(typeof(MEMORY)) }; if (GlobalMemoryStatusEx(ref m)) s.Memory = m.Load;
            var c = Settings.Current; if (c.StatsGpu) s.Gpu = _gpu.Use(); if (c.StatsHeat) s.Heat = GpuReader.Heat();
            var now = Stopwatch.GetTimestamp(); var seconds = _at == 0 ? 0 : (now - _at) / (double)Stopwatch.Frequency; _at = now;
            var next = Counters(); long down = 0, up = 0; long[] old;
            foreach (var n in next) if (_net.TryGetValue(n.Key, out old)) { down += Math.Max(0, n.Value[0] - old[0]); up += Math.Max(0, n.Value[1] - old[1]); }
            _net = next; if (seconds > 0) { s.Down = down / seconds; s.Up = up / seconds; }
            return s;
        }
        internal static int Busy(long idle, long total) => total <= 0 ? 0 : (int)Math.Max(0, Math.Min(100, Math.Round(100.0 * (total - idle) / total)));
        /// Bytes in and out of every real network adapter. Virtual ones and VPNs would count the same traffic twice.
        static Dictionary<long, long[]> Counters()
        {
            var r = new Dictionary<long, long[]>(); IntPtr t; if (GetIfTable2(out t) != 0) return r;
            try
            {
                for (int i = 0, n = Marshal.ReadInt32(t); i < n; i++)
                {
                    var p = t + First + i * Row; var flags = Marshal.ReadByte(p, FlagsAt);
                    if ((flags & 1) == 0 || (flags & 2) != 0 || Marshal.ReadInt32(p, OperAt) != 1 || Marshal.ReadInt32(p, TypeAt) == 24) continue;       // hardware, no filter, up, no loopback
                    r[Marshal.ReadInt64(p)] = new[] { Marshal.ReadInt64(p, InAt), Marshal.ReadInt64(p, OutAt) };
                }
            }
            finally { FreeMibTable(t); }
            return r;
        }
    }

    /// CPU, memory and network speed. Every number has a fixed place, so nothing moves.
    public sealed class StatsItem : BarItem
    {
        public event Action Clicked;
        readonly StatsSampler _source; bool _running; StatsSample _last = new StatsSample(); TextBlock _cpu, _memory, _down, _up, _gpu, _heat;
        internal bool RunningForTest => _running;

        public StatsItem() : this(StatsSampler.Shared) { }
        internal StatsItem(StatsSampler source) { _source = source; _source.Changed += OnSample; IsVisibleChanged += (s, e) => Run(); Begin(); }

        protected override void Build()
        {
            var t = Theme.Current; _cpu = Cell("100%"); _memory = Cell("100%"); _down = Cell("888 MB/s"); _up = Cell("888 MB/s"); _gpu = Cell("100%"); _heat = Cell("100°");
            var c = Settings.Current; _built = Which(); var row = new StackPanel { Orientation = Orientation.Horizontal }; double Gap() => row.Children.Count == 0 ? 0 : 12;
            if (c.StatsCpu) { row.Children.Add(Label("CPU", Gap())); row.Children.Add(_cpu); } if (c.StatsMemory) { row.Children.Add(Label("RAM", Gap())); row.Children.Add(_memory); }
            if (c.StatsGpu || c.StatsHeat && _last.Heat > 0) { row.Children.Add(Label("GPU", Gap())); if (c.StatsGpu) row.Children.Add(_gpu); if (c.StatsHeat && _last.Heat > 0) { _heat.Margin = new Thickness(c.StatsGpu ? 6 : 0, 0, 0, 0); row.Children.Add(_heat); } }
            if (c.StatsDown) { row.Children.Add(Arrow("M12 5v14M6 13l6 6 6-6", Gap())); row.Children.Add(_down); } if (c.StatsUp) { row.Children.Add(Arrow("M12 19V5M6 11l6-6 6 6", Gap())); row.Children.Add(_up); }
            Child = Button = new BarButton(row, 24, new Thickness(8, 0, 8, 0), false, () => Clicked?.Invoke());
        }
        int _built; static int Which() { var c = Settings.Current; return !c.TopBarStats ? 0 : (c.StatsCpu ? 1 : 0) | (c.StatsMemory ? 2 : 0) | (c.StatsDown ? 4 : 0) | (c.StatsUp ? 8 : 0) | (c.StatsGpu ? 16 : 0) | (c.StatsHeat ? 32 : 0); }
        static TextBlock Label(string s, double gap) { var b = Ui.Text(s, Theme.Current.SubB, 12); b.Margin = new Thickness(gap, 0, 4, 0); return b; }
        /// As wide as the widest text it can get.
        static TextBlock Cell(string widest)
        {
            var b = Ui.Text(widest, Theme.Current.InkB, 13); b.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); Typography.SetNumeralAlignment(b, FontNumeralAlignment.Tabular);
            b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); b.Width = Math.Ceiling(b.DesiredSize.Width) + 1; b.TextAlignment = TextAlignment.Right; b.TextTrimming = TextTrimming.None; b.Text = ""; return b;
        }
        static FrameworkElement Arrow(string path, double gap)
        {
            var p = new Path { Data = Geometry.Parse(path), Stroke = Theme.Current.SubB, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            return new Viewbox { Width = 12, Height = 12, Margin = new Thickness(gap, 0, 2, 0), Child = new Canvas { Width = 24, Height = 24, Children = { p } }, IsHitTestVisible = false };
        }
        protected override void Configure() { if (Which() != 0 && Which() != _built) Build(); Visibility = Which() != 0 ? Visibility.Visible : Visibility.Collapsed; Run(); }
        /// Only while it can be seen: a bar hidden behind a full-screen app costs nothing.
        void Run()
        {
            var on = IsVisible && Which() != 0 && !Disposed; if (on == _running) return; _running = on;
            if (on) _source.Start(); else _source.Stop();
        }
        void OnSample(StatsSample s) => Post(() => { if (_running) { var heat = _last.Heat > 0; _last = s; if (heat != s.Heat > 0) Build(); Update(); } });
        protected override void Update()
        {
            var s = _last; Put(_cpu, s.Cpu < 0 ? "\u2013" : s.Cpu + "%"); Put(_memory, s.Memory > 0 ? s.Memory + "%" : "\u2013"); Put(_down, Speed(s.Down)); Put(_up, Speed(s.Up));
            Put(_gpu, s.Gpu < 0 ? "\u2013" : s.Gpu + "%"); Put(_heat, s.Heat + "\u00B0");
            var c = Settings.Current; AutomationProperties.SetName(Button, (c.StatsGpu ? "graphics card " + _gpu.Text + ", " : "") + (c.StatsHeat && s.Heat > 0 ? "graphics card " + s.Heat + " degrees, " : "") + (c.StatsCpu ? "CPU " + _cpu.Text + ", " : "") + (c.StatsMemory ? "memory " + _memory.Text + ", " : "") + (c.StatsDown ? "download " + _down.Text + ", " : "") + (c.StatsUp ? "upload " + _up.Text + ", " : "") + "open Task Manager");
        }
        static void Put(TextBlock b, string s) { if (b.Text != s) b.Text = s; }
        internal static string Speed(double bytes)
        {
            var v = bytes / 1024; var unit = " KB/s"; if (Math.Round(v) >= 1000) { v /= 1024; unit = " MB/s"; } if (Math.Round(v) >= 1000) { v /= 1024; unit = " GB/s"; }
            return v.ToString(unit != " KB/s" && Math.Round(v, 1) < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + unit;
        }
        protected override void Release() { Run(); _source.Changed -= OnSample; }
    }
}
