using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// A match for a typed place name.
    public sealed class Place
    {
        public string Name = "", Region = "", Country = ""; public double Lat, Lon;
        /// "Name, Region, Country" without repeats.
        public string Label => string.Join(", ", new[] { Name, Region, Country }.Where(s => !string.IsNullOrEmpty(s)).Distinct());
        public override string ToString() => Label;
    }
    internal sealed class HourCast { public DateTime Time; public double Temp; public int Code; public bool Day; }
    internal sealed class DayCast { public DateTime Date; public double Low, High; public int Code; }
    /// Celsius and km/h. Times of hours and days are local to the place.
    internal sealed class WeatherData
    {
        public DateTime At; public TimeSpan Offset; public double Temp, Feels, Wind, WindFrom; public int Code; public bool Day;
        public List<HourCast> Hours = new List<HourCast>(); public List<DayCast> Days = new List<DayCast>();
    }

    /// Weather from Open-Meteo for the place in the settings. Shared and counted: no timer and no traffic unless somebody watches and a place is set. UI thread.
    public sealed class WeatherService
    {
        internal static readonly TimeSpan Every = TimeSpan.FromMinutes(30), StaleAfter = TimeSpan.FromHours(3);
        static readonly int[] RetryMinutes = { 1, 5, 15, 30 };
        internal static readonly WeatherService Shared = new WeatherService(Load, () => DateTime.UtcNow);

        readonly Func<double, double, Task<WeatherData>> _load; readonly Func<DateTime> _now; DispatcherTimer _timer; Dispatcher _ui; int _users, _run, _failures; string _key; bool _busy; DateTime _next;
        internal WeatherService(Func<double, double, Task<WeatherData>> load, Func<DateTime> now) { _load = load; _now = now; }
        /// UI thread.
        internal event Action Changed;
        internal WeatherData Current { get; private set; }
        internal bool Failed => _failures > 0;
        internal bool Stale => Current != null && _now() - Current.At > StaleAfter;
        internal bool WaitingForTest => _timer != null && _timer.IsEnabled; internal TimeSpan DueForTest => _next - _now();

        /// Every Start needs one Stop.
        internal void Start()
        {
            if (_users++ == 0)
            {
                if (_timer == null) { _ui = Dispatcher.CurrentDispatcher; _timer = new DispatcherTimer(DispatcherPriority.Background, _ui); _timer.Tick += (s, e) => { Changed?.Invoke(); Plan(); }; }
                Settings.Changed += OnSettings; SystemEvents.PowerModeChanged += OnPower;
            }
            OnSettings();
        }
        internal void Stop()
        {
            if (--_users > 0) return;
            Settings.Changed -= OnSettings; SystemEvents.PowerModeChanged -= OnPower; _timer.Stop(); _run++; _busy = false;
        }
        internal static bool HasPlace => !string.IsNullOrWhiteSpace(Settings.Current.WeatherPlace);
        void OnSettings()
        {
            var s = Settings.Current; var key = HasPlace ? Number(s.WeatherLat) + "," + Number(s.WeatherLon) : null;
            if (key != _key) { _key = key; Current = null; _failures = 0; _run++; _busy = false; _next = _now(); Changed?.Invoke(); }
            Plan();
        }
        void OnPower(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) _ui.BeginInvoke(new Action(Woke)); }
        /// The network needs a moment after sleep.
        internal void Woke() { if (_users == 0 || _key == null || _busy) return; Changed?.Invoke(); if (_next < _now().AddSeconds(8)) _next = _now().AddSeconds(8); Plan(); }

        void Plan()
        {
            _timer.Stop(); if (_users == 0 || _key == null || _busy) return;
            var now = _now(); if (_next - now > Every + TimeSpan.FromMinutes(1)) _next = now;      // the clock was set back
            if (now >= _next) { Fetch(); return; }
            var wait = _next - now; if (Current != null && !Stale) { var grey = Current.At + StaleAfter - now + TimeSpan.FromSeconds(1); if (grey < wait) wait = grey; }
            _timer.Interval = wait < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : wait; _timer.Start();
        }
        void Fetch()
        {
            _busy = true; var run = _run; var s = Settings.Current;
            _load(s.WeatherLat, s.WeatherLon).ContinueWith(t => { var x = t.Exception?.GetBaseException(); _ui.BeginInvoke(new Action(() => Done(run, x == null && !t.IsCanceled ? t.Result : null, x))); }, TaskScheduler.Default);
        }
        void Done(int run, WeatherData d, Exception x)
        {
            if (run != _run) return; _busy = false;        // another place, or nobody watches any more
            if (d != null) { d.At = _now(); Current = d; _failures = 0; _next = d.At + Every; }
            else { Log.Write("weather: " + (x == null ? "no answer" : x.GetType().Name + (x is WebException w ? " " + w.Status : ""))); _next = _now().AddMinutes(RetryMinutes[Math.Min(_failures, RetryMinutes.Length - 1)]); _failures++; }
            Changed?.Invoke(); Plan();
        }

        // ---- network, on pool threads
        /// Up to five places with this name; empty when there is none. The task fails when the service cannot be reached.
        public static Task<IList<Place>> Find(string name)
        {
            name = (name ?? "").Trim(); if (name.Length < 2) return Task.FromResult<IList<Place>>(new List<Place>());
            return Task.Run(() => ParsePlaces(Get("https://geocoding-api.open-meteo.com/v1/search?count=5&language=en&format=json&name=" + Uri.EscapeDataString(name.Length > 100 ? name.Substring(0, 100) : name))));
        }
        static Task<WeatherData> Load(double lat, double lon) => Task.Run(() => Parse(Get("https://api.open-meteo.com/v1/forecast?latitude=" + Number(lat) + "&longitude=" + Number(lon)
            + "&current=temperature_2m,apparent_temperature,weather_code,is_day,wind_speed_10m,wind_direction_10m&hourly=temperature_2m,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min&forecast_days=7&forecast_hours=24&timezone=auto&timeformat=unixtime")));
        /// About 100 m: enough for the weather.
        static string Number(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        internal static string Get(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(url); r.Timeout = r.ReadWriteTimeout = 10000; r.AutomaticDecompression = DecompressionMethods.GZip; r.UserAgent = "GlassDesktop/1.0"; r.Accept = "application/json"; r.KeepAlive = false; r.AllowAutoRedirect = false;
            // The two limits above count per step; this one is for everything together.
            using (new Timer(_ => { try { r.Abort(); } catch (Exception) { } }, null, 10000, Timeout.Infinite))
            using (var a = (HttpWebResponse)r.GetResponse())
            {
                if (a.StatusCode != HttpStatusCode.OK) throw new IOException("status " + (int)a.StatusCode);
                using (var s = new StreamReader(a.GetResponseStream())) return s.ReadToEnd();
            }
        }

        internal static IList<Place> ParsePlaces(string json)
        {
            var all = new List<Place>(); object list; if (!Read(json).TryGetValue("results", out list) || !(list is System.Collections.IEnumerable)) return all;
            foreach (var o in (System.Collections.IEnumerable)list)
                if (o is Dictionary<string, object> p && all.Count < 5) all.Add(new Place { Name = Str(p, "name"), Region = Str(p, "admin1"), Country = Str(p, "country"), Lat = Num(p["latitude"]), Lon = Num(p["longitude"]) });
            return all;
        }
        internal static WeatherData Parse(string json)
        {
            var r = Read(json); var c = (Dictionary<string, object>)r["current"]; var h = (Dictionary<string, object>)r["hourly"]; var d = (Dictionary<string, object>)r["daily"];
            var offset = TimeSpan.FromSeconds(Num(r["utc_offset_seconds"]));
            var w = new WeatherData { Offset = offset, Temp = Num(c["temperature_2m"]), Feels = Num(c["apparent_temperature"]), Code = (int)Num(c["weather_code"]), Day = Num(c["is_day"]) != 0, Wind = Num(c["wind_speed_10m"]), WindFrom = Num(c["wind_direction_10m"]) };
            object[] time = Row(h, "time"), temp = Row(h, "temperature_2m"), code = Row(h, "weather_code"), day = Row(h, "is_day");
            for (int i = 0; i < time.Length; i++) if (temp[i] != null && code[i] != null) w.Hours.Add(new HourCast { Time = Local(time[i], offset), Temp = Num(temp[i]), Code = (int)Num(code[i]), Day = day[i] == null || Num(day[i]) != 0 });
            object[] date = Row(d, "time"), dc = Row(d, "weather_code"), max = Row(d, "temperature_2m_max"), min = Row(d, "temperature_2m_min");
            // Noon, so that a change to or from summer time does not push a day into its neighbour.
            for (int i = 0; i < date.Length; i++) if (max[i] != null && min[i] != null && dc[i] != null) w.Days.Add(new DayCast { Date = Local(date[i], offset).AddHours(12).Date, High = Num(max[i]), Low = Num(min[i]), Code = (int)Num(dc[i]) });
            return w;
        }
        static Dictionary<string, object> Read(string json) => new JavaScriptSerializer { MaxJsonLength = 1 << 20 }.Deserialize<Dictionary<string, object>>(json) ?? throw new FormatException();
        static object[] Row(Dictionary<string, object> d, string k) => ((System.Collections.IEnumerable)d[k]).Cast<object>().ToArray();
        static DateTime Local(object unix, TimeSpan offset) => new DateTime(1970, 1, 1).AddSeconds(Num(unix)) + offset;
        static double Num(object o) => Convert.ToDouble(o ?? throw new FormatException(), CultureInfo.InvariantCulture);
        static string Str(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) ? o as string ?? "" : ""; }
    }
}
