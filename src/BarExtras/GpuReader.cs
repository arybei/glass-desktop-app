using System;
using System.Runtime.InteropServices;

namespace GlassDesktop
{
    /// Use and temperature of the graphics card, the way the Task Manager gets them. No driver, no administrator. One thread at a time.
    internal sealed unsafe class GpuReader : IDisposable
    {
        [DllImport("pdh", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh")] static extern int PdhCollectQueryData(IntPtr q); [DllImport("pdh")] static extern int PdhCloseQuery(IntPtr q);
        [DllImport("pdh", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArray(IntPtr c, uint format, ref int size, out int count, IntPtr items);
        [DllImport("gdi32")] static extern int D3DKMTEnumAdapters2(ref Adapters a); [DllImport("gdi32")] static extern int D3DKMTQueryAdapterInfo(ref Query q); [DllImport("gdi32")] static extern int D3DKMTCloseAdapter(ref uint h);
        [StructLayout(LayoutKind.Sequential)] struct Item { public IntPtr Name; public int Status; int _pad; public double Value; }
        [StructLayout(LayoutKind.Sequential)] struct Adapters { public uint Count; public IntPtr List; }
        [StructLayout(LayoutKind.Sequential)] struct Query { public uint Handle; public int Type; public IntPtr Data; public int Size; }
        [StructLayout(LayoutKind.Sequential)] struct Perf { public uint Index; public ulong Mem, MaxMem, MaxMemOc, MemBand, Pcie; public uint Fan, Power, Temp; public byte State; }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct AdapterInfo { public uint Handle; public uint Low; public int High; public int Sources, Precise; }
        IntPtr _q, _c; bool _tried;

        /// Percent, or -1 while there is nothing to say.
        public int Use()
        {
            if (_q == IntPtr.Zero) { if (_tried) return -1; _tried = true; if (PdhOpenQuery(null, IntPtr.Zero, out _q) != 0) { _q = IntPtr.Zero; return -1; } if (PdhAddEnglishCounter(_q, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _c) != 0) { PdhCloseQuery(_q); _q = IntPtr.Zero; return -1; } PdhCollectQueryData(_q); return -1; }
            if (PdhCollectQueryData(_q) != 0) return -1; int size = 0, n; if (PdhGetFormattedCounterArray(_c, 0x200, ref size, out n, IntPtr.Zero) != unchecked((int)0x800007D2) || size == 0) return 0;
            var b = Marshal.AllocHGlobal(size); try { if (PdhGetFormattedCounterArray(_c, 0x200, ref size, out n, b) != 0) return -1; var p = (Item*)b; double sum = 0; for (var i = 0; i < n; i++) if (p[i].Status == 0 || p[i].Status == 1) sum += p[i].Value; return (int)Math.Round(Math.Max(0, Math.Min(100, sum))); } finally { Marshal.FreeHGlobal(b); }
        }
        /// Degrees Celsius of the warmest card, or 0 when none reports it.
        public static int Heat()
        {
            var a = new Adapters { Count = 16 }; var list = stackalloc AdapterInfo[16]; a.List = (IntPtr)list; if (D3DKMTEnumAdapters2(ref a) != 0) return 0; var most = 0.0;
            for (var i = 0; i < a.Count && i < 16; i++)
            {
                var p = new Perf(); var q = new Query { Handle = list[i].Handle, Type = 62, Data = (IntPtr)(&p), Size = sizeof(Perf) }; if (D3DKMTQueryAdapterInfo(ref q) == 0 && p.Temp > 0 && p.Temp < 1500) most = Math.Max(most, p.Temp / 10.0); var h = list[i].Handle; D3DKMTCloseAdapter(ref h);
            }
            return (int)Math.Round(most);
        }
        public void Dispose() { if (_q != IntPtr.Zero) PdhCloseQuery(_q); _q = _c = IntPtr.Zero; _tried = false; }
    }
}
