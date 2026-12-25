using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    internal static class WidgetParts
    {
        public static TextBlock Digits(TextBlock b) { b.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"); Typography.SetNumeralAlignment(b, FontNumeralAlignment.Tabular); return b; }
        public static T At<T>(T e, double l, double t, double r, double b) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
        public static void Put(TextBlock b, string s) { if (b.Text != s) b.Text = s; }
        public static DockPanel Pair(FrameworkElement left, FrameworkElement right) { DockPanel.SetDock(right, Dock.Right); return new DockPanel { LastChildFill = true, Children = { right, left } }; }
    }

    internal sealed class ClockWidget : DesktopWidget
    {
        TextBlock _time, _date; readonly DispatcherTimer _tick = new DispatcherTimer(); internal Func<DateTime> Now = () => DateTime.Now;
        public ClockWidget() : base("clock") { _tick.Tick += (s, e) => Update(); }
        protected override UIElement Build(Theme t) { _time = WidgetParts.Digits(Ui.Text("", t.InkB, 48, FontWeights.SemiBold)); _date = Ui.Text("", t.SubB, 14); return new StackPanel { Margin = new Thickness(20, 10, 20, 16), Children = { _time, _date } }; }
        protected override void Fill()
        {
            var n = Now(); var c = CultureInfo.CurrentCulture; WidgetParts.Put(_time, n.ToString("t", c)); WidgetParts.Put(_date, n.ToString("dddd", c) + ", " + n.ToString("M", c)); AutomationProperties.SetName(this, _time.Text + ", " + _date.Text); _tick.Interval = TimeSpan.FromMilliseconds(60050 - n.Second * 1000 - n.Millisecond);
        }
        protected override void Start() => _tick.Start(); protected override void Stop() => _tick.Stop();
    }

    internal sealed class WeatherWidget : DesktopWidget
    {
        readonly WeatherService _source; StackPanel _all; public WeatherWidget() : this(WeatherService.Shared) { } internal WeatherWidget(WeatherService s) : base("weather") { _source = s; }
        protected override UIElement Build(Theme t) => _all = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        protected override void Fill()
        {
            var t = Theme.Current; var d = _source.Current; _all.Children.Clear(); _all.Children.Add(Ui.Text(WeatherService.HasPlace ? Settings.Current.WeatherPlace : "Weather", t.InkB, 14, FontWeights.SemiBold));
            if (d == null) { var n = Ui.Text(!WeatherService.HasPlace ? "Choose a town in the settings, under Top bar" : _source.Failed ? "Can't be loaded right now" : "Loading\u2026", t.SubB, 13); n.TextWrapping = TextWrapping.Wrap; _all.Children.Add(n); return; }
            var ink = _source.Stale ? t.MuteB : t.InkB; var icon = WeatherLook.Icon(WeatherLook.Name(d.Code, d.Day), 36, ink); icon.VerticalAlignment = VerticalAlignment.Center; _all.Children.Add(WidgetParts.At(WidgetParts.Pair(WidgetParts.Digits(Ui.Text(WeatherLook.Degrees(d.Temp), ink, 36)), icon), 0, 4, 0, 0));
            var day = d.Days.FirstOrDefault(); var words = Ui.Text(WeatherLook.Words(d.Code), t.SubB, 13); _all.Children.Add(day == null ? (UIElement)words : WidgetParts.Pair(words, Ui.Text(WeatherLook.Degrees(day.Low) + " to " + WeatherLook.Degrees(day.High), t.SubB, 13)));
        }
        protected override void Start() { _source.Changed += Update; Settings.Changed += Update; _source.Start(); } protected override void Stop() { _source.Changed -= Update; Settings.Changed -= Update; _source.Stop(); }
    }

    internal sealed class CalendarWidget : DesktopWidget
    {
        Grid _days; TextBlock _month; DateTime _shown; readonly DispatcherTimer _tick = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) }; internal Func<DateTime> Now = () => DateTime.Now;
        public CalendarWidget() : base("calendar") { _tick.Tick += (s, e) => { if (Now().Date != _shown) Update(); }; }
        protected override UIElement Build(Theme t) { _month = Ui.Text("", t.InkB, 14, FontWeights.SemiBold); _month.Margin = new Thickness(6, 0, 0, 8); _days = new Grid(); for (var i = 0; i < 7; i++) _days.ColumnDefinitions.Add(new ColumnDefinition()); return new StackPanel { Margin = new Thickness(14, 16, 14, 12), Children = { _month, _days } }; }
        protected override void Fill()
        {
            var t = Theme.Current; var c = CultureInfo.CurrentCulture; var f = c.DateTimeFormat; var today = _shown = Now().Date; var cal = f.Calendar; var first = cal.AddDays(today, 1 - cal.GetDayOfMonth(today)); var m = today.ToString("Y", c); _month.Text = char.ToUpper(m[0], c) + m.Substring(1);
            _days.Children.Clear(); _days.RowDefinitions.Clear(); var cells = CalendarPanel.Cells(first, f.FirstDayOfWeek); var rows = cal.GetMonth(cells[35]) == cal.GetMonth(today) ? 6 : 5; for (var r = 0; r <= rows; r++) _days.RowDefinitions.Add(new RowDefinition { Height = new GridLength(r == 0 ? 22 : 28) });
            void Add(FrameworkElement e, int col, int row) { e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(e, col); Grid.SetRow(e, row); _days.Children.Add(e); }
            for (var i = 0; i < 7; i++) Add(Ui.Text(f.ShortestDayNames[((int)f.FirstDayOfWeek + i) % 7], t.SubB, 12), i, 0);
            for (var i = 0; i < rows * 7; i++)
            {
                var on = cells[i] == today; if (cal.GetMonth(cells[i]) != cal.GetMonth(today)) continue; var b = WidgetParts.Digits(Ui.Text(cal.GetDayOfMonth(cells[i]).ToString(c), on ? t.KnobB : t.InkB, 13, on ? FontWeights.SemiBold : FontWeights.Normal)); b.HorizontalAlignment = HorizontalAlignment.Center; b.VerticalAlignment = VerticalAlignment.Center;
                Add(new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = on ? t.AccentB : null, Child = b }, i % 7, i / 7 + 1);
            }
        }
        protected override void Start() => _tick.Start(); protected override void Stop() => _tick.Stop();
    }

    internal sealed class SongWidget : DesktopWidget
    {
        readonly ISongService _songs; Border _cover; TextBlock _title, _artist; PanelButton _previous, _play, _next; ImageSource _shown; public SongWidget() : this(SongService.Shared) { } internal SongWidget(ISongService s) : base("song") { _songs = s; }
        protected override UIElement Build(Theme t)
        {
            _shown = null; _cover = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 12, 0) }; _title = Ui.Text("", t.InkB, 14, FontWeights.SemiBold); _artist = Ui.Text("", t.SubB, 13); DockPanel.SetDock(_cover, Dock.Left);
            PanelButton B(string name, Action a) { var b = new PanelButton(8, name) { Width = 44, Height = 36, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Center }; b.Click += (s, e) => a(); return b; } _previous = B("Previous track", _songs.Previous); _play = B("Play", _songs.PlayPause); _next = B("Next track", _songs.Next);
            return new StackPanel { Margin = new Thickness(16, 16, 16, 8), Children = { new DockPanel { Children = { _cover, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } } } }, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), Children = { _previous, _play, _next } } } };
        }
        protected override void Fill()
        {
            var t = Theme.Current; var s = _songs.Current; WidgetParts.Put(_title, s.Active ? s.Title : "Nothing is playing"); WidgetParts.Put(_artist, s.Active ? s.Artist : ""); _artist.Visibility = _artist.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; var cover = s.Active ? s.Cover : null;
            if (cover == null) { _cover.Background = t.HoverB; if (_cover.Child == null) { var i = Ui.Icon("mus", 22, t.SubB); i.HorizontalAlignment = HorizontalAlignment.Center; _cover.Child = i; } } else if (cover != _shown) { _cover.Child = null; _cover.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill }; } _shown = cover;
            void Set(PanelButton b, string icon, bool on) { b.IsEnabled = on; b.Content = Ui.Icon(icon, 18, on ? t.InkB : t.MuteB, true); } Set(_previous, "prev", s.Active && s.CanPrevious); Set(_play, s.Playing ? "pause" : "play", s.Active && s.CanPlayPause); Set(_next, "next", s.Active && s.CanNext); AutomationProperties.SetName(_play, s.Playing ? "Pause" : "Play");
        }
        void News() => Post(Update);
        protected override void Start() { _songs.Changed += News; _songs.Start(false); } protected override void Stop() { _songs.Changed -= News; _songs.Stop(false); }
    }

    internal sealed class CoinsWidget : DesktopWidget
    {
        readonly CoinService _source; StackPanel _all; public CoinsWidget() : this(CoinService.Shared) { } internal CoinsWidget(CoinService s) : base("coins") { _source = s; }
        protected override UIElement Build(Theme t) => _all = new StackPanel { Margin = new Thickness(20, 16, 20, 14) };
        protected override void Fill()
        {
            var t = Theme.Current; var all = CoinService.Chosen; _all.Children.Clear(); if (all.Count == 0) { _all.Children.Add(Ui.Text("No coins chosen", t.InkB, 14, FontWeights.SemiBold)); _all.Children.Add(Ui.Text("Click to choose some", t.SubB, 13)); return; }
            foreach (var c in all)
            {
                var p = _source.Of(c); var old = p == null || DateTime.UtcNow - p.At > CoinService.StaleAfter; var name = Ui.Text(c.Symbol, t.InkB, 14, FontWeights.SemiBold); var change = WidgetParts.Digits(Ui.Text(p?.Change == null ? "" : CoinService.Percent(p.Change.Value), t.SubB, 13)); change.Width = 60; change.TextAlignment = TextAlignment.Right;
                var price = WidgetParts.Digits(Ui.Text(p == null ? "\u2013" : p.Text, t.InkB, 14)); var right = new StackPanel { Orientation = Orientation.Horizontal, Opacity = old ? .5 : 1, Children = { price, change } }; var row = WidgetParts.Pair(name, right); row.Height = 28; name.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Center; var one = c; row.Tag = one; if (row is Panel back) back.Background = Brushes.Transparent; _all.Children.Add(row);
            }
        }
        internal override MenuEntry More(DependencyObject at) { for (; at is Visual; at = VisualTreeHelper.GetParent(at)) if ((at as FrameworkElement)?.Tag is Coin c) return CoinItem.Remove(c); return null; }
        protected override void Open_() => Ask();
        protected override void Start() { _source.Changed += Update; Settings.Changed += Update; _source.Start(); } protected override void Stop() { _source.Changed -= Update; Settings.Changed -= Update; _source.Stop(); }
    }

    internal sealed class StatsWidget : DesktopWidget
    {
        readonly StatsSampler _source; StackPanel _all; readonly Dictionary<string, KeyValuePair<TextBlock, Border>> _rows = new Dictionary<string, KeyValuePair<TextBlock, Border>>(); internal StatsSample Last = new StatsSample(); const double Bar = Wide - 42;
        public StatsWidget() : this(StatsSampler.Shared) { } internal StatsWidget(StatsSampler s) : base("stats") { _source = s; }
        protected override UIElement Build(Theme t) { _rows.Clear(); return _all = new StackPanel { Margin = new Thickness(20, 12, 20, 16) }; }
        void Row(string name, int percent, string extra)
        {
            var t = Theme.Current; KeyValuePair<TextBlock, Border> r; if (!_rows.TryGetValue(name, out r))
            {
                var fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = t.AccentB, HorizontalAlignment = HorizontalAlignment.Left }; r = _rows[name] = new KeyValuePair<TextBlock, Border>(WidgetParts.Digits(Ui.Text("", t.InkB, 13)), fill); var top = WidgetParts.Pair(Ui.Text(name, t.SubB, 13), r.Key);
                _all.Children.Add(WidgetParts.At(top, 0, 6, 0, 4)); _all.Children.Add(new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = t.LineB, Child = fill });
            }
            WidgetParts.Put(r.Key, percent < 0 ? "\u2013" : percent + "%" + extra); r.Value.Width = percent <= 0 ? 0 : Math.Max(6, Bar * percent / 100);
        }
        protected override void Fill() { Row("CPU", Last.Cpu, ""); Row("Memory", Last.Memory, ""); if (Settings.Current.StatsGpu) Row("Graphics", Last.Gpu, Last.Heat > 0 ? ", " + Last.Heat + "\u00B0" : ""); }
        void News(StatsSample s) => Post(() => { Last = s; Update(); });
        protected override void Open_() => Ask();
        protected override void Start() { _source.Changed += News; _source.Start(); } protected override void Stop() { _source.Changed -= News; _source.Stop(); }
    }

    internal sealed class NoteWidget : DesktopWidget
    {
        TextBlock _text, _when; List<QuickNote> _notes = new List<QuickNote>(); public NoteWidget() : base("note") { } internal NoteWidget(List<QuickNote> n) : base("note") { _notes = n; _given = true; } readonly bool _given;
        protected override UIElement Build(Theme t) { _text = Ui.Text("", t.InkB, 14); _text.TextWrapping = TextWrapping.Wrap; _text.LineHeight = 20; _text.MaxHeight = 160; _when = Ui.Text("", t.SubB, 12); _when.Margin = new Thickness(0, 6, 0, 0); return new StackPanel { Margin = new Thickness(20, 16, 20, 14), Children = { _text, _when } }; }
        protected override void Fill() { var n = _notes.Where(x => x.Text.Trim().Length > 0).OrderByDescending(x => x.When).FirstOrDefault(); WidgetParts.Put(_text, n == null ? "No notes yet" : n.Text.Trim()); WidgetParts.Put(_when, n == null ? "Click to write one" : n.When.ToString("g", CultureInfo.CurrentCulture)); }
        void News(NotesStore s) { _notes = s.All.ToList(); Update(); }
        protected override void Open_() => Ask();
        protected override void Start() { NotesStore.Saved += News; if (!_given) News(new NotesStore()); } protected override void Stop() => NotesStore.Saved -= News;
    }
}
