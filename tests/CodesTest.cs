// Login codes: finding them, mails, a pretend mail server, notifications, the phone. All texts are made up; the clipboard is not touched.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Net; using System.Net.Sockets; using System.Text; using System.Threading; using System.Threading.Tasks; using System.Windows.Threading;
namespace GlassDesktop
{
    static class CodesTest
    {
        static int _bad; static void Is(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) _bad++; }
        static void Code(string text, string want, bool loose = false) { var c = LoginCode.Find(text, loose); Is(c == want, (want ?? "nothing") + (c == want ? "" : " but got " + (c ?? "nothing")) + ": " + text.Replace("\n", " / ")); }
        static bool Until(Func<bool> f, int ms = 6000) { var t = Environment.TickCount; while (!f()) { if (Environment.TickCount - t > ms) return false; Wait(20); } return true; }
        static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (x, y) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
        static byte[] Mail(string subject, string body) => Encoding.UTF8.GetBytes("From: a@example.com\r\nSubject: " + subject + "\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n" + body);
        /// Speaks as much IMAP as MailWatch uses. Remembers every command.
        sealed class Server
        {
            public readonly TcpListener L = new TcpListener(IPAddress.Loopback, 0); public readonly List<string> Said = new List<string>(); public readonly List<Tuple<int, DateTimeOffset, byte[]>> Box = new List<Tuple<int, DateTimeOffset, byte[]>>(); public string Password = "good"; NetworkStream _s; TcpClient _c; public volatile bool Idle; public int Sessions;
            public Server() { L.Start(); new Thread(() => { while (true) { TcpClient c; try { c = L.AcceptTcpClient(); } catch (Exception) { return; } Sessions++; _c = c; try { Serve(c.GetStream()); } catch (Exception) { } Idle = false; } }) { IsBackground = true }.Start(); }
            public void Put(byte[] m, int minutesOld = 0) { lock (Box) Box.Add(Tuple.Create(100 + Box.Count, DateTimeOffset.Now.AddMinutes(-minutesOld), m)); if (Idle) Say("* " + Box.Count + " EXISTS"); } public void Cut() => _c.Close();
            void Say(string l) { var b = Encoding.ASCII.GetBytes(l + "\r\n"); lock (L) _s.Write(b, 0, b.Length); }
            void Serve(NetworkStream s)
            {
                _s = s; var r = new StreamReader(s, Encoding.ASCII); Say("* OK ready"); string l, idle = null; while ((l = r.ReadLine()) != null)
                {
                    lock (Said) Said.Add(l); if (l == "DONE") { Idle = false; Say(idle + " OK done"); continue; } var p = l.Split(' '); var t = p[0];
                    if (p[1] == "LOGIN") Say(t + (p[3] == "\"" + Password + "\"" ? " OK in" : " NO [AUTHENTICATIONFAILED] Invalid credentials")); else if (p[1] == "EXAMINE") { Say("* " + Box.Count + " EXISTS"); Say("* OK [UIDVALIDITY 7] ok"); Say("* OK [UIDNEXT " + (100 + Box.Count) + "] ok"); Say(t + " OK [READ-ONLY]"); } else if (p[1] == "IDLE") { idle = t; Say("+ idling"); Idle = true; }
                    else if (p[1] == "UID") { var from = int.Parse(p[3].Split(':')[0]); foreach (var m in Box.Where(m => m.Item1 >= from).DefaultIfEmpty(Box.Last()).ToList()) { Say("* 1 FETCH (UID " + m.Item1 + " INTERNALDATE \"" + m.Item2.ToString("dd-MMM-yyyy HH:mm:ss zzz", System.Globalization.CultureInfo.InvariantCulture).Replace(":", ":").Remove(24, 1) + "\" BODY[]<0> {" + m.Item3.Length + "}"); lock (L) s.Write(m.Item3, 0, m.Item3.Length); Say(")"); } Say(t + " OK fetched"); }
                    else Say(t + " BAD what");
                }
            }
        }
        [STAThread] static void Main()
        {
            Code("Your verification code is 482913.", "482913"); Code("G-482913 is your Google verification code.", "482913"); Code("Dein Best\u00E4tigungscode lautet 4829. Er ist 10 Minuten g\u00FCltig.", "4829"); Code("Discord-Sicherheitscode: 482 913", "482913"); Code("Your login code:482913", "482913"); Code("Use code 7KQ2M9 to sign in", "7KQ2M9"); Code("Ihre TAN 482913 f\u00FCr 120,00 EUR an DE12 3456 7890", "482913");
            Code("482913 is your Instagram code. Don't share it.", "482913"); Code("Card ending in 4412: your code is 9031", "9031"); Code("Dein Code ist 2024", "2024"); Code("Your code is 118204\n\n@example.com #118204", "118204"); Code("Hier ist dein Einmalpasswort: 482913. Fragen? 0800 1234567", "482913");
            Code("Use promo code SAVE20 for 20% off until 31.12.2026", null); Code("Your parcel 482913 arrives today", null); Code("QR code 482913", null); Code("Meet at 18:30, code word is banana", null); Code("Rabattcode SOMMER24 jetzt nutzen", null); Code("Reset at https://example.com/code/482913", null); Code("Sale: 1299 EUR. No code needed.", null); Code("", null); Code("(c) 2026 Your code of conduct", null);
            Code("Telegram 48291", "48291", true); Code("Call 482913 or 555123", null, true); Code("See you in 2026", null, true); var t0 = Environment.TickCount; LoginCode.Find(new string('1', 9000) + " code " + string.Concat(Enumerable.Repeat("A1 code ", 1300))); Is(Environment.TickCount - t0 < 2500, "a strange text does not hold it up");
            Func<string, string> of = m => Mime.Texts(Encoding.GetEncoding(28591).GetBytes(m)).Select(x => LoginCode.Find(x)).FirstOrDefault(x => x != null);
            Is(of("Subject: =?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes("Dein Code: 482913")) + "?=\r\n\r\nHallo") == "482913", "code in an encoded subject"); Is(of("Subject: Hi\r\nContent-Type: text/html; charset=\"utf-8\"\r\nContent-Transfer-Encoding: quoted-printable\r\n\r\n<style>.a{color:#123456}</style><p>Your code</p><td style=3D\"color:#654321\"><b>48=\r\n2913</b></td>") == "482913", "html in quoted-printable");
            Is(of("Subject: Hi\r\nContent-Type: multipart/mixed;\r\n boundary=\"x\"\r\n\r\n--x\r\nContent-Type: multipart/alternative; boundary=y\r\n\r\n--y\r\nContent-Type: text/plain\r\n\r\nOpen this mail in a browser\r\n--y\r\nContent-Type: text/html\r\nContent-Transfer-Encoding: base64\r\n\r\n" + Convert.ToBase64String(Encoding.UTF8.GetBytes("<h1>Sign-in code</h1><div>482913</div>")) + "\r\n--y--\r\n--x\r\nContent-Type: text/plain\r\nContent-Disposition: attachment\r\n\r\ncode 999999\r\n--x--") == "482913", "parts in parts, attachments left out"); Is(of("nonsense") == null && Mime.Texts(new byte[0]).Length == 2, "broken mails do no harm");
            Is(MailAccount.HostOf("A@Gmail.com") == "imap.gmail.com" && MailAccount.HostOf("a@example.com") == null, "known servers only");

            var said = new List<string>(); Action click = null; LoginCodes.Tell = (c, s, a, ms) => { said.Add(c + "|" + s); click = a; }; string copied = null; LoginCodes.Copy = c => { copied = c; return true; }; Settings.Current.LoginCodes = "ask"; MailAccount.File_ = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".key"); MailWatch.Again = 200; MailWatch.Quiet = 1500;
            var sv = new Server(); sv.Put(Mail("Old", "Your code is 111111")); MailWatch.Open = h => { var c = new TcpClient("127.0.0.1", ((IPEndPoint)sv.L.LocalEndpoint).Port); return c.GetStream(); };
            MailWatch.Use(new MailAccount { Address = "me@gmail.com", Password = "good", Host = "x" }); Is(Until(() => sv.Idle) && Until(() => MailWatch.State == "Connected"), "connects and waits"); Is(!Encoding.ASCII.GetString(File.ReadAllBytes(MailAccount.File_)).Contains("good"), "password is stored encrypted");
            var t = Environment.TickCount; sv.Put(Mail("Login", "Your code is 482913")); Is(Until(() => said.Count == 1) && said[0] == "482913|From email. Click to copy" && copied == null, "new mail shows its code, " + (Environment.TickCount - t) + " ms"); click(); Is(copied == "482913" && LoginCodes.Last == "482913", "click copies it");
            Is(Until(() => sv.Idle), "waits again"); sv.Put(Mail("News", "Hello there")); sv.Put(Mail("Late", "Your code is 222222"), 30); Wait(500); Is(!said.Any(x => x.StartsWith("222222") || x.StartsWith("111111")), "old mails are left alone"); var n = sv.Said.Count(x => x == "DONE"); Is(Until(() => sv.Said.Count(x => x == "DONE") > n, 4000) && sv.Sessions == 1, "stays awake on the same connection");
            Until(() => sv.Idle); sv.Cut(); Until(() => !sv.Idle); sv.Put(Mail("Gap", "Your code is 333444")); Is(Until(() => said.Any(x => x.StartsWith("333444"))), "mail during a lost connection is found after"); Is(sv.Said.All(x => x == "DONE" || new[] { "LOGIN", "EXAMINE", "IDLE", "UID" }.Contains(x.Split(' ')[1])) && sv.Said.Where(x => x.Contains("FETCH")).All(x => x.Contains("BODY.PEEK")), "only commands that read");
            sv.Password = "other"; var logins = sv.Said.Count(x => x.Contains("LOGIN")); sv.Cut(); Is(Until(() => MailWatch.Bad), "wrong password is told"); Wait(700); Is(sv.Said.Count(x => x.Contains("LOGIN")) == logins + 1, "and not tried again and again"); MailWatch.Remove(); Is(!File.Exists(MailAccount.File_) && MailWatch.Address == "", "account removed"); sv.L.Stop();

