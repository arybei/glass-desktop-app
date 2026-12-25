using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace GlassDesktop
{
    /// Reads the text in a picture with the recognition Windows brings along. Everything stays on this PC, except that a coin address may be checked at Jupiter.
    internal static class ScreenText
    {
        internal static Func<List<string>, IEnumerable<string>> Known = all => Jupiter.Of(all).Keys;
        public static async Task<string> Read(BitmapSource picture)
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages(); if (engine == null) throw new NotSupportedException("no text recognition");
            // Small letters are read far better when they are larger.
            var k = Math.Min(picture.PixelHeight < 900 ? 2.5 : 1.5, (OcrEngine.MaxImageDimension - 4.0) / Math.Max(picture.PixelWidth, picture.PixelHeight)); var big = new FormatConvertedBitmap(new TransformedBitmap(picture, new ScaleTransform(k, k)), PixelFormats.Bgra32, null, 0);
            int w = big.PixelWidth, h = big.PixelHeight; var px = new byte[w * h * 4]; big.CopyPixels(px, w * 4, 0); var r = await engine.RecognizeAsync(SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore)).AsTask().ConfigureAwait(false);
            return string.Join(Environment.NewLine, r.Lines.Select(l => l.Text)).Trim();
        }
        static readonly Regex Long = new Regex(@"[A-Za-z0-9]{32,46}");
        /// An address with 0, O, I or l in it was misread, for Solana never uses them. The likely readings are looked up, and only one that exists is taken.
        public static string Address(string text)
        {
            var one = Long.Match(text).Value; if (one.Length == 0) one = Long.Match(text.Replace(" ", "")).Value; if (one.Length == 0 || text.StartsWith("0x", StringComparison.Ordinal)) return null; var all = Readings(one).Where(CoinData.IsAddress).Take(64).ToList(); if (all.Count == 0) return null;
            if (all.Count == 1 && all[0] == one) return one; return Known(all).FirstOrDefault();
        }
        internal static IEnumerable<string> Readings(string s)
        {
            var list = new List<string> { "" }; foreach (var c in s) { var by = c == '0' || c == 'O' ? "oQD" : c == 'I' || c == 'l' ? "1iL" : c.ToString(); list = list.SelectMany(x => by.Select(b => x + b)).Take(243).ToList(); } return list;
        }
    }

    public sealed partial class ScreenshotTool
    {
        internal event Action<string, string> TextRead;
        /// Select an area, get its text on the clipboard.
        public void ReadText() => Pick(ShotKind.Area, (screens, r) =>
        {
            _busy = true; Task.Run(async () =>
            {
                var text = await ScreenText.Read(Crop(screens, r)); string found = null; if (Settings.Current.CoinPaste) try { found = ScreenText.Address(text); } catch (Exception x) { Log.Write("address check: " + x.GetType().Name); } return Tuple.Create(text, found);
            }).ContinueWith(t => _ui.BeginInvoke(new Action(() =>
            {
                _busy = false; if (_disposed) return; if (t.IsFaulted) { var x = t.Exception.GetBaseException(); Log.Write("text from screen: " + x.GetType().Name); TextRead?.Invoke("Text can't be read", x is NotSupportedException ? "Windows has no text recognition for your languages" : ""); return; }
                var copy = t.Result.Item2 ?? t.Result.Item1; if (copy.Length == 0) { TextRead?.Invoke("No text found", "Try a larger area"); return; }
                _clip.Write(ClipData.OfText(copy), ok => _ui.BeginInvoke(new Action(() => TextRead?.Invoke(ok ? t.Result.Item2 != null ? "Address copied" : "Text copied" : "Clipboard is busy, try again", ok ? string.Join(" ", copy.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)) : ""))));
            })));
        });
    }
}
