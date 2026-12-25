using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Calendar = System.Globalization.Calendar;

namespace GlassDesktop
{
    /// One month in the user's own calendar, first day of the week and language.
    public sealed class CalendarPanel : BarPanel
    {
        const double CellW = 48, CellH = 36, WeekW = 32;
        internal Func<DateTime> Now = () => DateTime.Now;
        public bool ShowWeekNumbers { get; set; }

        readonly DispatcherTimer _midnight; CultureInfo _c; Calendar _cal; DateTime _month, _today, _focus; bool _keepFocus;
        NoticeList _notices; internal NoticeList NoticesForTest => _notices;
        TextBlock _name; PanelButton _back; readonly PanelButton[] _days = new PanelButton[42]; readonly TextBlock[] _weeks = new TextBlock[6]; DateTime[] _dates = new DateTime[42];
        internal PanelButton[] DaysForTest => _days; internal string NameForTest => _name.Text; internal DateTime[] DatesForTest => _dates; internal DateTime FocusForTest => _focus; internal bool WaitsForTest => _midnight.IsEnabled; internal Button BackForTest => _back;

        public CalendarPanel() : this(false) { }
        public CalendarPanel(bool weekNumbers) : base("Calendar", 7 * CellW + 24 + (weekNumbers ? WeekW : 0), 780)
        {
            ShowWeekNumbers = weekNumbers; _c = CultureInfo.CurrentCulture; _cal = _c.DateTimeFormat.Calendar; _midnight = new DispatcherTimer(); _midnight.Tick += (s, e) => NewDay();
        }

