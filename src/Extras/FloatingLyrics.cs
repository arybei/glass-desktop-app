using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The line being sung in large letters, over everything. Dragging moves it, a right click hides it.
    internal sealed class FloatingLyrics : ToolWindow
    {
        const double Wide = 680, High = 72; readonly LineNow _line = LineNow.Shared; readonly DispatcherTimer _quiet = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) }; TextBlock _text; bool _on, _down, _moved; Native.POINT _from; Native.RECT _at;
        public FloatingLyrics() : base(false, Elevation.Panel, 22, "Floating lyrics")
        {
            _line.Changed += Fill; _quiet.Tick += (s, e) => { _quiet.Stop(); if (_line.Text.Length == 0) Vanish(false); }; Rebuild(); Follow();
            MouseLeftButtonDown += (s, e) => { Native.GetCursorPos(out _from); _down = true; _moved = false; CaptureMouse(); };
            MouseMove += (s, e) => { Native.POINT p; if (!_down || !Native.GetCursorPos(out p)) return; int dx = p.X - _from.X, dy = p.Y - _from.Y; if (!_moved && Math.Abs(dx) + Math.Abs(dy) < 5) return; _moved = true; Place(_at.Left + dx, _at.Top + dy, _at.Width, _at.Height); };
            MouseLeftButtonUp += (s, e) => ReleaseMouseCapture(); LostMouseCapture += (s, e) => { if (_down && _moved) Keep(); _down = false; };
            MouseRightButtonUp += (s, e) => { e.Handled = true; Native.POINT p; Native.GetCursorPos(out p); new DockMenu(new List<MenuEntry> { new MenuEntry { Text = "Hide floating lyrics", Run = () => { Settings.Current.FloatLyrics = false; Settings.Apply(); } }, new MenuEntry { Text = "Back to the bottom", Run = () => { Settings.Current.FloatMoved = false; Settings.Apply(); if (IsOpen) Lay(); } } }, p.X, p.Y).Show(); };
        }
        public void Follow() { var on = Settings.Current.FloatLyrics; if (on == _on) return; _on = on; if (on) { _line.Start(); Fill(); } else { _line.Stop(); _quiet.Stop(); Vanish(false); } }
        void Fill()
        {
            if (!_on) return; var s = _line.Text; if (s.Length == 0) { if (GameMode.Active) Vanish(false); else { _quiet.Stop(); _quiet.Start(); } return; } _quiet.Stop();
            if (WindowTracker.FullScreenOn(0)) { Vanish(false); return; }
            if (_text.Text != s) { _text.Text = s; _text.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ui.Time(200)) { EasingFunction = Ui.Ease }); } if (!IsOpen) Appear();
        }
        protected override UIElement Build()
        {
            _text = Ui.Text(_line.Text, Theme.Current.InkB, 26, FontWeights.SemiBold); _text.TextTrimming = TextTrimming.None;
            return new Border { Background = Theme.Current.GlassB, CornerRadius = new CornerRadius(21), Padding = new Thickness(28, 8, 28, 8), Cursor = Cursors.SizeAll, Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = _text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        }
        protected override void Lay()
        {
            if (_down) return; double s; var c = Settings.Current; var first = Native.PrimaryMonitor(out s); var m = first; double w, h, x, y;
            if (c.FloatMoved) { x = c.FloatX; y = c.FloatY; m = MonitorAt(x + Wide / 2, y + High / 2, out s).rcMonitor; } else { x = m.Left + (m.Width - Wide * s) / 2; y = m.Bottom - (High + 110) * s; } w = Wide * s; h = High * s;
            x = Clamp(x, m.Left, m.Right - w); y = Clamp(y, m.Top, m.Bottom - h); Fit(x, y, Wide, High, s); _at = new Native.RECT { Left = (int)Math.Round(x), Top = (int)Math.Round(y), Right = (int)Math.Round(x + w), Bottom = (int)Math.Round(y + h) };
        }
        void Keep() { Native.POINT p; Native.GetCursorPos(out p); _down = false; var c = Settings.Current; c.FloatMoved = true; c.FloatX = _at.Left + p.X - _from.X; c.FloatY = _at.Top + p.Y - _from.Y; Settings.Apply(); Lay(); }
        protected override void OnClosed(EventArgs e) { _quiet.Stop(); _line.Changed -= Fill; if (_on) { _on = false; _line.Stop(); } base.OnClosed(e); }
    }
}
