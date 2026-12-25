using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The level for a moment under the top bar. Only shows; never takes a click or the keyboard.
    public sealed class VolumePopup : ToolWindow
    {
        const double Wide = 232, High = 44, Gap = 10; internal const int StayMs = 1500;
        readonly DispatcherTimer _stay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(StayMs) };
        int _percent; bool _muted; Border _icon; Bar _bar; TextBlock _number;
        public VolumePopup() : base(false, Elevation.Panel, High / 2, "Volume") { _stay.Tick += (s, e) => { _stay.Stop(); Vanish(false); }; Rebuild(); }
        /// Call it as often as the level changes. Does nothing while Settings.Current.OwnVolumePopup is off.
        public void Show(int percent, bool muted)
        {
            if (!Settings.Current.OwnVolumePopup) return;
            var was = IsOpen; _percent = Math.Max(0, Math.Min(100, percent)); _muted = muted; Paint(was);
            _stay.Stop(); _stay.Start(); if (!was) Appear();
        }
        internal double ShownLevel => _bar.Level; internal string ShownText => _number.Text;
        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); Native.SetWindowLong(Hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(Hwnd, Native.GWL_EXSTYLE) | 0x20); }       // clicks go through
        protected override void Lay()
        {
            double s; var m = Native.PrimaryMonitor(out s); var i = MonitorAt(m.Left, m.Top, out s);
            Fit(m.Left + (m.Width - Wide * s) / 2, Math.Max(i.rcWork.Top, m.Top + TopBarWindow.BarHeight * s) + Gap * s, Wide, High, s);
        }
        protected override UIElement Build()
        {
            _icon = new Border { Width = 20, Margin = new Thickness(16, 0, 12, 0) }; _bar = new Bar { Height = 6, VerticalAlignment = VerticalAlignment.Center };
            _number = Ui.Text("", Theme.Current.InkB, 13); _number.Width = 28; _number.TextAlignment = TextAlignment.Right; _number.TextTrimming = TextTrimming.None; _number.Margin = new Thickness(8, 0, 18, 0); System.Windows.Documents.Typography.SetNumeralAlignment(_number, FontNumeralAlignment.Tabular);
            DockPanel.SetDock(_icon, Dock.Left); DockPanel.SetDock(_number, Dock.Right); Paint(false);
            return new DockPanel { IsHitTestVisible = false, Children = { _icon, _number, _bar } };
        }
        void Paint(bool animate)
        {
            var t = Theme.Current; var name = _muted ? "vol0" : _percent == 0 ? "vol0" : _percent < 50 ? "vol1" : "vol2";
            if (!Equals(_icon.Tag, name) || !animate) { _icon.Tag = name; _icon.Child = BarIcons.Make(name, 20, t.InkB); }
            _number.Text = _percent.ToString(); _number.Foreground = _muted ? t.MuteB : t.InkB; _bar.Dim = _muted; _bar.Go(_percent, animate);
            var text = "Volume " + _percent + " percent" + (_muted ? ", muted" : ""); AutomationProperties.SetName(this, text); if (animate) Say(text);
        }
        protected override void OnClosed(EventArgs e) { _stay.Stop(); base.OnClosed(e); }

        sealed class Bar : FrameworkElement
        {
            static readonly DependencyProperty LevelProperty = DependencyProperty.Register("Level", typeof(double), typeof(Bar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender)); bool _dim;
            public double Level => (double)GetValue(LevelProperty); public bool Dim { set { _dim = value; InvalidateVisual(); } }
            public void Go(double to, bool animate)
            {
                if (animate && Ui.Motion) BeginAnimation(LevelProperty, new DoubleAnimation(to, Ui.Time(120)) { EasingFunction = Ui.Ease }, HandoffBehavior.SnapshotAndReplace);
                else { BeginAnimation(LevelProperty, null); SetValue(LevelProperty, to); }
            }
            protected override void OnRender(DrawingContext d)
            {
                double w = ActualWidth, h = ActualHeight, x = w * Level / 100; var t = Theme.Current; var all = new RectangleGeometry(new Rect(0, 0, w, h), h / 2, h / 2);
                d.PushClip(all); d.DrawRectangle(t.LineB, null, new Rect(0, 0, w, h)); d.DrawRectangle(_dim ? t.OffB : t.AccentB, null, new Rect(0, 0, x, h)); d.Pop();
            }
        }
    }
}
