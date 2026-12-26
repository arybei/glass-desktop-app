// Repeated messages, with made-up people. The pill appears on the last screen for a moment; nothing real is read.
using System; using System.Collections.Generic; using System.Linq; using System.Threading; using System.Threading.Tasks; using System.Windows; using System.Windows.Threading; using GlassDesktop;
static class RepeatTest
{
    static int _bad; static readonly DateTimeOffset T = DateTimeOffset.Now; const string Pc = "com.squirrel.Discord.Discord", Phone = "Microsoft.YourPhone_8wekyb3d8bbwe!YourPhoneNotifications_com.hammerandchisel.discord"; static uint _id;
    static void Check(string n, bool ok) { if (!ok) { _bad++; Console.WriteLine("FAIL: " + n); } }
    static Notice N(double sec, string app, string who, string what) => new Notice { Id = ++_id, App = app == Phone ? "Phone Link" : "Discord", AppId = app, Title = who, Body = what, When = T.AddSeconds(sec) };
    /// Which of them are hidden, as 0 and 1.
    static string Run(params Notice[] l) { Repeats.Forget(); return string.Concat(l.Select(n => Repeats.Is(n) ? "1" : "0")); }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    [STAThread] static void Main()
    {
        Check("two Discords", Run(N(0, Pc, "Olek", "hi there"), N(1, Pc, "Olek", "hi there")) == "01");
        Check("PC and phone", Run(N(0, Pc, "Olek (#general, Boats)", "hi there"), N(9, Phone, "Olek", "Hi  there")) == "01");
        Check("phone first", Run(N(0, Phone, "Discord", "Olek\nhi there"), N(2, Pc, "Olek", "hi there")) == "01");
        Check("two Discords and the phone", Run(N(0, Pc, "Olek", "hi"), N(1, Pc, "Olek", "hi"), N(4, Phone, "Olek", "hi")) == "011");
        Check("cut on the phone", Run(N(0, Pc, "Olek", "Are we still on for tomorrow? I can bring the prints."), N(3, Phone, "Olek", "Are we still on for tomorrow? I can\u2026")) == "01");
        Check("ok twice, each on the phone too", Run(N(0, Pc, "Olek", "ok"), N(1, Phone, "Olek", "ok"), N(10, Pc, "Olek", "ok"), N(11, Phone, "Olek", "ok")) == "0101");
        Check("the same words later", Run(N(0, Pc, "Olek", "ok"), N(5, Pc, "Olek", "ok")) == "00"); Check("much later on the phone", Run(N(0, Pc, "Olek", "ok"), N(60, Phone, "Olek", "ok")) == "00");
        Check("two people", Run(N(0, Pc, "Olek (#general, Boats)", "gm"), N(1, Pc, "Ada (#general, Boats)", "gm"), N(2, Phone, "Mia", "gm")) == "000"); Check("a name inside a name", Run(N(0, Pc, "Al", "gm"), N(1, Phone, "Alex", "gm")) == "00");
        Check("other words", Run(N(0, Pc, "Olek", "ok"), N(1, Pc, "Olek", "ok then"), N(2, Phone, "Olek", "okay")) == "000"); Check("nothing in it", Run(N(0, Pc, "Olek", ""), N(1, Pc, "Olek", "hi"), N(2, Pc, "", "")) == "000");
        ClickAway.DeafForTest = true; ToolWindow.Quiet = true; var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; new Thread(() => { Thread.Sleep(40000); Console.WriteLine("timeout"); Environment.Exit(3); }) { IsBackground = true }.Start(); Theme.Start(app.Dispatcher, "dark"); SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        MessagePill.MonitorForTest = Native.Monitors().Count - 1; Settings.Current.LoginCodes = "off"; Settings.Current.MessagePill = true; Check("on at first", new Settings().HideRepeats);
        foreach (var hide in new[] { true, false })
        {
            Settings.Current.HideRepeats = hide; var all = new List<Notice>(); NoticeService.Read = () => Task.FromResult(all.ToList()); NoticeWatch.Follow(); Wait(1300);
            all.Insert(0, N(0, Pc, "Olek", "hi there")); all.Insert(0, N(1, Phone, "Olek", "hi there")); Wait(1500); Check("one is shown", MessagePill.At(0) != null && MessagePill.At(0).IsOpen); Check(hide ? "the second is not" : "switched off: both", (MessagePill.At(1) != null && MessagePill.At(1).IsOpen) == !hide); NoticeWatch.Stop(); MessagePill.End(); Wait(200);
        }
        Console.WriteLine(_bad + " failed"); Environment.Exit(_bad);
    }
}
