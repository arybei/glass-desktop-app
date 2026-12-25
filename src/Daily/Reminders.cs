using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    public sealed class Reminder { public string Text { get; set; } public DateTime Due { get; set; } }

    /// "pizza in 12 min", "timer 5 min", "call mum at 6", "tomorrow at 9:30 dentist". The times shown are the ones it will use, so a guess can be seen before Enter.
    internal static class ReminderText
    {
        const string Span = @"(?<n>\d+(?:[.,]\d+)?)\s*(?<u>seconds?|secs?|s|minutes?|mins?|m|hours?|hrs?|h|days?|d)(?:\s*(?:and\s+)?(?<n2>\d+)\s*(?:minutes?|mins?|m))?", Clock = @"(?<h>\d{1,2})(?:[:.](?<m>\d{2}))?\s*(?<ap>am|pm)?",
            Days = @"(?<day>today|tonight|tomorrow|(?:on\s+)?(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday))", Lead = @"^(?:remind(?:\s+me)?|reminder|timer|alarm)\b[:\s]*(?:to\s+|for\s+)?";
        static readonly RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex[] In = { new Regex(@"^(?:in\s+)?" + Span + @"$", O), new Regex(@"^(?<t>.*\S)\s+in\s+" + Span + "$", O), new Regex(@"^in\s+" + Span + @"\s+(?<t>\S.*)$", O) };
        static readonly Regex[] At = { new Regex(@"^(?<t>.*?)\s*(?:\b" + Days + @"\s+)?\bat\s+" + Clock + @"(?:\s+" + Days.Replace("<day>", "<day2>") + ")?$", O), new Regex("^" + Days + @"\s+(?:at\s+)?" + Clock + @"\s+(?<t>\S.*)$", O) };

        public static Reminder Parse(string s, DateTime now)
        {
            s = (s ?? "").Trim(); if (s.Length < 4 || s.Length > 200) return null; var led = Regex.Match(s, Lead, O); var named = led.Success && led.Length > 0; var rest = named ? s.Substring(led.Length).Trim() : s;
            for (var i = 0; i < In.Length; i++)
            {
                var m = In[i].Match(rest); if (!m.Success || i == 0 && !named) continue; double n; if (!double.TryParse(m.Groups["n"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) return null;
                var u = char.ToLowerInvariant(m.Groups["u"].Value[0]); var span = n * (u == 's' ? 1 : u == 'm' ? 60 : u == 'h' ? 3600 : 86400) + (m.Groups["n2"].Success ? 60.0 * int.Parse(m.Groups["n2"].Value) : 0); if (span < 1 || span > 400 * 86400.0) return null;
                return Of(m.Groups["t"].Value, now.AddSeconds(span), "Timer, " + n.ToString("0.##") + (u == 's' ? " s" : u == 'm' ? " min" : u == 'h' ? " h" : n == 1 ? " day" : " days") + (m.Groups["n2"].Success ? " " + m.Groups["n2"].Value + " min" : ""));
            }
            foreach (var r in At)
            {
                var m = r.Match(rest); if (!m.Success) continue; var text = m.Groups["t"].Value; if (!named && !text.Any(char.IsLetter)) continue;
                int h = int.Parse(m.Groups["h"].Value), min = m.Groups["m"].Success ? int.Parse(m.Groups["m"].Value) : 0; var ap = m.Groups["ap"].Value.ToLowerInvariant(); if (h > 23 || min > 59 || ap != "" && (h < 1 || h > 12)) return null;
                if (ap != "") h = h % 12 + (ap == "pm" ? 12 : 0); var day = (m.Groups["day"].Success ? m.Groups["day"].Value : m.Groups["day2"].Value).ToLowerInvariant().Replace("on ", "").Trim(); var loose = ap == "" && h >= 1 && h <= 12; var due = now.Date.AddHours(h).AddMinutes(min);
                if (day == "" || day == "today" || day == "tonight")
                {
                    if (loose && (due <= now || day == "tonight" && h < 12)) { var later = now.Date.AddHours(h % 12 + 12).AddMinutes(min); if (later > now) due = later; }
                    if (due <= now) { if (day != "") return null; due = now.Date.AddDays(1).AddHours(h).AddMinutes(min); }
                }
                else
                {
                    var add = 1; if (day != "tomorrow") { var want = (int)Enum.Parse(typeof(DayOfWeek), day, true); add = ((want - (int)now.DayOfWeek + 7) % 7); if (add == 0) add = 7; }
                    if (loose && h < 7) h += 12; due = now.Date.AddDays(add).AddHours(h).AddMinutes(min);      // nobody means four in the morning
                }
                return Of(text, due, "Reminder");
            }
            return null;
        }
        static Reminder Of(string t, DateTime due, string none)
        {
            t = Regex.Replace(t.Trim(' ', ',', ':'), @"^(?:to|for|remind me to)\s+", "", O).Trim(); if (t.Length == 0) t = none; return new Reminder { Text = char.ToUpper(t[0]) + t.Substring(1), Due = due.ToUniversalTime() };
        }
        /// "18:00", "tomorrow, 09:30", "in 12 min".
        public static string When(DateTime utc, DateTime now)
        {
            var d = utc.ToLocalTime(); var c = CultureInfo.CurrentCulture; var left = d - now; if (left.TotalMinutes < 60 && left.TotalSeconds > 0) return left.TotalSeconds < 90 ? "in " + Math.Ceiling(left.TotalSeconds) + " s" : "in " + Math.Round(left.TotalMinutes) + " min";
            var t = d.ToString("t", c); return d.Date == now.Date ? t : d.Date == now.Date.AddDays(1) ? "tomorrow, " + t : (d - now).TotalDays < 7 ? d.ToString("dddd", c) + ", " + t : d.ToString("d", c) + ", " + t;
        }
    }

    /// In a small file beside the settings. Never logged, never sent anywhere. One timer, for the next one due. UI thread.
    internal static class Reminders
    {
        internal static string File_ = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reminders.json"); static List<Reminder> _all; static DispatcherTimer _timer; public static event Action Changed;
        public static List<Reminder> All { get { if (_all == null) { _all = new List<Reminder>(); try { if (File.Exists(File_)) _all = (new JavaScriptSerializer().Deserialize<List<Reminder>>(File.ReadAllText(File_)) ?? _all).Where(r => r?.Text != null).OrderBy(r => r.Due).ToList(); } catch (Exception x) { Log.Write("reminders: " + x.GetType().Name); } } return _all; } }
        public static void Add(Reminder r) { All.Add(r); Save(); }
        public static void Remove(Reminder r) { All.Remove(r); Save(); }
        static void Save() { _all = All.OrderBy(r => r.Due).ToList(); try { if (_all.Count == 0) File.Delete(File_); else File.WriteAllText(File_, new JavaScriptSerializer().Serialize(_all)); } catch (Exception x) { Log.Write("reminders not saved: " + x.GetType().Name); } Plan(); Changed?.Invoke(); }
        public static void Start() { if (_timer != null) return; _timer = new DispatcherTimer(); _timer.Tick += (s, e) => Plan(); SystemEvents.PowerModeChanged += Woke; Plan(); }
        public static void Stop() { if (_timer == null) return; _timer.Stop(); _timer = null; SystemEvents.PowerModeChanged -= Woke; }
        static void Woke(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) _timer?.Dispatcher.BeginInvoke(new Action(Plan)); }
        static bool _ringing;
        static void Plan()
        {
            if (_timer == null || _ringing) return; _timer.Stop(); var due = All.Where(r => r.Due <= DateTime.UtcNow).ToList();
            if (due.Count > 0) { _ringing = true; try { foreach (var r in due) All.Remove(r); Save(); } finally { _ringing = false; } foreach (var r in due) Ring(r); }
            var next = All.FirstOrDefault(); if (next == null) return; var wait = next.Due - DateTime.UtcNow; _timer.Interval = wait < TimeSpan.FromMilliseconds(20) ? TimeSpan.FromMilliseconds(20) : wait > TimeSpan.FromMinutes(30) ? TimeSpan.FromMinutes(30) : wait; _timer.Start();
        }
        static void Ring(Reminder r)
        {
            var late = DateTime.UtcNow - r.Due; Alarm.Tell(Alarm.Bell, r.Text, late.TotalMinutes < 2 ? r.Due.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) : "Was due " + r.Due.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
                new AlarmButton("Done", null), new AlarmButton("In 10 min", () => Add(new Reminder { Text = r.Text, Due = DateTime.UtcNow.AddMinutes(10) })));
        }
    }
}
