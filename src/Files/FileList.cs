using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    internal enum ListLook { Column, Details, Results, Tiles }

    /// One list of files. The same control draws a column, a table and tiles; only what is on the screen is made.
    internal sealed class FileList : Grid
    {
        /// Rows and tiles find their list through this: it passes down the tree.
        internal static readonly DependencyProperty OwnerProperty = DependencyProperty.RegisterAttached("Owner", typeof(FileList), typeof(FileList), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
        public readonly ListBox Box; readonly Canvas _over = new Canvas { IsHitTestVisible = false }; readonly TextBlock _note; readonly HashSet<FileRow> _rows = new HashSet<FileRow>(); ScrollViewer _scroll; internal Brush ChosenInk; internal string Match = "";
        public ListLook Look { get; private set; } public string Folder; public List<FileEntry> Items { get; private set; } = new List<FileEntry>(); internal double TileW = 190, TileH = 160; bool _strong = true;
        /// Opened: Enter or a double click. Picked: the choice changed. Menu: right click or the menu key, in pixels of the screen.
        public event Action<FileEntry> Opened; public event Action Picked, Touched; public event Action<Point> Menu; public event Action<FileEntry, string> Renamed; public event Action<IDataObject, string, DragDropEffects> Dropped;
        public static double RowH => Math.Round(36 * Math.Max(1, Ui.Pt(14) / 14));

        public FileList(ListLook look)
        {
            Look = look; Background = Brushes.Transparent;
            Box = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), FocusVisualStyle = null, SelectionMode = SelectionMode.Extended, Style = new Style(typeof(ListBox)), Padding = new Thickness(0), AllowDrop = true, IsTextSearchEnabled = true };
            Box.Template = (ControlTemplate)XamlReader.Parse(Host); TextSearch.SetTextPath(Box, "Name"); ScrollViewer.SetHorizontalScrollBarVisibility(Box, ScrollBarVisibility.Disabled); ScrollViewer.SetCanContentScroll(Box, true);
            VirtualizingPanel.SetIsVirtualizing(Box, true); VirtualizingPanel.SetVirtualizationMode(Box, VirtualizationMode.Recycling); VirtualizingPanel.SetScrollUnit(Box, ScrollUnit.Pixel); KeyboardNavigation.SetTabNavigation(Box, KeyboardNavigationMode.Once);
            var row = new FrameworkElementFactory(typeof(FileRow)); SetValue(OwnerProperty, this); row.SetBinding(FileRow.ChosenProperty, new Binding("IsSelected") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListBoxItem), 1) }); Box.ItemTemplate = new DataTemplate { VisualTree = row };
            var item = new Style(typeof(ListBoxItem)); item.Setters.Add(new Setter(TemplateProperty_, XamlReader.Parse(Item))); item.Setters.Add(new Setter(FocusVisualStyleProperty, null)); item.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0))); item.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding("Name"))); Box.ItemContainerStyle = item;
            _note = SettingsLook.Text("", "Sub"); _note.HorizontalAlignment = HorizontalAlignment.Center; _note.VerticalAlignment = VerticalAlignment.Top; _note.Margin = new Thickness(16, 40, 16, 0); _note.TextWrapping = TextWrapping.Wrap; _note.TextAlignment = TextAlignment.Center; _note.IsHitTestVisible = false;
            Children.Add(Box); Children.Add(_note); Children.Add(_over); Show(look); Input();
        }
        static readonly DependencyProperty TemplateProperty_ = Control.TemplateProperty;
        const string Ns = " xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' ";
        internal const string Bars = "<ScrollViewer.Resources><Style TargetType='ScrollBar'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Border Background='Transparent' Width='11'><Track x:Name='PART_Track' IsDirectionReversed='True' Margin='1,4,3,4'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border x:Name='b' Background='{DynamicResource Thumb}' CornerRadius='3' Width='6' HorizontalAlignment='Right'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></Border></ControlTemplate></Setter.Value></Setter><Style.Triggers><Trigger Property='Orientation' Value='Horizontal'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Border Background='Transparent' Height='11'><Track x:Name='PART_Track' Margin='4,1,4,3'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='{DynamicResource Thumb}' CornerRadius='3' Height='6' VerticalAlignment='Bottom'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></Border></ControlTemplate></Setter.Value></Setter></Trigger></Style.Triggers></Style></ScrollViewer.Resources>";
        const string Host = "<ControlTemplate TargetType='ListBox'" + Ns + "><ScrollViewer x:Name='scroll' Focusable='False' Background='Transparent'><ScrollViewer.Template><ControlTemplate TargetType='ScrollViewer'><Grid><ScrollContentPresenter x:Name='PART_ScrollContentPresenter' CanContentScroll='{TemplateBinding CanContentScroll}' Margin='8,0,8,0'/><ScrollBar x:Name='PART_VerticalScrollBar' HorizontalAlignment='Right' Maximum='{TemplateBinding ScrollableHeight}' ViewportSize='{TemplateBinding ViewportHeight}' Value='{Binding VerticalOffset, Mode=OneWay, RelativeSource={RelativeSource TemplatedParent}}' Visibility='{TemplateBinding ComputedVerticalScrollBarVisibility}'/></Grid></ControlTemplate></ScrollViewer.Template>" + Bars + "<ItemsPresenter/></ScrollViewer></ControlTemplate>";
        static readonly string Item = "<ControlTemplate TargetType='ListBoxItem'" + Ns + "xmlns:g='clr-namespace:GlassDesktop;assembly=" + typeof(Border).Assembly.GetName().Name + "'><g:Border x:Name='b' Background='Transparent' CornerRadius='8' BorderThickness='1' BorderBrush='Transparent'><ContentPresenter/></g:Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Hover}'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Chosen}'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='{DynamicResource Ring}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";

        /// Changes how it looks and keeps what is chosen.
        public void Show(ListLook look)
        {
            Look = look; FrameworkElementFactory p;
            if (look == ListLook.Tiles) p = new FrameworkElementFactory(typeof(TilePanel)); else p = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
            Box.ItemsPanel = new ItemsPanelTemplate(p); KeyboardNavigation.SetDirectionalNavigation(Box, KeyboardNavigationMode.Contained); Colours(); Redraw();
        }
        public void Size(double w) { TileW = w; TileH = Math.Round(w * .68) + 34; if (Look != ListLook.Tiles) return; Panel?.InvalidateMeasure(); Redraw(); }
        TilePanel Panel { get { return Find<TilePanel>(Box); } }
        internal static T Find<T>(DependencyObject d) where T : DependencyObject { for (int i = 0, n = VisualTreeHelper.GetChildrenCount(d); i < n; i++) { var c = VisualTreeHelper.GetChild(d, i); if (c is T t) return t; var r = Find<T>(c); if (r != null) return r; } return null; }
        ScrollViewer Scroll => _scroll ?? (_scroll = Box.Template.FindName("scroll", Box) as ScrollViewer);
        /// A strong choice is in the accent colour: the list the user is in. The others show it quietly.
        public bool Strong { get => _strong; set { if (_strong == value) return; _strong = value; Colours(); Redraw(); } }
        public void Colours() { var t = Theme.Current; var full = Look == ListLook.Column && Strong; var c = t.Accent; Resources["Chosen"] = full ? t.AccentB : Strong ? Theme.B(Color.FromArgb((byte)(t.IsDark ? 62 : 42), c.R, c.G, c.B)) : t.HoverB; ChosenInk = full ? t.KnobB : t.InkB; }
        public void Redraw() { foreach (var r in _rows) { r.InvalidateMeasure(); r.InvalidateVisual(); } }
        internal void Live(FileRow r, bool on) { if (on) _rows.Add(r); else _rows.Remove(r); }

        // ---- content
        /// What is already there keeps its icon, and the choice and the place in the list stay.
        public void Put(List<FileEntry> items, string note = null)
        {
            var was = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase); foreach (var i in Items) was[i.Path] = i; var same = items.Count == Items.Count;
            for (var n = 0; n < items.Count; n++) { FileEntry o; if (!was.TryGetValue(items[n].Path, out o)) { same = false; continue; } var i = items[n]; if (o.Changed == i.Changed && o.Bytes == i.Bytes && o.Name == i.Name && o.Where == i.Where) items[n] = o; else { i.Icon = o.Icon; same = false; } if (same && !ReferenceEquals(items[n], Items[n])) same = false; }
            _note.Text = note ?? ""; if (same && Box.ItemsSource != null) return;
            var chosen = new HashSet<string>(Chosen.Select(c => c.Path), StringComparer.OrdinalIgnoreCase); var at = Scroll?.VerticalOffset ?? 0; var focused = Box.IsKeyboardFocusWithin && _name == null; _quiet = true; Items = items; Box.ItemsSource = items; foreach (var i in items) if (chosen.Contains(i.Path)) Box.SelectedItems.Add(i); _quiet = false;
            if (at > 0) { Box.UpdateLayout(); Scroll?.ScrollToVerticalOffset(at); } if (focused) Focus_(); if (chosen.Count != Box.SelectedItems.Count) Picked?.Invoke();
        }
        public void Clear(string note = null) { _quiet = true; Items = new List<FileEntry>(); Box.ItemsSource = Items; _quiet = false; _note.Text = note ?? ""; Scroll?.ScrollToTop(); }
        bool _quiet; public List<FileEntry> Chosen => Box.SelectedItems.Cast<FileEntry>().OrderBy(i => Items.IndexOf(i)).ToList();
        public FileEntry One => Box.SelectedItems.Count == 1 ? (FileEntry)Box.SelectedItem : null;
        public bool Choose(IEnumerable<string> paths, bool show = true)
        {
            var set = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase); var hit = Items.Where(i => set.Contains(i.Path)).ToList(); _quiet = true; Box.SelectedItems.Clear(); foreach (var i in hit) Box.SelectedItems.Add(i); _quiet = false; if (hit.Count == 0) { Picked?.Invoke(); return false; }
            if (show) Box.ScrollIntoView(hit[0]); Picked?.Invoke(); return true;
        }
        public void Focus_()
        {
            if (Box.Items.Count == 0) { Box.Focus(); return; } var i = Box.SelectedItem ?? Box.Items[0]; Box.ScrollIntoView(i); Box.UpdateLayout(); var c = Box.ItemContainerGenerator.ContainerFromItem(i) as ListBoxItem; if (c != null) c.Focus(); else Box.Focus();
        }

        // ---- the parts of a row
        internal struct Cell { public string By, Text; public double X, W; public bool Right; }
        internal List<Cell> Cells(double w)
        {
            var l = new List<Cell>(); if (Look == ListLook.Column) { l.Add(new Cell { By = "name", X = 0, W = w }); return l; } double k = Math.Max(1, Ui.Pt(13) / 13), size = 84 * k, when = 158 * k, kind = 96 * k, gap = 12; var results = Look == ListLook.Results;
            var right = w; if (w > 300) { l.Insert(0, new Cell { By = "size", Text = "Size", X = right - size, W = size, Right = true }); right -= size + gap; } if (!results && w > 640) { l.Insert(0, new Cell { By = "kind", Text = "Kind", X = right - kind, W = kind }); right -= kind + gap; } if (w > 460) { l.Insert(0, new Cell { By = "changed", Text = "Changed", X = right - when, W = when }); right -= when + gap; }
            if (results) { var where = Math.Round(right * .42); l.Insert(0, new Cell { By = "where", Text = "Folder", X = right - where, W = where }); right -= where + gap; } l.Insert(0, new Cell { By = "name", Text = "Name", X = 0, W = right }); return l;
        }

        // ---- mouse and keyboard
        Point _from; FileEntry _press, _later; bool _band; Border _box; List<FileEntry> _before; FileEntry _target; long _typed; internal static Func<IList<string>, DataObject> Drag = FileActions.DragData;
        static ListBoxItem ItemAt(object o) { var d = o as DependencyObject; while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : null; return d as ListBoxItem; }
        bool OnBar(object o) { var d = o as DependencyObject; while (d is Visual && d != Box) { if (d is ScrollBar) return true; d = VisualTreeHelper.GetParent(d); } return false; }
        void Input()
        {
            Resources["Ring"] = Brushes.Transparent; Box.PreviewKeyDown += (s, e) => Resources["Ring"] = Theme.Current.AccentB; Box.PreviewMouseDown += (s, e) => Resources["Ring"] = Brushes.Transparent; Box.SelectionChanged += (s, e) => { if (!_quiet) Picked?.Invoke(); }; Box.GotKeyboardFocus += (s, e) => Touched?.Invoke();
            Box.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (OnBar(e.OriginalSource)) return; EndName(true); Touched?.Invoke(); _from = e.GetPosition(Box); _later = null; var c = ItemAt(e.OriginalSource); var f = _press = c?.DataContext as FileEntry;
                if (f == null) { if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0) Box.SelectedItems.Clear(); _before = Chosen; Box.Focus(); _band = Look != ListLook.Column; Box.CaptureMouse(); e.Handled = true; return; }
                if (e.ClickCount == 2) { e.Handled = true; _press = null; Opened?.Invoke(f); return; }
                // A press on one of several chosen files may be the start of a drag, so the others stay chosen until the button is up.
                if (c.IsSelected && Keyboard.Modifiers == ModifierKeys.None) { _later = f; c.Focus(); e.Handled = true; }
            };
            Box.PreviewMouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) { _press = null; return; } var p = e.GetPosition(Box); var d = p - _from; var far = Math.Abs(d.X) >= SystemParameters.MinimumHorizontalDragDistance + 2 || Math.Abs(d.Y) >= SystemParameters.MinimumVerticalDragDistance + 2; if (_band && (_box != null || far)) { Band(p); return; } if (_press == null || !far) { if (_press != null) e.Handled = true; return; }
                var paths = Chosen.Where(f => !f.Foreign).Select(f => f.Path).ToList(); _press = _later = null; e.Handled = true; Box.ReleaseMouseCapture(); if (paths.Count == 0) return;
                try { DragDrop.DoDragDrop(Box, Drag(paths), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); } catch (Exception x) { Log.Write("files: drag failed: " + x.GetType().Name); }
            };
            Box.PreviewMouseLeftButtonUp += (s, e) => { if (_band || Box.IsMouseCaptured && _press == null) { _band = false; if (_box != null) { _over.Children.Remove(_box); _box = null; } Box.ReleaseMouseCapture(); } if (_later != null) { var f = _later; _later = null; if (Box.SelectedItems.Count > 1) { _quiet = true; Box.SelectedItems.Clear(); _quiet = false; Box.SelectedItem = f; } else Picked?.Invoke(); } _press = null; };
            Box.PreviewMouseRightButtonDown += (s, e) => { if (OnBar(e.OriginalSource)) return; EndName(true); Touched?.Invoke(); var c = ItemAt(e.OriginalSource); e.Handled = true; if (c == null) { Box.SelectedItems.Clear(); Box.Focus(); } else { if (!c.IsSelected) { _quiet = true; Box.SelectedItems.Clear(); _quiet = false; c.IsSelected = true; } c.Focus(); } };
            Box.PreviewMouseRightButtonUp += (s, e) => { if (OnBar(e.OriginalSource)) return; e.Handled = true; Menu?.Invoke(Box.PointToScreen(e.GetPosition(Box))); };
            Box.PreviewTextInput += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Text)) _typed = Environment.TickCount; };
            Box.DragOver += (s, e) => { e.Handled = true; e.Effects = Effect(e); }; Box.DragLeave += (s, e) => Aim(null); Box.Drop += (s, e) => { e.Handled = true; var how = Effect(e); var to = _target?.Path ?? Folder; Aim(null); if (how != DragDropEffects.None && to != null) Dropped?.Invoke(e.Data, to, how); };
        }
        /// Typing a name: a space then belongs to the name.
        public bool Typing => Environment.TickCount - _typed < 900 && _typed != 0; public bool Naming => _name != null;
        DragDropEffects Effect(DragEventArgs e)
        {
            var f = ItemAt(e.OriginalSource)?.DataContext as FileEntry; if (f != null && (!f.Folder || f.Foreign || Chosen.Contains(f) && Mouse.LeftButton == MouseButtonState.Pressed && Box.IsKeyboardFocusWithin)) f = null; var to = f?.Path ?? Folder; var how = to == null ? DragDropEffects.None : e.AllowedEffects & FileActions.EffectFor(e.Data, to, e.KeyStates); Aim(how == DragDropEffects.None ? null : f);
            // Near the edge the list moves on.
            var y = e.GetPosition(Box).Y; if (y < 24) Scroll?.ScrollToVerticalOffset(Scroll.VerticalOffset - 12); else if (y > Box.ActualHeight - 24) Scroll?.ScrollToVerticalOffset(Scroll.VerticalOffset + 12); return how;
        }
        void Aim(FileEntry f) { if (_target == f) return; _target = f; foreach (var r in _rows) r.InvalidateVisual(); }
        internal bool IsTarget(FileEntry f) => f != null && f == _target;
        void Band(Point p)
        {
            var t = Theme.Current; if (_box == null) { var c = t.Accent; _box = new Border { Background = Theme.B(Color.FromArgb(40, c.R, c.G, c.B)), BorderBrush = t.AccentB, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3) }; _over.Children.Add(_box); }
            p = new Point(Math.Max(0, Math.Min(Box.ActualWidth, p.X)), Math.Max(0, Math.Min(Box.ActualHeight, p.Y))); var r = new Rect(_from, p); Canvas.SetLeft(_box, r.X); Canvas.SetTop(_box, r.Y); _box.Width = r.Width; _box.Height = r.Height; var off = Scroll?.VerticalOffset ?? 0; r.Offset(-8, off); var hit = new HashSet<FileEntry>(_before);
            if (Look == ListLook.Tiles) { var g = Panel; if (g != null) for (var i = 0; i < Items.Count; i++) if (g.Where(i).IntersectsWith(r)) hit.Add(Items[i]); } else for (var i = Math.Max(0, (int)(r.Top / RowH)); i < Items.Count && i * RowH < r.Bottom; i++) hit.Add(Items[i]);
            _quiet = true; foreach (var f in Chosen) if (!hit.Contains(f)) Box.SelectedItems.Remove(f); foreach (var f in hit) if (!Box.SelectedItems.Contains(f)) Box.SelectedItems.Add(f); _quiet = false; Picked?.Invoke();
        }

        // ---- a new name, typed in place
        TextBox _name; FileEntry _named; internal TextBox NameForTest => _name;
        public void Rename(FileEntry f)
        {
            if (f == null || f.Foreign || f.Kind == "Drive") return; EndName(false); Box.ScrollIntoView(f); Box.UpdateLayout(); var c = Box.ItemContainerGenerator.ContainerFromItem(f) as ListBoxItem; if (c == null) return; var at = c.TranslatePoint(new Point(), this); var tile = Look == ListLook.Tiles; var full = System.IO.Path.GetFileName(f.Path);
            var w = tile ? c.ActualWidth - 8 : Math.Max(120, Cells(c.ActualWidth - 24)[0].W - 26); _named = f; _name = new TextBox { Text = full, Width = w, Height = 28, FontSize = Ui.Pt(tile ? 13 : 14), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(5, 0, 5, 0), BorderThickness = new Thickness(1.5), MaxLength = 240 };
            _name.SetResourceReference(Control.BackgroundProperty, "Solid"); _name.SetResourceReference(Control.ForegroundProperty, "Ink"); _name.SetResourceReference(TextBoxBase.CaretBrushProperty, "Ink"); _name.SetResourceReference(Control.BorderBrushProperty, "Accent"); AutomationProperties.SetName(_name, "New name");
            Canvas.SetLeft(_name, at.X + (tile ? 4 : 36)); Canvas.SetTop(_name, tile ? at.Y + c.ActualHeight - 33 : at.Y + (c.ActualHeight - 28) / 2); _over.IsHitTestVisible = true; _over.Children.Add(_name); _name.Focus(); var dot = f.Folder ? -1 : full.LastIndexOf('.'); _name.Select(0, dot > 0 ? dot : full.Length);
            _name.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; EndName(true); Focus_(); } else if (e.Key == Key.Escape) { e.Handled = true; EndName(false); Focus_(); } }; _name.LostKeyboardFocus += (s, e) => { if (s == _name) EndName(true); }; if (Scroll != null) Scroll.ScrollChanged += Moved;
        }
        void Moved(object s, ScrollChangedEventArgs e) { if (e.VerticalChange != 0) EndName(true); }
        void EndName(bool keep) { var b = _name; if (b == null) return; var f = _named; _name = null; _named = null; if (Scroll != null) Scroll.ScrollChanged -= Moved; _over.Children.Remove(b); _over.IsHitTestVisible = false; var to = b.Text.Trim(); if (keep && to.Length > 0 && to != System.IO.Path.GetFileName(f.Path)) Renamed?.Invoke(f, to); }
    }

    /// Draws one file. Text and icon are painted directly, so long lists scroll smoothly.
    internal sealed class FileRow : FrameworkElement
    {
        public static readonly DependencyProperty ChosenProperty = DependencyProperty.Register("Chosen", typeof(bool), typeof(FileRow), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        FileList List => (FileList)GetValue(FileList.OwnerProperty); FileEntry _f;
        public FileRow() { IsHitTestVisible = true; UseLayoutRounding = true; DataContextChanged += (s, e) => { if (_f != null) _f.PropertyChanged -= Icon; _f = DataContext as FileEntry; if (_f != null && IsLoaded) _f.PropertyChanged += Icon; InvalidateVisual(); }; Loaded += (s, e) => { List?.Live(this, true); if (_f != null) { _f.PropertyChanged -= Icon; _f.PropertyChanged += Icon; } }; Unloaded += (s, e) => { List?.Live(this, false); if (_f != null) _f.PropertyChanged -= Icon; }; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); }
        void Icon(object s, System.ComponentModel.PropertyChangedEventArgs e) => InvalidateVisual();
        protected override Size MeasureOverride(Size a) { var l = List; if (l != null && l.Look == ListLook.Tiles) return new Size(l.TileW - 12, l.TileH - 12); return new Size(double.IsInfinity(a.Width) ? 100 : a.Width, FileList.RowH - 2); }
        static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        FormattedText Text(string s, double size, Brush b, double w) => new FormattedText(s ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, Ui.Pt(size), b, null, TextFormattingMode.Ideal, VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = Math.Max(1, w), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, h = ActualHeight; d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); var l = List; var f = _f; if (l == null || f == null || w < 20) return; var t = Theme.Current; var on = (bool)GetValue(ChosenProperty); Brush ink = on ? l.ChosenInk : t.InkB, sub = on && l.ChosenInk != t.InkB ? l.ChosenInk : t.SubB; var k = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var dim = f.Hidden || FileActions.Cut.Contains(f.Path); if (dim) d.PushOpacity(.5);
            if (l.Look == ListLook.Tiles)
            {
                var pic = new Rect(6, 6, w - 12, h - 38); FileIcons.Want(f, (int)Math.Round(Math.Max(pic.Width, 64) * k), true, Dispatcher);
                if (f.HasPicture && f.Icon != null) { d.PushClip(Squircle.Shape(pic, 7)); double iw = f.Icon.Width, ih = f.Icon.Height, z = iw >= ih ? Math.Max(pic.Width / iw, pic.Height / ih) : Math.Min(pic.Width / iw, pic.Height / ih); if (iw < ih) d.DrawRectangle(t.HoverB, null, pic); d.DrawImage(f.Icon, new Rect(pic.X + (pic.Width - iw * z) / 2, pic.Y + (pic.Height - ih * z) / 2, iw * z, ih * z)); d.Pop(); }
                else if (f.Icon != null) { var s = Math.Min(72, pic.Height * .8); Draw(d, f.Icon, new Rect(pic.X + (pic.Width - s) / 2, pic.Y + (pic.Height - s) / 2, s, s)); }
                var n = Text(f.Name, 13, ink, w - 16); d.DrawText(n, new Point(f.HasPicture ? 8 : Math.Max(8, (w - n.Width) / 2), h - 26));
            }
            else
            {
                const double pad = 11, size = 22; FileIcons.Want(f, (int)Math.Round(32 * k), true, Dispatcher); if (f.Icon != null) { var at = new Rect(pad, (h - size) / 2, size, size); if (f.HasPicture) { d.PushClip(Squircle.Shape(at, 4)); double iw = f.Icon.Width, ih = f.Icon.Height, z = Math.Max(size / iw, size / ih); d.DrawImage(f.Icon, new Rect(at.X + (size - iw * z) / 2, at.Y + (size - ih * z) / 2, iw * z, ih * z)); d.Pop(); } else Draw(d, f.Icon, at); }
                foreach (var c in l.Cells(w - 2 * pad))
                {
                    if (c.By == "name") { var arrow = l.Look == ListLook.Column && f.Folder && !f.Foreign; var n = Text(f.Name, 14, ink, c.W - 32 - (arrow ? 20 : 0)); if (l.Match.Length > 0) foreach (var word in l.Match.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) { var hit = f.Name.IndexOf(word, StringComparison.CurrentCultureIgnoreCase); if (hit < 0 || hit + word.Length > f.Name.Length) continue; n.SetFontWeight(FontWeights.SemiBold, hit, word.Length); n.SetForegroundBrush(on ? ink : t.AccentB, hit, word.Length); } d.DrawText(n, new Point(pad + 32, (h - n.Height) / 2)); if (arrow) { var p = new Pen(sub, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; double x = w - pad - 8, y = h / 2; d.DrawLine(p, new Point(x, y - 4), new Point(x + 4, y)); d.DrawLine(p, new Point(x + 4, y), new Point(x, y + 4)); } continue; }
                    var s = Text(c.By == "changed" ? f.When : c.By == "kind" ? f.Kind : c.By == "where" ? f.Where : f.Size, 13, sub, c.W); if (c.Right) s.TextAlignment = TextAlignment.Right; d.DrawText(s, new Point(pad + c.X, (h - s.Height) / 2));
                }
            }
            if (dim) d.Pop(); if (l.IsTarget(f)) d.DrawSquircle(null, new Pen(t.AccentB, 2), new Rect(1, 1, w - 2, h - 2), 7);
        }
        static void Draw(DrawingContext d, ImageSource i, Rect r) { double k = Math.Min(r.Width / i.Width, r.Height / i.Height), w = i.Width * k, h = i.Height * k; d.DrawImage(i, new Rect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h)); }
    }

    /// Tiles of one size in rows; only those on the screen exist.
    internal sealed class TilePanel : VirtualizingPanel, IScrollInfo
    {
        FileList List => (FileList)GetValue(FileList.OwnerProperty); Size _view, _all; double _y; int Across => Math.Max(1, (int)(Math.Max(1, _view.Width) / List.TileW)); double Step => Math.Floor(_view.Width / Across); int Count => ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0;
        internal Rect Where(int i) => new Rect(i % Across * Step, i / Across * List.TileH, Step, List.TileH);
        protected override Size MeasureOverride(Size a)
        {
            var seen = InternalChildren; var gen = ItemContainerGenerator; _view = new Size(a.Width, double.IsInfinity(a.Height) ? 600 : a.Height); var n = Count; _all = new Size(_view.Width, Math.Ceiling(n / (double)Across) * List.TileH); _y = Math.Max(0, Math.Min(_y, _all.Height - _view.Height)); ScrollOwner?.InvalidateScrollInfo(); if (n == 0) { if (seen.Count > 0) RemoveInternalChildRange(0, seen.Count); return a; }
            int first = Math.Max(0, (int)(_y / List.TileH)) * Across, last = Math.Min(n - 1, ((int)((_y + _view.Height) / List.TileH) + 1) * Across - 1); var pos = gen.GeneratorPositionFromIndex(first); var at = pos.Offset == 0 ? pos.Index : pos.Index + 1;
            using (gen.StartAt(pos, GeneratorDirection.Forward, true)) for (var i = first; i <= last; i++, at++) { bool made; var c = (UIElement)gen.GenerateNext(out made); if (made) { if (at >= seen.Count) AddInternalChild(c); else InsertInternalChild(at, c); gen.PrepareItemContainer(c); } c.Measure(new Size(Step, List.TileH)); }
            for (var i = seen.Count - 1; i >= 0; i--) { var g = new GeneratorPosition(i, 0); var ix = gen.IndexFromGeneratorPosition(g); if (ix < first || ix > last) { if (((FrameworkElement)seen[i]).IsKeyboardFocusWithin) continue; gen.Remove(g, 1); RemoveInternalChildRange(i, 1); } } return a;
        }
        protected override Size ArrangeOverride(Size a) { for (var i = 0; i < InternalChildren.Count; i++) { var ix = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0)); if (ix < 0) continue; var r = Where(ix); r.Offset(0, -_y); r.Inflate(-4, -4); InternalChildren[i].Arrange(r); } return a; }
        protected override void OnItemsChanged(object s, ItemsChangedEventArgs e) { if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove || e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Replace) RemoveInternalChildRange(e.Position.Index, e.ItemUICount); InvalidateMeasure(); }
        protected override void BringIndexIntoView(int i) { double top = i / Across * List.TileH; if (top < _y) SetVerticalOffset(top); else if (top + List.TileH > _y + _view.Height) SetVerticalOffset(top + List.TileH - _view.Height); UpdateLayout(); }
        public bool CanVerticallyScroll { get; set; } public bool CanHorizontallyScroll { get; set; } public double ExtentWidth => _all.Width; public double ExtentHeight => _all.Height; public double ViewportWidth => _view.Width; public double ViewportHeight => _view.Height; public double HorizontalOffset => 0; public double VerticalOffset => _y; public ScrollViewer ScrollOwner { get; set; }
        public void SetVerticalOffset(double y) { y = Math.Max(0, Math.Min(y, _all.Height - _view.Height)); if (y == _y) return; _y = y; ScrollOwner?.InvalidateScrollInfo(); InvalidateMeasure(); } public void SetHorizontalOffset(double x) { }
        public void LineUp() => SetVerticalOffset(_y - 48); public void LineDown() => SetVerticalOffset(_y + 48); public void PageUp() => SetVerticalOffset(_y - _view.Height); public void PageDown() => SetVerticalOffset(_y + _view.Height); public void MouseWheelUp() => SetVerticalOffset(_y - 96); public void MouseWheelDown() => SetVerticalOffset(_y + 96); public void LineLeft() { } public void LineRight() { } public void PageLeft() { } public void PageRight() { } public void MouseWheelLeft() { } public void MouseWheelRight() { }
        public Rect MakeVisible(Visual v, Rect r) { for (var i = 0; i < InternalChildren.Count; i++) if (InternalChildren[i] == v || InternalChildren[i].IsAncestorOf(v)) { var ix = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0)); if (ix >= 0) { var w = Where(ix); if (w.Top < _y) SetVerticalOffset(w.Top); else if (w.Bottom > _y + _view.Height) SetVerticalOffset(w.Bottom - _view.Height); } break; } return r; }
    }
}
