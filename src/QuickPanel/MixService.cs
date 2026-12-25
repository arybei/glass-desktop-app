using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Media;

namespace GlassDesktop
{
    /// One app that has sound open. Key = the path of its program.
    internal sealed class AppSound { public string Key = "", Name = ""; public ImageSource Icon; public int Level; public bool Muted, Playing; }
    internal sealed class OutputDevice { public string Id = "", Name = ""; public bool Current; }
    internal sealed class MixState
    {
        public List<AppSound> Apps = new List<AppSound>(); public List<OutputDevice> Outputs = new List<OutputDevice>();
        public bool MicAvailable, MicMuted;
        /// DiscordListens: Discord has a microphone open, which it does in calls only.
        public bool DiscordRuns, DiscordListens, DiscordMuted;
    }
    internal interface IMixService : IPanelService
    {
        event Action<MixState> Changed;
        void SetAppLevel(string key, int percent); void SetAppMuted(string key, bool muted); void SetMicMuted(bool muted); void SetDiscordMuted(bool muted); void SetOutput(string id);
    }

    /// Volume per app, the microphone, Discord's use of the microphone, and the choice of output device.
    internal sealed class MixService : IMixService
    {
        [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Id; public int Pid; }
        [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Type, R1, R2, R3; public IntPtr A, B; }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumerator { void EnumAudioEndpoints(int flow, int mask, out ICollection c); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice d); }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICollection { void GetCount(out int n); void Item(int i, out IDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice { void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); void OpenPropertyStore(int access, out IStore s); void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore { void GetCount(out int n); void GetAt(int i, out PropertyKey k); void GetValue(ref PropertyKey k, out PropVariant v); }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessionManager { void A(); void B(); void GetSessionEnumerator(out ISessions s); }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessions { void GetCount(out int n); void GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISession
        {
            void GetState(out int state); void D1(); void D2(); void D3(); void D4(); void D5(); void D6(); void D7(); void D8();
            void D9(); void D10(); [PreserveSig] int GetProcessId(out int pid); [PreserveSig] int IsSystemSounds();
        }
        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISimpleVolume { void SetMasterVolume(float v, ref Guid c); void GetMasterVolume(out float v); void SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid c); void GetMute([MarshalAs(UnmanagedType.Bool)] out bool m); }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEndpointVolume { void A(); void B(); void C(); void D(); void E(); void F(); void G(); void H(); void I(); void J(); void K(); void SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid c); void GetMute([MarshalAs(UnmanagedType.Bool)] out bool m); }
        /// Not documented by Microsoft, but what every device switcher uses; unchanged since Windows 7.
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig { void A(); void B(); void C(); void D(); void E(); void F(); void G(); void H(); void I(); void J(); void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role); }
        [DllImport("ole32")] static extern int PropVariantClear(ref PropVariant v);
        [DllImport("kernel32")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder s, ref int n);

        sealed class Known { public string Name; public ImageSource Icon; }
        readonly Serial _jobs = new Serial("mix"); readonly Dictionary<string, Known> _known = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, int> _wanted = new Dictionary<string, int>(); readonly Timer _timer; int _reading; bool _live; volatile int _hold;
        IEnumerator _devices; Guid _ours = Guid.NewGuid();
        public event Action<MixState> Changed;
        public MixService() { _timer = new Timer(_ => Read()); }

        void Read() { if (Interlocked.Exchange(ref _reading, 1) == 0) _jobs.Post(() => { _reading = 0; Publish(); }); }
        public void Refresh() => Read();
        // Sessions come and go without one event that covers it all, so look once a second, and only while the panel is open.
        public void Start() { _live = true; _timer.Change(0, 1000); }
        // With Discord's microphone muted the top bar shows a mark, which has to go away again: keep looking, but rarely.
        public void Stop() { _live = false; _timer.Change(_hold != 0 ? 3000 : Timeout.Infinite, 3000); }

