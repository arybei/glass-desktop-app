using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    internal sealed class MailAccount
    {
        public string Address { get; set; } = ""; public string Password { get; set; } = ""; public string Host { get; set; } = "";
        internal static string File_ = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mail.key");
        /// Null: we cannot sign in there with a password.
        public static string HostOf(string address)
        {
            var d = address.Substring(address.IndexOf('@') + 1).Trim().ToLowerInvariant(); if (d == "gmail.com" || d == "googlemail.com") return "imap.gmail.com"; if (d == "icloud.com" || d == "me.com" || d == "mac.com") return "imap.mail.me.com"; return null;
        }
        /// Readable only by this Windows user.
        public static MailAccount Load() { try { return File.Exists(File_) ? new JavaScriptSerializer().Deserialize<MailAccount>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(File_), null, DataProtectionScope.CurrentUser))) : null; } catch (Exception x) { Log.Write("mail account: " + x.GetType().Name); return null; } }
        public void Save() => File.WriteAllBytes(File_, ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this)), null, DataProtectionScope.CurrentUser));
        public static void Forget() { try { File.Delete(File_); } catch (Exception x) { Log.Write("mail account: " + x.GetType().Name); } }
    }

    /// Waits at the inbox for new mail and hands over its text. The inbox is opened with EXAMINE, which only allows reading: nothing is marked, moved or deleted. Texts are looked at and dropped.
    internal static class MailWatch
    {
        sealed class Refused : Exception { }
        static Run _run; static Dispatcher _ui; static bool _power; public static event Action Changed; public static string State = ""; public static bool Bad; public static string Address = "";
        internal static Func<string, Stream> Open = host => { var c = new TcpClient(); try { if (!c.ConnectAsync(host, 993).Wait(15000)) throw new IOException(); c.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true); var s = new SslStream(c.GetStream(), false); s.ReadTimeout = 300000; s.WriteTimeout = 20000; s.AuthenticateAsClient(host, null, SslProtocols.Tls12, true); return s; } catch { c.Close(); throw; } };
        internal static int Again = 5000, Quiet = 240000;
        public static void Follow()
        {
            _ui = Dispatcher.CurrentDispatcher; if (!LoginCodes.On || GameMode.Active) { Stop(); return; } if (_run != null) return; var a = MailAccount.Load(); Address = a?.Address ?? ""; if (a == null) return;
            if (!_power) { _power = true; SystemEvents.PowerModeChanged += (s, e) => { if (e.Mode == PowerModes.Resume) _run?.Drop(); }; } Bad = false; State = "Connecting"; _run = new Run(a); Changed?.Invoke();
        }
        public static void Stop() { _run?.End(); _run = null; }
        public static void Use(MailAccount a) { Stop(); a.Save(); Follow(); }
        public static void Remove() { Stop(); MailAccount.Forget(); Address = State = ""; Bad = false; Changed?.Invoke(); }

        sealed class Run
        {
            readonly MailAccount _a; volatile bool _over; Stream _s; readonly ManualResetEvent _end = new ManualResetEvent(false); readonly byte[] _buffer = new byte[16384]; int _at, _have, _tag; long _next, _validity; readonly object _write = new object(); static readonly Encoding Raw = Encoding.GetEncoding(28591);
            public Run(MailAccount a) { _a = a; new Thread(Loop) { IsBackground = true, Name = "Mail" }.Start(); }
            public void End() { _over = true; _end.Set(); Drop(); }
            public void Drop() { try { _s?.Close(); } catch (Exception) { } }
            void Say(string t, bool bad = false) => _ui.BeginInvoke(new Action(() => { if (_run != this || State == t) return; State = t; Bad = bad; Log.Write("mail: " + t); Changed?.Invoke(); }));
            void Loop()
            {
                var wait = Again; while (!_over)
                {
                    try { Session(() => wait = Again); } catch (Refused) { Say("Password not accepted", true); return; } catch (Exception x) when (x is IOException || x is SocketException || x is AuthenticationException || x is ObjectDisposedException || x is AggregateException || x is InvalidOperationException || x is NotSupportedException) { } catch (Exception x) { Log.Write("mail: " + x.GetType().Name); }
                    Drop(); if (_over) return; Say("No connection, trying again"); if (_end.WaitOne(wait)) return; wait = Math.Min(wait * 2, 300000);
                }
            }
            void Send(string line) { var b = Encoding.ASCII.GetBytes(line + "\r\n"); lock (_write) { _s.Write(b, 0, b.Length); _s.Flush(); } }
            int Byte() { if (_at == _have) { _have = _s.Read(_buffer, 0, _buffer.Length); _at = 0; if (_have == 0) throw new IOException(); } return _buffer[_at++]; }
            /// One line of the server, and the bytes that belong to it.
            string Line(out byte[] block)
            {
                block = null; var all = new StringBuilder(); while (true)
                {
                    var line = new StringBuilder(); int b; while ((b = Byte()) != '\n') { if (line.Length > 100000) throw new IOException(); if (b != '\r') line.Append((char)b); }
                    all.Append(line); var m = Regex.Match(line.ToString(), @"\{(\d{1,9})\}$"); if (!m.Success) return all.ToString(); var n = int.Parse(m.Groups[1].Value); if (n > 1000000) throw new IOException(); var d = new byte[n]; for (var i = 0; i < n; i++) d[i] = (byte)Byte(); if (block == null || n > block.Length) block = d;
                }
            }
            string Ask(string command, Action<string, byte[]> each = null) { var t = "a" + ++_tag; Send(t + " " + command); while (true) { byte[] d; var l = Line(out d); if (l.StartsWith(t + " ")) return l.Substring(t.Length + 1); each?.Invoke(l, d); } }
            static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            void Session(Action well)
            {
                _at = _have = 0; _s = Open(_a.Host); if (_over) { Drop(); return; } byte[] none; if (!Line(out none).StartsWith("* OK")) throw new IOException();
                var r = Ask("LOGIN " + Quote(_a.Address) + " " + Quote(_a.Password)); if (!r.StartsWith("OK")) { if (Regex.IsMatch(r, "UNAVAILABLE|INUSE|LIMIT|Too many", RegexOptions.IgnoreCase)) throw new IOException(); throw new Refused(); }
                long next = 0, validity = 0; r = Ask("EXAMINE INBOX", (l, d) => { var m = Regex.Match(l, @"\[UIDNEXT (\d+)\]"); if (m.Success) next = long.Parse(m.Groups[1].Value); m = Regex.Match(l, @"\[UIDVALIDITY (\d+)\]"); if (m.Success) validity = long.Parse(m.Groups[1].Value); }); if (!r.StartsWith("OK") || next == 0) throw new IOException();
                well(); Say("Connected"); if (_next == 0 || validity != _validity) { _next = next; _validity = validity; } else if (next > _next) Fetch(); while (!_over) if (Wait()) Fetch();
            }
            /// True: there may be new mail.
            bool Wait()
            {
                var t = "a" + ++_tag; var told = 0; var fresh = false; Action done = () => { if (Interlocked.Exchange(ref told, 1) == 0) try { Send("DONE"); } catch (Exception) { } }; Send(t + " IDLE");
                using (var tick = new Timer(x => done(), null, Quiet, Timeout.Infinite)) while (true) { byte[] d; var l = Line(out d); if (Regex.IsMatch(l, @"^\* \d+ EXISTS")) { fresh = true; done(); } else if (l.StartsWith(t + " ")) { if (l.StartsWith(t + " OK")) return fresh; _end.WaitOne(15000); return true; } else if (l.StartsWith("* BYE")) throw new IOException(); }
            }
            void Fetch()
            {
                var from = _next; Ask("UID FETCH " + from + ":* (UID INTERNALDATE BODY.PEEK[]<0.150000>)", (l, d) =>
                {
                    var u = Regex.Match(l, @"\bUID (\d+)"); if (d == null || !u.Success) return; var id = long.Parse(u.Groups[1].Value); if (id < from) return; _next = Math.Max(_next, id + 1); DateTimeOffset at; var w = Regex.Match(l, "INTERNALDATE \"([^\"]+)\"");
                    if (w.Success && DateTimeOffset.TryParseExact(w.Groups[1].Value.Trim(), "d-MMM-yyyy HH:mm:ss zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out at) && (DateTimeOffset.Now - at).TotalMinutes > 10) return; var texts = Mime.Texts(d); _ui.BeginInvoke(new Action(() => { if (_run == this) LoginCodes.Came("email", false, texts); }));
                });
            }
        }
    }
}
