using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassDesktop
{
    internal enum LookKind { Card, Picture, Text, Media, Pdf }
    /// What a file turned out to be. Read on a pool thread.
    internal sealed class LookFile
    {
        const int MostText = 200 * 1024;
        static readonly HashSet<string> Pictures = Set(".jpg .jpeg .jfif .png .gif .bmp .webp .heic .heif .avif .tif .tiff .ico .dng .cr2 .nef .arw"), Media = Set(".mp4 .m4v .mov .mkv .webm .avi .wmv .mp3 .wav .flac .m4a .aac .wma .ogg .opus"),
            Closed = Set(".exe .dll .zip .rar .7z .iso .msi .docx .xlsx .pptx .doc .xls .ppt .psd .lnk .bin .pak .db .sqlite");
        static HashSet<string> Set(string s) => new HashSet<string>(s.Split(' '), StringComparer.OrdinalIgnoreCase);
        public string Path, Name, Info, Text; public LookKind Kind; public BitmapSource Picture; public bool Cut, Folder; public double W, H;

        public static LookFile Read(string path, int most)
        {
            var f = new LookFile { Path = path, Name = System.IO.Path.GetFileName(path) }; if (f.Name.Length == 0) f.Name = path;
            try
            {
                if (Directory.Exists(path)) { f.Folder = true; var n = 0; foreach (var _ in new DirectoryInfo(path).EnumerateFileSystemInfos()) if (++n > 9999) break; f.Info = n == 0 ? "Empty folder" : n == 1 ? "1 item" : (n > 9999 ? "More than 9,999" : n.ToString("N0")) + " items"; return f; }
                var i = new FileInfo(path); if (!i.Exists) { f.Info = "This file has no preview"; return f; }
                f.Info = Size(i.Length) + ", " + i.LastWriteTime.ToString("d MMM yyyy, HH:mm"); var ext = i.Extension;
                // Reading a file that is only online would download it.
                if (((int)i.Attributes & (0x1000 | 0x40000 | 0x400000)) != 0) { f.Info += ", online only"; return f; }
                if (Pictures.Contains(ext)) { f.LoadPicture(most); return f; }
                if (Media.Contains(ext)) { f.Kind = LookKind.Media; return f; } if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) { f.Kind = LookKind.Pdf; return f; }
                if (!Closed.Contains(ext) && i.Length > 0) f.LoadText();
            }
            catch (Exception x) { Log.Write("quick look: " + x.GetType().Name); f.Kind = LookKind.Card; if (f.Info == null) f.Info = "This cannot be read"; }
            return f;
        }
        void LoadPicture(int most)
        {
            using (var s = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var d = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames.OrderByDescending(x => x.PixelWidth).First(); int w = d.PixelWidth, h = d.PixelHeight, turn = 0;
                try { var o = (d.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation"); turn = o == null ? 1 : Convert.ToInt32(o); } catch (Exception) { }
                BitmapSource p;
                if (Math.Max(w, h) > most * 1.5) { s.Position = 0; var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; if (w >= h) b.DecodePixelWidth = most; else b.DecodePixelHeight = most; b.StreamSource = s; b.EndInit(); p = b; }
                else { s.Position = 0; p = BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames.OrderByDescending(x => x.PixelWidth).First(); }
                var angle = turn == 6 ? 90 : turn == 3 ? 180 : turn == 8 ? 270 : 0; if (angle != 0) { p = new TransformedBitmap(p, new RotateTransform(angle)); if (angle != 180) { var t = w; w = h; h = t; } }
                p.Freeze(); Picture = p; W = w; H = h; Kind = LookKind.Picture; Info = w.ToString("N0") + " × " + h.ToString("N0") + ", " + Info;
            }
        }
        void LoadText()
        {
            using (var s = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var b = new byte[(int)Math.Min(MostText, s.Length)]; int n = 0, r; while (n < b.Length && (r = s.Read(b, n, b.Length - n)) > 0) n += r;
                var wide = n > 1 && (b[0] == 0xFF && b[1] == 0xFE || b[0] == 0xFE && b[1] == 0xFF); if (!wide && Array.IndexOf(b, (byte)0, 0, Math.Min(n, 8192)) >= 0) return;
                using (var t = new StreamReader(new MemoryStream(b, 0, n), Guess(b, n), true)) Text = t.ReadToEnd().Replace("\t", "    ");
                Cut = s.Length > n; Kind = LookKind.Text;
            }
        }
        static Encoding Guess(byte[] b, int n)
        {
            // The cut may fall inside a character, so the last few bytes do not count.
            try { new UTF8Encoding(false, true).GetCharCount(b, 0, n < MostText ? n : LastWhole(b, n)); return Encoding.UTF8; } catch (DecoderFallbackException) { return Encoding.Default; }
        }
        static int LastWhole(byte[] b, int n) { while (n > 0 && (b[n - 1] & 0xC0) == 0x80) n--; return Math.Max(0, n - 1); }
        internal static string Size(long b) { string[] u = { "bytes", "KB", "MB", "GB", "TB" }; double v = b; var k = 0; while (v >= 1024 && k < 4) { v /= 1024; k++; } return v.ToString(k == 0 || v >= 10 ? "N0" : "0.0") + " " + (b == 1 ? "byte" : u[k]); }
    }
}