            Settings.Current.LoginCodes = "copy"; copied = null; Is(LoginCodes.Came("SMS", true, "Your code is 555666") && copied == "555666", "copied at once when wanted"); var k = said.Count; LoginCodes.Came("email", false, "Your code is 555666"); Is(said.Count == k, "the same code twice is told once"); LoginCodes.Now = () => DateTime.UtcNow.AddMinutes(11); Is(LoginCodes.Last == null, "forgotten after ten minutes"); LoginCodes.Now = () => DateTime.UtcNow;
            var list = new List<Notice> { new Notice { Id = 1, App = "Gmail", Title = "X", Body = "Your code is 777111", When = DateTimeOffset.Now } }; NoticeService.Read = () => Task.FromResult(list.ToList()); NoticeWatch.Follow(); NoticeWatch.Look(); Wait(50); Is(copied == "555666", "notifications from before are left alone"); list.Add(new Notice { Id = 2, App = "Phone Link", AppId = "Microsoft.YourPhone_8wekyb3d8bbwe!YourPhoneNotifications_com.apple.MobileSMS", Title = "Service", Body = "48291" }); NoticeWatch.Look(); Wait(50); Is(copied == "48291" && said.Last().EndsWith("from SMS"), "SMS shown by Phone Link"); list.Add(new Notice { Id = 3, App = "Shop", Title = "Order", Body = "Parcel 482000 is on its way" }); NoticeWatch.Look(); Wait(50); Is(copied == "48291", "other notifications are left alone");
            Settings.Current.LoginCodes = "off"; NoticeWatch.Follow(); Is(!LoginCodes.Came("SMS", true, "code 123123"), "off is off");
            Console.WriteLine(_bad == 0 ? "all passed" : _bad + " failed"); Environment.Exit(_bad);
        }
    }
}
