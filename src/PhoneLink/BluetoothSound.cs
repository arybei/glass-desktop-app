using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace GlassDesktop
{
    /// The phone's sound over Bluetooth is played by Windows itself, so Discord and others do not hear it together with a window of ours. While the same sound comes over Wi-Fi, this one is muted.
    /// Windows remembers a muted sound, so it is written down until it is on again.
    internal static class BluetoothSound
    {
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevices { void Outputs(int flow, int mask, out IList_ c); }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IList_ { void Count(out int n); void Item(int i, out IDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevice { void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IManager { void A(); void B(); void Sessions(out ISessions s); }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISessions { void Count(out int n); void Get(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISession { void State(out int s); void Name([MarshalAs(UnmanagedType.LPWStr)] out string s); void C(); void D(); void E(); void F(); void G(); void H(); void I(); void Id([MarshalAs(UnmanagedType.LPWStr)] out string s); }
        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IVolume { void A(); void B(); void SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid c); void GetMute([MarshalAs(UnmanagedType.Bool)] out bool m); }
        static readonly object Lock = new object(); static bool _quiet; static Timer _again;

        /// Any thread. Bluetooth may connect again in between, so it is looked at every two seconds while it has to be quiet.
        public static void Quiet(bool on)
        {
            lock (Lock)
            {
                if (_quiet == on) return; _quiet = on; _again?.Dispose(); _again = null; if (on) { Note(true); _again = new Timer(_ => Look(), null, 0, 2000); } else Task.Run(() => Look());
            }
        }
        /// At the start: we did not get to it last time.
        public static void Restore() { if (Settings.Current.PhoneBluetoothMuted) Task.Run(() => Look()); }
        /// Before quitting, at once.
        public static void Stop() { lock (Lock) { _quiet = false; _again?.Dispose(); _again = null; if (!Settings.Current.PhoneBluetoothMuted) return; } Look(); }
        static void Look()
        {
            lock (Lock) try { var n = Each(_quiet); if (!_quiet && n > 0) Note(false); } catch (Exception x) { Log.Write("bluetooth sound: " + x.GetType().Name); }
        }
        internal static bool IsPhone(string id, string name) => id != null && name != null && id.IndexOf(@"\svchost.exe%b", StringComparison.OrdinalIgnoreCase) >= 0 && name.IndexOf("A2DP", StringComparison.OrdinalIgnoreCase) >= 0;
        static int Each(bool? mute)
        {
            var found = 0; _was = null; IList_ list; ((IDevices)AudioDevices.CreateEnumerator()).Outputs(0, 1, out list); int n; list.Count(out n);
            for (var i = 0; i < n; i++)
            {
                ISessions all; int k; try { IDevice d; list.Item(i, out d); var iid = typeof(IManager).GUID; object o; d.Activate(ref iid, 23, IntPtr.Zero, out o); ((IManager)o).Sessions(out all); all.Count(out k); } catch (Exception) { continue; }      // just unplugged
                for (var j = 0; j < k; j++) try { object s; all.Get(j, out s); string id, name; ((ISession)s).Id(out id); ((ISession)s).Name(out name); if (!IsPhone(id, name)) continue; found++; var v = (IVolume)s; bool was; v.GetMute(out was); _was = was; var us = Guid.Empty; if (mute != null && was != mute) v.SetMute(mute.Value, ref us); } catch (Exception) { }
            }
            return found;
        }
        static void Note(bool muted) { if (Settings.Current.PhoneBluetoothMuted == muted) return; Settings.Current.PhoneBluetoothMuted = muted; SaveNote(); }
        /// Writing settings belongs to the UI thread. Tests leave this empty.
        internal static Action SaveNote = () => { };
        static bool? _was; internal static int CountForTest() => Each(null); internal static bool? MutedForTest() { lock (Lock) { Each(null); return _was; } }
    }
}
