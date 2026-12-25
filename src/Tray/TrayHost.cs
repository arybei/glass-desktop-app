using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// One icon in the notification area. Tip can carry private text: never log it.
    public sealed class TrayIcon
    {
        internal IntPtr Window, Icon; internal uint Id, Message, Version; internal Guid Guid; internal bool Hidden;
        public string Tip { get; internal set; } = ""; public ImageSource Image { get; internal set; }
        internal string Key => Guid != Guid.Empty ? Guid.ToString() : Window + "|" + Id;
    }

    /// While the taskbar is hidden its notification area cannot be opened, so this keeps a copy of it. Apps send their icons to the topmost
    /// window of class "Shell_TrayWnd"; ours sits above the one of Explorer and passes every message on, so Explorer's area stays complete too.
    /// When this process ends, however that happens, the window is gone and apps talk to Explorer directly again.
    public static class TrayHost
    {
        delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WNDCLASS { public uint Style; public WndProc Proc; public int A, B; public IntPtr Inst, Icon, Cursor, Back; public string Menu, Name; }
        [StructLayout(LayoutKind.Sequential)] struct COPYDATA { public IntPtr Kind; public int Size; public IntPtr Data; }
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClass(ref WNDCLASS c);
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SetProp(IntPtr h, string name, IntPtr v);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr res);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SendNotifyMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
        [DllImport("user32")] static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint msg, uint action, IntPtr p);
        [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32")] static extern IntPtr CopyIcon(IntPtr h);
        [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32")] static extern bool GetCursorPos(out Native.POINT p);
        const string Class = "Shell_TrayWnd"; const uint CopyData = 0x4A;

        static readonly WndProc Proc = OnMessage; static readonly Dictionary<string, TrayIcon> Icons = new Dictionary<string, TrayIcon>(); static readonly List<string> Order = new List<string>();
        static Dispatcher _thread, _ui; static IntPtr _hwnd; static int _told; static ushort _class;
        /// UI thread, coalesced.
        public static event Action Changed;

        public static void Start(Dispatcher ui)
        {
            if (_thread != null) return; _ui = ui; var ready = new ManualResetEventSlim();
            // Its own thread: apps wait for the answer.
            var t = new Thread(() =>
            {
                _thread = Dispatcher.CurrentDispatcher;
                if (_class == 0) { var c = new WNDCLASS { Proc = Proc, Name = Class, Inst = Marshal.GetHINSTANCE(typeof(TrayHost).Module) }; _class = RegisterClass(ref c); }
                _hwnd = _class == 0 ? IntPtr.Zero : CreateWindowEx(0x88 | 0x08000000, Class, null, unchecked((int)0x80000000), 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, Marshal.GetHINSTANCE(typeof(TrayHost).Module), IntPtr.Zero);
                if (_hwnd == IntPtr.Zero) Log.Write("tray unavailable: " + Marshal.GetLastWin32Error());
                else
                {
                    SetProp(_hwnd, Taskbar.StandIn, new IntPtr(1)); ChangeWindowMessageFilterEx(_hwnd, CopyData, 1, IntPtr.Zero); Raise();
                    // Explorer lifts its own window now and then.
                    var again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; again.Tick += (s, e) => { if (_aside == 0 && FindWindowEx(IntPtr.Zero, IntPtr.Zero, Class, null) != _hwnd) Raise(); }; again.Start();
                }
                ready.Set(); Dispatcher.Run(); if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd); _hwnd = IntPtr.Zero;
                foreach (var i in Icons.Values) if (i.Icon != IntPtr.Zero) DestroyIcon(i.Icon); Icons.Clear(); Order.Clear();
            }) { IsBackground = true, Name = "Tray" };
            t.SetApartmentState(ApartmentState.STA); t.Start(); ready.Wait();
            // What Explorer itself sends after a restart: every app then reports its icon again.
            if (_hwnd != IntPtr.Zero) PostMessage(new IntPtr(0xFFFF), RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
        }
        public static void Stop() { var t = _thread; _thread = null; if (t != null) t.InvokeShutdown(); }
        static int _aside; static readonly object AsideLock = new object();
        /// Requests of our own bars must reach Explorer directly: passed on by us, it answers yes but the rectangle gets lost. Any thread.
        internal static void StepAside(bool on)
        {
            lock (AsideLock)
            {
                _aside += on ? 1 : -1; if (_hwnd == IntPtr.Zero) return;
                if (on && _aside == 1) Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE); else if (!on && _aside == 0) Raise();
            }
        }
        static void Raise() => Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

        /// UI thread. Icons whose app has gone are left out.
        public static List<TrayIcon> Current()
        {
            var t = _thread; if (t == null) return new List<TrayIcon>();
            return t.Invoke(() =>
            {
                foreach (var dead in Icons.Values.Where(i => !IsWindow(i.Window)).ToList()) Remove(dead.Key);
                return Order.Select(k => Icons[k]).Where(i => !i.Hidden && i.Image != null).ToList();
            });
        }

        static IntPtr OnMessage(IntPtr h, uint msg, IntPtr w, IntPtr l)
        {
            if (msg == CopyData)
            {
                var known = false;
                try { var c = Marshal.PtrToStructure<COPYDATA>(l); if (c.Kind == new IntPtr(1) && c.Size >= 8 + 952) known = Take(c.Data); } catch (Exception x) { Log.Write("tray message: " + x.GetType().Name); }
                IntPtr res = IntPtr.Zero; var real = Taskbar.Find(); if (real != IntPtr.Zero) SendMessageTimeout(real, msg, w, l, 2, 3000, out res);
                return known ? new IntPtr(1) : res;
            }
            if (msg >= 0x400 || msg == 0x111) { var real = Taskbar.Find(); if (real != IntPtr.Zero) { IntPtr res; SendMessageTimeout(real, msg, w, l, 2, 1000, out res); return res; } }
            return DefWindowProc(h, msg, w, l);
        }
        /// Data: signature, NIM_ message, then a NOTIFYICONDATA with 32-bit handles whatever the sender is.
        internal static bool Take(IntPtr data)
        {
            if (Marshal.ReadInt32(data) != 0x34753423) return false;
            int what = Marshal.ReadInt32(data, 4); var n = data + 8; uint flags = (uint)Marshal.ReadInt32(n, 12);
            var guid = (flags & 0x20) != 0 ? Marshal.PtrToStructure<Guid>(n + 936) : Guid.Empty; var window = new IntPtr(Marshal.ReadInt32(n, 4)); var id = (uint)Marshal.ReadInt32(n, 8);
            var key = guid != Guid.Empty ? guid.ToString() : window + "|" + id; TrayIcon i; var known = Icons.TryGetValue(key, out i);
            if (what == 2) { if (known) { Remove(key); Tell(); } return known; }
            if (what == 4) { if (known) i.Version = (uint)Marshal.ReadInt32(n, 800); return known; }
            if (what != 0 && what != 1) return false;
            if (!known) { if (!IsWindow(window)) return false; Icons[key] = i = new TrayIcon { Id = id, Guid = guid }; Order.Add(key); }
            i.Window = window; i.Id = id;
            if ((flags & 1) != 0) i.Message = (uint)Marshal.ReadInt32(n, 16);
            if ((flags & 4) != 0) i.Tip = Text(n + 24, 128);
            if ((flags & 8) != 0 && (Marshal.ReadInt32(n, 284) & 1) != 0) i.Hidden = (Marshal.ReadInt32(n, 280) & 1) != 0;
            if ((flags & 2) != 0) { var icon = CopyIcon(new IntPtr(Marshal.ReadInt32(n, 20))); if (icon != IntPtr.Zero) try { var b = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); i.Image = b; } finally { DestroyIcon(icon); } }
            Tell(); return true;
        }
        static string Text(IntPtr p, int max) { var s = new StringBuilder(); for (var i = 0; i < max; i++) { var c = (char)Marshal.ReadInt16(p, i * 2); if (c == 0) break; s.Append(c); } return s.ToString(); }
        static void Remove(string key) { Icons.Remove(key); Order.Remove(key); }
        static void Tell() { if (Interlocked.Exchange(ref _told, 1) == 0) _ui?.BeginInvoke(DispatcherPriority.Background, new Action(() => { _told = 0; Changed?.Invoke(); })); }

        internal static List<TrayIcon> IconsForTest => Order.Select(k => Icons[k]).ToList(); internal static void TellForTest() => Tell();

        // ---- clicks

        public enum Click { Left, Right, Double, Middle }
        /// Tells the app about a click at the pointer, in the form its version of the protocol expects.
        public static void Send(TrayIcon i, Click c)
        {
            if (i.Message == 0 || !IsWindow(i.Window)) return;
            int pid; GetWindowThreadProcessId(i.Window, out pid); AllowSetForegroundWindow(pid); if (c != Click.Double) AppMenus.Expect(pid); Native.POINT p; GetCursorPos(out p);
            foreach (var m in Messages(c, i.Version))
            {
                var at = new IntPtr((p.Y << 16) | (p.X & 0xFFFF));
                if (i.Version >= 4) SendNotifyMessage(i.Window, i.Message, at, new IntPtr((int)((i.Id & 0xFFFF) << 16 | m))); else SendNotifyMessage(i.Window, i.Message, new IntPtr((int)i.Id), new IntPtr((int)m));
            }
        }
        internal static uint[] Messages(Click c, uint version)
        {
            switch (c)
            {
                case Click.Right: return version >= 3 ? new uint[] { 0x204, 0x205, 0x7B } : new uint[] { 0x204, 0x205 };
                case Click.Double: return new uint[] { 0x203, 0x202 };
                case Click.Middle: return new uint[] { 0x207, 0x208 };
                default: return version >= 3 ? new uint[] { 0x201, 0x202, 0x400 } : new uint[] { 0x201, 0x202 };
            }
        }
    }
}
