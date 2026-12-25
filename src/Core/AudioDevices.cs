using System;

namespace GlassDesktop
{
    /// Windows hands out one shared device enumerator per process. Creating it through a single untyped wrapper lets
    /// several features cast it to their own private interface; separate [ComImport] classes would clash.
    public static class AudioDevices
    {
        static readonly Guid Clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        public static object CreateEnumerator() => Activator.CreateInstance(Type.GetTypeFromCLSID(Clsid, true));
    }
}
