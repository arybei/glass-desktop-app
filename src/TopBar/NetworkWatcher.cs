using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace GlassDesktop
{
    internal enum NetKind { Offline, Wired, Wifi }

    /// Which kind of connection carries the default route. Only listens to change events and never sends anything.
    internal sealed class NetworkWatcher : IDisposable
    {
        [DllImport("iphlpapi")] static extern int GetBestInterface(uint dest, out uint index);
        readonly Dispatcher _ui; readonly Action _changed; int _pending; volatile bool _closed;
        public NetKind Kind { get; private set; } = NetKind.Offline;
        public bool Known { get; private set; }

        public NetworkWatcher(Dispatcher ui, Action changed)
        {
            _ui = ui; _changed = changed;
            NetworkChange.NetworkAddressChanged += OnAddress; NetworkChange.NetworkAvailabilityChanged += OnAvailability;
            Refresh(0);
        }
        void OnAddress(object s, EventArgs e) => Refresh(400);
        void OnAvailability(object s, NetworkAvailabilityEventArgs e) => Refresh(400);
        /// Changes come in bursts, so they are read once after things settle.
        public void Refresh(int delay)
        {
            if (_closed || Interlocked.Exchange(ref _pending, 1) == 1) return;
            Task.Delay(delay).ContinueWith(_ =>
            {
                Interlocked.Exchange(ref _pending, 0);
                NetKind k;
                try { k = Read(); } catch (Exception x) { Log.Write("network state: " + x.GetType().Name); return; }
                if (_closed) return;
                _ui.BeginInvoke(new Action(() => { if (_closed || Known && k == Kind) return; Kind = k; Known = true; _changed(); }));
            }, TaskScheduler.Default);
        }
        static NetKind Read()
        {
            uint best; if (GetBestInterface(0x08080808, out best) != 0) best = 0;   // a routing table lookup, no traffic
            var up = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => new { Type = n.NetworkInterfaceType, IP = n.GetIPProperties() })
                .Where(n => n.IP.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any)))
                .Select(n => new { n.Type, Index = Index(n.IP) }).ToList();
            var route = up.FirstOrDefault(n => best != 0 && n.Index == best && (IsWifi(n.Type) || IsWired(n.Type)));
            if (route != null) return IsWifi(route.Type) ? NetKind.Wifi : NetKind.Wired;
            // Through a VPN, or IPv6 only: name the physical link below it.
            if (up.Any(n => IsWired(n.Type))) return NetKind.Wired;
            if (up.Any(n => IsWifi(n.Type))) return NetKind.Wifi;
            return best != 0 && up.Count > 0 ? NetKind.Wired : NetKind.Offline;
        }
        static uint Index(IPInterfaceProperties p) { try { return (uint)(p.GetIPv4Properties()?.Index ?? 0); } catch (NetworkInformationException) { return 0; } }
        static bool IsWifi(NetworkInterfaceType t) => t == NetworkInterfaceType.Wireless80211;
        static bool IsWired(NetworkInterfaceType t) => t == NetworkInterfaceType.Ethernet || t == NetworkInterfaceType.GigabitEthernet || t == NetworkInterfaceType.FastEthernetT || t == NetworkInterfaceType.FastEthernetFx || t == NetworkInterfaceType.Ethernet3Megabit;
        public void Dispose() { _closed = true; NetworkChange.NetworkAddressChanged -= OnAddress; NetworkChange.NetworkAvailabilityChanged -= OnAvailability; }
    }
}
