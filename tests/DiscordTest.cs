// The Discord status against a stand-in with a pipe name of its own. Never talks to a real Discord.
using System; using System.Diagnostics; using System.IO; using System.IO.Pipes; using System.Text; using System.Threading; using GlassDesktop;
static class DiscordTest
{
    static int _bad; static void Check(string n, bool ok) { if (!ok) { _bad++; Console.WriteLine("FAIL: " + n); } }
    static readonly string Name = "gloop-test-" + Guid.NewGuid().ToString("N") + "-";
    static NamedPipeServerStream Server(int i) => new NamedPipeServerStream(Name + i, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
    static bool Come(NamedPipeServerStream s, int ms) { var a = s.BeginWaitForConnection(null, null); if (!a.AsyncWaitHandle.WaitOne(ms)) return false; s.EndWaitForConnection(a); return true; }
    static string Get(Stream s, out int op)
    {
        op = -1; var h = Part(s, 8); if (h == null) return null; op = BitConverter.ToInt32(h, 0); return Encoding.UTF8.GetString(Part(s, BitConverter.ToInt32(h, 4)) ?? new byte[0]);
    }
    static byte[] Part(Stream s, int n) { var b = new byte[n]; for (var i = 0; i < n;) { var t = s.ReadAsync(b, i, n - i); try { if (!t.Wait(4000) || t.Result == 0) return null; } catch (AggregateException) { return null; } i += t.Result; } return b; }
    static void Put(Stream s, int op, string t) { var b = Encoding.UTF8.GetBytes(t); s.Write(BitConverter.GetBytes(op), 0, 4); s.Write(BitConverter.GetBytes(b.Length), 0, 4); s.Write(b, 0, b.Length); s.Flush(); }
    [STAThread] static void Main()
    {
        var real = DiscordStatus.AppId; DiscordStatus.Pipe = Name; DiscordStatus.Retry = 300; int op;
        Check("off by default", !new Settings().DiscordStatus);
        DiscordStatus.AppId = ""; Settings.Current.DiscordStatus = true; using (var s = Server(0)) { DiscordStatus.Follow(); Check("nothing without an ID", !Come(s, 900)); }
        DiscordStatus.AppId = "123456789012345678";
        using (var s = Server(3))
        {
            DiscordStatus.Follow(); Check("finds the pipe with a higher number", Come(s, 4000)); var hello = Get(s, out op); Check("says hello", op == 0 && hello.Contains("\"client_id\":\"123456789012345678\"") && hello.Contains("\"v\":1"));
            Put(s, 1, "{\"cmd\":\"DISPATCH\",\"evt\":\"READY\"}"); var set = Get(s, out op); Check("sets the status", op == 1 && set.Contains("SET_ACTIVITY") && set.Contains("\"pid\":" + Process.GetCurrentProcess().Id) && set.Contains(DiscordStatus.Line));
            Check("logo and page in it", set.Contains("\"large_image\":\"" + DiscordStatus.Picture + "\"") && set.Contains("\"state\":\"" + DiscordStatus.Where + "\"") && DiscordStatus.Picture.Length <= 256);
            Check("links to the project page", set.Contains("\"buttons\":[{\"label\":\"" + DiscordStatus.Button + "\",\"url\":\"https://github.com/arybei/glass-desktop-app\"}]") && Encoding.UTF8.GetByteCount(DiscordStatus.Button) <= 32);
            var at = set.IndexOf("\"start\":") + 8; var start = long.Parse(set.Substring(at, 13)); var ago = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - start; Check("counts from the start of the program", ago >= 0 && ago < 60000);
            Check("nothing private in it", set.IndexOf(Environment.UserName, StringComparison.OrdinalIgnoreCase) < 0 && set.IndexOf(Environment.MachineName, StringComparison.OrdinalIgnoreCase) < 0);
            Put(s, 1, "{\"cmd\":\"SET_ACTIVITY\"}"); Put(s, 3, "{\"a\":1}"); var pong = Get(s, out op); Check("answers a ping, sets the status once", op == 4 && pong == "{\"a\":1}");
        }
        using (var s = Server(0)) { Check("comes back after Discord restarts", Come(s, 4000)); Get(s, out op); Settings.Current.DiscordStatus = false; DiscordStatus.Follow(); Check("lets go when switched off", Get(s, out op) == null); }
        using (var s = Server(0)) Check("stays away when off", !Come(s, 900));
        Settings.Current.DiscordStatus = true; using (var s = Server(0)) { DiscordStatus.Follow(); Check("on again", Come(s, 4000)); Get(s, out op); Put(s, 2, "{\"code\":4000}"); Thread.Sleep(200); }
        using (var s = Server(0)) Check("does not pester after a refusal", !Come(s, 1500));
        DiscordStatus.Stop(); Check("the built-in ID is a number", real == "" || long.TryParse(real, out _)); Console.WriteLine(_bad + " failed"); Environment.Exit(_bad);
    }
}
