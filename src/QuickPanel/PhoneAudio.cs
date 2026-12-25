using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;

namespace GlassDesktop
{
    internal enum PhoneState { Off, Connecting, On, Waiting, Failed }
    internal sealed class Phone { public string Id, Name; public PhoneState State; public string Why = ""; }

    /// The PC as a Bluetooth speaker for a phone that is paired with it. Windows does the playing; the connection lives as long as we hold it.
    /// Turned on, it stays on after a restart. When the phone goes away we only wait: calling it back would take it from the speaker it moved to. UI thread.
    internal static class PhoneAudio
    {
        const int Most = 3; static readonly Dictionary<string, AudioPlaybackConnection> Open_ = new Dictionary<string, AudioPlaybackConnection>(); static List<Phone> _all = new List<Phone>(); static bool _busy, _stopped; static Dispatcher _ui;
        public static IReadOnlyList<Phone> All => _all;
        public static event Action Changed; public static event Action<Phone> Connected;
        static void Say() => Changed?.Invoke();

        /// After the start: what was on before is on again.
        public static async void Start() { _stopped = false; var want = Settings.Current.PhoneAudio; await Look(); if (string.IsNullOrEmpty(want)) return; var p = _all.FirstOrDefault(x => x.Id == want); if (p != null && p.State == PhoneState.Off) Set(p, true); }
        public static void Stop() { _stopped = true; foreach (var c in Open_.Values.ToList()) Drop(c); Open_.Clear(); }
        public static void Refresh() => Dispatcher.CurrentDispatcher.BeginInvoke(new Action(async () => await Look()), DispatcherPriority.Background);      // through the dispatcher, so that it continues on this thread
        internal static async Task Look()
        {
            _ui = Dispatcher.CurrentDispatcher; if (_busy) return; _busy = true;
            try
            {
                var found = await Task.Run(async () => (await DeviceInformation.FindAllAsync(AudioPlaybackConnection.GetDeviceSelector()).AsTask().ConfigureAwait(false)).Select(d => new Phone { Id = d.Id, Name = d.Name }).ToList());
                foreach (var f in found) { var old = _all.FirstOrDefault(x => x.Id == f.Id); if (old != null) { f.State = old.State; f.Why = old.Why; } }
                // One that is on stays in the list, also while Windows does not name it.
                _all = found.Concat(_all.Where(o => Open_.ContainsKey(o.Id) && found.All(f => f.Id != o.Id))).OrderBy(p => Open_.ContainsKey(p.Id) ? 0 : 1).ThenBy(p => p.Name).Take(Most).ToList();
            }
            catch (Exception x) { Log.Write("phone audio, list: " + x.GetType().Name); }
            finally { _busy = false; } Say();
        }
        static void Put(string id, PhoneState s, string why = "") { var p = _all.FirstOrDefault(x => x.Id == id); if (p == null) return; var was = p.State; p.State = s; p.Why = why; Say(); if (s == PhoneState.On && was != PhoneState.On) Connected?.Invoke(p); }
        static void Drop(AudioPlaybackConnection c) { try { c.StateChanged -= OnState; c.Dispose(); } catch (Exception x) { Log.Write("phone audio, close: " + x.GetType().Name); } }
        static void OnState(AudioPlaybackConnection c, object e) { var id = c.DeviceId; _ui?.BeginInvoke(new Action(() => { AudioPlaybackConnection now; if (!Open_.TryGetValue(id, out now) || now != c) return; Put(id, c.State == AudioPlaybackConnectionState.Opened ? PhoneState.On : PhoneState.Waiting); })); }

        public static async void Set(Phone p, bool on)
        {
            var id = p.Id; AudioPlaybackConnection c; if (Open_.TryGetValue(id, out c)) { Open_.Remove(id); Drop(c); }
            if (!on) { if (Settings.Current.PhoneAudio == id) { Settings.Current.PhoneAudio = ""; Settings.SaveSoon(); } Put(id, PhoneState.Off); return; }
            Settings.Current.PhoneAudio = id; Settings.SaveSoon(); Put(id, PhoneState.Connecting);
            foreach (var other in _all.Where(x => x.Id != id && Open_.ContainsKey(x.Id)).ToList()) { Drop(Open_[other.Id]); Open_.Remove(other.Id); Put(other.Id, PhoneState.Off); }      // one phone at a time
            try
            {
                c = AudioPlaybackConnection.TryCreateFromId(id); if (c == null) { Put(id, PhoneState.Failed, "Not available"); return; }
                Open_[id] = c; c.StateChanged += OnState; await c.StartAsync(); if (Gone(id, c)) return; var r = await c.OpenAsync(); if (Gone(id, c)) return;
                switch (r.Status)
                {
                    case AudioPlaybackConnectionOpenResultStatus.Success: Put(id, PhoneState.On); break;
                    case AudioPlaybackConnectionOpenResultStatus.RequestTimedOut: Put(id, PhoneState.Waiting); break;      // out of reach: it can still connect from the phone
                    default: Log.Write("phone audio: " + r.Status); Put(id, PhoneState.Failed, r.Status == AudioPlaybackConnectionOpenResultStatus.DeniedBySystem ? "Windows refused" : "Did not connect"); break;
                }
            }
            catch (Exception x) { Log.Write("phone audio: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); if (!Gone(id, c)) Put(id, PhoneState.Failed, "Did not connect"); }
        }
        static bool Gone(string id, AudioPlaybackConnection c) { AudioPlaybackConnection now; return _stopped || !Open_.TryGetValue(id, out now) || now != c; }
        public static string Text(Phone p) => p.State == PhoneState.On ? "Connected" : p.State == PhoneState.Connecting ? "Connecting" : p.State == PhoneState.Waiting ? "Waiting for phone" : p.State == PhoneState.Failed ? p.Why : "Off";
        /// Failed counts as off, so that one more click tries again.
        public static bool IsOn(Phone p) => p.State != PhoneState.Off && p.State != PhoneState.Failed;
    }
}
