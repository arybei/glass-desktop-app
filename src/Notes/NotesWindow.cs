using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Quick notes: a list on the left, the note on the right. Everything is saved half a second after the last key.
    public sealed class NotesWindow : ToolWindow
    {
        const double Wide = 640, High = 400, Side = 196, Head = 44; readonly NotesStore _store; readonly DispatcherTimer _save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; QuickNote _now, _deleted; int _deletedAt;
        TextBox _text; StackPanel _list; TextBlock _status; PanelButton _undo; bool _filling, _dirty; internal NotesStore Store => _store; internal TextBox Box => _text; internal StackPanel List => _list;
        public NotesWindow() : this(new NotesStore()) { }
        internal NotesWindow(NotesStore store) : base(true, Elevation.Window, 14, "Quick notes") { _store = store; _save.Tick += (s, e) => Flush(); PreviewKeyDown += OnKey; Rebuild(); }
        internal override bool Stays => true; internal override bool Resizes => true; internal override Size Least => new Size(440, 260);
        public void Toggle()
        {
            if (Returned()) { FocusOn(_text); return; } if (IsOpen) { Dismiss(); return; } if (_store.All.Count == 0) _store.All.Add(new QuickNote { When = DateTime.Now }); if (_now == null || !_store.All.Contains(_now)) _now = _store.All[0]; Fill(); Appear(); FocusOn(_text); _text.CaretIndex = _text.Text.Length;
        }
        protected override void OnHidden() { Flush(); _deleted = null; _store.All.RemoveAll(n => n.Text.Trim().Length == 0); }
        protected override void OnClosed(EventArgs e) { Flush(); base.OnClosed(e); }
        protected override void Lay() { double s; var m = Native.PanelMonitor(out s); Fit(m.Left + (m.Width - Wide * s) / 2, m.Top + m.Height * .2, Wide, High, s); }
        internal void Flush() { _save.Stop(); if (!_dirty) return; _dirty = false; var ok = _store.Save(); if (_status != null) _status.Text = ok ? "Saved" : "Could not be saved"; if (!ok) _dirty = true; }

        internal void New() { var empty = _store.All.FirstOrDefault(n => n.Text.Trim().Length == 0); if (empty == null) _store.All.Insert(0, empty = new QuickNote { When = DateTime.Now }); Open_(empty); }
        void Open_(QuickNote n) { _now = n; Fill(); FocusOn(_text); _text.CaretIndex = _text.Text.Length; }
        internal void Delete()
        {
            var i = _store.All.IndexOf(_now); if (i < 0) return; if (_now.Text.Trim().Length > 0) { _deleted = _now; _deletedAt = i; } _store.All.RemoveAt(i); if (_store.All.Count == 0) _store.All.Add(new QuickNote { When = DateTime.Now }); _dirty = true; Open_(_store.All[Math.Min(i, _store.All.Count - 1)]); Flush(); _status.Text = _deleted == null ? "" : "Deleted"; _undo.Visibility = _deleted == null ? Visibility.Collapsed : Visibility.Visible;
        }
        internal void Undo() { var n = _deleted; if (n == null) return; _deleted = null; _store.All.Insert(Math.Min(_deletedAt, _store.All.Count), n); _dirty = true; Open_(n); Flush(); }
        void OnKey(object s, KeyEventArgs e)
        {
            var c = Keyboard.Modifiers == ModifierKeys.Control; if (e.Key == Key.Escape) Dismiss(); else if (c && e.Key == Key.N) New(); else if (c && (e.Key == Key.Tab || e.Key == Key.PageDown)) Next(1); else if (c && e.Key == Key.PageUp || e.Key == Key.Tab && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) Next(-1); else return; e.Handled = true;
        }
        void Next(int by) { var a = _store.All; if (a.Count > 0) Open_(a[(a.IndexOf(_now) + by + a.Count) % a.Count]); }

        void Fill() { _filling = true; _text.Text = _now?.Text ?? ""; _filling = false; _status.Text = ""; _undo.Visibility = Visibility.Collapsed; ShowList(); }
        void Typed()
        {
            if (_filling || _now == null) return; _now.Text = _text.Text; _now.When = DateTime.Now; _dirty = true; _status.Text = ""; _undo.Visibility = Visibility.Collapsed; _save.Stop(); _save.Start();
            var i = _store.All.IndexOf(_now); if (i > 0) { _store.All.RemoveAt(i); _store.All.Insert(0, _now); ShowList(); } else if (_list.Children.Count > 0) ((TextBlock)((StackPanel)((Button)_list.Children[0]).Content).Children[0]).Text = _now.Name;
        }
        void ShowList()
        {
            var t = Theme.Current; _list.Children.Clear();
            foreach (var one in _store.All)
            {
                var n = one; var when = n.When.Date == DateTime.Today ? n.When.ToString("t") : n.When.ToString("d MMM"); var b = new PanelButton(8, n.Name) { Height = 48, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 0, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Ui.Text(n.Name, t.InkB, 13), Ui.Text(when, t.SubB, 12) } } };
                if (n == _now) { b.Background = t.HoverB; b.MouseLeave += (s, e) => b.Background = t.HoverB; AutomationProperties.SetItemStatus(b, "Open"); } b.Click += (s, e) => { Flush(); Open_(n); }; _list.Children.Add(b);
            }
        }
        protected override UIElement Build()
        {
            var t = Theme.Current; _list = new StackPanel { Margin = new Thickness(8, 0, 8, 8) }; var title = Ui.Text("Notes", t.InkB, 14, FontWeights.SemiBold); title.Margin = new Thickness(18, 0, 0, 0); var add = ToolButton.Make("M12 5v14M5 12h14", "New note, Ctrl+N", New); add.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(add, Dock.Right);
            var top = new DockPanel { Height = Head, Children = { add, title } }; DockPanel.SetDock(top, Dock.Top); var side = new Border { Width = Side, BorderBrush = t.LineB, BorderThickness = new Thickness(0, 0, 1, 0), Child = new DockPanel { Children = { top, new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false } } } }; DockPanel.SetDock(side, Dock.Left);
            _status = Ui.Text("", t.SubB, 12); _status.Margin = new Thickness(18, 0, 0, 0); _undo = new PanelButton(6, "Undo delete") { Height = 28, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(4, 0, 0, 0), Content = Ui.Text("Undo", t.AccentB, 13), Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left }; _undo.Click += (s, e) => Undo(); DockPanel.SetDock(_status, Dock.Left);
            var del = ToolButton.Make(ToolIcons.Trash, "Delete note", Delete); del.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(del, Dock.Right); var foot = new DockPanel { Height = Head, Children = { _status, del, _undo } }; DockPanel.SetDock(foot, Dock.Bottom);
            _text = new TextBox { AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = t.InkB, CaretBrush = t.InkB, SelectionBrush = t.AccentB, FontSize = Ui.Pt(14), Padding = new Thickness(16, 2, 16, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, FocusVisualStyle = null, UndoLimit = 200 }; AutomationProperties.SetName(_text, "Note");
            _text.TextChanged += (s, e) => Typed(); if (_now != null) Fill(); var close = ToolButton.Make("m6 6 12 12M18 6 6 18", "Close", Dismiss); close.HorizontalAlignment = HorizontalAlignment.Right; close.Margin = new Thickness(0, 0, 8, 0); var head = new Grid { Height = Head, Background = Brushes.Transparent, Children = { close } }; DockPanel.SetDock(head, Dock.Top); return new DockPanel { Children = { side, head, foot, _text } };
        }
    }
}
