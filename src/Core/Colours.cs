using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassDesktop
{
    /// Accent colours of the user's own.
    internal static class Colours
    {
        public static bool TryParse(string s, out Color c)
        {
            c = Colors.Black; uint v; if (s == null || s.Length != 7 || s[0] != '#' || !uint.TryParse(s.Substring(1), System.Globalization.NumberStyles.HexNumber, null, out v)) return false;
            c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v); return true;
        }
        public static string Text(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");

        /// h 0..360, s and l 0..1
        public static Color FromHsl(double h, double s, double l)
        {
            double a = s * Math.Min(l, 1 - l); byte F(double n) { var k = (n + h / 30) % 12; return (byte)Math.Round(255 * (l - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)))); }
            return Color.FromRgb(F(0), F(8), F(4));
        }
        public static void ToHsl(Color c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            l = (max + min) / 2; s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1)); h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d + 6) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        }
        static double Light(Color c) { double F(byte v) { var x = v / 255.0; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); } return .2126 * F(c.R) + .7152 * F(c.G) + .0722 * F(c.B); }
        internal static double Contrast(Color a, Color b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05); }
        /// Same hue, as light or dark as it takes to stand out from the glass like the built-in colours do.
        public static Color Readable(Color c, bool dark)
        {
            double h, s, l; ToHsl(c, out h, out s, out l); var back = dark ? Theme.Dark.Solid : Theme.Light.Solid; l = dark ? Math.Max(l, .6) : Math.Min(l, .42);
            for (var i = 0; i < 60; i++) { var x = FromHsl(h, s, l); if (Contrast(x, back) >= (dark ? 6 : 5)) return x; l = dark ? Math.Min(.95, l + .01) : Math.Max(.05, l - .01); }
            return FromHsl(h, s, l);
        }

        [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int what, int n, StringBuilder s, int how);
        static Color? _wall;
        public static void ForgetWallpaper() => _wall = null;
        public static Color OfWallpaper()
        {
            if (_wall != null) return _wall.Value; var c = Color.FromRgb(15, 102, 120);
            try
            {
                // Windows keeps the current picture here, also for slideshows and Spotlight.
                var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
                if (!File.Exists(f)) { var b = new StringBuilder(520); SystemParametersInfo(0x73, 520, b, 0); f = b.ToString(); }
                if (File.Exists(f)) using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var p = new BitmapImage(); p.BeginInit(); p.CacheOption = BitmapCacheOption.OnLoad; p.DecodePixelWidth = 96; p.StreamSource = s; p.EndInit(); c = Dominant(p);
                }
            }
            catch (Exception x) { Log.Write("no colour from the wallpaper: " + x.GetType().Name); }
            _wall = c; return c;
        }
        /// The hue that colours most of the picture, greys left out.
        internal static Color Dominant(BitmapSource p)
        {
            var f = new FormatConvertedBitmap(p, PixelFormats.Bgra32, null, 0); int w = f.PixelWidth, n = w * f.PixelHeight; var d = new byte[n * 4]; f.CopyPixels(d, w * 4, 0);
            const int Bins = 24; var weight = new double[Bins]; var r = new double[Bins]; var g = new double[Bins]; var b = new double[Bins]; double total = 0;
            for (var i = 0; i < n; i++)
            {
                double h, s, l; var c = Color.FromRgb(d[i * 4 + 2], d[i * 4 + 1], d[i * 4]); ToHsl(c, out h, out s, out l); var k = s * (1 - Math.Abs(2 * l - 1)); if (k < .08) continue;
                var bin = (int)(h / 360 * Bins) % Bins; weight[bin] += k; r[bin] += k * c.R; g[bin] += k * c.G; b[bin] += k * c.B; total += k;
            }
            if (total < n * .005) return Color.FromRgb(96, 104, 110);
            var best = 0; for (var i = 1; i < Bins; i++) if (weight[i] > weight[best]) best = i;
            return Color.FromRgb((byte)(r[best] / weight[best]), (byte)(g[best] / weight[best]), (byte)(b[best] / weight[best]));
        }
    }
}
