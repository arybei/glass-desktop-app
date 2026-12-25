// Follows Spotify's own lyrics view for a while and prints line numbers only, never the words. Closes the view again if it opened it.
using Border = GlassDesktop.Border; using System; using System.Linq; using System.Threading; using System.Windows; using System.Windows.Automation; using System.Windows.Controls; using System.Windows.Media; using System.Windows.Media.Imaging; using GlassDesktop;
static class WordsProbe
{
    [STAThread] static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Settings.Load(); Theme.Start(app.Dispatcher, "dark");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Background = Theme.Current.GlassB, UseLayoutRounding = true };
        foreach (var size in new[] { 12, 16, 18, 20 }) row.Children.Add(new Border { Width = 32, Height = 28, Child = Ui.Icon("pause", size, Theme.Current.InkB, true) });
        var chip = new BarButton(Ui.Icon("pause", 12, Theme.Current.InkB, true), 24, new Thickness(6, 0, 6, 0), false, null) { On = true }; row.Children.Add(chip);
        foreach (var dpi in new[] { 96.0, 120.0 }) { VisualTreeHelper.SetRootDpi(row, new DpiScale(dpi / 96, dpi / 96)); foreach (UIElement k in row.Children) k.InvalidateVisual(); row.InvalidateMeasure(); row.Measure(new Size(999, 28)); row.Arrange(new Rect(row.DesiredSize)); row.UpdateLayout();
            var b = new RenderTargetBitmap((int)(row.ActualWidth * dpi / 96), (int)(28 * dpi / 96), dpi, dpi, PixelFormats.Pbgra32); b.Render(row); var big = new TransformedBitmap(b, new ScaleTransform(1, 1)); var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.NearestNeighbor); using (var d = v.RenderOpen()) d.DrawImage(b, new Rect(0, 0, b.PixelWidth * 6, b.PixelHeight * 6)); var o = new RenderTargetBitmap(b.PixelWidth * 6, b.PixelHeight * 6, 96, 96, PixelFormats.Pbgra32); o.Render(v);
            var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(o)); using (var f = System.IO.File.Create("pause" + dpi + ".png")) e.Save(f); }
        var songs = SongService.Shared; songs.Start(true); var w = SpotifyWords.Shared; w.Start(); Thread.Sleep(3500); var c = songs.Current; Console.WriteLine("note song active " + c.Active + " playing " + c.Playing + " can open " + w.CanOpen + " open already " + (w.Lines != null));
        Lyrics l = null; try { l = LyricsService.Find(c.Title, c.Artist, c.Length.TotalSeconds).Result; } catch { } Console.WriteLine("note free site: " + (l == null ? "nothing" : "timed " + l.Timed));
        var mine = w.Lines == null && w.CanOpen; if (mine) { w.Open(); Thread.Sleep(3500); }
        for (var i = 0; i < 24; i++) { var at = songs.Current.PositionAt(DateTime.UtcNow).TotalSeconds; var n = w.Now; if (i % 2 == 0) Console.WriteLine("note " + at.ToString("0.0") + "s spotify line " + n + " of " + (w.Lines == null ? 0 : w.Lines.Lines.Count) + (l != null && l.Timed ? ", free site line " + LyricsService.Now(l.Lines, at) + (w.Lines != null && n >= 0 ? ", same words " + (LyricsService.Now(l.Lines, at) >= 0 && Bare(l.Lines[LyricsService.Now(l.Lines, at)].Text) == Bare(w.Lines.Lines[n].Text)) : "") : "")); Thread.Sleep(500); }
        if (mine) { bool r; foreach (var win in RemoteService.Windows("Spotify", out r)) foreach (AutomationElement b in win.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Lyrics"))) { object o; if (b.TryGetCurrentPattern(TogglePattern.Pattern, out o) && ((TogglePattern)o).Current.ToggleState == ToggleState.On) { ((TogglePattern)o).Toggle(); Console.WriteLine("note closed again"); } } Thread.Sleep(500); }
        Environment.Exit(0);
    }
    static string Bare(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}
