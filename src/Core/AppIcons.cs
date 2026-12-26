using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassDesktop
{
    /// Pictures the user chose in place of the icons of apps. Kept as PNG beside the settings, so the original may be moved or deleted.
    internal static class AppIcons
    {
        const int Size = 256; static string Folder => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icons"); static readonly ConcurrentDictionary<string, ImageSource> Cache = new ConcurrentDictionary<string, ImageSource>();
        /// UI thread; the id of the app.
        public static event Action<string> Changed;
        static string NameOf(string id) { var d = Settings.Current.AppIcons; if (d == null || id == null) return null; string n; return d.TryGetValue(id.ToLowerInvariant(), out n) ? n : null; }
        public static bool Has(string id) => NameOf(id) != null;
        /// Any thread. Null = the app's own icon.
        public static ImageSource Of(string id, int px)
        {
            var n = NameOf(id); if (n == null || px <= 0) return null; var key = px + "|" + n; ImageSource i; if (Cache.TryGetValue(key, out i)) return i;
            try { var f = Path.Combine(Folder, Path.GetFileName(n)); if (File.Exists(f)) { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = Math.Min(px, Size); b.UriSource = new Uri(f); b.EndInit(); b.Freeze(); i = b; } } catch (Exception x) { Log.Write("own icon: " + x.GetType().Name); }
            return Cache[key] = i;
        }
        /// file: a picture, an icon, a program or a shortcut. False when there is no picture in it.
        public static bool Set(string id, string file)
        {
            try
            {
                var ext = Path.GetExtension(file).ToLowerInvariant(); var s = ext == ".exe" || ext == ".lnk" || ext == ".dll" ? AppCatalog.GetFileIcon(file, Size) as BitmapSource : Read(file); if (s == null) return false; var png = Square(s);
                Directory.CreateDirectory(Folder); var name = Guid.NewGuid().ToString("N") + ".png"; using (var o = File.Create(Path.Combine(Folder, name))) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(png)); e.Save(o); } Put(id, name); return true;
            }
            catch (Exception x) { Log.Write("own icon not taken: " + x.GetType().Name); return false; }
        }
        public static void Reset(string id) { if (Has(id)) Put(id, null); }
        static void Put(string id, string name)
        {
            var old = NameOf(id); var d = new Dictionary<string, string>(Settings.Current.AppIcons ?? new Dictionary<string, string>()); if (name == null) d.Remove(id.ToLowerInvariant()); else d[id.ToLowerInvariant()] = name; Settings.Current.AppIcons = d;       // others read it from other threads: never change the old one
            if (old != null) try { File.Delete(Path.Combine(Folder, Path.GetFileName(old))); } catch (Exception x) { Log.Write("own icon left behind: " + x.GetType().Name); } Settings.Apply(); Changed?.Invoke(id);
        }
        /// The largest picture in the file.
        static BitmapSource Read(string file) { using (var f = File.OpenRead(file)) return BitmapDecoder.Create(f, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.OrderByDescending(x => (long)x.PixelWidth * x.PixelHeight).First(); }
        static BitmapSource Square(BitmapSource s)
        {
            double k = Math.Min((double)Size / s.PixelWidth, (double)Size / s.PixelHeight), w = s.PixelWidth * k, h = s.PixelHeight * k; var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); using (var d = v.RenderOpen()) d.DrawImage(s, new Rect((Size - w) / 2, (Size - h) / 2, w, h));
            var r = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32); r.Render(v); r.Freeze(); return r;
        }
        /// Lets the user choose a file. UI thread.
        public static void Ask(string id, string name)
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Choose an icon for " + name, Filter = "Pictures, icons and programs|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.ico;*.exe;*.lnk" }; if (d.ShowDialog() != true) return;
            if (!Set(id, d.FileName)) MessageBox.Show("Gloop cannot read a picture from that file.", "Gloop", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
