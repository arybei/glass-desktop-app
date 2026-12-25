using System;
using System.Runtime.InteropServices;
using Windows.Graphics.Effects;

namespace GlassDesktop
{
    /// The colour filter behind every glass surface. It treats brightness and colour separately: brightness is squeezed into a
    /// narrow band, so text stays readable over anything, while the colours of what is behind stay and may even be strengthened.
    /// A plain see-through tint cannot do that: it washes colour and contrast out together, which looks like grey plastic.
    internal static class GlassFilter
    {
        /// clear 0..1: how much of the light and dark behind remains. vivid 0..1: how strong its colours are.
        public static float[] Matrix(bool dark, double clear, double vivid)
        {
            double luma = dark ? .10 + .28 * clear : .06 + .28 * clear; return Matrix(luma, dark ? .085 : .955 - luma, (dark ? 1.3 : 1.1) * vivid, dark);
        }
        /// luma: share of the brightness that remains, on top of offset. chroma: share of the colour.
        public static float[] Matrix(double luma, double offset, double chroma, bool dark)
        {
            double[] l = { .2126, .7152, .0722 }; var m = new float[20];      // rows = input r,g,b,a,1; columns = output r,g,b,a
            for (int i = 0; i < 3; i++) for (int o = 0; o < 3; o++) m[i * 4 + o] = (float)(l[i] * (luma - chroma) + (i == o ? chroma : 0));
            m[15] = 1;
            // a whisper of blue-grey in the dark theme keeps black windows from turning it into a hole
            m[16] = (float)offset; m[17] = (float)(offset + (dark ? .004 : .002)); m[18] = (float)(offset + (dark ? .010 : .004));
            return m;
        }
    }

    /// Direct2D's blur, standard deviation in pixels.
    internal sealed class GaussEffect : D2DEffect { public GaussEffect(IGraphicsEffectSource source, float amount) : base("1FEB6D69-2FE6-4AC9-8C58-1D7F93E7A6A5", source, amount, 1u /* balanced */, 1u /* hard edge */) { Name = "Blur"; } }
    /// Direct2D's colour matrix.
    internal sealed class ColorMatrixEffect : D2DEffect { public ColorMatrixEffect(IGraphicsEffectSource source, float[] matrix) : base("921F03D6-641C-47DF-852D-B4BB6153AE11", source, matrix, 1u /* premultiplied */, true /* clamp */) { } }

    /// An effect of Direct2D, described the way the Windows compositor wants it (normally Win2D does this).
    internal abstract class D2DEffect : IGraphicsEffect, IGraphicsEffectSource, IGraphicsEffectD2D1Interop
    {
        static readonly Guid IidPropertyValue = new Guid("4BD682DD-7554-40E9-9A9B-82654EDE7E62");
        readonly Guid _id; readonly IGraphicsEffectSource _source; readonly object[] _values;
        public string Name { get; set; } = "Glass";
        protected D2DEffect(string id, IGraphicsEffectSource source, params object[] values) { _id = new Guid(id); _source = source; _values = values; }

        public int GetEffectId(out Guid id) { id = _id; return 0; }
        public int GetNamedPropertyMapping(string name, out uint index, out int mapping) { index = 0; mapping = 0; return unchecked((int)0x80070057); }
        public int GetPropertyCount(out uint count) { count = (uint)_values.Length; return 0; }
        public int GetProperty(uint index, out IntPtr value)
        {
            value = IntPtr.Zero; if (index >= _values.Length) return unchecked((int)0x80070057);
            var p = ToInspectable(_values[index]); try { var iid = IidPropertyValue; return Marshal.QueryInterface(p, ref iid, out value); } finally { Marshal.Release(p); }
        }
        public int GetSource(uint index, out IGraphicsEffectSource source) { source = index == 0 ? _source : null; return index == 0 ? 0 : unchecked((int)0x80070057); }
        public int GetSourceCount(out uint count) { count = 1; return 0; }

        // .NET unwraps Windows property values into plain numbers, but the compositor wants the wrapped ones: ask the factory directly.
        [DllImport("combase")] static extern int RoGetActivationFactory(IntPtr hstring, ref Guid iid, out IntPtr factory);
        [DllImport("combase", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int length, out IntPtr h);
        [DllImport("combase")] static extern int WindowsDeleteString(IntPtr h);
        delegate int MakeFloat(IntPtr self, float v, out IntPtr result); delegate int MakeUInt(IntPtr self, uint v, out IntPtr result); delegate int MakeBool(IntPtr self, byte v, out IntPtr result); delegate int MakeFloats(IntPtr self, uint n, [MarshalAs(UnmanagedType.LPArray)] float[] v, out IntPtr result);
        static IntPtr ToInspectable(object o)
        {
            const string cls = "Windows.Foundation.PropertyValue"; IntPtr name, factory, r; var iid = new Guid("629BDBC8-D932-4FF4-96B9-8D96C5C1E858");      // IPropertyValueStatics
            Marshal.ThrowExceptionForHR(WindowsCreateString(cls, cls.Length, out name));
            try { Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, ref iid, out factory)); } finally { WindowsDeleteString(name); }
            try
            {
                T Slot<T>(int n) => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory), n * IntPtr.Size));
                Marshal.ThrowExceptionForHR(o is float[] f ? Slot<MakeFloats>(33)(factory, (uint)f.Length, f, out r) : o is float x ? Slot<MakeFloat>(14)(factory, x, out r) : o is uint u ? Slot<MakeUInt>(11)(factory, u, out r) : Slot<MakeBool>(17)(factory, (bool)o ? (byte)1 : (byte)0, out r));
                return r;
            }
            finally { Marshal.Release(factory); }
        }
    }

    [ComImport, Guid("2FC57384-A068-44D7-A331-30982FCF7177"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IGraphicsEffectD2D1Interop
    {
        [PreserveSig] int GetEffectId(out Guid id);
        [PreserveSig] int GetNamedPropertyMapping([MarshalAs(UnmanagedType.LPWStr)] string name, out uint index, out int mapping);
        [PreserveSig] int GetPropertyCount(out uint count);
        [PreserveSig] int GetProperty(uint index, out IntPtr value);
        [PreserveSig] int GetSource(uint index, [MarshalAs(UnmanagedType.Interface)] out IGraphicsEffectSource source);
        [PreserveSig] int GetSourceCount(out uint count);
    }
}
