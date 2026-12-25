// Asks what is playing and what the lyrics site has for it. Changes nothing.
using System; using System.Linq; using System.Threading; using GlassDesktop;
static class SongProbe
{
    [STAThread] static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8; var s = SongService.Shared; s.Start(true); for (var i = 0; i < 20 && !(s.Current.Active && s.Current.Length > TimeSpan.Zero); i++) Thread.Sleep(200); Thread.Sleep(500); var c = s.Current;
        Console.WriteLine("active " + c.Active + " playing " + c.Playing + " source " + c.Source + " length " + c.Length.TotalSeconds + " at " + c.PositionAt(DateTime.UtcNow).TotalSeconds); Console.WriteLine("title [" + c.Title + "] clean [" + LyricsService.Clean(c.Title) + "] artist [" + c.Artist + "] first [" + LyricsService.First(c.Artist) + "]");
        try { var l = LyricsService.Find(c.Title, c.Artist, c.Length.TotalSeconds).Result; Console.WriteLine(l == null ? "nothing" : "timed " + l.Timed + " instrumental " + l.Instrumental + " lines " + l.Lines.Count); } catch (Exception x) { Console.WriteLine(x.GetBaseException().Message); }
        var k = LyricsService.Find("decide", "Fox Haynes", 211).Result; Console.WriteLine("swapped one: " + (k == null ? "nothing" : "timed " + k.Timed)); Console.WriteLine("other song refused: " + !LyricsService.Fits("Bloom", "Troye Sivan", "bloom", "Fox Haynes"));
        Environment.Exit(0);
    }
}
