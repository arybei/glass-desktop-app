using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;

namespace GlassDesktop
{
    internal enum PhoneState { Off, Connecting, On, Waiting, Failed }
    internal sealed class Phone { public string Id, Name; public PhoneState State; public string Why = ""; public ulong Bare; /* paired, but Windows has no sound from it yet: its Bluetooth address */ }

    /// The PC as a Bluetooth speaker for a phone that is paired with it. Windows does the playing; the connection lives as long as we hold it.
    /// Turned on, it stays on after a restart. When the phone goes away we only wait: calling it back would take it from the speaker it moved to. UI thread.
    internal static class PhoneAudio
    {
        const int Most = 3; static readonly Dictionary<string, AudioPlaybackConnection> Open_ = new Dictionary<string, AudioPlaybackConnection>(); static List<Phone> _all = new List<Phone>(); static bool _busy, _stopped, _started; static BluetoothDevice _link; static Dispatcher _ui;
        public static IReadOnlyList<Phone> All => _all;
        public static event Action Changed; public static event Action<Phone> Connected;
        static void Say() => Changed?.Invoke();

        /// After the start: what was on before is on again.
        public static async void Start() { _stopped = false; var want = Settings.Current.PhoneAudio; await Look(); if (string.IsNullOrEmpty(want)) { _started = true; return; } var p = _all.FirstOrDefault(x => x.Id == want); _started = true; if (p != null && p.State == PhoneState.Off) Set(p, true); }
        public static void Stop() { _stopped = true; Unlink(); foreach (var c in Open_.Values.ToList()) Drop(c); Open_.Clear(); }
        public static void Refresh() => Dispatcher.CurrentDispatcher.BeginInvoke(new Action(async () => await Look()), DispatcherPriority.Background);      // through the dispatcher, so that it continues on this thread
        internal static async Task Look()
        {
            _ui = Dispatcher.CurrentDispatcher; if (_busy) return; _busy = true;
            try
            {
                var found = await Task.Run(async () => (await DeviceInformation.FindAllAsync(AudioPlaybackConnection.GetDeviceSelector()).AsTask().ConfigureAwait(false)).Select(d => new Phone { Id = d.Id, Name = d.Name }).ToList()); found.AddRange(await Task.Run(() => Bare(found)));
                foreach (var f in found) { var old = _all.FirstOrDefault(x => x.Id == f.Id); if (old != null) { f.State = old.State; f.Why = old.Why; } }
                // One that is on stays in the list, also while Windows does not name it.
                _all = found.Concat(_all.Where(o => Open_.ContainsKey(o.Id) && found.All(f => f.Id != o.Id))).OrderBy(p => Open_.ContainsKey(p.Id) ? 0 : 1).ThenBy(p => p.Name).Take(Most).ToList();
            }
            catch (Exception x) { Log.Write("phone audio, list: " + x.GetType().Name); }
            finally { _busy = false; } Say();
            // Paired again after it was removed: on again, as it was before.
            var back = _stopped ? null : _all.FirstOrDefault(p => p.Bare == 0 && p.State == PhoneState.Off && p.Id == Settings.Current.PhoneAudio && !Open_.ContainsKey(p.Id)); if (back != null && _started) Set(back, true);
        }
        /// Paired phones Windows has no sound from. An iPhone can be paired and connected over the low energy link alone, which carries no music.
        static async Task<List<Phone>> Bare(List<Phone> have)
        {
            var r = new List<Phone>();
            try
            {
                foreach (var d in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)).AsTask().ConfigureAwait(false))
                    using (var b = await BluetoothDevice.FromIdAsync(d.Id).AsTask().ConfigureAwait(false)) if (b != null && b.ClassOfDevice.MajorClass == BluetoothMajorClass.Phone && !have.Any(p => Has(p, b.BluetoothAddress))) r.Add(new Phone { Id = "bare:" + b.BluetoothAddress.ToString("X12"), Name = d.Name, Bare = b.BluetoothAddress });
            }
            catch (Exception x) { Log.Write("phone audio, paired: " + x.GetType().Name); }
            return r;
        }
        static bool Has(Phone p, ulong address) => p.Bare == 0 && p.Id.IndexOf(address.ToString("X12"), StringComparison.OrdinalIgnoreCase) >= 0;

        static void Unlink() { var l = _link; _link = null; if (l == null) return; try { l.ConnectionStatusChanged -= OnLink; l.Dispose(); } catch (Exception x) { Log.Write("phone audio, link: " + x.GetType().Name); } }
        /// While we wait for the phone: once it is linked for whatever reason, the sound can be opened from here.
        static async void Watch(string id, AudioPlaybackConnection c)
        {
            Unlink();
            try
            {
                var found = await Task.Run(async () =>
                {
                    foreach (var d in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)).AsTask().ConfigureAwait(false)) { var b = await BluetoothDevice.FromIdAsync(d.Id).AsTask().ConfigureAwait(false); if (b == null) continue; if (id.IndexOf(b.BluetoothAddress.ToString("X12"), StringComparison.OrdinalIgnoreCase) >= 0) return b; b.Dispose(); }
                    return null;
                });
                if (found == null) return; if (Gone(id, c) || _link != null) { found.Dispose(); return; } _link = found; found.ConnectionStatusChanged += OnLink; if (found.ConnectionStatus == BluetoothConnectionStatus.Connected) OnLink(found, null);
            }
            catch (Exception x) { Log.Write("phone audio, link: " + x.GetType().Name); }
        }
        static void OnLink(BluetoothDevice b, object e)
        {
            _ui?.BeginInvoke(new Action(async () =>
            {
                try
                {
                    if (b != _link || b.ConnectionStatus != BluetoothConnectionStatus.Connected) return; Log.Write("phone audio: phone linked"); await Task.Delay(1500);      // the phone may open it by itself
                    var one = Open_.FirstOrDefault(x => b == _link && x.Key.IndexOf(b.BluetoothAddress.ToString("X12"), StringComparison.OrdinalIgnoreCase) >= 0); if (one.Value == null || one.Value.State == AudioPlaybackConnectionState.Opened) return;
                    var r = await one.Value.OpenAsync(); if (Gone(one.Key, one.Value)) return; Log.Write("phone audio, after the link: " + r.Status); if (r.Status == AudioPlaybackConnectionOpenResultStatus.Success) Put(one.Key, PhoneState.On);
                }
                catch (Exception x) { Log.Write("phone audio, link: " + x.GetType().Name); }
            }));
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Info { public int Size; public ulong Address; public uint Kind; public int Connected, Remembered, Paired; public long Seen1, Seen2, Used1, Used2; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name; }
        [DllImport("bthprops.cpl", CharSet = CharSet.Unicode)] static extern int BluetoothGetDeviceInfo(IntPtr radio, ref Info i);
        [DllImport("bthprops.cpl", CharSet = CharSet.Unicode)] static extern int BluetoothSetServiceState(IntPtr radio, ref Info i, ref Guid service, int on);
        /// Asks the phone what it offers, then has Windows set up its sound. What Windows answered.
        static async Task<int> SetUp(ulong address)
        {
            using (var b = await BluetoothDevice.FromBluetoothAddressAsync(address).AsTask().ConfigureAwait(false)) if (b != null) await b.GetRfcommServicesAsync(BluetoothCacheMode.Uncached).AsTask().ConfigureAwait(false);
            var i = new Info { Size = Marshal.SizeOf(typeof(Info)), Address = address }; var r = BluetoothGetDeviceInfo(IntPtr.Zero, ref i); if (r != 0) return r; var source = new Guid("0000110a-0000-1000-8000-00805f9b34fb"); return BluetoothSetServiceState(IntPtr.Zero, ref i, ref source, 1);
        }
        static string _setting = "";
        /// For two minutes, so there is time to pick up the phone and tap this PC in its list.
        static async void Prepare(Phone p)
        {
            var id = p.Id; var address = p.Bare; _setting = id; Put(id, PhoneState.Connecting); var end = DateTime.UtcNow.AddMinutes(2); var last = -1;
            while (DateTime.UtcNow < end)
            {
                try { var r = await Task.Run(() => SetUp(address)); if (r != last) Log.Write("phone audio, set up: " + r); last = r; } catch (Exception x) { Log.Write("phone audio, set up: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
                await Task.Delay(1500); if (_stopped || _setting != id) return; await Look(); if (_stopped || _setting != id) return;
                var real = _all.FirstOrDefault(x => Has(x, address)); if (real != null) { _setting = ""; Set(real, true); return; }
            }
            _setting = ""; Put(id, PhoneState.Failed, "Phone did not answer");
        }
        static void Put(string id, PhoneState s, string why = "") { var p = _all.FirstOrDefault(x => x.Id == id); if (p == null) return; var was = p.State; p.State = s; p.Why = why; Say(); if (s == PhoneState.On && was != PhoneState.On) Connected?.Invoke(p); }
        static void Drop(AudioPlaybackConnection c) { try { c.StateChanged -= OnState; c.Dispose(); } catch (Exception x) { Log.Write("phone audio, close: " + x.GetType().Name); } }
        static void OnState(AudioPlaybackConnection c, object e) { var id = c.DeviceId; _ui?.BeginInvoke(new Action(() => { AudioPlaybackConnection now; if (!Open_.TryGetValue(id, out now) || now != c) return; Log.Write("phone audio: " + c.State); Put(id, c.State == AudioPlaybackConnectionState.Opened ? PhoneState.On : PhoneState.Waiting); if (c.State != AudioPlaybackConnectionState.Opened && _link == null) Watch(id, c); })); }

        public static void Set(Phone p, bool on) => Set(p, on, false);
        static async void Set(Phone p, bool on, bool second)
        {
            var id = p.Id; _setting = ""; if (p.Bare != 0) { if (on) Prepare(p); else Put(id, PhoneState.Off); return; }
            AudioPlaybackConnection c; if (Open_.TryGetValue(id, out c)) { Open_.Remove(id); Drop(c); }
            Unlink(); if (!on) { if (Settings.Current.PhoneAudio == id) { Settings.Current.PhoneAudio = ""; Settings.SaveSoon(); } Put(id, PhoneState.Off); return; }
            Settings.Current.PhoneAudio = id; Settings.SaveSoon(); Put(id, PhoneState.Connecting); Log.Write("phone audio: on");
            foreach (var other in _all.Where(x => x.Id != id && Open_.ContainsKey(x.Id)).ToList()) { Drop(Open_[other.Id]); Open_.Remove(other.Id); Put(other.Id, PhoneState.Off); }      // one phone at a time
            try
            {
                c = AudioPlaybackConnection.TryCreateFromId(id); if (c == null) { Put(id, PhoneState.Failed, "Not available"); return; }
                Open_[id] = c; c.StateChanged += OnState; await c.StartAsync(); if (Gone(id, c)) return; var r = await c.OpenAsync(); if (Gone(id, c)) return;
                switch (r.Status)
                {
                    case AudioPlaybackConnectionOpenResultStatus.Success: Put(id, PhoneState.On); break;
                    // It did not answer. iPhones often do not when called, but they do connect when this PC is tapped on them, so keep listening. 0x8007001F is the same: the call ran out of time.
                    case AudioPlaybackConnectionOpenResultStatus.RequestTimedOut: case AudioPlaybackConnectionOpenResultStatus.UnknownFailure: Log.Write("phone audio: no answer, listening"); if (c.State != AudioPlaybackConnectionState.Opened) { Put(id, PhoneState.Waiting); Watch(id, c); } break;
                    default: Log.Write("phone audio: " + r.Status); Put(id, PhoneState.Failed, r.Status == AudioPlaybackConnectionOpenResultStatus.DeniedBySystem ? "Windows refused" : "Did not connect"); break;
                }
            }
            catch (Exception x) { Log.Write("phone audio: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); if (c != null && Gone(id, c)) return;
                // The phone was removed in Windows, or an earlier connection was closed a moment ago.
                if (c != null) { Open_.Remove(id); Drop(c); } Put(id, PhoneState.Connecting); await Task.Delay(1000); if (_stopped || Open_.ContainsKey(id) || Settings.Current.PhoneAudio != id) return; await Look();
                var now = _all.FirstOrDefault(y => y.Id == id); if (now == null) { Log.Write("phone audio: no longer paired"); return; }      // it was removed in Windows, and is off the list now
                if (!second && !Open_.ContainsKey(id)) { Set(now, true, true); return; } if (Open_.ContainsKey(id)) return;
                Put(id, PhoneState.Failed, "Did not connect");
            }
        }
        static bool Gone(string id, AudioPlaybackConnection c) { AudioPlaybackConnection now; return _stopped || !Open_.TryGetValue(id, out now) || now != c; }
        public static string Text(Phone p) => p.State == PhoneState.On ? "Connected" : p.State == PhoneState.Connecting ? p.Bare != 0 ? "Connect from phone" : "Connecting" : p.State == PhoneState.Waiting ? "Connect from phone" : p.State == PhoneState.Failed ? p.Why : "Off";
        public static string Help(Phone p) => p.State == PhoneState.Waiting || p.Bare != 0 && p.State == PhoneState.Connecting ? "On the phone, open Settings, Bluetooth and tap the name of this PC" : "Plays the sound of " + p.Name + " on this PC";
        /// Failed counts as off, so that one more click tries again.
        public static bool IsOn(Phone p) => p.State != PhoneState.Off && p.State != PhoneState.Failed;
    }
}
