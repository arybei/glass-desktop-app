using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassDesktop
{
    public sealed class SeenSong { public string Title { get; set; } = ""; public string Artist { get; set; } = ""; public DateTime At { get; set; } }

    /// The last fifty songs, in a small file beside the settings. A song counts after ten seconds. Never logged, never sent anywhere. UI thread.
    internal static class SongHistory
    {
        internal const int Most = 50; internal static string File_ = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "songs.json"); static List<SeenSong> _all; static string _key; static DispatcherTimer _wait;
        public static event Action Changed;
        public static List<SeenSong> All { get { if (_all == null) { _all = new List<SeenSong>(); try { if (File.Exists(File_)) _all = new JavaScriptSerializer().Deserialize<List<SeenSong>>(File.ReadAllText(File_)) ?? _all; } catch (Exception x) { Log.Write("song history: " + x.GetType().Name); } } return _all; } }
        internal static void Note(SongState s)
        {
            if (!Settings.Current.KeepSongs || !s.Active || !s.Playing) return; var key = LyricsService.Key(s); if (key == _key) return; _key = key; _wait?.Stop(); string t = s.Title, a = s.Artist;
            _wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) }; _wait.Tick += (o, e) => { ((DispatcherTimer)o).Stop(); if (_key == key) Add(t, a); }; _wait.Start();
        }
        internal static void Add(string title, string artist) { All.RemoveAll(x => x.Title == title && x.Artist == artist); All.Insert(0, new SeenSong { Title = title, Artist = artist, At = DateTime.UtcNow }); if (All.Count > Most) All.RemoveRange(Most, All.Count - Most); Save(); }
        public static void Clear() { All.Clear(); Save(); }
        static void Save() { try { if (All.Count == 0) File.Delete(File_); else File.WriteAllText(File_, new JavaScriptSerializer().Serialize(All)); } catch (Exception x) { Log.Write("song history not saved: " + x.GetType().Name); } Changed?.Invoke(); }
    }

    /// The colour a cover is remembered by.
    internal static class CoverColour
    {
        /// False for grey covers.
        public static bool Of(ImageSource cover, out double hue, out double strength)
        {
            hue = strength = 0; var b = cover as BitmapSource; if (b == null || b.PixelWidth < 4) return false; var small = new FormatConvertedBitmap(new TransformedBitmap(b, new ScaleTransform(24.0 / b.PixelWidth, 24.0 / b.PixelHeight)), PixelFormats.Bgra32, null, 0); int w = small.PixelWidth, h = small.PixelHeight; var p = new byte[w * h * 4]; small.CopyPixels(p, w * 4, 0);
            double[] sum = new double[24], x = new double[24], y = new double[24], sat = new double[24];
            for (var i = 0; i < p.Length; i += 4) { double a, s, l; Colours.ToHsl(Color.FromRgb(p[i + 2], p[i + 1], p[i]), out a, out s, out l); var weight = s * (1 - Math.Abs(2 * l - 1)); if (weight < .08) continue; var k = (int)(a / 15) % 24; sum[k] += weight; x[k] += Math.Cos(a * Math.PI / 180) * weight; y[k] += Math.Sin(a * Math.PI / 180) * weight; sat[k] += s * weight; }
            var best = Enumerable.Range(0, 24).OrderByDescending(k => sum[k]).First(); if (sum[best] < w * h * .015) return false; hue = (Math.Atan2(y[best], x[best]) * 180 / Math.PI + 360) % 360; strength = sat[best] / sum[best]; return true;
        }
    }
}
