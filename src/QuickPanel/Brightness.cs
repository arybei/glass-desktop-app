using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GlassDesktop
{
    internal sealed class ScreenLight { public int Screen, Level; }
    internal interface ILightService { event Action<List<ScreenLight>> Changed; void Refresh(); void Set(int screen, int percent); }

    /// The brightness of monitors that take orders over their cable (DDC/CI), as most do. They answer slowly, so all of it happens on one queue.
    internal sealed class LightService : ILightService
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)] struct PHYSICAL { public IntPtr Handle; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name; }
        [DllImport("dxva2")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr m, out int n);
        [DllImport("dxva2")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr m, int n, [Out] PHYSICAL[] all);
        [DllImport("dxva2")] static extern bool DestroyPhysicalMonitors(int n, PHYSICAL[] all);
        [DllImport("dxva2")] static extern bool GetMonitorBrightness(IntPtr h, out uint least, out uint now, out uint most);
        [DllImport("dxva2")] static extern bool SetMonitorBrightness(IntPtr h, uint to);
        public event Action<List<ScreenLight>> Changed; readonly Serial _jobs = new Serial("brightness"); readonly Dictionary<int, int> _want = new Dictionary<int, int>(); readonly Dictionary<int, uint[]> _range = new Dictionary<int, uint[]>();

        static T With<T>(int screen, Func<IntPtr, T> use, T none)
        {
            var all = Native.Monitors(); int n; if (screen >= all.Count || !GetNumberOfPhysicalMonitorsFromHMONITOR(all[screen], out n) || n < 1) return none; var p = new PHYSICAL[n]; if (!GetPhysicalMonitorsFromHMONITOR(all[screen], n, p)) return none;
            try { return use(p[0].Handle); } finally { DestroyPhysicalMonitors(n, p); }
        }
        public void Refresh() => _jobs.Post(() =>
        {
            var l = new List<ScreenLight>();
            for (int k = 0, n = Native.Monitors().Count; k < n; k++)
            {
                var r = With(k, h => { uint a, b, c; return GetMonitorBrightness(h, out a, out b, out c) && c > a ? new[] { a, b, c } : null; }, null); if (r == null) continue;
                _range[k] = r; lock (_want) if (_want.ContainsKey(k)) continue; l.Add(new ScreenLight { Screen = k, Level = (int)Math.Round(100.0 * (r[1] - r[0]) / (r[2] - r[0])) });
            }
            Changed?.Invoke(l);
        });
        /// While the slider moves only the latest place counts.
        public void Set(int screen, int percent)
        {
            lock (_want) { var waiting = _want.ContainsKey(screen); _want[screen] = percent; if (waiting) return; }
            _jobs.Post(async () =>
            {
                while (true)
                {
                    int to; lock (_want) to = _want[screen]; uint[] r; if (_range.TryGetValue(screen, out r)) With(screen, h => SetMonitorBrightness(h, r[0] + (uint)Math.Round((r[2] - r[0]) * Math.Max(0, Math.Min(100, to)) / 100.0)), false);
                    await Task.Delay(60).ConfigureAwait(false); lock (_want) if (_want[screen] == to) { _want.Remove(screen); return; }
                }
            });
        }
    }
}
