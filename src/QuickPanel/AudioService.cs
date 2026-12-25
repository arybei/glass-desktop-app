using System;
using System.Runtime.InteropServices;

namespace GlassDesktop
{
    /// Volume of the default playback device through CoreAudio.
    internal sealed class AudioService : IVolumeService
    {
        [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Id; public int Pid; }
        [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Type, R1, R2, R3; public IntPtr A, B; }
        [StructLayout(LayoutKind.Sequential)] struct VolumeData { public Guid Context; public int Muted; public float Level; }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            void RegisterEndpointNotificationCallback(IMMNotificationClient client);
            void UnregisterEndpointNotificationCallback(IMMNotificationClient client);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            void Activate(ref Guid iid, int clsCtx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            void OpenPropertyStore(int access, out IPropertyStore store);
        }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore { void GetCount(out int n); void GetAt(int i, out PropertyKey k); void GetValue(ref PropertyKey k, out PropVariant v); }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            void RegisterControlChangeNotify(IAudioEndpointVolumeCallback c);
            void UnregisterControlChangeNotify(IAudioEndpointVolumeCallback c);
            void GetChannelCount(out int n);
            void SetMasterVolumeLevel(float db, ref Guid context);
            void SetMasterVolumeLevelScalar(float level, ref Guid context);
            void GetMasterVolumeLevel(out float db);
            void GetMasterVolumeLevelScalar(out float level);
            void SetChannelVolumeLevel(int ch, float db, ref Guid context);
            void SetChannelVolumeLevelScalar(int ch, float level, ref Guid context);
            void GetChannelVolumeLevel(int ch, out float db);
            void GetChannelVolumeLevelScalar(int ch, out float level);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
        [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolumeCallback { [PreserveSig] int OnNotify(IntPtr data); }
        [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMNotificationClient
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
        }
        [DllImport("ole32")] static extern int PropVariantClear(ref PropVariant v);

        // CoreAudio forbids calling back into it from these, so they only queue work.
        sealed class Listener : IAudioEndpointVolumeCallback, IMMNotificationClient
        {
            readonly AudioService _s; public Listener(AudioService s) { _s = s; }
            public int OnNotify(IntPtr data)
            {
                // Our own changes are already on screen; echoing them back would fight the slider while it is dragged.
                if (data != IntPtr.Zero && Marshal.PtrToStructure<VolumeData>(data).Context != Ours) _s._jobs.Post(_s.Publish);
                return 0;
            }
            public int OnDefaultDeviceChanged(int flow, int role, string id) { if (flow == 0 && role == 0) _s._jobs.Post(_s.Rebind); return 0; }
            public int OnDeviceStateChanged(string id, int state) => 0;
            public int OnDeviceAdded(string id) => 0;
            public int OnDeviceRemoved(string id) => 0;
            public int OnPropertyValueChanged(string id, PropertyKey key) => 0;
        }

        static readonly Guid Ours = Guid.NewGuid();
        readonly Serial _jobs = new Serial("volume"); readonly Listener _listener;
        readonly object _lock = new object(); int _wanted = -1;
        IMMDeviceEnumerator _devices; IAudioEndpointVolume _volume; string _name = "", _full = ""; bool _live, _bound;

        public event Action<VolumeState> Changed;
        public AudioService() { _listener = new Listener(this); }

        public void Refresh() => _jobs.Post(() => { if (!_live) Rebind(); });
        public void Start() => _jobs.Post(() =>
        {
            if (_live) return;
            _live = true;
            try { Devices().RegisterEndpointNotificationCallback(_listener); } finally { Rebind(); }
        });
        public void Stop() => _jobs.Post(() =>
        {
            if (!_live) return;
            _live = false; Unbind();
            _devices.UnregisterEndpointNotificationCallback(_listener);
        });
        public void SetLevel(int percent)
        {
            // A drag produces far more values than the device needs: only the newest one is written.
            lock (_lock) { bool queued = _wanted >= 0; _wanted = Math.Max(0, Math.Min(100, percent)); if (queued) return; }
            _jobs.Post(() =>
            {
                int p; lock (_lock) { p = _wanted; _wanted = -1; }
                if (_volume == null) return;
                var c = Ours; _volume.SetMasterVolumeLevelScalar(p / 100f, ref c);
            });
        }
        public void SetMuted(bool muted) => _jobs.Post(() => { if (_volume == null) return; var c = Ours; _volume.SetMute(muted, ref c); });

        IMMDeviceEnumerator Devices() => _devices ?? (_devices = (IMMDeviceEnumerator)AudioDevices.CreateEnumerator());
        void Unbind()
        {
            var v = _volume; _volume = null;
            if (v != null && _bound) { _bound = false; try { v.UnregisterControlChangeNotify(_listener); } catch (Exception) { /* the device is gone */ } }
        }
        void Rebind()
        {
            Unbind(); _name = _full = "";
            try
            {
                IMMDevice d;
                if (Devices().GetDefaultAudioEndpoint(0, 0, out d) == 0 && d != null)
                {
                    var iid = typeof(IAudioEndpointVolume).GUID; object o; d.Activate(ref iid, 23, IntPtr.Zero, out o); _volume = (IAudioEndpointVolume)o;
                    IPropertyStore s; d.OpenPropertyStore(0, out s); _name = Read(s, 2); _full = Read(s, 14);
                    if (_live) { _volume.RegisterControlChangeNotify(_listener); _bound = true; }
                }
            }
            finally { Publish(); }
        }
        static string Read(IPropertyStore s, int pid)
        {
            var k = new PropertyKey { Id = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = pid }; PropVariant v; s.GetValue(ref k, out v);
            try { return v.Type == 31 ? Marshal.PtrToStringUni(v.A) ?? "" : ""; } finally { PropVariantClear(ref v); }
        }
        void Publish()
        {
            var s = new VolumeState { Device = _name, DeviceFull = _full };
            try
            {
                if (_volume != null) { float f; bool m; _volume.GetMasterVolumeLevelScalar(out f); _volume.GetMute(out m); s.Level = (int)Math.Round(f * 100); s.Muted = m; s.Available = true; }
            }
            finally { Changed?.Invoke(s); }
        }
    }
}
