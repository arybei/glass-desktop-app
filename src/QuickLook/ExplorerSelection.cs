using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Which file is chosen in the Explorer window in front, or on the desktop. Its thread lives only while somebody asks.
    internal sealed class ExplorerSelection : IDisposable
    {
        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        interface IShellWindows
        {
            int Count { get; } [return: MarshalAs(UnmanagedType.IDispatch)] object Item([In, MarshalAs(UnmanagedType.Struct)] object i); [return: MarshalAs(UnmanagedType.IUnknown)] object NewEnum();
            void Register([MarshalAs(UnmanagedType.IDispatch)] object o, int h, int c, out int k); void RegisterPending(int t, [MarshalAs(UnmanagedType.Struct)] ref object l, [MarshalAs(UnmanagedType.Struct)] ref object r, int c, out int k); void Revoke(int k); void OnNavigate(int k, [MarshalAs(UnmanagedType.Struct)] ref object l); void OnActivated(int k, short a);
            [return: MarshalAs(UnmanagedType.IDispatch)] object FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object loc, [MarshalAs(UnmanagedType.Struct)] ref object root, int cls, out int hwnd, int options);
        }
        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IServices { [PreserveSig] int QueryService(ref Guid sid, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("00000114-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IOleWindow { [PreserveSig] int GetWindow(out IntPtr h); }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string cls, string title);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);

        Dispatcher _thread; IShellWindows _windows;
        public Task<string> Now(IntPtr front)
        {
            if (_thread == null)
            {
                var ready = new ManualResetEventSlim(); var t = new Thread(() => { _thread = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true, Name = "Explorer selection" }; t.SetApartmentState(ApartmentState.STA); t.Start(); ready.Wait();
            }
            return _thread.InvokeAsync(() => { try { return Read(front); } catch (Exception x) when (x is COMException || x is TargetInvocationException || x is InvalidCastException || x is MissingMemberException || x is NullReferenceException) { _windows = null; return null; } }).Task;
        }
        static object Get(object o, string name, params object[] a) => o == null ? null : o.GetType().InvokeMember(name, BindingFlags.GetProperty | BindingFlags.InvokeMethod, null, o, a);
        string Read(IntPtr front)
        {
            if (_windows == null) _windows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
            var c = new System.Text.StringBuilder(64); GetClassName(front, c, 64); object found = null;
            if (c.ToString() != "CabinetWClass") { object none = 0, root = null; int h; found = _windows.FindWindowSW(ref none, ref root, 8, out h, 1); }
            else
            {
                var tab = FindWindowEx(front, IntPtr.Zero, "ShellTabWindowClass", null);      // the tab in front is the first
                for (int i = 0, n = _windows.Count; i < n; i++)
                {
                    var w = _windows.Item(i); if (w == null || Convert.ToInt64(Get(w, "HWND")) != front.ToInt64()) continue; if (tab == IntPtr.Zero || TabOf(w) == tab) { found = w; break; }
                }
            }
            var view = Get(found, "Document"); if (view == null) return null; var chosen = Get(view, "SelectedItems"); var count = Convert.ToInt32(Get(chosen, "Count")); if (count == 0) return null;
            if (count > 1) { var f = Get(view, "FocusedItem"); var p = Get(f, "Path") as string; if (p != null) return p; }
            return Get(Get(chosen, "Item", 0), "Path") as string;
        }
        static IntPtr TabOf(object w)
        {
            var s = w as IServices; if (s == null) return IntPtr.Zero; Guid sid = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"), iid = new Guid("000214E2-0000-0000-C000-000000000046"); object b; if (s.QueryService(ref sid, ref iid, out b) != 0) return IntPtr.Zero;
            IntPtr h; return b is IOleWindow o && o.GetWindow(out h) == 0 ? h : IntPtr.Zero;
        }
        public void Dispose() { _thread?.InvokeShutdown(); _thread = null; _windows = null; }
    }
}
