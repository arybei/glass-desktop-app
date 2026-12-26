// Own icons for apps, in an empty folder: no windows, no settings of the user.
using System; using System.IO; using System.Linq; using System.Windows; using System.Windows.Media; using System.Windows.Media.Imaging; using GlassDesktop;
static class IconTest
{
    static int _bad; static void Check(bool ok, string what) { if (!ok) _bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static Color At(ImageSource i, double x, double y) { var b = new FormatConvertedBitmap((BitmapSource)i, PixelFormats.Bgra32, null, 0); var p = new byte[4]; b.CopyPixels(new Int32Rect((int)(x * (b.PixelWidth - 1)), (int)(y * (b.PixelHeight - 1)), 1, 1), p, 4, 0); return Color.FromArgb(p[3], p[2], p[1], p[0]); }
    [STAThread] static int Main()
    {
        new Application(); const string id = @"C:\Windows\notepad.exe"; var told = 0; AppIcons.Changed += x => told++; var own = AppCatalog.GetIcon(id, 48); Check(own != null && !AppIcons.Has(id), "its own at first");
        var v = new DrawingVisual(); using (var d = v.RenderOpen()) d.DrawRectangle(Brushes.Red, null, new Rect(0, 0, 200, 100)); var r = new RenderTargetBitmap(200, 100, 96, 96, PixelFormats.Pbgra32); r.Render(v); using (var f = File.Create("wide.png")) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r)); e.Save(f); }
        Check(AppIcons.Set(id, Path.GetFullPath("wide.png")) && AppIcons.Has(id.ToUpper()), "a picture is taken"); File.Delete("wide.png"); var i = AppCatalog.GetIcon(id, 48); Check(((BitmapSource)i).PixelWidth == 48 && At(i, .5, .5) == Colors.Red && At(i, .5, .02).A == 0, "shown whole, not stretched, original no longer needed"); Check(((BitmapSource)new DockHost().Icon(id, 60)).PixelWidth == 60, "in the dock too");
        Check(AppIcons.Set(id, @"C:\Windows\explorer.exe") && At(AppCatalog.GetIcon(id, 48), .5, .5) != Colors.Red && Directory.GetFiles("icons").Length == 1, "from a program; the picture before is gone"); File.WriteAllText("no.png", "no picture"); Check(!AppIcons.Set(id, Path.GetFullPath("no.png")) && AppIcons.Has(id), "nonsense changes nothing");
        AppIcons.Reset(id); Check(!AppIcons.Has(id) && AppCatalog.GetIcon(id, 48) == own && Directory.GetFiles("icons").Length == 0 && told == 3, "back to its own"); Settings.Flush(); Settings.Load(); Check(Settings.Current.AppIcons.Count == 0, "saved"); Console.WriteLine(_bad + " failed"); return _bad;
    }
}
