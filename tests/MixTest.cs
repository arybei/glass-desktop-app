// Prints which apps have sound open. "set" also changes the volume of this test's own, silent sound and checks that no other app changed.
using System; using System.Diagnostics; using System.Threading; using System.Windows; using GlassDesktop;
static class MixTest
{
    [STAThread] static void Main(string[] args)
    {
        var app = new Application(); Theme.Start(app.Dispatcher, "dark"); var m = new MixService(); var got = new AutoResetEvent(false); MixState s = null; m.Changed += x => { s = x; got.Set(); };
        for (var i = 0; i < 3; i++) { var t = Stopwatch.StartNew(); m.Refresh(); if (!got.WaitOne(8000)) { Console.WriteLine("nothing"); return; } Console.WriteLine("read " + t.ElapsedMilliseconds + " ms"); }
        foreach (var a in s.Apps) Console.WriteLine("  " + a.Name + " level=" + a.Level + " muted=" + a.Muted + " playing=" + a.Playing + " icon=" + (a.Icon != null));
        Console.WriteLine("outputs=" + s.Outputs.Count + " mic=" + s.MicAvailable + " micMuted=" + s.MicMuted + " discord runs=" + s.DiscordRuns + " listens=" + s.DiscordListens + " muted=" + s.DiscordMuted);
        if (args.Length > 0)
        {
            var wav = new System.IO.MemoryStream(); var b = new System.IO.BinaryWriter(wav); int n = 48000 * 2 * 8; b.Write(new[] { 'R', 'I', 'F', 'F' }); b.Write(36 + n); b.Write("WAVEfmt ".ToCharArray()); b.Write(16); b.Write((short)1); b.Write((short)1); b.Write(48000); b.Write(96000); b.Write((short)2); b.Write((short)16); b.Write("data".ToCharArray()); b.Write(n); b.Write(new byte[n]); wav.Position = 0;
            var p = new System.Media.SoundPlayer(wav); p.Play(); Thread.Sleep(800); var me = Process.GetCurrentProcess().MainModule.FileName;
            Func<AppSound> read = () => { got.Reset(); m.Refresh(); got.WaitOne(3000); return s.Apps.Find(a => a.Key.Equals(me, StringComparison.OrdinalIgnoreCase)); };
            Func<string> others = () => { var t = ""; foreach (var a in s.Apps) if (!a.Key.Equals(me, StringComparison.OrdinalIgnoreCase)) t += a.Name + a.Level + a.Muted; return t + s.MicMuted + s.DiscordMuted; };
            var x = read(); var before = others(); Console.WriteLine("own sound found=" + (x != null)); if (x == null) Environment.Exit(1);
            m.SetAppLevel(me, 30); m.SetAppLevel(me, 42); x = read(); x = read(); Console.WriteLine("level 42: " + x.Level); m.SetAppMuted(me, true); x = read(); x = read(); Console.WriteLine("muted: " + x.Muted); m.SetAppLevel(me, 100); x = read(); x = read(); Console.WriteLine("level unmutes: " + (!x.Muted && x.Level == 100)); Console.WriteLine("others untouched: " + (before == others()));
        }
        Environment.Exit(0);
    }
}
