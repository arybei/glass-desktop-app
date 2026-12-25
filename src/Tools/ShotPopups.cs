using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The picture just taken, for five seconds in the bottom right. Resting the pointer on it keeps it there.
    internal sealed class ShotCard : ToolWindow
    {
        internal const double PicW = 248, PicH = 140; const double Pad = 8, Foot = 40, Edge = 16; internal static int StayMs = 5000;
        readonly ScreenshotTool _tool; readonly DispatcherTimer _stay = new DispatcherTimer(); BitmapSource _pic; string _file; bool _copied, _film;
        public string File => _file; internal string Words => _film ? _file == null ? "Not recorded" : "Recording saved" : _file == null ? _copied ? "Copied, not saved" : "Not saved" : _copied ? "Saved and copied" : "Saved, not copied";
        public ShotCard(ScreenshotTool tool) : base(false, Elevation.Panel, 14, "Screenshot")
        {
            _tool = tool; _stay.Tick += (s, e) => { _stay.Stop(); Vanish(false); }; MouseEnter += (s, e) => _stay.Stop(); MouseLeave += (s, e) => { if (IsOpen) _stay.Start(); }; Rebuild();
        }
        public void Show(BitmapSource picture, string file, bool copied)
        {
            _pic = picture; _file = file; _copied = copied; _film = false; Up();
        }
        public void ShowRecording(BitmapSource picture, string file) { _pic = picture; _file = file; _film = true; Up(); }
        void Up()
        {
            Rebuild(); Appear(); _stay.Interval = TimeSpan.FromMilliseconds(StayMs); _stay.Stop(); if (!IsMouseOver) _stay.Start(); Say(Words);
        }
        /// At once, so it is not in the next picture.
        public void Away() { _stay.Stop(); Vanish(false, true); }
        protected override void OnHidden() { _pic = null; Rebuild(); }
        protected override void OnClosed(EventArgs e) { _stay.Stop(); base.OnClosed(e); }
        protected override void Lay()
        {
            double s; var m = Native.PrimaryMonitor(out s); var work = MonitorAt(m.Left, m.Top, out s).rcWork; double w = PicW + 2 * Pad + 2, h = PicH + 2 * Pad + Foot + 2;
            Fit(work.Right - (w + Edge) * s, work.Bottom - (h + Edge) * s, w, h, s);
        }
        void Then(Action<string> a) { var f = _file; Away(); if (f != null) a(f); }
        internal void OpenIt() => Then(_tool.OpenFile); internal void ShowIt() => Then(_tool.Reveal); internal void DeleteIt() => Then(_tool.Recycle);
        protected override UIElement Build()
        {
            var t = Theme.Current; var i = new Image { Source = _pic, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
            var open = new PanelButton(6, _film ? "Open the recording" : "Open the screenshot") { Width = PicW, Height = PicH, Content = i, HorizontalContentAlignment = HorizontalAlignment.Center, IsEnabled = _file != null }; open.Click += (s, e) => OpenIt();
            var show = ToolButton.Make(ToolIcons.Folder, "Show in folder", ShowIt); var del = ToolButton.Make(ToolIcons.Trash, "Move to recycle bin", DeleteIt); show.Visibility = del.Visibility = _file == null ? Visibility.Collapsed : Visibility.Visible;
            var words = Ui.Text(Words, t.InkB, 13); words.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(del, Dock.Right); DockPanel.SetDock(show, Dock.Right);
            return new StackPanel { Margin = new Thickness(Pad), Children = { open, new DockPanel { Height = Foot, Margin = new Thickness(0, 4, 0, -4), Children = { del, show, words } } } };
        }
    }

    /// The three kinds of screenshot and of recording. Calling ShowAt while it is open closes it.
    public sealed class ScreenshotMenu : ToolWindow
    {
        const double Wide = 232, Gap = 13;  const double RowH = 36, Pad = 6; readonly ScreenshotTool _tool; readonly List<Button> _rows = new List<Button>(); double _right, _top; ShotKind? _next; bool _film, _read; readonly RecordTool _record;
        public ScreenshotMenu(ScreenshotTool tool, RecordTool record = null) : base(true, Elevation.Panel, 12, "Screenshot") { _tool = tool; _record = record; Rebuild(); }
        internal IReadOnlyList<Button> Rows => _rows;
        /// The top right corner, in physical pixels; kept inside that monitor.
        public void ShowAt(double rightPx, double topPx) { if (IsOpen) { Dismiss(); return; } _right = rightPx; _top = topPx; _next = null; _read = false; Rebuild(); Appear(); FocusOn(_rows[0]); }
        protected override void Lay()
        {
            double s, h = _rows.Count * RowH + (_record == null ? 0 : Gap) + 2 * Pad + 2; var m = MonitorAt(_right - 1, _top, out s).rcMonitor; Fit(Clamp(_right - Wide * s, m.Left + 8 * s, m.Right - (Wide + 8) * s), Clamp(_top, m.Top, m.Bottom - (h + 8) * s), Wide, h, s);
        }
        protected override UIElement Build()
        {
            var p = new StackPanel { Margin = new Thickness(Pad) }; _rows.Clear();
            void Add(string icon, string text, ShotKind k, bool film = false)
            {
                var i = icon == null ? Ui.Icon("desk", 18, Theme.Current.SubB) : StartIcons.Draw(icon, 18, Theme.Current.SubB); i.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(i, Dock.Left);
                var b = new PanelButton(6, text) { Height = RowH, Padding = new Thickness(10, 0, 10, 0), HorizontalContentAlignment = HorizontalAlignment.Left, Content = new DockPanel { Children = { i, Ui.Text(text, Theme.Current.InkB) } } };
                b.Click += (s, e) => { if (!IsOpen) return; _next = k; _film = film; Vanish(true, true); }; _rows.Add(b); p.Children.Add(b);
            }
            Add(ToolIcons.Area, "Select an area", ShotKind.Area); Add(ToolIcons.Window, "Select a window", ShotKind.Window); Add(null, "Whole screen", ShotKind.Screen); if (_record == null) return p;
            var read = Row(ToolIcons.Text, "Copy text", null); read.Click += (s, e) => { if (!IsOpen) return; _read = true; Vanish(true, true); };
            p.Children.Add(new Border { Height = 1, Margin = new Thickness(10, 6, 10, 6), Background = Theme.Current.LineB });
            if (_record.IsOn) { var stop = Row("M7 7h10v10H7z", "Stop recording", null); stop.Click += (s, e) => { if (!IsOpen) return; Vanish(true); _record.Stop(); }; return p; }
            Add(ToolIcons.Area, "Record an area", ShotKind.Area, true); Add(ToolIcons.Window, "Record a window", ShotKind.Window, true); Add(null, "Record the screen", ShotKind.Screen, true);
            var on = Settings.Current.RecordSound; var tick = on ? Ui.Icon("check", 16, Theme.Current.InkB) : null; var sound = Row(null, "With sound", tick, "vol"); AutomationProperties.SetItemStatus(sound, on ? "On" : "Off"); sound.Click += (s, e) => { Settings.Current.RecordSound = !on; Settings.Apply(); Rebuild(); FocusOn(_rows[_rows.Count - 1]); }; return p;
            Button Row(string icon, string text, FrameworkElement end, string own = null)
            {
                var i = own != null ? Ui.Icon(own, 18, Theme.Current.SubB) : StartIcons.Draw(icon, 18, Theme.Current.SubB); i.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(i, Dock.Left); var d = new DockPanel { Children = { i } }; if (end != null) { DockPanel.SetDock(end, Dock.Right); d.Children.Add(end); } d.Children.Add(Ui.Text(text, Theme.Current.InkB));
                var b = new PanelButton(6, text) { Height = RowH, Padding = new Thickness(10, 0, 10, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = d }; _rows.Add(b); p.Children.Add(b); return b;
            }
        }
        /// Only once the menu is gone, or it would be in the picture.
        protected override void OnHidden() { var k = _next; _next = null; if (_read) { _read = false; _tool.ReadText(); return; } if (k == null) return; if (_film) _tool.Choose(k.Value, r => _record.Start(k.Value, r)); else _tool.Start(k.Value); }
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            var i = _rows.FindIndex(r => r.IsKeyboardFocused);
            if (e.Key == Key.Escape) Dismiss(); else if (e.Key == Key.Down) _rows[(i + 1) % _rows.Count].Focus(); else if (e.Key == Key.Up) _rows[(i <= 0 ? _rows.Count : i) - 1].Focus(); else { base.OnPreviewKeyDown(e); return; }
            e.Handled = true;
        }
    }
}
