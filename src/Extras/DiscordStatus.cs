using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace GlassDesktop
{
    /// "Playing Gloop" in Discord, with how long it has been running and a button to the project page, nothing else. Talks only to the Discord app on this PC, through its own
    /// pipe; Discord takes the status away by itself when the pipe closes.
    internal static class DiscordStatus
    {
        /// The Application ID from discord.com/developers, which is public. While it is empty the feature and its switch stay away.
        internal static string AppId = "1586092503201746997";
        internal static string Pipe = "discord-ipc-"; internal static int Retry = 30000;
        internal const string Line = "Making Windows look better";
        /// Others can press it; Discord never lets one press the button in one's own status.
        internal const string Button = "Get it on GitHub", Page = "https://github.com/" + Updates.Repo;
        /// Seen in one's own status too. The picture comes from the project page, so a new logo needs no upload at Discord. Discord keeps pictures by address: raise the number with every new one.
        internal const string Where = "GitHub: " + Updates.Repo, Picture = "https://raw.githubusercontent.com/" + Updates.Repo + "/main/design/logo.png?3";
        public static bool Available => AppId.Length > 0;
        static CancellationTokenSource _run;

        /// After a change of the settings and when a game comes or goes. UI thread.
        public static void Follow()
        {
            var on = Available && Settings.Current.DiscordStatus && !GameMode.Active; if (on == (_run != null)) return;
            if (!on) { Stop(); return; }
            _run = new CancellationTokenSource(); var t = _run.Token; Task.Run(() => Keep(t));
        }
        public static void Stop() { var r = _run; _run = null; r?.Cancel(); }

        static async Task Keep(CancellationToken t)
        {
            while (!t.IsCancellationRequested)
            {
                var wait = Retry;
                try { using (var p = Find()) if (p != null) using (t.Register(p.Dispose)) if (!await Talk(p).ConfigureAwait(false)) wait = Retry * 20; }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException || e is OperationCanceledException || e is UnauthorizedAccessException || e is ArgumentException) { }      // Discord was closed
                try { await Task.Delay(wait, t).ConfigureAwait(false); } catch (OperationCanceledException) { }
            }
        }
        /// Each Discord that runs has a number of its own.
        static NamedPipeClientStream Find()
        {
            for (var i = 0; i < 10; i++)
            {
                var p = new NamedPipeClientStream(".", Pipe + i, PipeDirection.InOut, PipeOptions.Asynchronous);
                try { p.Connect(0); return p; } catch (Exception e) when (e is TimeoutException || e is IOException || e is UnauthorizedAccessException) { p.Dispose(); }
            }
            return null;
        }
        /// False when Discord refuses us, which another try soon would not change.
        static async Task<bool> Talk(Stream p)
        {
            var json = new JavaScriptSerializer(); await Send(p, 0, json.Serialize(new Dictionary<string, object> { { "v", 1 }, { "client_id", AppId } })).ConfigureAwait(false); bool told = false, sure = false;
            while (true)
            {
                var head = await Read(p, 8).ConfigureAwait(false); int op = BitConverter.ToInt32(head, 0), n = BitConverter.ToInt32(head, 4); if (n < 0 || n > 1 << 20) return false;
                var body = await Read(p, n).ConfigureAwait(false);
                if (op == 2) { Log.Write("discord status: refused"); return false; }
                if (op == 3) { await Send(p, 4, Encoding.UTF8.GetString(body)).ConfigureAwait(false); continue; }
                if (op == 1 && told && !sure) { sure = true; Log.Write("discord status: " + (Encoding.UTF8.GetString(body).Contains("\"evt\":\"ERROR\"") ? "not accepted" : "on")); }
                if (op != 1 || told) continue;
                told = true; DateTime since; int id; using (var me = Process.GetCurrentProcess()) { since = me.StartTime.ToUniversalTime(); id = me.Id; }
                var activity = new Dictionary<string, object> { { "details", Line }, { "state", Where }, { "assets", new Dictionary<string, object> { { "large_image", Picture }, { "large_text", "Gloop" } } }, { "timestamps", new Dictionary<string, object> { { "start", new DateTimeOffset(since).ToUnixTimeMilliseconds() } } }, { "buttons", new[] { new Dictionary<string, object> { { "label", Button }, { "url", Page } } } } };
                await Send(p, 1, json.Serialize(new Dictionary<string, object> { { "cmd", "SET_ACTIVITY" }, { "args", new Dictionary<string, object> { { "pid", id }, { "activity", activity } } }, { "nonce", Guid.NewGuid().ToString() } })).ConfigureAwait(false);
            }
        }
        static Task Send(Stream p, int op, string s)
        {
            var b = Encoding.UTF8.GetBytes(s); var all = new byte[8 + b.Length]; BitConverter.GetBytes(op).CopyTo(all, 0); BitConverter.GetBytes(b.Length).CopyTo(all, 4); b.CopyTo(all, 8); return p.WriteAsync(all, 0, all.Length);
        }
        static async Task<byte[]> Read(Stream p, int n)
        {
            var b = new byte[n]; for (var i = 0; i < n;) { var k = await p.ReadAsync(b, i, n - i).ConfigureAwait(false); if (k == 0) throw new EndOfStreamException(); i += k; } return b;
        }
    }
}
