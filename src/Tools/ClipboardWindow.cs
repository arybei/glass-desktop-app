using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassDesktop
{
    /// The list of copied things. Typing filters, arrows choose, Enter puts one back.
    public sealed class ClipboardWindow : ToolWindow
    {
        const double Wide = 560, Field = 52, RowHeight = 48, Pad = 8, Foot = 44, TopShare = .2044; const int MaxRows = 7;
        readonly ClipboardHistory _history; readonly List<Row> _rows = new List<Row>(); List<ClipData> _shown = new List<ClipData>();
        TextBox _box; TextBlock _hint, _none, _foot; StackPanel _list; ScrollViewer _scroll; Button _clear; int _sel, _lines = 3; bool _busy; string _query = ""; Native.POINT _mouse;
        /// The entry is on the clipboard and the window from before has the keyboard again: now is the time to press Ctrl+V.
        public event Action PasteRequested;

        public ClipboardWindow(ClipboardHistory history) : base(true, Elevation.Window, 14, "Clipboard history")
        {
            _history = history; _history.Changed += HistoryChanged; PreviewKeyDown += OnKey; Rebuild();
        }
        protected override void OnClosed(EventArgs e) { _history.Changed -= HistoryChanged; base.OnClosed(e); }
        /// Does nothing while the history is switched off.
        public void Toggle()
        {
            if (IsOpen) { Dismiss(); return; }
            if (!_history.IsOn) return;
            _busy = false; _query = ""; _box.Clear(); _sel = 0; _foot.Text = Help; Refresh(); _scroll.ScrollToTop(); _lines = Math.Max(3, Math.Min(MaxRows, _shown.Count)); Native.GetCursorPos(out _mouse);
            Appear(); FocusOn(_box);
        }
        const string Help = "Enter pastes, Delete removes, Ctrl+P pins";
        void HistoryChanged() { if (!_history.IsOn) Vanish(true); if (IsOpen) Refresh(); }
        protected override void OnHidden() { _shown = new List<ClipData>(); _rows.Clear(); _list.Children.Clear(); }
        protected override void Lay()
        {
            double s; var m = Native.PrimaryMonitor(out s); Fit(m.Left + (m.Width - Wide * s) / 2, m.Top + m.Height * TopShare, Wide, Field + 1 + 2 * Pad + _lines * RowHeight + 1 + Foot + 2, s);
        }

        // ---- list
        internal IReadOnlyList<ClipData> Shown => _shown; internal int Selected => _sel; internal string Query { get => _box.Text; set => _box.Text = value; }
        static bool Match(ClipData d, string q)
        {
            var c = System.Globalization.CultureInfo.CurrentCulture.CompareInfo; const System.Globalization.CompareOptions o = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
            return c.IndexOf(d.Preview, q, o) >= 0 || c.IndexOf(d.Info, q, o) >= 0 || d.Text != null && d.Text.IndexOf(q, 0, Math.Min(d.Text.Length, 100000), StringComparison.OrdinalIgnoreCase) >= 0;
        }
        void Refresh()
        {
            var was = _sel < _shown.Count ? _shown[_sel] : null; var at = _scroll.VerticalOffset;
            _shown = _query.Length == 0 ? _history.Entries.ToList() : _history.Entries.Where(d => Match(d, _query)).ToList();
            var i = was == null ? -1 : _shown.IndexOf(was); _sel = i >= 0 ? i : Math.Max(0, Math.Min(_sel, _shown.Count - 1));
            _list.Children.Clear(); _rows.Clear(); foreach (var d in _shown) { var r = new Row(this, d, _rows.Count); _rows.Add(r); _list.Children.Add(r); }
            _none.Text = _history.Count == 0 ? "Nothing copied yet" : "No copies match"; _none.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _clear.IsEnabled = _history.Entries.Any(d => !d.Pinned); _clear.Opacity = _clear.IsEnabled ? 1 : .45;
            Mark(); _scroll.ScrollToVerticalOffset(at);
        }
        void Mark() { for (var i = 0; i < _rows.Count; i++) _rows[i].Selected = i == _sel; }
        internal void Step(int by, bool wrap = true)
        {
            if (_shown.Count == 0) return; Native.GetCursorPos(out _mouse);
            Select(wrap ? (_sel + by + _shown.Count) % _shown.Count : Math.Max(0, Math.Min(_shown.Count - 1, _sel + by)));
            var y = _sel * RowHeight; if (y < _scroll.VerticalOffset) _scroll.ScrollToVerticalOffset(y); else if (y + RowHeight > _scroll.VerticalOffset + _scroll.ViewportHeight) _scroll.ScrollToVerticalOffset(y + RowHeight - _scroll.ViewportHeight);
        }
        void Select(int i) { if (i == _sel || i >= _shown.Count) return; _sel = i; Mark(); Say(_shown[i].Preview + ", " + _shown[i].Info); }
        /// Rows that slide under a resting pointer must not take the selection.
        void Hovered(int i) { Native.POINT p; Native.GetCursorPos(out p); if (Math.Abs(p.X - _mouse.X) + Math.Abs(p.Y - _mouse.Y) < 4) return; _mouse = p; Select(i); }

        internal void Use(int i)
        {
            if (_busy || i >= _shown.Count) return; _busy = true;
            _history.PutBack(_shown[i], ok =>
            {
                _busy = false; if (!IsOpen) return;
                if (!ok) { _foot.Text = "The clipboard is busy, try again"; Say(_foot.Text); return; }
                var inFront = Quiet || Native.GetForegroundWindow() == HwndForTest;     // otherwise the user went elsewhere: do not paste there
                Vanish(true); if (inFront) PasteRequested?.Invoke();
            });
        }
        internal void RemoveSelected() { if (_sel < _shown.Count) _history.Remove(_shown[_sel]); }
        void TogglePin(ClipData d) => _history.Pin(d, !d.Pinned);
        void OnKey(object sender, KeyEventArgs e)
        {
            var typing = !(Keyboard.FocusedElement is Button);
            switch (e.Key)
            {
                case Key.Escape: if (_box.Text.Length > 0) _box.Clear(); else Dismiss(); break;
                case Key.Up: Step(-1); break;
                case Key.Down: Step(1); break;
                case Key.PageUp: Step(1 - _lines, false); break;
                case Key.PageDown: Step(_lines - 1, false); break;
                case Key.Enter when typing: if (!e.IsRepeat) Use(_sel); break;
                case Key.Delete when typing && _box.SelectionLength == 0 && _box.CaretIndex == _box.Text.Length: RemoveSelected(); break;
                case Key.P when Keyboard.Modifiers == ModifierKeys.Control: if (_sel < _shown.Count) TogglePin(_shown[_sel]); break;
                default: return;
            }
            e.Handled = true;
        }

        // ---- visuals
        protected override UIElement Build()
        {
            var t = Theme.Current; var focus = _box != null && _box.IsKeyboardFocused;
            _box = new TextBox { FontSize = Ui.Pt(18), Foreground = t.InkB, CaretBrush = t.InkB, SelectionBrush = t.AccentB, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), Margin = new Thickness(-2, 0, -2, 0), VerticalAlignment = VerticalAlignment.Center, MaxLength = 200, ContextMenu = null, FocusVisualStyle = null, Text = _query, CaretIndex = _query.Length };
            AutomationProperties.SetName(_box, "Search copies"); AutomationProperties.SetHelpText(_box, Help);
            _box.TextChanged += (s, e) => { _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; var q = _box.Text.Trim(); if (q == _query) return; _query = q; if (!IsOpen) return; _sel = 0; _shown = new List<ClipData>(); Native.GetCursorPos(out _mouse); Refresh(); _scroll.ScrollToTop(); };
            _hint = Ui.Text("Search copies", t.SubB, 18); _hint.IsHitTestVisible = false; _hint.Visibility = _query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var icon = Ui.Icon("search", 18, t.SubB); icon.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(icon, Dock.Left);
            var field = new DockPanel { Height = Field, Margin = new Thickness(20, 0, 20, 0), Children = { icon, new Grid { Children = { _hint, _box } } } };

            _list = new StackPanel(); _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Margin = new Thickness(Pad, 0, Pad, 0) };
            _none = Ui.Text("", t.SubB); _none.HorizontalAlignment = HorizontalAlignment.Center;
            var middle = new Grid { Margin = new Thickness(0, Pad, 0, Pad), Children = { _scroll, _none, new ScrollHandle(_scroll) } };

            _foot = Ui.Text(Help, t.SubB, 12); _clear = new PanelButton(6, "Clear everything that is not pinned") { Height = 30, Padding = new Thickness(12, 0, 12, 0), Content = Ui.Text("Clear", t.InkB, 13), VerticalAlignment = VerticalAlignment.Center };
            _clear.Click += (s, e) => { _history.Clear(); FocusOn(_box); }; DockPanel.SetDock(_clear, Dock.Right);
            var foot = new DockPanel { Height = Foot, Margin = new Thickness(20, 0, 8, 0), Children = { _clear, _foot } };
            Border Line() => new Border { Height = 1, Background = t.LineB };
            var l1 = Line(); var l2 = Line(); foreach (var x in new UIElement[] { field, l1 }) DockPanel.SetDock(x, Dock.Top); foreach (var x in new UIElement[] { foot, l2 }) DockPanel.SetDock(x, Dock.Bottom);
            if (IsOpen) { Refresh(); if (focus) Dispatcher.BeginInvoke(new Action(() => FocusOn(_box))); }
            return new DockPanel { Children = { field, l1, foot, l2, middle } };
        }

        /// A button for screen readers and the mouse; the keyboard stays in the search field.
        sealed class Row : Button
        {
            static readonly ControlTemplate Look = MakeLook(); readonly PanelButton _pin, _del; readonly ClipData _d; bool _on;
            static ControlTemplate MakeLook()
            {
                var b = new FrameworkElementFactory(typeof(Border)); b.SetValue(Border.CornerRadiusProperty, new CornerRadius(6)); b.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
                b.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter))); var t = new ControlTemplate(typeof(Button)) { VisualTree = b }; t.Seal(); return t;
            }
            public Row(ClipboardWindow w, ClipData d, int index)
            {
                _d = d; var t = Theme.Current; Template = Look; Height = RowHeight; Focusable = false; Background = Brushes.Transparent; HorizontalContentAlignment = HorizontalAlignment.Stretch; AutomationProperties.SetName(this, d.Preview + ", " + d.Info + (d.Pinned ? ", pinned" : ""));
                FrameworkElement pic;
                if (d.Thumb != null)
                {
                    var i = new Image { Source = d.Thumb, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
                    pic = new Border { Child = i, Width = 48, Height = 36 };
                }
                else pic = new Border { Width = 48, Child = d.Kind == ClipKind.Files ? Ui.Icon("doc", 20, t.SubB) : StartIcons.Draw(ToolIcons.Text, 20, t.SubB) };
                pic.Margin = new Thickness(6, 0, 10, 0); DockPanel.SetDock(pic, Dock.Left);
                _pin = Small(ToolIcons.Pin, d.Pinned ? "Unpin" : "Pin", () => w.TogglePin(d)); if (d.Pinned) _pin.Content = StartIcons.Draw(ToolIcons.Pin, 18, t.AccentB);
                _del = Small(ToolIcons.Trash, "Remove", () => w._history.Remove(d)); _del.Margin = new Thickness(0, 0, 6, 0);
                DockPanel.SetDock(_del, Dock.Right); DockPanel.SetDock(_pin, Dock.Right);
                var info = Ui.Text(d.Info, t.SubB, 12); info.Margin = new Thickness(12, 0, 8, 0); DockPanel.SetDock(info, Dock.Right);
                Content = new DockPanel { Background = Brushes.Transparent, Children = { pic, _del, _pin, info, Ui.Text(d.Preview, t.InkB) } };
                MouseMove += (s, e) => w.Hovered(index); Click += (s, e) => { if (e.OriginalSource == this) w.Use(index); }; Paint();
            }
            static PanelButton Small(string icon, string name, Action a) { var b = ToolButton.Make(icon, name, a, 30); b.Focusable = false; return b; }
            public bool Selected { set { if (_on == value) return; _on = value; Paint(); } }
            void Paint() { Background = _on ? Theme.Current.HoverB : Brushes.Transparent; _del.Visibility = _on ? Visibility.Visible : Visibility.Hidden; _pin.Visibility = _on || _d.Pinned ? Visibility.Visible : Visibility.Hidden; }
        }
    }
}