        protected override UIElement Build(Theme t)
        {
            _name = Ui.Text("", t.InkB, 14, FontWeights.SemiBold); AutomationProperties.SetLiveSetting(_name, AutomationLiveSetting.Polite);
            var next = Arrow("Next month", "chev", 0, 1); var previous = Arrow("Previous month", "chev", 180, -1);
            _back = new PanelButton(6, "Back to today") { Height = 32, Padding = new Thickness(10, 0, 10, 0), Content = Ui.Text("Today", t.AccentB, 13) }; _back.Click += (s, e) => GoTo(_today, true);
            var head = new DockPanel { Margin = new Thickness(12, 0, 0, 4), Height = 36 }; foreach (var b in new[] { next, previous, _back }) { DockPanel.SetDock(b, Dock.Right); head.Children.Add(b); } head.Children.Add(_name);

            var g = new Grid(); int off = ShowWeekNumbers ? 1 : 0; if (off == 1) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(WeekW) });
            for (int i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellW) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) }); for (int i = 0; i < 6; i++) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CellH) });
            var f = _c.DateTimeFormat;
            for (int i = 0; i < 7; i++)
            {
                var d = ((int)f.FirstDayOfWeek + i) % 7; var b = Ui.Text(f.ShortestDayNames[d], t.SubB, 12); b.HorizontalAlignment = HorizontalAlignment.Center; AutomationProperties.SetName(b, f.DayNames[d]); Grid.SetColumn(b, i + off); g.Children.Add(b);
            }
            for (int i = 0; i < 42; i++)
            {
                int n = i; var b = _days[i] = new PanelButton(16, "") { Width = 32, Height = 32, HorizontalContentAlignment = HorizontalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                // Set here again because the shared hover paints transparent, and today keeps its accent.
                b.MouseEnter += (s, e) => Paint(n); b.MouseLeave += (s, e) => Paint(n); b.Click += (s, e) => GoTo(_dates[n], true); b.GotKeyboardFocus += (s, e) => { if (!_keepFocus) SetFocusDay(_dates[n]); };
                Grid.SetColumn(b, i % 7 + off); Grid.SetRow(b, i / 7 + 1); g.Children.Add(b);
            }
            if (off == 1) for (int i = 0; i < 6; i++) { var b = _weeks[i] = Digits(Ui.Text("", t.MuteB, 11)); b.HorizontalAlignment = HorizontalAlignment.Center; Grid.SetRow(b, i + 1); g.Children.Add(b); }
            var all = new StackPanel { Margin = new Thickness(11, 8, 11, 8), Children = { head, g } }; if (IsOpen) Show_(); _notices?.Stop(); _notices = null; if (!Settings.Current.NotificationPanel) return all;
            _notices = new NoticeList { Margin = new Thickness(11, 8, 11, 0) }; _notices.Used += Dismiss; if (IsOpen) _notices.Start(); return new StackPanel { Children = { _notices, Line(t, 4, 0), all } };
        }
        PanelButton Arrow(string name, string icon, double angle, int by)
        {
            var i = Ui.Icon(icon, 16, Theme.Current.InkB); i.RenderTransformOrigin = new Point(.5, .5); i.RenderTransform = new RotateTransform(angle);
            var b = new PanelButton(6, name) { Width = 32, Height = 32, Content = i, HorizontalContentAlignment = HorizontalAlignment.Center }; b.Click += (s, e) => Turn(by, false); return b;
        }

        protected override void Opening()
        {
            var c = CultureInfo.CurrentCulture; var other = !c.Equals(_c) || c.DateTimeFormat.FirstDayOfWeek != _c.DateTimeFormat.FirstDayOfWeek; _c = c; _cal = c.DateTimeFormat.Calendar; if (other) Redo();
            _today = Now().Date; Wait(); GoTo(_today, false); if (Settings.Current.NotificationPanel != (_notices != null)) Redo(); _notices?.Start();
        }
        protected override void Closing_() { _midnight.Stop(); _notices?.Stop(); }
        protected override void FocusFirst() => FocusDay();
        void Wait() { var n = Now(); _midnight.Stop(); _midnight.Interval = n.Date.AddDays(1) - n + TimeSpan.FromMilliseconds(50); _midnight.Start(); }
        void NewDay() { var was = _today; _today = Now().Date; Wait(); if (_focus == was) _focus = _today; Show_(); }

        protected override void OnPreviewKeyDown(KeyEventArgs e) { base.OnPreviewKeyDown(e); if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None) e.Handled = Press(e.Key); }
        internal bool Press(Key k)
        {
            var inGrid = _days.Any(d => d.IsKeyboardFocused) || !IsKeyboardFocusWithin;
            switch (k)
            {
                case Key.PageUp: Turn(-1, true); return true;
                case Key.PageDown: Turn(1, true); return true;
                case Key.Home: GoTo(_today, true); return true;
                case Key.Left: if (!inGrid) return false; GoTo(Add(_focus, -1), true); return true;
                case Key.Right: if (!inGrid) return false; GoTo(Add(_focus, 1), true); return true;
                case Key.Up: if (!inGrid) return false; GoTo(Add(_focus, -7), true); return true;
                case Key.Down: GoTo(inGrid ? Add(_focus, 7) : _focus, true); return true;
                default: return false;
            }
        }
        DateTime Add(DateTime d, int days) { try { return Clamp(d.AddDays(days)); } catch (ArgumentOutOfRangeException) { return d; } }
        DateTime Clamp(DateTime d) => d < _cal.MinSupportedDateTime.Date.AddDays(45) || d > _cal.MaxSupportedDateTime.Date.AddDays(-45) ? _focus : d;
        void Turn(int months, bool focus) { DateTime to; try { to = Clamp(_cal.AddMonths(_focus, months)); } catch (ArgumentOutOfRangeException) { return; } GoTo(to, focus); }
        void GoTo(DateTime day, bool focus) { _focus = day.Date; Show_(); if (focus && IsKeyboardFocusWithin) FocusDay(); }
        void SetFocusDay(DateTime d) { _focus = d; for (int i = 0; i < 42; i++) _days[i].IsTabStop = _dates[i] == _focus; }
        void FocusDay() { var i = Array.IndexOf(_dates, _focus); if (i < 0) return; _keepFocus = true; _days[i].Focus(); _keepFocus = false; }

        void Show_()
        {
            _month = _cal.AddDays(_focus, 1 - _cal.GetDayOfMonth(_focus)); _dates = Cells(_month, _c.DateTimeFormat.FirstDayOfWeek);
            var name = _month.ToString(_c.DateTimeFormat.YearMonthPattern, _c); if (name.Length > 0) name = char.ToUpper(name[0], _c) + name.Substring(1); if (_name.Text != name) _name.Text = name;
            for (int i = 0; i < 42; i++)
            {
                var d = _dates[i]; var b = _days[i]; var today = d == _today; b.IsTabStop = d == _focus;
                b.Content = Digits(Ui.Text(_cal.GetDayOfMonth(d).ToString(_c), Theme.Current.InkB, 13, today ? FontWeights.SemiBold : FontWeights.Normal));
                AutomationProperties.SetName(b, d.ToString("D", _c) + (today ? ", today" : "")); Paint(i);
            }
            if (ShowWeekNumbers) for (int i = 0; i < 6; i++) if (_weeks[i] != null) { var n = Week(_dates[i * 7], _c); _weeks[i].Text = n.ToString(); AutomationProperties.SetName(_weeks[i], "Week " + n); }
            _back.Visibility = InMonth(_today) ? Visibility.Hidden : Visibility.Visible;
        }
        bool InMonth(DateTime d) => _cal.GetMonth(d) == _cal.GetMonth(_month) && _cal.GetYear(d) == _cal.GetYear(_month) && _cal.GetEra(d) == _cal.GetEra(_month);
        void Paint(int i)
        {
            var t = Theme.Current; var b = _days[i]; var d = _dates[i]; var today = d == _today;
            b.Background = today ? t.AccentB : b.IsMouseOver ? t.HoverB : Brushes.Transparent;
            ((TextBlock)b.Content).Foreground = today ? t.KnobB : InMonth(d) ? t.InkB : t.MuteB; ((TextBlock)b.Content).Opacity = today || InMonth(d) ? 1 : .7;
        }
        /// Six weeks, beginning with the one the month starts in.
        internal static DateTime[] Cells(DateTime first, DayOfWeek start)
        {
            var from = first.AddDays(-(((int)first.DayOfWeek - (int)start + 7) % 7)); return Enumerable.Range(0, 42).Select(i => from.AddDays(i)).ToArray();
        }
        /// The number of the week that begins on `start`, by the culture's rule. .NET gives some days around New Year week 53 where ISO says 1, so ask for the day that decides.
        internal static int Week(DateTime start, CultureInfo c)
        {
            var f = c.DateTimeFormat; var decides = f.CalendarWeekRule == CalendarWeekRule.FirstFourDayWeek ? 3 : f.CalendarWeekRule == CalendarWeekRule.FirstDay ? 6 : 0;
            return f.Calendar.GetWeekOfYear(start.AddDays(decides), f.CalendarWeekRule, f.FirstDayOfWeek);
        }
    }
}
