using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The upper part of the panel under the clock. Reads only while the panel is open.
    internal sealed class NoticeList : StackPanel
    {
        const int Most = 40; internal const double Tall = 336; readonly StackPanel _rows = new StackPanel(); readonly TextBlock _none; readonly PanelButton _clear; readonly SettingSwitch_ _quiet; readonly DispatcherTimer _again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        List<Notice> _now = new List<Notice>(); string _shown = "?"; bool _open, _busy; readonly HashSet<uint> _gone = new HashSet<uint>(); internal event Action Used; internal Action<string> Launch = AppCatalog.Launch; internal IList<Notice> Now => _now; internal StackPanel Rows => _rows;

        public NoticeList()
        {
            var t = Theme.Current; var title = Ui.Text("Notifications", t.InkB, 14, FontWeights.SemiBold); AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
            _clear = new PanelButton(6, "Clear all notifications") { Height = 32, Padding = new Thickness(10, 0, 10, 0), Content = Ui.Text("Clear all", t.AccentB, 13) }; _clear.Click += (s, e) => { foreach (var n in _now.ToList()) Drop(n, false); Show_(); }; DockPanel.SetDock(_clear, Dock.Right);
            Children.Add(new DockPanel { Height = 36, Margin = new Thickness(12, 0, 2, 0), Children = { _clear, title } });
            _quiet = new SettingSwitch_("Do not disturb"); _quiet.Click += (s, e) => { var to = !_quiet.On; if (NoticeService.SetQuiet(to)) _quiet.On = to; }; Children.Add(_quiet);
            _none = Ui.Text("No notifications", t.SubB, 13); _none.HorizontalAlignment = HorizontalAlignment.Center; _none.Margin = new Thickness(0, 14, 0, 18); Children.Add(_none);
            Children.Add(new ScrollViewer { MaxHeight = Tall, Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }); _again.Tick += (s, e) => Load();
        }
        public void Start() { _open = true; _gone.Clear(); var q = NoticeService.GetQuiet(); _quiet.Visibility = q == null ? Visibility.Collapsed : Visibility.Visible; _quiet.On = q == true; _again.Start(); Load(); }
        public void Stop() { _open = false; _again.Stop(); _now = new List<Notice>(); }
        async void Load()
        {
            if (_busy) return; _busy = true; List<Notice> l; try { l = await Task.Run(() => NoticeService.Read()); } finally { _busy = false; } if (!_open) return;
            _none.Text = l == null ? "Windows does not share them. See Settings, Privacy, Notifications" : "No notifications"; _now = (l ?? new List<Notice>()).Where(n => !_gone.Contains(n.Id)).ToList(); Show_();
        }
        void Drop(Notice n, bool show) { _gone.Add(n.Id); _now.Remove(n); var id = n.Id; Task.Run(() => NoticeService.Remove(id)); if (show) Show_(); }
        void Show_()
        {
            _none.Visibility = _now.Count == 0 ? Visibility.Visible : Visibility.Collapsed; _clear.Visibility = _now.Count == 0 ? Visibility.Hidden : Visibility.Visible; var now = DateTimeOffset.Now;
            var key = string.Join("|", _now.Select(n => n.Id + NoticeService.Ago(n.When, now))); if (key == _shown) return; _shown = key; _rows.Children.Clear(); foreach (var n in _now.Take(Most)) _rows.Children.Add(Row(n, now));
            if (_now.Count > Most) { var more = Ui.Text(_now.Count - Most + " older ones", Theme.Current.SubB, 12); more.Margin = new Thickness(12, 8, 0, 8); _rows.Children.Add(more); }
        }
        UIElement Row(Notice n, DateTimeOffset now)
        {
            var t = Theme.Current; var icon = new Image { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) }; RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality); DockPanel.SetDock(icon, Dock.Left); Icon(icon, n.AppId);
            var when = Ui.Text(NoticeService.Ago(n.When, now), t.SubB, 12); when.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(when, Dock.Right); var text = new StackPanel { Margin = new Thickness(0, 8, 0, 10), Children = { new DockPanel { Height = 22, Children = { icon, when, Ui.Text(n.App, t.SubB, 12) } } } };
            if (n.Title.Length > 0) { var h = Ui.Text(n.Title, t.InkB, 13, FontWeights.SemiBold); h.Margin = new Thickness(0, 2, 0, 0); text.Children.Add(h); }
            if (n.Body.Length > 0) { var b = Ui.Text(n.Body.Replace("\n", " "), t.InkB, 13); b.TextWrapping = TextWrapping.Wrap; b.MaxHeight = 36 * Ui.Pt(13) / 13; b.Margin = new Thickness(0, 1, 0, 0); text.Children.Add(b); }
            var open = new PanelButton(8, n.App + ". " + n.Title + ". " + n.Body) { Padding = new Thickness(12, 0, 12, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = text }; open.Click += (s, e) => { Drop(n, false); Used?.Invoke(); if (!string.IsNullOrEmpty(n.AppId)) Launch(n.AppId); };
            var x = ToolButton.Make("m7 7 10 10M17 7 7 17", "Remove", () => Drop(n, true), 24); x.HorizontalAlignment = HorizontalAlignment.Right; x.VerticalAlignment = VerticalAlignment.Top; x.Margin = new Thickness(0, 7, 6, 0); x.Background = Theme.B(t.Solid); x.Opacity = 0;
            var g = new Grid { Margin = new Thickness(0, 0, 0, 2), Children = { open, x } }; g.MouseEnter += (s, e) => { x.Opacity = 1; when.Opacity = 0; }; g.MouseLeave += (s, e) => { x.Opacity = x.IsKeyboardFocused ? 1 : 0; when.Opacity = 1 - x.Opacity; }; x.GotKeyboardFocus += (s, e) => { x.Opacity = 1; when.Opacity = 0; }; x.LostKeyboardFocus += (s, e) => { x.Opacity = 0; when.Opacity = 1; }; return g;
        }
        static async void Icon(Image to, string app) { if (string.IsNullOrEmpty(app)) return; try { to.Source = await Task.Run(() => AppCatalog.GetIcon(app, 24)); } catch (Exception x) { Log.Write("notification icon: " + x.GetType().Name); } }

        /// A row with a small switch, in the look of the panels.
        internal sealed class SettingSwitch_ : Button
        {
            bool _on; readonly Border _track, _knob;
            public SettingSwitch_(string name)
            {
                PanelChrome.Apply(this, 8); AutomationProperties.SetName(this, name); Height = 40; Padding = new Thickness(12, 0, 12, 0); HorizontalContentAlignment = HorizontalAlignment.Stretch;
                _knob = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Margin = new Thickness(2), VerticalAlignment = VerticalAlignment.Center }; _track = new Border { Width = 36, Height = 20, CornerRadius = new CornerRadius(10), Child = _knob, VerticalAlignment = VerticalAlignment.Center };
                var moon = Ui.Icon("night", 18, Theme.Current.SubB); moon.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(moon, Dock.Left); DockPanel.SetDock(_track, Dock.Right); Content = new DockPanel { Children = { moon, _track, Ui.Text(name, Theme.Current.InkB, 13) } }; On = false;
            }
            public bool On { get => _on; set { _on = value; var t = Theme.Current; _track.Background = value ? t.AccentB : t.OffB; _knob.Background = t.KnobB; _knob.HorizontalAlignment = value ? HorizontalAlignment.Right : HorizontalAlignment.Left; AutomationProperties.SetItemStatus(this, value ? "On" : "Off"); } }
        }
    }
}
