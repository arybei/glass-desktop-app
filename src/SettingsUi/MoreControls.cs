using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassDesktop
{
    /// Every hue from left to right, vivid at the top and pale at the bottom. How light it gets is up to the theme, so that it stays readable.
    internal sealed class ColourField : Control
    {
        double _h = -1, _s; public event Action<Color> Chosen;
        public ColourField(string name)
        {
            Width = 200; Height = 56; Focusable = true; Template = null; SettingsLook.Focus(this, 8, 3); AutomationProperties.SetName(this, name); AutomationProperties.SetHelpText(this, "Arrow keys change the colour");
        }
        /// Null: another accent is in use.
        public void Show(Color? c) { if (c == null) _h = -1; else { double h, s, l; Colours.ToHsl(c.Value, out h, out s, out l); if (IsMouseCaptured) return; _h = s == 0 && _h >= 0 ? _h : h; _s = s; } InvalidateVisual(); }
        void Go(double h, double s) { _h = Math.Max(0, Math.Min(359, h)); _s = Math.Max(0, Math.Min(1, s)); InvalidateVisual(); Chosen?.Invoke(Colours.FromHsl(_h, _s, .5)); }
        void At(Point p) => Go(p.X / Math.Max(1, ActualWidth) * 359, 1 - p.Y / Math.Max(1, ActualHeight));
        protected override void OnRender(DrawingContext d)
        {
            var r = new Rect(RenderSize); var hue = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) }; for (var i = 0; i <= 12; i++) hue.GradientStops.Add(new GradientStop(Colours.FromHsl(i * 30 % 360, 1, .5), i / 12.0));
            var pale = new LinearGradientBrush(Color.FromArgb(0, 128, 128, 128), Color.FromRgb(128, 128, 128), 90);
            d.DrawRoundedRectangle(hue, null, r, 8, 8); d.DrawRoundedRectangle(pale, new Pen(Theme.Current.EdgeB, 1), r, 8, 8); if (_h < 0) return;
            var at = new Point(Math.Max(8, Math.Min(r.Width - 8, _h / 359 * r.Width)), Math.Max(8, Math.Min(r.Height - 8, (1 - _s) * r.Height)));
            d.DrawEllipse(Theme.B(Colours.FromHsl(_h, _s, .5)), new Pen(Brushes.White, 2), at, 7, 7); d.DrawEllipse(null, new Pen(Theme.B(Color.FromArgb(140, 0, 0, 0)), 1), at, 8.5, 8.5);
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); if (CaptureMouse()) At(e.GetPosition(this)); e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (IsMouseCaptured) At(e.GetPosition(this)); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (IsMouseCaptured) ReleaseMouseCapture(); e.Handled = true; }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None) e.Handled = Press(e.Key); }
        internal bool Press(Key k)
        {
            double h = _h < 0 ? 200 : _h, s = _h < 0 ? .7 : _s;
            switch (k) { case Key.Left: Go(h - 5, s); return true; case Key.Right: Go(h + 5, s); return true; case Key.Up: Go(h, s + .05); return true; case Key.Down: Go(h, s - .05); return true; default: return false; }
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
    }

    /// Small tiles in a row that can be dragged into another order. With the keyboard: Ctrl and an arrow key.
    internal sealed class OrderStrip
    {
        public readonly ListBox List; public event Action<List<string>> Moved; ListBoxItem _held; double _from, _grab; bool _moving, _changed;
        public OrderStrip(string name, IDictionary<string, string> labels)
        {
            List = SettingsLook.List(name, true, SettingsLook.Item(6, null, null, null, 1)); AutomationProperties.SetHelpText(List, "Ctrl and an arrow key move the selected one");
            foreach (var l in labels)
            {
                var i = new ListBoxItem { Tag = l.Key, Content = l.Value, FontSize = Ui.Pt(12), Height = 30, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(0, 0, 4, 0), Cursor = Cursors.SizeWE }; i.SetResourceReference(Control.BackgroundProperty, "Line"); List.Items.Add(i);
                i.PreviewMouseLeftButtonDown += (s, e) => { _held = i; _from = e.GetPosition(List).X; _grab = _from - Left(i); _moving = _changed = false; i.CaptureMouse(); i.IsSelected = true; i.Focus(); e.Handled = true; };
                i.MouseMove += (s, e) => { if (_held != i) return; var x = e.GetPosition(List).X; if (!_moving && Math.Abs(x - _from) < 4) return; if (!_moving) { _moving = true; Panel.SetZIndex(i, 1); i.SetResourceReference(Control.BackgroundProperty, "Key"); } To(i, x); };
                i.MouseLeftButtonUp += (s, e) => { if (_held == i) i.ReleaseMouseCapture(); }; i.LostMouseCapture += (s, e) => { if (_held != i || _swapping) return; _held = null; if (_moving) { i.SetResourceReference(Control.BackgroundProperty, "Line"); var off = (i.RenderTransform as TranslateTransform)?.X ?? 0; Ui.Glide(i, off, 180); Panel.SetZIndex(i, 0); } if (_changed) Tell(); };
            }
            List.PreviewKeyDown += (s, e) => { if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key == Key.Left || e.Key == Key.Right)) { e.Handled = true; Step(e.Key == Key.Left ? -1 : 1); } };
        }
        bool _swapping;
        void To(ListBoxItem i, double x)
        {
            // The held one stays under the pointer; the others make room once its middle has passed theirs.
            var last = (ListBoxItem)List.Items[List.Items.Count - 1]; var left = Math.Max(0, Math.Min(Left(last) + last.ActualWidth - i.ActualWidth, x - _grab)); double middle = left + i.ActualWidth / 2;
            var at = 0; foreach (ListBoxItem o in List.Items) if (o != i && Left(o) + o.ActualWidth / 2 < middle) at++;
            if (at != List.Items.IndexOf(i)) { Put(i, at); _changed = true; _swapping = true; i.CaptureMouse(); _swapping = false; }
            i.RenderTransform = new TranslateTransform(left - Left(i), 0);
        }
        /// Where the layout has it, without the slide that may still be under way.
        static double Left(ListBoxItem i) => VisualTreeHelper.GetOffset(i).X;
        void Put(ListBoxItem i, int at) => Slide(() => { _swapping = true; List.Items.Remove(i); List.Items.Insert(at, i); i.IsSelected = true; List.UpdateLayout(); _swapping = false; });
        /// Changes the order and lets every item glide from where it is seen now.
        void Slide(Action change)
        {
            double Seen(ListBoxItem o) => Left(o) + (o.RenderTransform is TranslateTransform t ? t.X : 0);
            var was = List.Items.Cast<ListBoxItem>().ToDictionary(o => o, Seen); change(); foreach (var o in was) if (o.Key != _held) Ui.Glide(o.Key, o.Value - Left(o.Key));
        }
        internal void Step(int by) { var i = List.SelectedItem as ListBoxItem; if (i == null) return; var at = List.Items.IndexOf(i) + by; if (at < 0 || at >= List.Items.Count) return; Put(i, at); i.Focus(); Tell(); }
        internal List<string> Order => List.Items.Cast<ListBoxItem>().Select(i => (string)i.Tag).ToList();
        void Tell() => Moved?.Invoke(Order);
        public void Show(List<string> order) { if (_held != null || Order.SequenceEqual(order)) return; for (var n = 0; n < order.Count; n++) { var i = List.Items.Cast<ListBoxItem>().First(x => (string)x.Tag == order[n]); if (List.Items.IndexOf(i) != n) { List.Items.Remove(i); List.Items.Insert(n, i); } } }
    }

    /// The columns of a screen as a small picture; the lines between them can be dragged. With the keyboard: up and down choose a line, left and right move it.
    internal sealed class ZoneStrip : Control
    {
        double[] _w = { .5, .5 }; int _line; bool _held; public event Action<double[]> Changed;
        public ZoneStrip(string name) { Height = 72; Focusable = true; Template = null; SettingsLook.Focus(this, 8, 3); AutomationProperties.SetName(this, name); AutomationProperties.SetHelpText(this, "Up and down choose a line, left and right move it"); }
        public void Show(double[] w) { if (_held) return; _w = w; _line = Math.Max(0, Math.Min(_line, w.Length - 2)); AutomationProperties.SetItemStatus(this, string.Join(", ", w.Select(v => Math.Round(v * 100) + "%"))); InvalidateVisual(); }
        double Edge(int i) => _w.Take(i + 1).Sum() * ActualWidth;
        int LineAt(double x) { var best = -1; for (var i = 0; i < _w.Length - 1; i++) if (Math.Abs(Edge(i) - x) <= 10 && (best < 0 || Math.Abs(Edge(i) - x) < Math.Abs(Edge(best) - x))) best = i; return best; }
        void Use(double[] w) { _w = w; InvalidateVisual(); Changed?.Invoke(w); }
        protected override void OnRender(DrawingContext d)
        {
            var t = Theme.Current; double left = 0; d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            for (var i = 0; i < _w.Length; i++)
            {
                var right = Edge(i); var r = new Rect(left + 2.5, .5, Math.Max(1, right - left - 5), ActualHeight - 1); d.DrawRoundedRectangle(t.LineB, new Pen(t.EdgeB, 1), r, 6, 6);
                var s = new FormattedText(Math.Round(_w[i] * 100) + "%", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Text, Segoe UI"), Ui.Pt(13), t.InkB, VisualTreeHelper.GetDpi(this).PixelsPerDip); d.DrawText(s, new Point(r.X + (r.Width - s.Width) / 2, (ActualHeight - s.Height) / 2));
                left = right;
            }
            for (var i = 0; i < _w.Length - 1; i++) d.DrawRoundedRectangle(t.AccentB, null, new Rect(Edge(i) - 1.5, ActualHeight / 2 - 14, 3, 28), 1.5, 1.5);
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); var i = LineAt(e.GetPosition(this).X); if (i >= 0 && CaptureMouse()) { _line = i; _held = true; } e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); var x = e.GetPosition(this).X; Cursor = _held || LineAt(x) >= 0 ? Cursors.SizeWE : Cursors.Arrow; if (_held) Use(ZoneMath.MoveLine(_w, _line, x / Math.Max(1, ActualWidth))); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (IsMouseCaptured) ReleaseMouseCapture(); e.Handled = true; }
        protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); _held = false; }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None) e.Handled = Press(e.Key); }
        internal bool Press(Key k)
        {
            if (_w.Length < 2) return false;
            switch (k) { case Key.Up: _line = Math.Max(0, _line - 1); return true; case Key.Down: _line = Math.Min(_w.Length - 2, _line + 1); return true; case Key.Left: case Key.Right: Use(ZoneMath.MoveLine(_w, _line, _w.Take(_line + 1).Sum() + (k == Key.Left ? -.01 : .01))); return true; default: return false; }
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
    }

    internal static class SlimScroll
    {
        /// A thin bar without arrows, only there when the page is longer than the window.
        public static ScrollViewer Around(FrameworkElement page)
        {
            const string x = "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'><Setter Property='Width' Value='8'/><Setter Property='MinWidth' Value='8'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Track x:Name='PART_Track' IsDirectionReversed='True' Margin='0,4,2,16'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='{DynamicResource Edge}' CornerRadius='3' Width='6'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></ControlTemplate></Setter.Value></Setter></Style>";
            var v = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            v.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), System.Windows.Markup.XamlReader.Parse(x)); return v;
        }
    }
}
