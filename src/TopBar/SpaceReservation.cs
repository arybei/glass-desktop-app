using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace GlassDesktop
{
    /// Reserves a strip at the top of the primary monitor through the documented app bar API, so maximized windows sit below the bar.
    ///  - Every rectangle is in physical pixels. The API works in the DPI context of the calling thread, so it is set explicitly.
    ///  - SHAppBarMessage blocks on Explorer, so it runs on a pool thread; `_gate` keeps the calls in order.
    ///  - SETPOS makes the shell send ABN_POSCHANGED around. The window debounces that and calls Request again; SETPOS is only
    ///    repeated when the wanted rectangle really changed, so the exchange always dies out.
    ///  - Release may come from any thread (exit and crash handlers), any number of times, also while a request is running.
    internal sealed class SpaceReservation
    {
        [StructLayout(LayoutKind.Sequential)] internal struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public Native.RECT rc; public IntPtr lParam; }
        internal delegate UIntPtr ShellCall(uint msg, ref APPBARDATA d);
        [DllImport("shell32", EntryPoint = "SHAppBarMessage")] static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
        [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
        internal const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABM_WINDOWPOSCHANGED = 9, ABE_TOP = 1;
        public const int ABN_POSCHANGED = 1, ABN_FULLSCREENAPP = 2;

        readonly object _gate = new object(), _wantLock = new object();
        readonly IntPtr _hwnd; readonly uint _callback; readonly Action<Native.RECT> _placed; readonly ShellCall _call;
        Native.RECT _monitor; int _height;                       // latest wish, under _wantLock
        bool _registered, _set; Native.RECT _asked, _given;      // under _gate
        volatile bool _released;
        public bool Released => _released;

        /// `placed` receives the strip the shell gave us, on a pool thread.
        public SpaceReservation(IntPtr hwnd, uint callbackMessage, Action<Native.RECT> placed, ShellCall call = null)
        {
            _hwnd = hwnd; _callback = callbackMessage; _placed = placed; _call = call ?? Ask;
            AppDomain.CurrentDomain.ProcessExit += OnExit;
        }
        void OnExit(object s, EventArgs e) => Release();

        static UIntPtr Ask(uint msg, ref APPBARDATA d) { TrayHost.StepAside(true); try { return SHAppBarMessage(msg, ref d); } finally { TrayHost.StepAside(false); } }
        APPBARDATA Data() => new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = _hwnd, uCallbackMessage = _callback, uEdge = ABE_TOP };

        public Task Request(Native.RECT monitor, int height)
        {
            lock (_wantLock) { _monitor = monitor; _height = height; }
            return Run(Reserve);
        }
        /// Explorer restarted: it no longer knows us.
        public void Forget() { lock (_wantLock) _forget = true; }
        bool _forget;
        public Task MovedNote() => Run(() => { lock (_gate) if (_registered && !_released) { var d = Data(); _call(ABM_WINDOWPOSCHANGED, ref d); } });

        Task Run(Action a) => Task.Run(() =>
        {
            if (_released) return;
            var old = IntPtr.Zero;
            try { old = SetThreadDpiAwarenessContext(new IntPtr(-4)); a(); }
            catch (Exception x) { Log.Write("app bar: " + x.GetType().Name + " " + x.Message); }
            finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
        });

        void Reserve()
        {
            Native.RECT given;
            lock (_gate)
            {
                try
                {
                    Native.RECT mon; int h; bool forget = false;
                    lock (_wantLock) { mon = _monitor; h = _height; if (_forget) { _forget = false; forget = true; } }
                    if (_released) return;
                    var d = Data();
                    // Windows sends the same message after a scale change, and then still knows us: always sign off first (harmless if unknown).
                    if (forget && _registered) { _call(ABM_REMOVE, ref d); _registered = _set = false; d = Data(); }
                    if (!_registered)
                    {
                        // Mark first: if a release cannot wait for this call, REMOVE is still sent afterwards. REMOVE for an unknown window does nothing.
                        _registered = true;
                        if (_call(ABM_NEW, ref d) == UIntPtr.Zero) { _registered = false; Log.Write("app bar: registration refused"); Refused(new Native.RECT { Left = mon.Left, Top = mon.Top, Right = mon.Right, Bottom = mon.Top + h }); return; }
                        _refusals = 0;
                    }
                    if (_released) return;
                    d.rc = new Native.RECT { Left = mon.Left, Top = mon.Top, Right = mon.Right, Bottom = mon.Top + h };
                    _call(ABM_QUERYPOS, ref d);                       // may push us below another bar on the same edge
                    d.rc.Left = mon.Left; d.rc.Right = mon.Right; d.rc.Bottom = d.rc.Top + h;
                    if (!_set || !Same(d.rc, _asked))
                    {
                        if (_released) return;
                        _asked = d.rc; _set = true;
                        _call(ABM_SETPOS, ref d); _given = d.rc;
                    }
                    given = _given;
                }
                finally { if (_released) Remove(); }
            }
            _placed(given);
        }
        int _refusals;
        /// Shows the bar without reserved space and tries again later: Explorer may still be starting.
        void Refused(Native.RECT plain) { _placed(plain); if (++_refusals <= 6) Task.Delay(5000).ContinueWith(_ => Run(Reserve)); }
        /// Under _gate, or as a last resort when the gate is stuck.
        void Remove()
        {
            if (_registered) { _registered = _set = false; var d = Data(); _call(ABM_REMOVE, ref d); }
        }
        public void Release()
        {
            _released = true;
            var held = false;
            try
            {
                AppDomain.CurrentDomain.ProcessExit -= OnExit;
                // The timeout avoids a deadlock when the shell itself waits for our UI thread. A request still running sees _released and cleans up.
                Monitor.TryEnter(_gate, 1500, ref held);
                Remove();
            }
            catch (Exception x) { Log.Write("app bar release: " + x.GetType().Name); }
            finally { if (held) Monitor.Exit(_gate); }
        }
        internal static bool Same(Native.RECT a, Native.RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
    }
}
