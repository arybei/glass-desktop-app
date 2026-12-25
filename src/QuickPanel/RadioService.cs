using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace GlassDesktop
{
    /// Wi-Fi and Bluetooth through Windows.Devices.Radios.
    internal sealed class RadioService : IRadioService
    {
        readonly Serial _jobs = new Serial("radios"); IReadOnlyList<Radio> _radios = new Radio[0]; bool _live;
        public event Action<RadioId, RadioInfo> Changed;

        public void Refresh() => _jobs.Post(async () => { if (!_live) { await Load().ConfigureAwait(false); Publish(); } });
        public void Start() => _jobs.Post(async () =>
        {
            if (_live) return;
            _live = true;
            try
            {
                await Load().ConfigureAwait(false);
                foreach (var r in _radios) r.StateChanged += OnRadio;
                NetworkInformation.NetworkStatusChanged += OnNetwork;
            }
            finally { Publish(); }
        });
        public void Stop() => _jobs.Post(() =>
        {
            if (!_live) return;
            _live = false;
            foreach (var r in _radios) r.StateChanged -= OnRadio;
            NetworkInformation.NetworkStatusChanged -= OnNetwork;
        });
        public void Set(RadioId id, bool on) => _jobs.Post(async () =>
        {
            // Always publish afterwards: when Windows refuses, the switch must go back to the truth.
            try
            {
                if (await Radio.RequestAccessAsync().AsTask().ConfigureAwait(false) != RadioAccessStatus.Allowed) { Log.Write("quick panel, radios: access refused"); return; }
                foreach (var r in Of(id))
                    if (await r.SetStateAsync(on ? RadioState.On : RadioState.Off).AsTask().ConfigureAwait(false) != RadioAccessStatus.Allowed) Log.Write("quick panel, radios: change refused");
            }
            finally { Publish(); }
        });

        async Task Load() => _radios = await Radio.GetRadiosAsync().AsTask().ConfigureAwait(false);
        void OnRadio(Radio sender, object args) => _jobs.Post(Publish);
        void OnNetwork(object sender) => _jobs.Post(Publish);
        IEnumerable<Radio> Of(RadioId id) => _radios.Where(r => r.Kind == (id == RadioId.WiFi ? RadioKind.WiFi : RadioKind.Bluetooth));

        void Publish()
        {
            foreach (var id in new[] { RadioId.WiFi, RadioId.Bluetooth })
            {
                var s = new RadioInfo();
                try
                {
                    // Disabled = blocked by a hardware switch or policy, so there is nothing to toggle.
                    var states = Of(id).Select(r => r.State).ToList();
                    s.On = states.Contains(RadioState.On); s.Available = s.On || states.Contains(RadioState.Off);
                    if (s.On && id == RadioId.WiFi) s.Detail = Network();
                }
                finally { Changed?.Invoke(id, s); }
            }
        }
        // The profile name, not GetConnectedSsid: that one can raise the Windows location prompt.
        static string Network()
        {
            try { return NetworkInformation.GetConnectionProfiles().FirstOrDefault(p => p.IsWlanConnectionProfile && p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)?.ProfileName; }
            catch (Exception x) { Log.Write("quick panel, network: 0x" + x.HResult.ToString("X8")); return null; }
        }
    }
}
