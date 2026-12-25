using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace GlassDesktop
{
    /// Something waiting on the PC until the phone fetches it.
    internal sealed class Outgoing { public string Id = Guid.NewGuid().ToString("N"), Name, File, Text; public long Size; }

    /// Answers our iPhone app in the home network. Only while the user turned it on, only for devices in a private network, and only for messages sealed with the key from the pairing code.
    /// What the phone may do is this list: tell its battery, give text, links, files and messages with a login code, fetch what was put out for it, press the media and volume keys, and show its screen. The part of the app that sends the screen has a key of its own that can do nothing else. Any thread; events come on pool threads.
    internal sealed class PhoneServer : IDisposable
    {
        internal const int Port = 47830, Piece = 512 << 10, MostGuests = 8, Patience = 20000; internal const long Largest = 4L << 30;
        readonly byte[] _key; readonly TcpListener _listener; readonly string _folder; int _guests; volatile bool _over; readonly object _lock = new object(); readonly List<Outgoing> _out = new List<Outgoing>(); readonly HashSet<TcpClient> _open = new HashSet<TcpClient>();
        internal readonly int At; internal Func<Dictionary<string, object>> State = () => new Dictionary<string, object>();
        /// The screen of the phone: connection and message. And: this connection is gone.
        internal Func<object, WireMessage, WireMessage> Screen; internal Action<object> ScreenGone; public event Action<string, int, bool> Seen; public event Action<string> TextCame, LinkCame, FileCame, CodeCame; public event Action<string, int> Pressed; public event Action Fetched;
        public PhoneServer(byte[] key, string folder, int port = Port, bool onlyHere = false) { _key = key; _folder = folder; _listener = new TcpListener(onlyHere ? IPAddress.Loopback : IPAddress.Any, port); _listener.Start(8); At = ((IPEndPoint)_listener.LocalEndpoint).Port; Task.Run(Accept); }
        public void Dispose() { _over = true; try { _listener.Stop(); } catch (SocketException) { } lock (_open) foreach (var c in _open) c.Close(); }
        public List<Outgoing> Waiting { get { lock (_lock) return _out.ToList(); } }
        public void Offer(Outgoing o) { lock (_lock) { _out.Add(o); if (_out.Count > 50) _out.RemoveAt(0); } }

        public void Drop(string id) { lock (_lock) _out.RemoveAll(x => x.Id == id); }
        internal static bool Near(IPAddress a)
        {
            if (IPAddress.IsLoopback(a)) return true; var b = a.GetAddressBytes(); return b.Length == 4 && (b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] < 32 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254);
        }
        /// Our addresses in the home network, real network cards with a router first.
        internal static List<string> Sample; // for the pictures
        internal static List<string> Addresses() => Sample ?? NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback).Select(n => n.GetIPProperties()).OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .SelectMany(p => p.UnicastAddresses).Select(u => u.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && Near(a) && !a.ToString().StartsWith("169.")).Select(a => a.ToString()).Distinct().Take(3).ToList();

        async Task Accept()
        {
            while (!_over)
            {
                TcpClient c; try { c = await _listener.AcceptTcpClientAsync().ConfigureAwait(false); } catch (Exception) { if (_over) return; await Task.Delay(500).ConfigureAwait(false); continue; }
                bool near; try { near = Near(((IPEndPoint)c.Client.RemoteEndPoint).Address); } catch (SocketException) { near = false; } if (!near) { c.Close(); continue; } if (Interlocked.Increment(ref _guests) > MostGuests) { Interlocked.Decrement(ref _guests); c.Close(); continue; }
                lock (_open) _open.Add(c); var one = c; var _ = Task.Run(async () => { try { await Serve(one).ConfigureAwait(false); } catch (Exception x) when (x is IOException || x is ObjectDisposedException || x is SocketException) { } catch (Exception x) { Log.Write("phone link: " + x.GetType().Name); } finally { ScreenGone?.Invoke(one); lock (_open) _open.Remove(one); one.Close(); Interlocked.Decrement(ref _guests); } });
            }
        }
        async Task Serve(TcpClient c)
        {
            c.NoDelay = true; var s = c.GetStream(); var hello = Wire.Random(Wire.HelloLength); await s.WriteAsync(hello, 0, hello.Length).ConfigureAwait(false); var wire = new Wire(_key, hello); var onlyScreen = false;
            for (var n = 0; !_over; n++)
            {
                // The first message may already be a piece of a file. Nobody without the key gets a second one.
                var length = Wire.Size(await Take(c, s, 4).ConfigureAwait(false), 0); if (length < 65 || length > Wire.Most) return; var sealed_ = await Take(c, s, length).ConfigureAwait(false); var plain = wire.Open(sealed_, true, n);
                if (plain == null && n == 0) { wire = new Wire(Wire.ScreenKey(_key), hello); onlyScreen = true; plain = wire.Open(sealed_, true, 0); } if (plain == null) return;
                var m = WireMessage.Unpack(plain); var screen = m.Text("op") == "screen" || m.Text("op") == "sound"; var answer = screen && Screen != null ? Screen(c, m) : screen || onlyScreen ? Say("ok", false, "why", "Not possible") : Answer(m); var reply = wire.Seal(answer.Pack(), false, n); await s.WriteAsync(Wire.Size(reply.Length), 0, 4).ConfigureAwait(false); await s.WriteAsync(reply, 0, reply.Length).ConfigureAwait(false);
            }
        }
        static async Task<byte[]> Take(TcpClient c, NetworkStream s, int n)
        {
            var b = new byte[n]; using (var late = new CancellationTokenSource(Patience)) using (late.Token.Register(c.Close)) for (var at = 0; at < n;) { var got = await s.ReadAsync(b, at, n - at).ConfigureAwait(false); if (got == 0) throw new IOException(); at += got; } return b;
        }
        static WireMessage Say(params object[] pairs) { var m = new WireMessage(); for (var i = 0; i < pairs.Length; i += 2) m.Head[(string)pairs[i]] = pairs[i + 1]; return m; }
        WireMessage Answer(WireMessage m)
        {
            switch (m.Text("op"))
            {
                case "hello": Seen?.Invoke(Short(m.Text("name"), 60), (int)Math.Max(-1, Math.Min(100, m.Number("battery"))), m.Number("charging") != 0); var r = new WireMessage { Head = State() }; r.Head["ok"] = true; r.Head["pc"] = Environment.MachineName; r.Head["out"] = Waiting.Select(o => new Dictionary<string, object> { { "id", o.Id }, { "name", o.Name }, { "size", o.Size }, { "text", o.Text ?? "" }, { "file", o.File != null } }).ToArray(); return r;
                case "text": var t = Short(m.Text("text"), 1000000); if (t.Length == 0) break; TextCame?.Invoke(t); return Say("ok", true);
                case "code": CodeCame?.Invoke(Short(m.Text("text"), 4000)); return Say("ok", true);
                case "link": Uri u; if (!Uri.TryCreate(m.Text("text"), UriKind.Absolute, out u) || u.Scheme != "http" && u.Scheme != "https") break; LinkCame?.Invoke(u.AbsoluteUri); return Say("ok", true);
                case "press": var what = m.Text("key"); if (!new[] { "play", "next", "previous", "volume", "mute" }.Contains(what)) break; Pressed?.Invoke(what, (int)Math.Max(0, Math.Min(100, m.Number("value")))); return Say("ok", true);
                case "put": return Put(m);
                case "get": Outgoing o1; lock (_lock) o1 = _out.FirstOrDefault(x => x.Id == m.Text("id") && x.File != null); if (o1 == null) break; try { using (var f = new FileStream(o1.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { var at = m.Number("at"); if (at < 0 || at > f.Length) break; f.Position = at; var b = new byte[(int)Math.Min(Piece, f.Length - at)]; var got = 0; while (got < b.Length) { var k = f.Read(b, got, b.Length - got); if (k == 0) break; got += k; } var a = Say("ok", got == b.Length, "size", f.Length); a.Body = b; return a; } } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { return Say("ok", false, "why", "The file is gone or in use"); }
                case "done": lock (_lock) _out.RemoveAll(x => x.Id == m.Text("id")); Fetched?.Invoke(); return Say("ok", true);
            }
            return Say("ok", false, "why", "Not possible");
        }
        static string Short(string s, int n) => s.Length > n ? s.Substring(0, n) : s;

        /// The pieces of a file come in order. It gets its name only once it is complete.
        WireMessage Put(WireMessage m)
        {
            var id = m.Text("id"); long at = m.Number("at"), size = m.Number("size"); if (id.Length != 32 || id.Any(x => !Uri.IsHexDigit(x)) || size < 0 || size > Largest || at < 0 || at + m.Body.Length > size || m.Body.Length > Wire.Most) return Say("ok", false, "why", "Too large");
            var part = Path.Combine(_folder, "." + id + ".part"); try
            {
                Directory.CreateDirectory(_folder); lock (_lock)
                {
                    if (at == 0) { var disk = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(_folder))); if (disk.AvailableFreeSpace < size + (200L << 20)) return Say("ok", false, "why", "The PC has too little space"); }
                    using (var f = new FileStream(part, at == 0 ? FileMode.Create : FileMode.Open, FileAccess.Write)) { if (f.Length != at) return Say("ok", false, "why", "Start again"); f.Position = at; f.Write(m.Body, 0, m.Body.Length); }
                    if (at + m.Body.Length < size) return Say("ok", true); var to = Free(_folder, Clean(m.Text("name"))); File.Move(part, to);
                    // Like a download: Windows warns before it runs something that came from outside.
                    try { File.WriteAllText(to + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch (Exception) { MarkFailed(to); } FileCame?.Invoke(to); return Say("ok", true);
                }
            }
            catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { Log.Write("phone file: " + x.GetType().Name); return Say("ok", false, "why", "The PC could not save it"); }
        }
        [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string f, uint a, uint s, IntPtr x, uint c, uint g, IntPtr t);
        /// .NET Framework refuses names with a colon, Windows does not.
        static void MarkFailed(string to) { using (var h = CreateFile(to + ":Zone.Identifier", 0x40000000, 0, IntPtr.Zero, 2, 0x80, IntPtr.Zero)) { if (h.IsInvalid) { Log.Write("phone file has no mark"); return; } using (var f = new FileStream(h, FileAccess.Write)) { var b = System.Text.Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\n"); f.Write(b, 0, b.Length); } } }
        internal static string Clean(string name)
        {
            name = name.Replace('/', '\\'); name = name.Substring(name.LastIndexOf('\\') + 1); name = new string(name.Where(c => c >= ' ' && Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0 && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim(' ', '.'); if (name.Length > 120) { var e = Path.GetExtension(name); if (e.Length > 12) e = ""; name = name.Substring(0, 120 - e.Length) + e; }
            var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant(); if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])) name = "_" + name; return name.Length == 0 ? "From phone" : name;
        }
        static string Free(string folder, string name) { for (var n = 1; ; n++) { var f = Path.Combine(folder, n == 1 ? name : Path.GetFileNameWithoutExtension(name) + " (" + n + ")" + Path.GetExtension(name)); if (!File.Exists(f) && !Directory.Exists(f)) return f; } }
    }

    /// The key of the paired phone, readable only by this Windows user.
    internal static class PhoneKey
    {
        internal static string File_ = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "phone.key");
        public static byte[] Get() { try { return File.Exists(File_) ? ProtectedData.Unprotect(File.ReadAllBytes(File_), null, DataProtectionScope.CurrentUser) : null; } catch (Exception x) { Log.Write("phone key: " + x.GetType().Name); return null; } }
        public static byte[] New() { var k = Wire.Random(Wire.KeyLength); File.WriteAllBytes(File_, ProtectedData.Protect(k, null, DataProtectionScope.CurrentUser)); return k; }
        public static void Forget() { try { File.Delete(File_); } catch (Exception x) { Log.Write("phone key: " + x.GetType().Name); } }
        public static string Link(byte[] key, IEnumerable<string> hosts, int port) => "glassdesktop://pair?h=" + string.Join(",", hosts) + "&p=" + port + "&k=" + Convert.ToBase64String(key).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
