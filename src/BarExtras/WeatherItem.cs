using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GlassDesktop
{
    /// Line icons in the style of Ui.Icon, and the words for the WMO weather codes.
    internal static class WeatherLook
    {
        const string Cloud = "M7 19a4.500 4.500 0 0 1 -.5 -8.970A6 6 0 0 1 18 9.500a4.750 4.750 0 0 1 -.5 9.500z", High = "M7 15a4.250 4.250 0 0 1 -.4 -8.480A5.750 5.750 0 0 1 17.700 6a4.500 4.500 0 0 1 -.2 9z ", Low = "M9 20a3.800 3.800 0 0 1 -.4 -7.580A5 5 0 0 1 18.200 12a4 4 0 0 1 -.4 8z ";
        static readonly Dictionary<string, string> Paths = new Dictionary<string, string>
        {
            { "sun", "M8 12a4 4 0 1 0 8 0a4 4 0 1 0 -8 0z M12 3v2M12 19v2M3 12h2M19 12h2M5.600 5.600l1.400 1.400M17 17l1.400 1.400M5.600 18.400l1.400-1.400M17 7l1.400-1.400" },
            { "moon", "M20 14.500A8.500 8.500 0 1 1 9.500 4a7 7 0 0 0 10.500 10.500z" },
            { "partsun", Low + "M5.400 10.900A4 4 0 1 1 11.600 6.600M8 1.500v1.200M1.500 8h1.200M3.400 3.400l.9 .9M12.600 3.400l-.9 .9" },
            { "partmoon", Low + "M10.800 7.600A4.500 4.500 0 1 1 5.300 2.200a3.700 3.700 0 0 0 5.500 5.400z" },
            { "cloud", Cloud },
            { "fog", High + "M5 18.500h14M8 21.500h8" },
            { "drizzle", High + "M8 18v1.500M12 20v1.500M16 18v1.500" },
            { "rain", High + "M8.500 18l-1.200 3.500M12.700 18l-1.200 3.500M16.900 18l-1.200 3.500" },
            { "snow", High + "M8 18v4M6.300 19l3.400 2M9.700 19l-3.400 2M16 18v4M14.300 19l3.400 2M17.700 19l-3.400 2" },
            { "storm", High + "M12.800 17l-2.300 3h3l-2.300 3" },
        };
        public static string Name(int code, bool day)
        {
            if (code <= 1) return day ? "sun" : "moon"; if (code == 2) return day ? "partsun" : "partmoon"; if (code == 3) return "cloud"; if (code <= 48) return "fog"; if (code <= 57) return "drizzle";
            if (code <= 67) return "rain"; if (code <= 77) return "snow"; if (code <= 82) return "rain"; if (code <= 86) return "snow"; return "storm";
        }
        public static string Words(int code)
        {
            switch (code)
            {
                case 0: return "Clear"; case 1: return "Mostly clear"; case 2: return "Partly cloudy"; case 3: return "Overcast"; case 45: case 48: return "Fog";
                case 51: case 53: case 55: return "Drizzle"; case 56: case 57: return "Freezing drizzle"; case 61: return "Light rain"; case 63: return "Rain"; case 65: return "Heavy rain"; case 66: case 67: return "Freezing rain";
                case 71: return "Light snow"; case 73: case 77: return "Snow"; case 75: return "Heavy snow"; case 80: case 81: return "Showers"; case 82: return "Heavy showers"; case 85: case 86: return "Snow showers";
                case 95: return "Thunderstorm"; case 96: case 99: return "Thunderstorm with hail"; default: return "Cloudy";
            }
        }
        public static FrameworkElement Icon(string name, double size, Brush brush)
        {
            var p = new Path { Data = Geometry.Parse(Paths[name]), Stroke = brush, StrokeThickness = 24 / size, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { p } }, IsHitTestVisible = false };
        }
        public static IEnumerable<string> Names => Paths.Keys;
        public static string Degrees(double celsius) => (int)Math.Round(Settings.Current.WeatherFahrenheit ? celsius * 9 / 5 + 32 : celsius, MidpointRounding.AwayFromZero) + "\u00B0";
        static readonly string[] From = { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };
        public static string Wind(double kmh, double from)
        {
            var f = Settings.Current.WeatherFahrenheit; var v = (int)Math.Round(f ? kmh / 1.609344 : kmh); if (v == 0) return "No wind";
            return "Wind " + v + (f ? " mph" : " km/h") + " from the " + From[(int)Math.Round(((from % 360) + 360) % 360 / 45) % 8];
        }
        /// "15:00" or "3 PM", as the user writes the time.
        public static string Hour(DateTime t, CultureInfo c) => t.ToString(c.DateTimeFormat.ShortTimePattern.Contains("H") ? c.DateTimeFormat.ShortTimePattern : "h tt", c);
    }

    /// Icon and temperature. Not there at all while no place is set.
    public sealed class WeatherItem : BarItem
    {
        /// Right edge and top for WeatherPanel.Toggle, physical pixels.
        public event Action<double, double> Clicked;
        readonly WeatherService _weather; bool _running; StackPanel _row; internal TextBlock TextForTest;

        public WeatherItem() : this(WeatherService.Shared) { }
        internal WeatherItem(WeatherService weather) { _weather = weather; _weather.Changed += Update; Begin(); }

        protected override void Build() { _row = new StackPanel { Orientation = Orientation.Horizontal }; Child = Button = new BarButton(_row, 24, new Thickness(8, 0, 8, 0), false, () => Anchor(Clicked)); }
        protected override void Configure()
        {
            var on = Settings.Current.TopBarWeather && WeatherService.HasPlace && !Disposed; if (on == _running) return; _running = on;
            if (on) _weather.Start(); else _weather.Stop();
        }
        protected override void Update()
        {
            Visibility = _running ? Visibility.Visible : Visibility.Collapsed; if (!_running) return;
            var d = _weather.Current; var t = Theme.Current; var old = d == null || _weather.Stale; var ink = old ? t.MuteB : t.InkB;
            var text = TextForTest = Digits(Ui.Text(d == null ? "\u2013\u00B0" : WeatherLook.Degrees(d.Temp), ink, 13)); text.Margin = new Thickness(6, 0, 0, 0);
            _row.Children.Clear(); _row.Children.Add(WeatherLook.Icon(d == null ? "cloud" : WeatherLook.Name(d.Code, d.Day), 16, ink)); _row.Children.Add(text);
            AutomationProperties.SetName(Button, d == null ? "Weather, not available yet" : "Weather: " + WeatherLook.Words(d.Code) + ", " + text.Text + (old ? ", old values" : "") + ". Open forecast");
        }
        static TextBlock Digits(TextBlock b) { System.Windows.Documents.Typography.SetNumeralAlignment(b, FontNumeralAlignment.Tabular); return b; }
        protected override void Release() { _weather.Changed -= Update; Configure(); }
    }

    /// Now, the next hours and seven days.
    public sealed class WeatherPanel : BarPanel
    {
        const int HoursShown = 6;
        readonly WeatherService _weather; readonly Action<string> _launch; StackPanel _all; PanelButton _credit; internal Panel ContentForTest => _all; internal Button CreditForTest => _credit; internal Func<DateTime> Now = () => DateTime.UtcNow;

        public WeatherPanel() : this(WeatherService.Shared, Launch) { }
        internal WeatherPanel(WeatherService weather, Action<string> launch) : base("Weather", 336, 560) { _weather = weather; _launch = launch; }

        protected override UIElement Build(Theme t) { _all = new StackPanel { Margin = new Thickness(0, 16, 0, 8) }; _credit = null; Fill(); return _all; }
        protected override void Opening() { _weather.Changed += Fill; Settings.Changed += Fill; _weather.Start(); Fill(); }
        protected override void Closing_() { _weather.Changed -= Fill; Settings.Changed -= Fill; _weather.Stop(); }
        protected override void FocusFirst() => _credit.Focus();

        void Fill()
        {
            var t = Theme.Current; var d = _weather.Current; var c = CultureInfo.CurrentCulture; var focused = _credit != null && _credit.IsKeyboardFocused; _all.Children.Clear();
            var place = Ui.Text(WeatherService.HasPlace ? Settings.Current.WeatherPlace : "Weather", t.InkB, 14, FontWeights.SemiBold); place.Margin = new Thickness(16, 0, 16, 0); _all.Children.Add(place);
            if (d == null)
            {
                var none = Ui.Text(!WeatherService.HasPlace ? "Choose a place in the settings." : _weather.Failed ? "The weather can't be loaded right now. It tries again by itself." : "Loading\u2026", t.SubB, 13);
                none.TextWrapping = TextWrapping.Wrap; none.Margin = new Thickness(16, 4, 16, 8); _all.Children.Add(none);
            }
            else
            {
                var old = _weather.Stale; Brush ink = old ? t.MuteB : t.InkB, sub = old ? t.MuteB : t.SubB; var local = Now() + d.Offset;
                var icon = WeatherLook.Icon(WeatherLook.Name(d.Code, d.Day), 44, ink); icon.Margin = new Thickness(0, 0, 12, 0);
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Children = { Ui.Text(WeatherLook.Words(d.Code), ink, 14), Ui.Text("Feels like " + WeatherLook.Degrees(d.Feels), sub, 13) } };
                _all.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 8, 16, 0), Children = { icon, Digits(Ui.Text(WeatherLook.Degrees(d.Temp), ink, 40)), words } });
                var wind = Ui.Text(WeatherLook.Wind(d.Wind, d.WindFrom), sub, 13); wind.Margin = new Thickness(16, 4, 16, 0); _all.Children.Add(wind);

                var hours = d.Hours.Where(h => h.Time > local).Take(HoursShown).ToList();
                if (hours.Count > 0)
                {
                    _all.Children.Add(Line(t, 12, 12)); var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = HoursShown, Margin = new Thickness(8, 0, 8, 0) };
                    foreach (var h in hours)
                    {
                        var i = WeatherLook.Icon(WeatherLook.Name(h.Code, h.Day), 20, ink); i.Margin = new Thickness(0, 6, 0, 6); var temp = Digits(Ui.Text(WeatherLook.Degrees(h.Temp), ink, 13)); AutomationProperties.SetName(temp, WeatherLook.Words(h.Code) + ", " + temp.Text);
                        var s = new StackPanel { Children = { Digits(Ui.Text(WeatherLook.Hour(h.Time, c), sub, 12)), i, temp } };
                        foreach (FrameworkElement x in s.Children) x.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(s);
                    }
                    _all.Children.Add(g);
                }
                var days = d.Days.Where(x => x.Date >= local.Date).ToList(); if (days.Count > 0) _all.Children.Add(Line(t, 12, 4));
                foreach (var x in days)
                {
                    var name = Ui.Text(x.Date == local.Date ? "Today" : x.Date.ToString("dddd", CultureInfo.InvariantCulture), ink, 13); name.Width = 104; var i = WeatherLook.Icon(WeatherLook.Name(x.Code, true), 20, ink);
                    var what = Ui.Text(WeatherLook.Words(x.Code), sub, 12); what.Margin = new Thickness(10, 0, 8, 0); var low = Temp(x.Low, sub); var high = Temp(x.High, ink); AutomationProperties.SetName(low, "Low " + low.Text); AutomationProperties.SetName(high, "High " + high.Text);
                    var row = new DockPanel { Height = 32, Margin = new Thickness(16, 0, 16, 0) }; DockPanel.SetDock(name, Dock.Left); DockPanel.SetDock(i, Dock.Left); DockPanel.SetDock(high, Dock.Right); DockPanel.SetDock(low, Dock.Right);
                    foreach (var e in new[] { name, i, high, low, what }) row.Children.Add(e); _all.Children.Add(row);
                }
            }
            _all.Children.Add(Line(t, 4, 4));
            if (_credit == null) { _credit = new PanelButton(6, "Weather data by Open-Meteo.com, opens the website") { Height = 32, Margin = new Thickness(8, 0, 8, 0), Padding = new Thickness(8, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch }; _credit.Click += (s, e) => { Dismiss(); _launch("https://open-meteo.com/"); }; }
            var foot = new DockPanel(); if (d != null) { var at = Ui.Text(d.At.ToLocalTime().ToString("t", c), t.SubB, 12); AutomationProperties.SetName(at, "Updated " + at.Text); at.Text = "Updated " + at.Text; DockPanel.SetDock(at, Dock.Right); foot.Children.Add(at); }
            foot.Children.Add(Ui.Text("Weather data by Open-Meteo.com", t.SubB, 12)); _credit.Content = foot; _all.Children.Add(_credit); if (focused) _credit.Focus();
        }
        static TextBlock Temp(double v, Brush b) { var x = Digits(Ui.Text(WeatherLook.Degrees(v), b, 13)); x.Width = 40; x.TextAlignment = TextAlignment.Right; return x; }
        static void Launch(string url) => Task.Run(() => { try { using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { } } catch (Exception x) { Log.Write("weather site: " + x.GetType().Name); } });
    }
}
