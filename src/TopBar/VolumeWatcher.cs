using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Listens to the volume of the default playback device. Read-only: it never changes anything.
    /// All COM work happens on pool threads (MTA); results are coalesced onto the UI thread.
    internal sealed class VolumeWatcher : IDisposable
    {
        internal sealed class State { public bool Device, Muted; public int Percent; }
        const int S_OK = 0, eRender = 0, eMultimedia = 1;

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient c);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient c);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback c);
            [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback c);
            [PreserveSig] int GetChannelCount(out uint n);
            [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float v, IntPtr ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
            [PreserveSig] int SetChannelVolumeLevel(uint c, float db, IntPtr ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint c, float v, IntPtr ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint c, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint c, out float v);
            [PreserveSig] int SetMute(int mute, IntPtr ctx);
            [PreserveSig] int GetMute(out int mute);
        }
        [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolumeCallback { [PreserveSig] int OnNotify(IntPtr data); }
        [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid Id; public int Pid; }
        [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMNotificationClient
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PROPERTYKEY key);
        }

        /// One per bound device, so late notifications of the previous device are ignored.
        sealed class VolumeSink : IAudioEndpointVolumeCallback
        {
            readonly VolumeWatcher _w; public VolumeSink(VolumeWatcher w) { _w = w; }
            public int OnNotify(IntPtr p)
            {
                try
                {   // AUDIO_VOLUME_NOTIFICATION_DATA: GUID context, BOOL muted, float master, ...
                    if (p != IntPtr.Zero && ReferenceEquals(_w._sink, this))
                    {
                        Interlocked.Increment(ref _w.Notifications);
                        _w.Publish(Marshal.ReadInt32(p, 16) != 0, BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(p, 20)), 0));
                    }
                }
                catch { }
                return S_OK;
            }
        }
        sealed class DeviceSink : IMMNotificationClient
        {
            readonly VolumeWatcher _w; public DeviceSink(VolumeWatcher w) { _w = w; }
            public int OnDeviceStateChanged(string id, int state) { _w.Refresh(150); return S_OK; }
            public int OnDeviceAdded(string id) => S_OK;
            public int OnDeviceRemoved(string id) { _w.Refresh(150); return S_OK; }
            public int OnDefaultDeviceChanged(int flow, int role, string id) { if (flow == eRender) _w.Refresh(150); return S_OK; }
            public int OnPropertyValueChanged(string id, PROPERTYKEY key) => S_OK;
        }

        readonly object _gate = new object(); readonly Dispatcher _ui; readonly Action _changed;
        IMMDeviceEnumerator _devices; DeviceSink _deviceSink; IAudioEndpointVolume _volume; volatile VolumeSink _sink;
        State _latest; int _queued, _pending; volatile bool _closed;
        internal int Notifications;
        /// Null until the first reading. UI thread.
        public State Current { get; private set; }

        public VolumeWatcher(Dispatcher ui, Action changed) { _ui = ui; _changed = changed; Refresh(0); }

        /// Binds to whatever the default device is now. Never called from inside a COM callback directly.
        public void Refresh(int delay)
        {
            if (_closed || Interlocked.Exchange(ref _pending, 1) == 1) return;
            Task.Delay(delay).ContinueWith(_ => { Interlocked.Exchange(ref _pending, 0); Bind(); }, TaskScheduler.Default);
        }
        void Bind()
        {
            lock (_gate)
            {
                if (_closed) return;
                try
                {
                    if (_devices == null)
                    {
                        _devices = (IMMDeviceEnumerator)AudioDevices.CreateEnumerator(); _deviceSink = new DeviceSink(this);
                        var reg = _devices.RegisterEndpointNotificationCallback(_deviceSink);
                        if (reg != S_OK) { Marshal.ReleaseComObject(_devices); _devices = null; Marshal.ThrowExceptionForHR(reg); }
                    }
                    Unbind();
                    IMMDevice dev;
                    if (_devices.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev) != S_OK || dev == null) { Post(new State()); return; }
                    object o; var iid = typeof(IAudioEndpointVolume).GUID;
                    var hr = dev.Activate(ref iid, 23, IntPtr.Zero, out o); Marshal.ReleaseComObject(dev);
                    Marshal.ThrowExceptionForHR(hr);
                    _volume = (IAudioEndpointVolume)o; var sink = new VolumeSink(this); _sink = sink;
                    Marshal.ThrowExceptionForHR(_volume.RegisterControlChangeNotify(sink));
                    int mute; float v;
                    Marshal.ThrowExceptionForHR(_volume.GetMute(out mute)); Marshal.ThrowExceptionForHR(_volume.GetMasterVolumeLevelScalar(out v));
                    Publish(mute != 0, v); _retries = 0;
                }
                catch (Exception x) { Log.Write("volume state: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); Unbind(); Post(new State()); if (++_retries <= 6) Refresh(5000); }
            }
        }
        int _retries;
        void Unbind()
        {
            var v = _volume; var s = _sink; _volume = null; _sink = null;
            if (v == null) return;
            try { if (s != null) v.UnregisterControlChangeNotify(s); Marshal.ReleaseComObject(v); } catch (Exception x) { Log.Write("volume release: " + x.GetType().Name); }
        }
        void Publish(bool muted, float v) => Post(new State { Device = true, Muted = muted, Percent = (int)Math.Round(Math.Max(0, Math.Min(1, v)) * 100) });
        void Post(State s)
        {
            Volatile.Write(ref _latest, s);
            if (_closed || Interlocked.Exchange(ref _queued, 1) == 1) return;
            _ui.BeginInvoke(new Action(() => { Interlocked.Exchange(ref _queued, 0); if (_closed) return; Current = Volatile.Read(ref _latest); _changed(); }));
        }
        /// Test only: writes the current level back to itself, which makes the device notify without an audible change.
        internal void EchoForTest() => Task.Run(() => { lock (_gate) { float v; if (_volume != null && _volume.GetMasterVolumeLevelScalar(out v) == S_OK) _volume.SetMasterVolumeLevelScalar(v, IntPtr.Zero); } });

        delegate int NotifyCall(IntPtr self, IntPtr data);
        /// Test only: delivers a notification through the COM entry point Windows would call, with the native data layout.
        internal void SimulateForTest(bool muted, float level)
        {
            var sink = _sink; if (sink == null) return;
            IntPtr com = Marshal.GetComInterfaceForObject(sink, typeof(IAudioEndpointVolumeCallback)), data = Marshal.AllocHGlobal(64);
            try
            {
                Marshal.Copy(new byte[64], 0, data, 64); Marshal.WriteInt32(data, 16, muted ? 1 : 0); Marshal.Copy(new[] { level }, 0, data + 20, 1);
                var slot3 = Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), 3 * IntPtr.Size);
                Marshal.GetDelegateForFunctionPointer<NotifyCall>(slot3)(com, data);
            }
            finally { Marshal.FreeHGlobal(data); Marshal.Release(com); }
        }

        public void Dispose()
        {
            _closed = true;
            Task.Run(() =>
            {
                lock (_gate)
                {
                    Unbind();
                    try { if (_devices != null) { _devices.UnregisterEndpointNotificationCallback(_deviceSink); Marshal.ReleaseComObject(_devices); _devices = null; } }
                    catch (Exception x) { Log.Write("volume close: " + x.GetType().Name); }
                }
            });
        }
    }
}
