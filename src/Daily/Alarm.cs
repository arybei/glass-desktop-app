using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace GlassDesktop
{
    internal sealed class AlarmButton { public readonly string Text; public readonly Action Run; public AlarmButton(string text, Action run) { Text = text; Run = run; } }
    /// What must not be missed: a reminder, a coin alert. Stays below the top bar until it is answered, one after the other, and never takes the keyboard. While a game runs only the sound comes. UI thread.
    internal sealed class Alarm : ToolWindow
    {
        internal const string Bell = "M6 16.500V11a6 6 0 0 1 12 0v5.500l1.500 1.500h-15zM10 20.500h4", Chart = "M4 17l5-6 4 3 7-8M15 6h5v5";
        sealed class One { public string Icon, Head, Sub; public AlarmButton[] Buttons; }
        static readonly Queue<One> Waiting = new Queue<One>(); static Alarm _window; internal static Action Sound = () => System.Media.SystemSounds.Exclamation.Play(); internal static Alarm Shown => _window;
        One _one; const double W = 380;
        Alarm() : base(false, Elevation.Window, 16, "Reminder") { Rebuild(); }
        public static void Tell(string icon, string head, string sub, params AlarmButton[] buttons) { Waiting.Enqueue(new One { Icon = icon, Head = head, Sub = sub, Buttons = buttons }); try { Sound(); } catch (Exception x) { Log.Write("alarm sound: " + x.GetType().Name); } Next(); }
        public static void Start() { GameMode.Changed += Next; } public static void Stop() { GameMode.Changed -= Next; Waiting.Clear(); _window?.Close(); _window = null; }
        static void Next()
        {
            if (Waiting.Count == 0 || GameMode.Active || _window != null && _window._one != null) return; if (_window == null) _window = new Alarm(); _window._one = Waiting.Dequeue(); _window.Rebuild(); _window.Appear(); _window.SetTopmost(true); _window.Say(_window._one.Head + ", " + _window._one.Sub);
        }
        void Answer(AlarmButton b) { _one = null; Vanish(false, Waiting.Count > 0); b.Run?.Invoke(); Next(); }
        protected override void Lay()
        {
            double s; var m = Native.PanelMonitor(out s); Surface.Width = W; Surface.Height = double.NaN; Surface.Measure(new Size(W, double.PositiveInfinity)); Fit(m.Left + (m.Width - W * s) / 2, m.Top + 44 * s, W, Math.Ceiling(Surface.DesiredSize.Height), s);
        }
        protected override UIElement Build()
        {
            var t = Theme.Current; if (_one == null) return new Grid(); var icon = StartIcons.Draw(_one.Icon, 22, t.AccentB); icon.VerticalAlignment = VerticalAlignment.Top; icon.Margin = new Thickness(0, 1, 14, 0); DockPanel.SetDock(icon, Dock.Left);
            var head = Ui.Text(_one.Head, t.InkB, 15, FontWeights.SemiBold); head.TextWrapping = TextWrapping.Wrap; head.MaxHeight = 84; var sub = Ui.Text(_one.Sub, t.SubB, 13); sub.TextWrapping = TextWrapping.Wrap; sub.Margin = new Thickness(0, 2, 0, 0); var foot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            foreach (var b in _one.Buttons) { var one = b; var x = DailyParts.Button(b.Text, () => Answer(one)); foot.Children.Add(x); }
            AutomationProperties.SetName(this, _one.Head); return new Border { Background = t.GlassB, CornerRadius = new CornerRadius(15), Padding = new Thickness(18, 16, 18, 16), Child = new DockPanel { Children = { icon, new StackPanel { Children = { head, sub, foot } } } } };
        }
    }

    internal static class DailyParts
    {
        public static PanelButton Button(string text, Action click)
        {
            var t = Theme.Current; var b = new PanelButton(8, text) { Height = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Center, Background = t.HoverB, Content = Ui.Text(text, t.InkB, 13) }; b.Click += (s, e) => { e.Handled = true; click(); }; return b;
        }
        /// Title at the left, buttons at the right.
        public static DockPanel Head(string title, params UIElement[] ends)
        {
            var x = Ui.Text(title, Theme.Current.InkB, 14, FontWeights.SemiBold); x.VerticalAlignment = VerticalAlignment.Center; x.Margin = new Thickness(18, 0, 0, 0); var r = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }; foreach (var e in ends) r.Children.Add(e); DockPanel.SetDock(r, Dock.Right); return new DockPanel { Height = 48, Children = { r, x } };
        }
        public const string Cross = "m6 6 12 12M18 6 6 18";
        public static TextBlock Quiet(string s) { var x = Ui.Text(s, Theme.Current.SubB, 13); x.TextWrapping = TextWrapping.Wrap; return x; }
    }
}
