using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Devices.Enumeration;

namespace GlassDesktop
{
    internal sealed class Battery { public string Id, Name; public int Level; }
    /// What connected Bluetooth devices last told Windows about their battery. Every five minutes and when the quick panel opens. UI thread.
    internal static class Batteries
    {
        internal const int Low = 15; const string Level = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2", Linked = "{83DA6326-97A6-4088-9453-A1923F573B29} 15", Box = "System.Devices.ContainerId";
        public static List<Battery> All = new List<Battery>(); internal static Battery FromApp; internal static DateTime FromAppAt; public static event Action Changed; static DispatcherTimer _timer; static bool _busy; static readonly Dictionary<string, int> Before = new Dictionary<string, int>(); internal static Func<Task<List<Battery>>> Read = Load; internal static Action<Battery> Warn;
        public static void Follow() { var on = Settings.Current.Batteries && !GameMode.Active; if (on == (_timer != null)) return; if (!on) { Stop(); All = new List<Battery>(); Changed?.Invoke(); return; } _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(5) }; _timer.Tick += (s, e) => Refresh(); _timer.Start(); Refresh(); }
        public static void Stop() { _timer?.Stop(); _timer = null; }
        public static async void Refresh()
        {
            if (_busy || _timer == null) return; _busy = true; List<Battery> now = null; try { now = await Read(); } catch (Exception x) { Log.Write("batteries: " + x.GetType().Name); } finally { _busy = false; } if (now == null || _timer == null) return;
            // Windows may keep an old value, so only a level seen falling is worth a warning.
            foreach (var b in now) { int was; if (Before.TryGetValue(b.Id, out was) && was > Low && b.Level <= Low) Warn?.Invoke(b); Before[b.Id] = b.Level; }
            All = now; Changed?.Invoke();
        }
        /// From our app on the phone, which knows better than Windows.
        public static void Report(Battery b) { FromApp = b; FromAppAt = DateTime.UtcNow; if (_timer == null) return; int was; if (Before.TryGetValue(b.Id, out was) && was > Low && b.Level <= Low) Warn?.Invoke(b); Before[b.Id] = b.Level; Changed?.Invoke(); }
        public static List<Battery> Shown => FromApp == null || (DateTime.UtcNow - FromAppAt).TotalMinutes > 15 ? All : new[] { FromApp }.Concat(All.Where(b => b.Name.IndexOf("iphone", StringComparison.OrdinalIgnoreCase) < 0)).ToList();
        static async Task<List<Battery>> Load()
        {
            var nodes = (await DeviceInformation.FindAllAsync("System.Devices.DeviceInstanceId:~<\"BTH\"", new[] { Level, Linked, Box }, DeviceInformationKind.Device).AsTask().ConfigureAwait(false)).ToList(); object Of(DeviceInformation d, string k) { object v; return d.Properties.TryGetValue(k, out v) ? v : null; }
            var list = new List<Battery>(); foreach (var g in nodes.Where(d => Of(d, Box) != null).GroupBy(d => Of(d, Box).ToString())) { var v = g.Select(d => Of(d, Level)).FirstOrDefault(x => x is byte); if (v == null || !g.Any(d => Of(d, Linked) as bool? == true)) continue; var box = await DeviceInformation.CreateFromIdAsync("{" + g.Key.Trim('{', '}') + "}", new string[0], DeviceInformationKind.DeviceContainer).AsTask().ConfigureAwait(false); list.Add(new Battery { Id = g.Key, Name = box.Name, Level = Math.Min(100, (int)(byte)v) }); }
            return list.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }
}
