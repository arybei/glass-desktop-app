using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassDesktop
{
    /// The small pictures of a Windows menu. They belong to the other app, so the menu paints itself into a bitmap of ours and each row's picture is cut out.
    internal sealed class MenuLook
    {
        [StructLayout(LayoutKind.Sequential)] struct ItemInfo { public int Size; public uint Mask, Type, State, Id; public IntPtr Sub, Checked, Unchecked, Data, Text; public uint Length; public IntPtr Picture; }
        [DllImport("user32", EntryPoint = "GetMenuItemInfoW")] static extern bool GetMenuItemInfo(IntPtr m, uint i, bool byPlace, ref ItemInfo o); [DllImport("user32")] static extern bool GetMenuItemRect(IntPtr h, IntPtr m, uint i, out Native.RECT r);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Native.RECT r); [DllImport("user32")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
        byte[] _px; int _w, _h; readonly IntPtr _window, _menu; Native.RECT _at; bool _tried;
        public MenuLook(IntPtr window, IntPtr menu) { _window = window; _menu = menu; GetWindowRect(window, out _at); }

        /// Null when the row has none.
        public ImageSource Of(uint row)
        {
            var o = new ItemInfo { Size = Marshal.SizeOf(typeof(ItemInfo)), Mask = 0x88 }; if (!GetMenuItemInfo(_menu, row, true, ref o) || o.Picture == IntPtr.Zero && o.Unchecked == IntPtr.Zero) return null;
            Native.RECT r; if (!GetMenuItemRect(IntPtr.Zero, _menu, row, out r) || !Paint()) return null;
            return Cut(_px, _w, _h, Math.Max(0, r.Left - _at.Left), Math.Max(0, r.Top - _at.Top), Math.Min(_w, r.Right - _at.Left), Math.Min(_h, r.Bottom - _at.Top), Theme.Current.Ink);
        }
        bool Paint()
        {
            if (_tried) return _px != null; _tried = true; int w = _at.Right - _at.Left, h = _at.Bottom - _at.Top; if (w < 20 || h < 10 || w > 3000 || h > 3000) return false;
            using (var b = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(b)) { var dc = g.GetHdc(); var ok = PrintWindow(_window, dc, 0); g.ReleaseHdc(dc); if (!ok) return false; }
                var d = b.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat); var p = new byte[w * h * 4]; Marshal.Copy(d.Scan0, p, 0, p.Length); b.UnlockBits(d); _px = p; _w = w; _h = h;
            }
            return true;
        }
        /// The first shape in a row, up to the gap before the text. One colour becomes the colour of our text, others stay as they are.
        internal static ImageSource Cut(byte[] px, int w, int h, int left, int top, int right, int bottom, Color ink)
        {
            int tall = bottom - top, reach = Math.Min(right, left + tall * 2); if (tall < 12 || reach - left < tall) return null;
            int Bg() { var y = (top + 2) * w * 4; var x = y + (left + tall / 4) * 4; return px[x] | px[x + 1] << 8 | px[x + 2] << 16; }
            var bg = Bg(); int B = bg & 255, G = bg >> 8 & 255, R = bg >> 16; int Off(int x, int y) { var i = (y * w + x) * 4; return Math.Max(Math.Abs(px[i] - B), Math.Max(Math.Abs(px[i + 1] - G), Math.Abs(px[i + 2] - R))); }
            int y0 = top + 3, y1 = bottom - 3, a = -1, z = -1, gap = Math.Max(4, tall / 6); for (var x = left + 2; x < reach; x++) { var any = false; for (var y = y0; y < y1 && !any; y++) any = Off(x, y) > 14; if (any) { if (a < 0) a = x; z = x; } else if (a >= 0 && x - z >= gap) break; }
            if (a < 0 || z - a + 1 > tall * 1.2 || z >= reach - gap) return null; int t = y1, u = y0, most = 1, colourful = 0, seen = 0;
            for (var y = y0; y < y1; y++) for (var x = a; x <= z; x++) { var o = Off(x, y); if (o <= 14) continue; t = Math.Min(t, y); u = Math.Max(u, y); most = Math.Max(most, o); seen++; var i = (y * w + x) * 4; if (Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) - Math.Min(px[i], Math.Min(px[i + 1], px[i + 2])) > 30) colourful++; }
            if (u <= t) return null; int cw = z - a + 1, ch = u - t + 1, side = Math.Max(cw, ch); var plain = colourful * 12 < seen; var q = new byte[side * side * 4]; int dx = (side - cw) / 2, dy = (side - ch) / 2;
            for (var y = 0; y < ch; y++) for (var x = 0; x < cw; x++)
            {
                var i = ((y + t) * w + x + a) * 4; var j = ((y + dy) * side + x + dx) * 4; var o = Off(x + a, y + t); var k = plain ? (double)o / most : Math.Min(1, o / 40.0); if (o <= 6) k = 0;
                q[j] = (byte)((plain ? ink.B : px[i]) * k); q[j + 1] = (byte)((plain ? ink.G : px[i + 1]) * k); q[j + 2] = (byte)((plain ? ink.R : px[i + 2]) * k); q[j + 3] = (byte)(255 * k);
            }
            var s = BitmapSource.Create(side, side, 96, 96, PixelFormats.Pbgra32, null, q, side * 4); s.Freeze(); return s;
        }
    }
}
