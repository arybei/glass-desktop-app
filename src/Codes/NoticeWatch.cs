using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Looks for login codes in notifications as they arrive, also those of an iPhone that Phone Link shows. Windows tells programs like ours nothing by itself, so it asks every two seconds. UI thread.
    internal static class NoticeWatch
    {
        static DispatcherTimer _tick; static HashSet<uint> _known; static bool _busy; static int _failed;
        public static void Follow()
        {
            var on = LoginCodes.On && !GameMode.Active; if (on == (_tick != null)) return; if (!on) { Stop(); return; }
            _known = null; _failed = 0; _tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) }; _tick.Tick += (s, e) => Look(); _tick.Start();
        }
        public static void Stop() { _tick?.Stop(); _tick = null; _known = null; }
        internal static async void Look()
        {
            if (_busy) return; _busy = true; try
            {
                var all = await NoticeService.Read(); if (_tick == null) return; if (all == null) { if (++_failed >= 5) _tick.Interval = TimeSpan.FromMinutes(5); return; } _failed = 0; _tick.Interval = TimeSpan.FromSeconds(2);
                var first = _known == null; var fresh = first ? new List<Notice>() : all.Where(n => !_known.Contains(n.Id)).ToList(); _known = new HashSet<uint>(all.Select(n => n.Id));
                foreach (var n in fresh) { var sms = (n.AppId ?? "").EndsWith("MobileSMS", StringComparison.OrdinalIgnoreCase); if (LoginCodes.Came(sms ? "SMS" : n.App.Length > 0 ? n.App : "a notification", sms, n.Title + "\n" + n.Body, n.Body)) break; }
            }
            catch (Exception x) { Log.Write("notice codes: " + x.GetType().Name); }
            finally { _busy = false; }
        }
    }
}
