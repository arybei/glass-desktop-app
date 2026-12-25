// Reads, and with "set" flips and restores, do not disturb. Prints no notification content.
using System; using System.Runtime.InteropServices; using System.Threading; using System.Linq; using Windows.UI.Notifications; using Windows.UI.Notifications.Management;
static class ProbeTest {
  [ComImport, Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IQuiet { [PreserveSig] int Get([MarshalAs(UnmanagedType.LPWStr)] out string id); [PreserveSig] int Set([MarshalAs(UnmanagedType.LPWStr)] string id); }
  static void Main(string[] a) {
    try { var q=(IQuiet)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("f53321fa-34f8-4b7f-b9a3-361877cb94cf"))); string was, now; Console.WriteLine("note get 0x"+q.Get(out was).ToString("X8")+" "+was);
      if (a.Length>0 && was!=null) { var other=was.EndsWith("Unrestricted")?"Microsoft.QuietHoursProfile.PriorityOnly":"Microsoft.QuietHoursProfile.Unrestricted"; Console.WriteLine("note set 0x"+q.Set(other).ToString("X8")); Thread.Sleep(300); q.Get(out now); Console.WriteLine("note now "+now); q.Set(was); Thread.Sleep(300); q.Get(out now); Console.WriteLine("note restored "+(now==was)); } } catch(Exception x){ Console.WriteLine("note quiet failed "+x.GetType().Name+" 0x"+x.HResult.ToString("X8")); }
    try { var l=UserNotificationListener.Current; var t=System.WindowsRuntimeSystemExtensions.AsTask(l.GetNotificationsAsync(NotificationKinds.Toast)); t.Wait(5000); Console.WriteLine("note count "+t.Result.Count+", with app info "+t.Result.Count(n=>{ try { return n.AppInfo!=null; } catch { return false; } })); } catch(Exception x){ Console.WriteLine("note list failed "+x.GetType().Name); }
  } }
