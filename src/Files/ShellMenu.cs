using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;

namespace GlassDesktop
{
    /// Windows' own menu for files, with everything other programs added to it. UI thread.
    internal static class ShellMenu
    {
        [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IContextMenu
        {
            [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags); [PreserveSig] int InvokeCommand(ref InvokeInfo i); [PreserveSig] int GetCommandString(IntPtr id, uint type, IntPtr reserved, IntPtr name, uint size);
        }
        [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu2
        {
            [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags); [PreserveSig] int InvokeCommand(ref InvokeInfo i); [PreserveSig] int GetCommandString(IntPtr id, uint type, IntPtr reserved, IntPtr name, uint size);
            [PreserveSig] int HandleMenuMsg(uint m, IntPtr w, IntPtr l);
        }
        [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu3
        {
            [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags); [PreserveSig] int InvokeCommand(ref InvokeInfo i); [PreserveSig] int GetCommandString(IntPtr id, uint type, IntPtr reserved, IntPtr name, uint size);
            [PreserveSig] int HandleMenuMsg(uint m, IntPtr w, IntPtr l); [PreserveSig] int HandleMenuMsg2(uint m, IntPtr w, IntPtr l, out IntPtr result);
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct InvokeInfo { public int Size; public uint Mask; public IntPtr Window, Verb, Args, Folder; public int Show; public uint HotKey; public IntPtr Icon, Title, VerbW, ArgsW, FolderW, TitleW; public int X, Y; }
        [ComImport, Guid("000214e6-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellFolder
        {
            [PreserveSig] int ParseDisplayName(IntPtr h, IntPtr bc, IntPtr name, IntPtr eaten, out IntPtr pidl, IntPtr attributes); [PreserveSig] int EnumObjects(IntPtr h, uint f, out IntPtr e); [PreserveSig] int BindToObject(IntPtr pidl, IntPtr bc, ref Guid riid, out IntPtr o); [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr bc, ref Guid riid, out IntPtr o);
            [PreserveSig] int CompareIDs(IntPtr l, IntPtr a, IntPtr b); [PreserveSig] int CreateViewObject(IntPtr h, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }
        [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemArray { [PreserveSig] int BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [DllImport("shell32")] static extern int SHCreateShellItemArrayFromIDLists(uint n, IntPtr[] pidls, [MarshalAs(UnmanagedType.Interface)] out IShellItemArray a);
        [DllImport("user32")] static extern IntPtr CreatePopupMenu();
        [DllImport("user32")] static extern bool DestroyMenu(IntPtr m);
        [DllImport("user32")] static extern int GetMenuItemCount(IntPtr m);
        [DllImport("user32")] static extern int TrackPopupMenuEx(IntPtr m, uint flags, int x, int y, IntPtr h, IntPtr tpm);
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern short GetKeyState(int k);
        static readonly Guid BHID_SFObject = new Guid("3981e224-f559-11d3-8e3a-00c04f6837d5"), BHID_SFUIObject = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5");

        /// Set it to offer "Rename" in the menu; it is told which file the user wants to rename.
        internal static Action<string> RenameAsked;
        static bool Down(int key) => GetKeyState(key) < 0;

        /// The menu of these files, which are all in one folder, at a place in physical pixels. Returns when the menu has closed.
        public static void Show(IList<string> paths, IntPtr owner, int screenX, int screenY) => Safely("menu", () => { if (paths == null || paths.Count == 0) return; var m = ForItems(paths); if (m != null) Run(m, paths, null, owner, screenX, screenY); });
        /// The menu of the empty space in a folder.
        public static void ShowForFolder(string folder, IntPtr owner, int screenX, int screenY) => Safely("folder menu", () => { var m = ForSpace(folder, owner); if (m != null) Run(m, null, folder, owner, screenX, screenY); });
        /// Windows' window with the properties of these files, one window for all of them.
        public static void Properties(IList<string> paths, IntPtr owner) => Safely("properties", () =>
        {
            if (paths == null || paths.Count == 0) return; var m = ForItems(paths); if (m == null) return; IntPtr menu = CreatePopupMenu(), a = Marshal.StringToHGlobalAnsi("properties"), w = Marshal.StringToHGlobalUni("properties");
            try { m.QueryContextMenu(menu, 0, 1, 0x7FFF, 0); var i = new InvokeInfo { Size = Marshal.SizeOf(typeof(InvokeInfo)), Mask = 0x4000, Window = owner, Verb = a, VerbW = w, Show = 1 }; Told(m.InvokeCommand(ref i)); }
            finally { Marshal.FreeHGlobal(a); Marshal.FreeHGlobal(w); DestroyMenu(menu); FileActions.Free(m); }
        });
        static void Safely(string what, Action a) { try { a(); } catch (Exception x) { Log.Write("shell " + what + " failed: " + x.GetType().Name); } }
        static void Told(int hr) { if (hr < 0 && hr != unchecked((int)0x800704C7)) Log.Write("shell command ended with 0x" + hr.ToString("X8")); }

        static IContextMenu ForItems(IList<string> paths)
        {
            var ids = new List<IntPtr>(); IShellItemArray all = null;
            try
            {
                foreach (var p in paths) { var i = FileActions.Item(p); if (i == null) continue; IntPtr id; try { if (Shell.SHGetIDListFromObject(i, out id) == 0) ids.Add(id); } finally { FileActions.Free(i); } }
                if (ids.Count == 0 || SHCreateShellItemArrayFromIDLists((uint)ids.Count, ids.ToArray(), out all) != 0) return null;
                Guid how = BHID_SFUIObject, iid = typeof(IContextMenu).GUID; object o; var hr = all.BindToHandler(IntPtr.Zero, ref how, ref iid, out o); Told(hr); return hr == 0 ? (IContextMenu)o : null;
            }
            finally { foreach (var id in ids) Marshal.FreeCoTaskMem(id); FileActions.Free(all); }
        }
        static IContextMenu ForSpace(string folder, IntPtr owner)
        {
            var i = FileActions.Item(folder); if (i == null) return null; object f = null;
            try
            {
                Guid how = BHID_SFObject, iid = typeof(IShellFolder).GUID; var hr = i.BindToHandler(IntPtr.Zero, ref how, ref iid, out f); if (hr != 0) { Told(hr); return null; }
                object o; iid = typeof(IContextMenu).GUID; hr = ((IShellFolder)f).CreateViewObject(owner, ref iid, out o); Told(hr); return hr == 0 ? (IContextMenu)o : null;
            }
            finally { FileActions.Free(f); FileActions.Free(i); }
        }
        /// For tests: how many entries the menu would have, without showing it.
        internal static int Entries(IList<string> paths, string folder = null)
        {
            var m = folder != null ? ForSpace(folder, IntPtr.Zero) : ForItems(paths); if (m == null) return 0; var menu = CreatePopupMenu();
            try { return m.QueryContextMenu(menu, 0, 1, 0x7FFF, 0) < 0 ? 0 : GetMenuItemCount(menu); } finally { DestroyMenu(menu); FileActions.Free(m); }
        }
        static string VerbOf(IContextMenu m, int id)
        {
            var b = Marshal.AllocHGlobal(520); try { Marshal.WriteInt16(b, 0); return m.GetCommandString((IntPtr)id, 4 /* the name, Unicode */, IntPtr.Zero, b, 260) == 0 ? (Marshal.PtrToStringUni(b) ?? "").ToLowerInvariant() : ""; }
            catch (Exception) { return ""; } finally { Marshal.FreeHGlobal(b); }        // many programs give their commands no name
        }

        static void Run(IContextMenu m, IList<string> paths, string folder, IntPtr owner, int x, int y)
        {
            var menu = CreatePopupMenu(); HwndSource w = null; IContextMenu2 m2 = null; IContextMenu3 m3 = null;
            try
            {
                var rename = paths != null && paths.Count == 1 && RenameAsked != null; if (m.QueryContextMenu(menu, 0, 1, 0x7FFF, (rename ? 0x10u : 0) | (Down(0x10) ? 0x100u : 0)) < 0) return; m3 = m as IContextMenu3; m2 = m as IContextMenu2;
                // Submenus such as "Send to" are filled and drawn by their program, which has to hear these messages.
                w = new HwndSource(new HwndSourceParameters("Files menu", 0, 0) { ParentWindow = owner, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 });
                w.AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
                {
                    if (msg != 0x117 && msg != 0x2B && msg != 0x2C && msg != 0x120) return IntPtr.Zero;
                    try
                    {
                        IntPtr r; if (m3 != null) { if (m3.HandleMenuMsg2((uint)msg, wp, lp, out r) == 0) { handled = true; return msg == 0x120 ? r : msg == 0x117 ? IntPtr.Zero : (IntPtr)1; } }
                        else if (m2 != null && msg != 0x120 && m2.HandleMenuMsg((uint)msg, wp, lp) == 0) { handled = true; return msg == 0x117 ? IntPtr.Zero : (IntPtr)1; }
                    }
                    catch (Exception e) { Log.Write("shell submenu failed: " + e.GetType().Name); }
                    return IntPtr.Zero;
                });
                if (owner == IntPtr.Zero) SetForegroundWindow(w.Handle);        // or a click elsewhere would not close it
                var id = TrackPopupMenuEx(menu, 0x100 | 0x2 /* return the choice, right button too */, x, y, w.Handle, IntPtr.Zero); if (id <= 0) return;
                bool shift = Down(0x10), ctrl = Down(0x11); if (Ours(VerbOf(m, id - 1), paths, folder, owner, shift)) return; var dir = folder != null ? Marshal.StringToHGlobalUni(folder) : IntPtr.Zero;
                try
                {
                    var i = new InvokeInfo { Size = Marshal.SizeOf(typeof(InvokeInfo)), Mask = 0x4000u | 0x20000000u | (shift ? 0x10000000u : 0) | (ctrl ? 0x40000000u : 0), Window = owner, Verb = (IntPtr)(id - 1), VerbW = (IntPtr)(id - 1), FolderW = dir, Show = 1, X = x, Y = y };
                    Told(m.InvokeCommand(ref i));
                }
                finally { if (dir != IntPtr.Zero) Marshal.FreeHGlobal(dir); }
            }
            finally { DestroyMenu(menu); w?.Dispose(); FileActions.Free(m); }
        }
        /// These go through FileActions, so they can be undone and cut files look cut.
        static bool Ours(string verb, IList<string> paths, string folder, IntPtr owner, bool shift)
        {
            switch (verb)
            {
                case "cut": case "copy": if (paths == null) return false; FileActions.ToClipboard(paths, verb == "cut"); return true;
                case "delete": if (paths == null) return false; var gone = shift ? FileActions.DeleteForever(paths, owner) : FileActions.Recycle(paths, owner); return true;
                case "rename": if (paths == null || RenameAsked == null) return false; RenameAsked(paths[0]); return true;
                case "paste": if (!FileActions.CanPaste || folder == null && paths.Count != 1) return false; var put = FileActions.Paste(folder ?? paths[0], owner); return true;
                default: return false;
            }
        }
    }
}
