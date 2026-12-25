using System;
using System.Runtime.InteropServices;

namespace GlassDesktop
{
    /// The folder dialog of Windows.
    public static class FolderPicker
    {
        [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDialog
        {
            [PreserveSig] int Show(IntPtr owner); void A(); void B(); void C(); void D(); void E(); void SetOptions(uint o); void GetOptions(out uint o); void F(); void G(); void H(); void I(); void J(); void K(); void L();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string t); void M(); void N(); void GetResult(out IItem i);
        }
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IItem { void A(); void B(); void GetDisplayName(uint kind, out IntPtr name); }
        /// UI thread; null when cancelled.
        public static string Ask(string title, IntPtr owner = default(IntPtr))
        {
            try
            {
                var d = (IDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"), true));
                uint o; d.GetOptions(out o); d.SetOptions(o | 0x20 | 0x40); d.SetTitle(title); if (d.Show(owner) != 0) return null;
                IItem i; d.GetResult(out i); IntPtr p; i.GetDisplayName(0x80058000, out p); try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
            }
            catch (Exception x) { Log.Write("folder dialog: 0x" + x.HResult.ToString("X8")); return null; }
        }
    }
}