        public void SetAppLevel(string key, int percent)
        {
            lock (_wanted) { var queued = _wanted.ContainsKey(key); _wanted[key] = percent; if (queued) return; }       // only the newest value of a drag
            _jobs.Post(() => { int p; lock (_wanted) { p = _wanted[key]; _wanted.Remove(key); } Each(0, key, v => { v.SetMasterVolume(Math.Max(0, Math.Min(100, p)) / 100f, ref _ours); v.SetMute(false, ref _ours); }); });
        }
        public void SetAppMuted(string key, bool muted) => _jobs.Post(() => { Each(0, key, v => v.SetMute(muted, ref _ours)); Publish(); });
        public void SetDiscordMuted(bool muted) => _jobs.Post(() => { Each(1, null, v => v.SetMute(muted, ref _ours)); Publish(); });
        public void SetMicMuted(bool muted) => _jobs.Post(() => { try { Mic()?.SetMute(muted, ref _ours); } finally { Publish(); } });
        public void SetOutput(string id) => _jobs.Post(() =>
        {
            try { var p = (IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"), true)); for (var role = 0; role < 3; role++) p.SetDefaultEndpoint(id, role); }
            finally { Publish(); }
        });

        internal static bool IsDiscord(string path)
        {
            var n = Path.GetFileNameWithoutExtension(path ?? "").ToLowerInvariant(); return n == "discord" || n == "discordptb" || n == "discordcanary";
        }
        IEnumerator Devices() => _devices ?? (_devices = (IEnumerator)AudioDevices.CreateEnumerator());
        static T Open<T>(IDevice d) where T : class { var iid = typeof(T).GUID; object o; d.Activate(ref iid, 23, IntPtr.Zero, out o); return (T)o; }
        IEndpointVolume Mic() { IDevice d; return Devices().GetDefaultAudioEndpoint(1, 2, out d) == 0 && d != null ? Open<IEndpointVolume>(d) : null; }
        IEnumerable<IDevice> All(int flow) { ICollection c; Devices().EnumAudioEndpoints(flow, 1, out c); int n; c.GetCount(out n); for (var i = 0; i < n; i++) { IDevice d; c.Item(i, out d); yield return d; } }

        /// Every open session on every device: an app may play on another device than the default one.
        IEnumerable<KeyValuePair<string, object>> Sessions(int flow)
        {
            var paths = new Dictionary<int, string>();
            foreach (var d in All(flow))
            {
                ISessions list; int n;
                try { Open<ISessionManager>(d).GetSessionEnumerator(out list); list.GetCount(out n); } catch (Exception) { continue; }     // the device just went away
                for (var i = 0; i < n; i++)
                {
                    object o; int state, pid; string path;
                    try { list.GetSession(i, out o); var s = (ISession)o; s.GetState(out state); if (state == 2 || s.IsSystemSounds() == 0 || s.GetProcessId(out pid) < 0 || pid == 0) continue; } catch (Exception) { continue; }
                    if (!paths.TryGetValue(pid, out path)) paths[pid] = path = PathOf(pid);
                    if (path != null) yield return new KeyValuePair<string, object>(path, o);
                }
            }
        }
        void Each(int flow, string key, Action<ISimpleVolume> act)
        {
            foreach (var s in Sessions(flow)) if (key == null ? IsDiscord(s.Key) : string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)) act((ISimpleVolume)s.Value);
        }
        static string PathOf(int pid)
        {
            var h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return null;
            try { var s = new StringBuilder(1024); int n = s.Capacity; return QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : null; } finally { CloseHandle(h); }
        }
        Known About(string path)
        {
            Known k; if (_known.TryGetValue(path, out k)) return k;
            k = new Known { Name = Path.GetFileNameWithoutExtension(path) };
            try { var d = FileVersionInfo.GetVersionInfo(path).FileDescription; if (!string.IsNullOrWhiteSpace(d)) k.Name = d.Trim(); } catch (Exception) { }
            try { k.Icon = AppCatalog.OnIconThread(() => AppCatalog.GetFileIcon(path, 40)); } catch (Exception) { }
            return _known[path] = k;
        }
        static string NameOf(IDevice d)
        {
            IStore s; d.OpenPropertyStore(0, out s); var k = new PropertyKey { Id = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 14 }; PropVariant v; s.GetValue(ref k, out v);
            try { return v.Type == 31 ? Marshal.PtrToStringUni(v.A) ?? "" : ""; } finally { PropVariantClear(ref v); }
        }
        void Publish()
        {
            var m = new MixState(); var apps = new Dictionary<string, AppSound>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in Sessions(0))
            {
                var v = (ISimpleVolume)s.Value; float f; bool mute; int state; v.GetMasterVolume(out f); v.GetMute(out mute); ((ISession)s.Value).GetState(out state);
                AppSound a; if (!apps.TryGetValue(s.Key, out a)) { var k = About(s.Key); apps[s.Key] = a = new AppSound { Key = s.Key, Name = k.Name, Icon = k.Icon, Muted = true }; }
                a.Level = Math.Max(a.Level, (int)Math.Round(f * 100)); a.Muted &= mute; a.Playing |= state == 1;
            }
            m.Apps = apps.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            bool listens = false, muted = true;
            foreach (var s in Sessions(1)) if (IsDiscord(s.Key)) { bool q; int state; ((ISession)s.Value).GetState(out state); ((ISimpleVolume)s.Value).GetMute(out q); listens |= state == 1; muted &= q; m.DiscordRuns = true; }
            m.DiscordListens = listens; m.DiscordMuted = m.DiscordRuns && muted; m.DiscordRuns |= m.Apps.Any(a => IsDiscord(a.Key));
            var mic = Mic(); if (mic != null) { bool q; mic.GetMute(out q); m.MicAvailable = true; m.MicMuted = q; }
            string current = null; IDevice now; if (Devices().GetDefaultAudioEndpoint(0, 0, out now) == 0 && now != null) now.GetId(out current);
            foreach (var d in All(0)) { string id; d.GetId(out id); m.Outputs.Add(new OutputDevice { Id = id, Name = NameOf(d), Current = id == current }); }
            var hold = m.DiscordMuted ? 1 : 0; if (hold != _hold) { _hold = hold; if (!_live) Stop(); }
            Changed?.Invoke(m);
        }
    }
}
