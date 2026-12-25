using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace GlassDesktop
{
    internal sealed class Notice { public uint Id; public string App, AppId, Title, Body; public DateTimeOffset When; }

    /// The notifications Windows still holds, and its do-not-disturb switch. Nothing is stored or logged.
    internal static class NoticeService
    {
        [ComImport, Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IQuietHours { [PreserveSig] int Get([MarshalAs(UnmanagedType.LPWStr)] out string id); [PreserveSig] int Set([MarshalAs(UnmanagedType.LPWStr)] string id); }
        const string Off = "Microsoft.QuietHoursProfile.Unrestricted", On = "Microsoft.QuietHoursProfile.PriorityOnly";
        static T Quiet<T>(Func<IQuietHours, T> f, T failed)
        {
            try { var q = (IQuietHours)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("f53321fa-34f8-4b7f-b9a3-361877cb94cf"))); try { return f(q); } finally { Marshal.ReleaseComObject(q); } }
            catch (Exception x) { Log.Write("do not disturb: " + x.GetType().Name); return failed; }
        }

        // Seams for the tests.
        /// Null when Windows does not say.
        internal static Func<bool?> GetQuiet = () => Quiet<bool?>(q => { string s; return q.Get(out s) == 0 && s != null ? s != Off : (bool?)null; }, null);
        internal static Func<bool, bool> SetQuiet = on => Quiet(q => q.Set(on ? On : Off) == 0, false);
        /// Newest first; null when Windows does not let us read them.
        internal static Func<Task<List<Notice>>> Read = ReadAll; internal static Action<uint> Remove = id => { try { UserNotificationListener.Current.RemoveNotification(id); } catch (Exception x) { Log.Write("notification not removed: " + x.GetType().Name); } };

        static async Task<List<Notice>> ReadAll()
        {
            try
            {
                var l = UserNotificationListener.Current; if (l.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed && await l.RequestAccessAsync().AsTask().ConfigureAwait(false) != UserNotificationListenerAccessStatus.Allowed) return null;
                var all = await l.GetNotificationsAsync(NotificationKinds.Toast).AsTask().ConfigureAwait(false); var r = new List<Notice>();
                foreach (var n in all)
                {
                    var o = new Notice { Id = n.Id, When = n.CreationTime, App = "", Title = "", Body = "" };
                    try { o.App = n.AppInfo.DisplayInfo.DisplayName; o.AppId = n.AppInfo.AppUserModelId; } catch (Exception) { }
                    try { var t = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(x => (x.Text ?? "").Trim()).Where(x => x.Length > 0).ToList(); if (t != null && t.Count > 0) { o.Title = t[0]; o.Body = string.Join("\n", t.Skip(1)); } } catch (Exception) { }
                    if (o.Title.Length > 0 || o.App.Length > 0) r.Add(o);
                }
                return r.OrderByDescending(n => n.When).ToList();
            }
            catch (Exception x) { Log.Write("notifications: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); return null; }
        }
        internal static string Ago(DateTimeOffset when, DateTimeOffset now)
        {
            var d = now - when; if (d.TotalMinutes < 1) return "Now"; if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " min"; var c = System.Globalization.CultureInfo.CurrentCulture;
            return when.LocalDateTime.Date == now.LocalDateTime.Date ? when.LocalDateTime.ToString("t", c) : d.TotalDays < 6 ? when.LocalDateTime.ToString("ddd", c) : when.LocalDateTime.ToString("d MMM", c);
        }
    }
}
