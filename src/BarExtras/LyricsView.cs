using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace GlassDesktop
{
    /// The words of the song. With times, the line being sung is bright and stays in the middle; a click on a line goes there.
    internal sealed class LyricsView : Border
    {
        readonly ScrollViewer _scroll; readonly StackPanel _lines = new StackPanel(); readonly List<TextBlock> _texts = new List<TextBlock>(); Lyrics _shown; int _now = -2; int _hands;
        public event Action<double> Chosen; internal int NowForTest => _now; internal int CountForTest => _texts.Count; internal string NoteForTest { get; private set; }
        static readonly DependencyProperty AtProperty = DependencyProperty.Register("At", typeof(double), typeof(LyricsView), new PropertyMetadata(0.0, (d, e) => ((LyricsView)d)._scroll.ScrollToVerticalOffset((double)e.NewValue)));
        public LyricsView()
        {
            ClipToBounds = true; _scroll = SlimScroll.Around(_lines); _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden; Child = _scroll; AutomationProperties.SetName(_scroll, "Lyrics");
            _scroll.PreviewMouseWheel += (s, e) => { _hands = Environment.TickCount; BeginAnimation(AtProperty, null); _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - e.Delta * .6); e.Handled = true; };
        }
        /// A sentence instead of lyrics.
        public void Say(string s, string button = null, Action click = null) { _shown = null; _texts.Clear(); _lines.Children.Clear(); _now = -2; NoteForTest = s; var t = Ui.Text(s, Theme.Current.SubB, 13); t.TextWrapping = TextWrapping.Wrap; t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(24, 12, 24, 12); _lines.Children.Add(t); _lines.Margin = new Thickness(0);
            if (button != null) Offer(button, click); }
        void Offer(string button, Action click) { var b = new PanelButton(8, button) { Height = 32, Padding = new Thickness(12, 0, 12, 0), HorizontalAlignment = HorizontalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Content = Ui.Text(button, Theme.Current.AccentB, 13) }; b.Click += (o, e) => click(); _lines.Children.Add(b); }
        bool _offers;
        /// The button stands above lyrics without times.
        public void Show(Lyrics l, double at, string button = null, Action click = null)
        {
            if (_shown != l || _offers != (button != null))
            {
                _shown = l; _offers = button != null; _now = -2; NoteForTest = null; _texts.Clear(); _lines.Children.Clear(); var t = Theme.Current; _hands = Environment.TickCount - 100000; BeginAnimation(AtProperty, null); _scroll.ScrollToTop();
                if (button != null) Offer(button, click);
                foreach (var one in l.Lines)
                {
                    var line = one; var b = Ui.Text(one.Text.Length == 0 && l.Timed ? "\u2022 \u2022 \u2022" : one.Text, l.Timed ? t.SubB : t.InkB, l.Timed ? 15 : 13); b.TextWrapping = TextWrapping.Wrap; if (l.Timed) b.FontWeight = FontWeights.SemiBold;
                    var box = new Border { Padding = new Thickness(16, l.Timed ? 5 : 2, 16, l.Timed ? 5 : 2), Background = Brushes.Transparent, Child = b }; if (l.Timed && !l.Live) { box.Cursor = Cursors.Hand; box.MouseLeftButtonUp += (s, e) => { _hands = Environment.TickCount - 100000; Chosen?.Invoke(line.At); }; }
                    _texts.Add(b); _lines.Children.Add(box);
                }
                // Room so that the first and last line can stand in the middle too.
                _lines.Margin = l.Timed ? new Thickness(0, Height / 2 - 20, 0, Height / 2 - 20) : new Thickness(0, 8, 0, 12);
            }
            if (l.Timed) Move(LyricsService.Now(l.Lines, at));
        }
        void Move(int to)
        {
            if (to == _now) return; var first = _now == -2; var t = Theme.Current; if (_now >= 0) _texts[_now].Foreground = t.SubB; _now = to; if (to >= 0) _texts[to].Foreground = t.InkB;
            // Whoever scrolls by hand reads on in peace for a few seconds.
            if (unchecked(Environment.TickCount - _hands) < 4000) return; _lines.UpdateLayout(); var box = (FrameworkElement)_lines.Children[Math.Max(0, to)];
            var y = Math.Max(0, box.TranslatePoint(new Point(0, box.ActualHeight / 2), _lines).Y + _lines.Margin.Top - Height / 2); if (first || !Ui.Motion) { BeginAnimation(AtProperty, null); _scroll.ScrollToVerticalOffset(y); SetCurrentValue(AtProperty, y); return; }
            BeginAnimation(AtProperty, new DoubleAnimation(_scroll.VerticalOffset, y, Ui.Time(260)) { EasingFunction = Ui.Ease });
        }
    }
}
