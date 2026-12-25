// Reads the state of Spotify's slider and Discord's buttons. "spotify" also moves the slider one step and back, and checks both arrived. Never presses anything in Discord.
using System; using System.Diagnostics; using System.Threading; using GlassDesktop;
static class RemoteTest
{
    [System.Runtime.InteropServices.DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool IsIconic(IntPtr h);
    static string Owner() { int p; GetWindowThreadProcessId(Native.GetForegroundWindow(), out p); if (p == Process.GetCurrentProcess().Id) return "ours"; try { var n = Process.GetProcessById(p).ProcessName; return n == "Spotify" || n == "Discord" ? n : "other"; } catch { return "none"; } }
    /// Does moving Spotify's slider from the real panel take the panel away? Moves it one step and back.
    static void Front()
    {
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown }; Settings.Load(); Theme.Start(app.Dispatcher, "dark"); RemoteState s = null; var r = new RemoteService(); r.Changed += x => s = x;
        var w = new QuickPanelWindow(new AudioService(), new RadioService(), new MediaService(), new MixService(), r, u => { }); double sc; var m = Native.PrimaryMonitor(out sc); w.Toggle(m.Right, m.Top + 40);
        Action<int> watch = ms => { var t = Stopwatch.StartNew(); string last = null; while (t.ElapsedMilliseconds < ms) { var o = Owner() + (w.IsOpen ? " panel open" : " panel CLOSED"); if (o != last) Console.WriteLine("  " + t.ElapsedMilliseconds + " ms: front " + (last = o)); var fr = new System.Windows.Threading.DispatcherFrame(); app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() => fr.Continue = false)); System.Windows.Threading.Dispatcher.PushFrame(fr); Thread.Sleep(5); } };
        watch(2500); foreach (var p in Process.GetProcessesByName("Spotify")) if (p.MainWindowHandle != IntPtr.Zero) Console.WriteLine("spotify minimised " + IsIconic(p.MainWindowHandle)); if (s == null || !s.SpotifyReady) { Console.WriteLine("spotify not ready"); return; } int old = s.SpotifyLevel, other = old >= 50 ? old - 10 : old + 10;
        try { Console.WriteLine("one step"); r.SetSpotify(other); watch(1500); } finally { Console.WriteLine("lock accepted " + StayInFront.Locked); Console.WriteLine("back"); r.SetSpotify(old); watch(1800); r.Refresh(); watch(700); Console.WriteLine("level restored " + (s.SpotifyLevel == old)); if (s.SpotifyLevel != old) { r.SetSpotify(old); watch(1800); } w.Dismiss(); watch(300); }
    }
    [STAThread] static void Main(string[] a)
    {
        if (a.Length > 0 && a[0] == "front") { Front(); return; }
        var r = new RemoteService(); RemoteState s = null; int n = 0; var got = new AutoResetEvent(false); r.Changed += x => { s = x; n++; got.Set(); };
        for (var i = 0; i < 4; i++) { var t = Stopwatch.StartNew(); r.Refresh(); if (!got.WaitOne(9000)) { Console.WriteLine("nothing"); return; } Console.WriteLine("read " + t.ElapsedMilliseconds + " ms: spotify runs=" + s.SpotifyRuns + " ready=" + s.SpotifyReady + " level=" + s.SpotifyLevel + " | discord runs=" + s.DiscordRuns + " ready=" + s.DiscordReady + " muted=" + s.Muted + " deafened=" + s.Deafened); Thread.Sleep(700); }
        if (a.Length > 0 && s.SpotifyReady)
        {
            int old = s.SpotifyLevel, other = old >= 50 ? old - 10 : old + 10; Action<int> set = p => { got.Reset(); var t = Stopwatch.StartNew(); r.SetSpotify(p); got.WaitOne(9000); Thread.Sleep(1500); got.Reset(); r.Refresh(); got.WaitOne(3000); Console.WriteLine("set " + p + " -> " + s.SpotifyLevel); };
            try { set(other); r.SetSpotify(other + 10); r.SetSpotify(other); } finally { set(old); if (s.SpotifyLevel != old) set(old); } Console.WriteLine("back to the start: " + (s.SpotifyLevel == old));
        }
    }
}
