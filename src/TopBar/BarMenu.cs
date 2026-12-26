using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassDesktop
{
    public sealed class MenuToggle { public string Text; public bool On; public Action<bool> Set; }

    /// The bar's right-click menu. Closes on a choice, Escape, or when it loses focus.
    internal sealed class BarMenu : GlassWindow
    {
        const double W = 224, Pad = 6, RowH = 32, Radius = 12;
        readonly List<BarButton> _rows = new List<BarButton>();
        readonly IntPtr _before; readonly double _x, _y; readonly Border _surface; readonly double _h; readonly BarTween _fade;
        bool _closing;

        /// Opens at a physical position; kept inside the primary monitor.
        public BarMenu(double x, double y, bool activates, Action<string> theme, Action quit, MenuToggle[] toggles = null, Action settings = null, Action tasks = null, IEnumerable<KeyValuePair<string, Action>> extras = null) : base(activates)
        {
            Shadow = Elevation.Panel;
            _x = x; _y = y; _before = Native.GetForegroundWindow();
            Title = "Gloop menu"; Left = Top = 0; FontSize = 13;
            var t = Theme.Current; Foreground = t.InkB;
            var list = new StackPanel { Margin = new Thickness(Pad - 1) };
            var head = Ui.Text("Theme", t.SubB, 12); head.Margin = new Thickness(12, 0, 0, 0);
            list.Children.Add(new Border { Height = 28, Child = head });
            foreach (var m in new[] { new[] { "system", "Follow Windows" }, new[] { "light", "Light" }, new[] { "dark", "Dark" } })
                list.Children.Add(Row(m[1], Theme.Mode == m[0], () => theme(m[0])));
            list.Children.Add(new Border { Height = 1, Margin = new Thickness(12, 4, 12, 4), Background = t.LineB });
            if (toggles != null && toggles.Length > 0)
            {
                foreach (var g in toggles) list.Children.Add(Row(g.Text, g.On, () => g.Set(!g.On)));
                list.Children.Add(new Border { Height = 1, Margin = new Thickness(12, 4, 12, 4), Background = t.LineB });
            }
            if (extras != null) foreach (var one in extras) list.Children.Add(Row(one.Key, null, one.Value));
            if (tasks != null) list.Children.Add(Row("Task Manager", null, tasks));
            if (settings != null) list.Children.Add(Row("Settings", null, settings));
            list.Children.Add(Row("Quit Gloop", null, quit));
            Content = _surface = Ui.Surface(Radius, list); _surface.Opacity = 0;
            _surface.Measure(new Size(W, double.PositiveInfinity)); _h = Math.Ceiling(_surface.DesiredSize.Height);
            Width = W; Height = _h;
            _fade = new BarTween(0, v => { _surface.Opacity = v; SetGlassOpacity(v); });
            Deactivated += (s, e) => Dismiss(false); ClickAway.Watch(this, () => Dismiss(false));
        }
        BarButton Row(string text, bool? chosen, Action act)
        {
            var g = new DockPanel();
            if (chosen == true) { var c = BarIcons.Make("check", 16, Theme.Current.InkB); DockPanel.SetDock(c, Dock.Right); g.Children.Add(c); }
            g.Children.Add(Ui.Text(text, Theme.Current.InkB, 13));
            var b = new BarButton(g, RowH, new Thickness(12, 0, 12, 0), true, () => { if (_closing) return; Dismiss(true); act(); });
            AutomationProperties.SetName(b, chosen == true ? text + ", selected" : text);
            _rows.Add(b); return b;
        }
        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); Arrange_(); SetGlassOpacity(0); }
        protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Dispatcher.BeginInvoke(new Action(() => { if (!_closing) Arrange_(); })); }
        void Arrange_()
        {
            double s; var m = Native.Area(Native.MonitorFromPoint(new Native.POINT { X = (int)_x, Y = (int)_y }, 2), out s); double w = Math.Round(W * s), h = Math.Round(_h * s), edge = 8 * s;
            var x = Math.Round(Math.Max(m.Left + edge, Math.Min(_x, m.Right - w - edge))); var y = Math.Round(Math.Max(m.Top, Math.Min(_y, m.Bottom - h - edge)));
            Place(x, y, w, h); SetGlass(0, 0, w, h, Radius * s);
        }
        protected override void OnContentRendered(EventArgs e) { base.OnContentRendered(e); if (!_closing) _fade.To(1, 120); }
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (_closing) { e.Handled = true; return; }
            if (e.Key == Key.Escape) { e.Handled = true; Dismiss(true); return; }
            if (e.Key == Key.Down || e.Key == Key.Up || e.Key == Key.Home || e.Key == Key.End)
            {
                var i = _rows.FindIndex(r => r.IsKeyboardFocused); var n = _rows.Count;
                i = e.Key == Key.Home ? 0 : e.Key == Key.End ? n - 1 : e.Key == Key.Down ? (i + 1) % n : (i <= 0 ? n : i) - 1;
                _rows[i].Focus(); e.Handled = true; return;
            }
            base.OnPreviewKeyDown(e);
        }
        [System.Runtime.InteropServices.DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        /// The menu is no longer in use; it may still be fading.
        internal event Action Ended;
        /// `restore`: give the focus back to the window that had it (not when the user already clicked elsewhere).
        public void Dismiss(bool restore)
        {
            if (_closing) return; _closing = true;
            if (restore && _before != IntPtr.Zero && Native.GetForegroundWindow() == Hwnd) SetForegroundWindow(_before);
            Ended?.Invoke(); if (!Ui.Motion || !IsVisible) { Close(); return; }
            LetClicksThrough(); _fade.To(0, Ui.Out, Close);
        }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; _fade.Stop(); base.OnClosing(e); }
    }
}
