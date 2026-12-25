using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Shows one folder: as columns with a preview, as a list, as pictures, or what a search found.
    internal sealed class FilePane : DockPanel
    {
        sealed class Column { public FileList List; public FolderReader Reader; public Border Frame; public List<string> Want; public string Naming; public bool First; }
        const double ColumnW = 240; readonly List<Column> _cols = new List<Column>(); readonly StackPanel _row = new StackPanel { Orientation = Orientation.Horizontal }; readonly ScrollViewer _side; readonly Border _head = new Border { Height = 32, BorderThickness = new Thickness(0, 0, 0, 1) }; readonly FilePreview _preview = new FilePreview(); readonly Border _previewFrame;
        readonly Grid _body = new Grid(); readonly List<string> _back = new List<string>(), _ahead = new List<string>(); readonly DispatcherTimer _late; List<FileEntry> _found; string _sort, _group = "All"; bool _down, _moving; int _ask;
        public string Folder { get; private set; } public bool Home => Places_.IsStart(Folder) && Text.Length == 0; bool Cols => View == "columns" && Text.Length == 0 && !Home;
        /// False where there is no room for a preview: two folders side by side.
        public bool Side = true; readonly HomeTiles _tiles = new HomeTiles(); public event Action<FileEntry, Point> PlaceMenu; public string View { get; private set; } = "list"; public string Text { get; private set; } = ""; public bool Everywhere { get; private set; } = true; public string Group => _group;
        public FileList Active { get; private set; }
        /// Went: another folder or view. Picked: another choice or content.
        public event Action Went, Picked; public event Action<FileEntry> Opened; public event Action<Point> Menu; public event Action<FileEntry, string> Renamed; public event Action<IDataObject, string, DragDropEffects> Dropped; public event Action Touched;
        public FilePreview Preview => _preview; internal Func<string, string> RootOf = p => Path.GetPathRoot(p);

        public FilePane()
        {
            LastChildFill = true; _sort = FilesState.Now.Sort; _down = FilesState.Now.Down; _side = (ScrollViewer)System.Windows.Markup.XamlReader.Parse("<ScrollViewer xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Focusable='False' HorizontalScrollBarVisibility='Auto' VerticalScrollBarVisibility='Disabled'>" + FileList.Bars + "</ScrollViewer>"); _side.Content = _row;
            _previewFrame = new Border { Child = _preview }; SetDock(_head, Dock.Top); _head.SetResourceReference(Border.BorderBrushProperty, "Line"); Children.Add(_body); _previewFrame.SetResourceReference(Border.BorderBrushProperty, "Line"); _tiles.Chosen += f => Go(f.Path); _tiles.Menu += (f, p) => PlaceMenu?.Invoke(f, p); _tiles.Dropped += (d, to, how) => Dropped?.Invoke(d, to, how); _late = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) }; _late.Tick += (s, e) => { _late.Stop(); Ask(); }; SizeChanged += (s, e) => Widths();
        }
        // ---- going somewhere
        public void Go(string folder, string select = null, bool remember = true)
        {
            if (string.IsNullOrEmpty(folder)) return; if (!Places_.IsStart(folder)) try { folder = Path.GetFullPath(folder); } catch (Exception) { return; } if (Text.Length > 0) { Text = ""; _found = null; }
            if (remember && Folder != null && !Places_.Same(folder, Folder)) { _back.Add(Folder); if (_back.Count > 100) _back.RemoveAt(0); _ahead.Clear(); } Folder = folder; Usual(); Lay(select == null ? null : new List<string> { select }); Went?.Invoke();
        }
        public bool CanBack => _back.Count > 0; public bool CanAhead => _ahead.Count > 0; public string Above => Folder == null || Places_.IsStart(Folder) ? null : (Folder.TrimEnd('\\').Length == 2 ? null : Path.GetDirectoryName(Folder.TrimEnd('\\'))) ?? Places_.Start;
        void Usual() { _sort = Places_.IsStart(Folder) ? "" : FilesState.Now.Sort; _down = _sort != "" && FilesState.Now.Down; }
        static void Loose(FrameworkElement e) { if (e.Parent is Panel p) p.Children.Remove(e); else if (e.Parent is Decorator d) d.Child = null; }
        public void Back() { if (Text.Length > 0) { Find("", Everywhere); return; } if (!CanBack) return; var from = Folder; var to = _back[_back.Count - 1]; _back.RemoveAt(_back.Count - 1); _ahead.Add(from); Go(to, Places_.Inside(from, to) ? Places_.Chain(from, to).Skip(1).FirstOrDefault() : null, false); }
        public void Ahead() { if (!CanAhead) return; var to = _ahead[_ahead.Count - 1]; _ahead.RemoveAt(_ahead.Count - 1); _back.Add(Folder); Go(to, null, false); }
        public void Up() { var a = Above; if (a != null) Go(a, Folder); }
        public void Show(string view) { if (View == view) return; var chosen = Chosen.Select(c => c.Path).ToList(); View = view; if (Folder != null) { Lay(chosen); Went?.Invoke(); } }

        // ---- lists
        void Drop() { foreach (var c in _cols) c.Reader?.Dispose(); _cols.Clear(); _row.Children.Clear(); }
        void Lay(List<string> want)
        {
            Drop(); _body.Children.Clear(); _side.Content = null; _side.Content = _row; Active = null; _preview.Show(null, 0); var columns = Cols; _head.Visibility = columns || !Home && View == "grid" && Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Loose(_side); Loose(_previewFrame); Loose(_head); Loose(_tiles);
            if (!columns)
            {
                var c = Add(Folder, Text.Length > 0 || Home ? ListLook.Results : View == "grid" ? ListLook.Tiles : ListLook.Details, want); c.First = true; var left = new DockPanel(); if (Home) { SetDock(_tiles, Dock.Top); left.Children.Add(_tiles); } SetDock(_head, Dock.Top); left.Children.Add(_head); left.Children.Add(c.List); c.List.SizeChanged += (s, e) => Heads();
                var two = new Grid(); two.ColumnDefinitions.Add(new ColumnDefinition()); two.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); two.Children.Add(left); Grid.SetColumn(_previewFrame, 1); two.Children.Add(_previewFrame); _body.Children.Add(two); Active = c.List; Strong(); Widths(); if (Home) Lately(); return;
            }
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.Children.Add(_side); Grid.SetColumn(_previewFrame, 1); g.Children.Add(_previewFrame); _body.Children.Add(g);
            var chain = Places_.Chain(Folder, RootOf(Folder)); for (var i = 0; i < chain.Count; i++) { var c = Add(chain[i], ListLook.Column, i + 1 < chain.Count ? new List<string> { chain[i + 1] } : want); c.First = i == chain.Count - 1; } Active = _cols[_cols.Count - 1].List; Strong(); Widths(); ToEnd();
        }
        Column Add(string folder, ListLook look, List<string> want)
        {
            var c = new Column { List = new FileList(look) { Folder = look == ListLook.Results ? null : folder }, Want = want }; AutomationProperties.SetName(c.List.Box, look == ListLook.Results ? "Search results" : Places_.NameOf(folder)); _cols.Add(c); var l = c.List; if (look == ListLook.Tiles) l.Size(TileWidth);
            l.Picked += () => OnPicked(c); l.Touched += () => { if (Active != l) { Active = l; Strong(); Picked?.Invoke(); } Touched?.Invoke(); }; l.Opened += f => Opened?.Invoke(f); l.Menu += p => Menu?.Invoke(p); l.Renamed += (f, n) => Renamed?.Invoke(f, n); l.Dropped += (d, to, how) => Dropped?.Invoke(d, to, how); l.Box.PreviewKeyDown += (s, e) => Key(c, e);
            if (look == ListLook.Column) { c.Frame = new Border { Child = l, Width = ColumnW, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(0, 6, 0, 0) }; c.Frame.SetResourceReference(Border.BorderBrushProperty, "Line"); _row.Children.Add(c.Frame); } else l.Margin = new Thickness(0, 6, 0, 0);
            if (look == ListLook.Results) return c; c.Reader = new FolderReader(); c.Reader.Came += (items, problem) => Came(c, items, problem); c.Reader.Open(folder); return c;
        }
        void Came(Column c, List<FileEntry> items, string problem)
        {
            if (!_cols.Contains(c)) return; items.Sort(new FileOrder(_sort, _down)); _moving = true; c.List.Put(items, problem ?? (items.Count == 0 ? "This folder is empty" : null)); _moving = false; var first = c.First;
            if (c.Want != null) { var w = c.Want; c.Want = null; var columns = c.List.Look == ListLook.Column; _moving = columns; c.List.Choose(w); _moving = false; if (c.List == Active) _preview.Show(c.List.Chosen, _previewFrame.ActualWidth); }
            if (c.Naming != null) { var n = items.FirstOrDefault(i => Places_.Same(i.Path, c.Naming)); c.Naming = null; if (n != null) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => c.List.Rename(n))); }
            // The keyboard goes to the new list, unless the user is typing somewhere.
            if (first) { c.First = false; if (c.List == Active && Window.GetWindow(this)?.IsActive == true && !(Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)) c.List.Focus_(); }
            Picked?.Invoke();
        }
        void OnPicked(Column c)
        {
            if (_moving) return; if (!Cols) _preview.Show(c.List.Chosen, _previewFrame.ActualWidth); else
            {
                var at = _cols.IndexOf(c); if (at < 0) return; var one = c.List.One; var into = one != null && one.Folder ? one.Path : null; var next = at + 1 < _cols.Count ? _cols[at + 1] : null;
                if (into == null || next == null || !Places_.Same(next.List.Folder, into))
                {
                    while (_cols.Count > at + 1) { var x = _cols[_cols.Count - 1]; x.Reader.Dispose(); _cols.RemoveAt(_cols.Count - 1); _row.Children.Remove(x.Frame); } if (into != null) Add(into, ListLook.Column, null);
                    var now = into ?? c.List.Folder; if (!Places_.Same(now, Folder)) { if (Folder != null) { _back.Add(Folder); _ahead.Clear(); } Folder = now; Went?.Invoke(); } Widths(); ToEnd();
                }
                var chosen = c.List.Chosen; _preview.Show(chosen, _previewFrame.ActualWidth);
            }
            if (c.List == Active || Active == null) Picked?.Invoke();
        }
        bool _front = true; /// False: another pane is in use, so the choice here is shown quietly.
        public bool Front { get => _front; set { if (_front == value) return; _front = value; Strong(); } }
        void Strong() { foreach (var c in _cols) c.List.Strong = _front && c.List == Active; }
        void ToEnd() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => _side.ScrollToRightEnd()));
        void Widths()
        {
            if (ActualWidth < 10) return; _tiles.MaxHeight = Math.Max(120, ActualHeight * .58); if (!Cols) { var room = Side && FilesState.Now.Preview && ActualWidth >= 640; _previewFrame.Visibility = room ? Visibility.Visible : Visibility.Collapsed; _previewFrame.Width = room ? Math.Round(Math.Min(380, ActualWidth * .32)) : 0; _previewFrame.BorderThickness = new Thickness(1, 0, 0, 0); return; }
            _previewFrame.Width = double.NaN; _previewFrame.BorderThickness = new Thickness(0); var w = _cols.Count * ColumnW; var preview = ActualWidth < ColumnW + 260 ? 0 : 280; _previewFrame.Visibility = preview == 0 ? Visibility.Collapsed : Visibility.Visible; _side.Width = Math.Min(w, ActualWidth - preview);
        }
        void Key(Column c, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None || !Cols || c.List.Naming) return; var at = _cols.IndexOf(c);
            if (e.Key == System.Windows.Input.Key.Right) { e.Handled = true; if (at + 1 < _cols.Count) { var n = _cols[at + 1]; Active = n.List; Strong(); if (n.List.One == null && n.List.Items.Count > 0) n.List.Box.SelectedIndex = 0; n.List.Focus_(); } else OnPicked(c); }
            else if (e.Key == System.Windows.Input.Key.Left) { e.Handled = true; if (at > 0) { var p = _cols[at - 1]; c.List.Choose(new string[0], false); Active = p.List; Strong(); p.List.Focus_(); OnPicked(p); } }
        }
        public void Into(FileEntry f) { if (Cols) { var at = _cols.FindIndex(c => Places_.Same(c.List.Folder, f.Path)); if (at >= 0) { var n = _cols[at]; Active = n.List; Strong(); if (n.List.Items.Count > 0 && n.List.One == null) n.List.Box.SelectedIndex = 0; n.List.Focus_(); return; } } Go(f.Path); }
        public List<FileEntry> Chosen => Active?.Chosen ?? new List<FileEntry>(); public int Count => (_cols.LastOrDefault(c => c.List == Active) ?? _cols.LastOrDefault())?.List.Items.Count ?? 0;
        public void Focus_() => Active?.Focus_();
        public void Reload() { if (Home) { Lately(); return; } foreach (var c in _cols) c.Reader?.Read(); }
        /// Chooses these as soon as they are there; naming: and lets the user type a name for the first.
        public void Expect(IEnumerable<string> paths, bool naming = false)
        {
            var l = paths.ToList(); if (l.Count == 0) return; var dir = Path.GetDirectoryName(l[0]); var c = _cols.LastOrDefault(x => Places_.Same(x.List.Folder, dir)); if (c == null) return; Active = c.List; Strong(); c.Want = l; if (naming) c.Naming = l[0]; c.Reader?.Read();
        }

        // ---- the home page
        int _homeAsk;
        void Lately()
        {
            var n = ++_homeAsk; var ui = Dispatcher; Task.Run(() =>
            {
                var files = new List<FileEntry>(); var often = new List<FileEntry>(); foreach (var p in Places_.Lately()) try { if (Directory.Exists(p)) often.Add(new FileEntry { Path = p, Name = Places_.NameOf(p), Folder = true }); else { var i = new FileInfo(p); if (!i.Exists) continue; var f = FileEntry.Of(i); f.Where = Places_.Short(i.DirectoryName); files.Add(f); } } catch (Exception) { }
                var drives = Places_.Drives(); ui.BeginInvoke(new Action(() =>
                {
                    if (n != _homeAsk || !Home || _cols.Count == 0) return; _tiles.Put(Places_.Pinned(), often, drives); var c = _cols[0]; if (_sort != "") files.Sort(new FileOrder(_sort, _down)); _moving = true; c.List.Put(files, files.Count == 0 ? "Files you open show up here" : null); _moving = false;
                    if (c.First) { c.First = false; if (Window.GetWindow(this)?.IsActive == true && !(Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)) c.List.Focus_(); } Picked?.Invoke();
                }));
            });
        }
        /// The preview was switched on or off.
        public void Room() => Widths();

        // ---- order
        public string Sort => _sort; public bool Down => _down;
        public void Order(string by) { if (_sort == by) _down = !_down; else { _sort = by; _down = by == "changed" || by == "size"; } if (by != "where" && !Home) { FilesState.Now.Sort = _sort; FilesState.Now.Down = _down; FilesState.Save(); } foreach (var c in _cols) { var l = c.List.Items.ToList(); l.Sort(new FileOrder(_sort, _down)); _moving = true; c.List.Put(l); _moving = false; } Heads(); }
        void Heads()
        {
            var l = _cols.Count == 1 ? _cols[0].List : null; if (l == null || _head.Visibility != Visibility.Visible) return; var can = new Canvas { Margin = new Thickness(19, 0, 19, 0) }; _head.Child = can;
            foreach (var c in l.Cells(Math.Max(100, l.ActualWidth - 40)))
            {
                var on = _sort == c.By && !(Text.Length > 0 && _sort == ""); var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = c.Right ? HorizontalAlignment.Right : HorizontalAlignment.Left }; row.Children.Add(SettingsLook.Text(c.Text, "Sub", 13)); if (on) { var a = SettingsLook.Icon(_down ? "m7 10 5 5 5-5" : "m7 14 5-5 5 5", 14, "Sub"); a.Margin = new Thickness(3, 1, 0, 0); row.Children.Add(a); }
                var b = new Button { Content = row, Height = 26, Width = c.W + (c.By == "name" ? 0 : 12), Padding = new Thickness(6, 0, 6, 0) }; SettingsLook.Button(b, 6, "Sort by " + c.Text.ToLower() + (on ? _down ? ", descending" : ", ascending" : "")); b.HorizontalContentAlignment = c.Right ? HorizontalAlignment.Right : HorizontalAlignment.Left; b.Focusable = false; var by = c.By; b.Click += (s, e) => Order(by); Canvas.SetLeft(b, c.X - 6); Canvas.SetTop(b, 2); can.Children.Add(b);
            }
        }
        double TileWidth => 120 + FilesState.Now.Tile * 2.2; public void Tiles() { foreach (var c in _cols) c.List.Size(TileWidth); }

        // ---- search
        public void Find(string text, bool everywhere)
        {
            text = (text ?? "").Trim(); if (text == Text && everywhere == Everywhere) return; var was = Text; Text = text; Everywhere = everywhere; if (text.Length == 0) { _late.Stop(); _ask++; _found = null; _group = "All"; Usual(); Lay(null); Went?.Invoke(); return; }
            if (was.Length == 0) { _sort = ""; _down = false; Lay(null); Went?.Invoke(); } _late.Stop(); _late.Start();
        }
        public void Only(string group) { _group = group; Results(); Went?.Invoke(); }
        async void Ask() { var n = ++_ask; List<FileHit> hits = null; try { hits = await FilesLink.Find(Text, Everywhere || Places_.IsStart(Folder) ? null : Folder, 500); } catch (Exception x) { Log.Write("files: search failed: " + x.GetType().Name); } if (n != _ask || Text.Length == 0) return; _found = (hits ?? new List<FileHit>()).Select(FileEntry.Of).ToList(); Results(); Details(_found, n); }
        void Results() { if (_found == null || _cols.Count == 0) return; var l = _found.Where(f => f.Is(_group)).ToList(); if (_sort != "") l.Sort(new FileOrder(_sort, _down)); _cols[0].List.Match = Text; _cols[0].List.Put(l, l.Count == 0 ? "Nothing found" : null); Picked?.Invoke(); }
        /// The finder knows names only; sizes are read afterwards.
        void Details(List<FileEntry> l, int n) { var ui = Dispatcher; Task.Run(() => { foreach (var f in l) { if (n != _ask) return; if (f.Folder) continue; try { var i = new FileInfo(f.Path); if (i.Exists) { f.Bytes = i.Length; if (f.Changed == DateTime.MinValue) f.Changed = i.LastWriteTime; f.Picture = FileEntry.Of(i).Picture; f.Asked = 0; } } catch (Exception) { } } ui.BeginInvoke(new Action(() => { if (n == _ask && _cols.Count > 0) _cols[0].List.Redraw(); })); }); }
        public void Colours() { foreach (var c in _cols) { c.List.Colours(); c.List.Redraw(); } _preview.Colours(); _tiles.Draw(); }
        public void Close() { _ask++; _late.Stop(); Drop(); _preview.Show(null, 0); }
    }

    /// The upper part of the home page: pinned and often used folders, and the drives.
    internal sealed class HomeTiles : UserControl
    {
        readonly StackPanel _all = new StackPanel { Margin = new Thickness(12, 4, 12, 0) }; List<FileEntry> _pins = new List<FileEntry>(), _drives = new List<FileEntry>(); string _was; int _across; readonly TextBlock _recent;
        public event Action<FileEntry> Chosen; public event Action<FileEntry, Point> Menu; public event Action<IDataObject, string, DragDropEffects> Dropped;
        public HomeTiles() { Focusable = false; IsTabStop = false; var whole = new DockPanel(); _recent = SettingsLook.Text("Recent files", "Ink", 14, FontWeights.SemiBold); _recent.Margin = new Thickness(22, 12, 0, 6); DockPanel.SetDock(_recent, Dock.Bottom); whole.Children.Add(_recent); whole.Children.Add(SlimScroll.Around(_all)); Content = whole; SizeChanged += (s, e) => { if (Across != _across) Draw(); }; }
        int Across => Math.Max(1, (int)((ActualWidth - 24) / (158 * Math.Max(1, Ui.Pt(14) / 14))));
        public void Put(List<FileEntry> pins, List<FileEntry> often, List<FileEntry> drives) { _pins = pins.Concat(often.Where(o => !pins.Any(p => Places_.Same(p.Path, o.Path)))).ToList(); _drives = drives; var key = string.Join("|", _pins.Concat(_drives).Select(f => f.Path + f.Free)); if (key == _was) return; _was = key; Draw(); }
        public void Draw()
        {
            _across = Across; _all.Children.Clear(); if (_pins.Count + _drives.Count == 0) return; Head("Folders"); Grid_(_pins); Head("Drives"); Grid_(_drives);
        }
        void Head(string t) { var x = SettingsLook.Text(t, "Ink", 14, FontWeights.SemiBold); x.Margin = new Thickness(10, 12, 0, 6); _all.Children.Add(x); }
        void Grid_(List<FileEntry> l) { var g = new System.Windows.Controls.Primitives.UniformGrid { Columns = _across }; foreach (var f in l) g.Children.Add(Tile(f)); _all.Children.Add(g); }
        UIElement Tile(FileEntry f)
        {
            var drive = f.Used >= 0; var i = StartIcons.Picture(drive ? 32 : 24); var ui = Dispatcher; Task.Run(() => { var s = AppCatalog.GetFileIcon(f.Path, 64); ui.BeginInvoke(new Action(() => i.Source = s)); }); var row = new DockPanel(); DockPanel.SetDock(i, Dock.Left); row.Children.Add(i); var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) }; text.Children.Add(SettingsLook.Text(f.Name, "Ink")); if (drive) text.Children.Add(SettingsLook.Text(f.Free + " free", "Sub", 13)); row.Children.Add(text);
            var b = new Button { Content = row, Height = drive ? 54 : 40, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 4, 2), ToolTip = f.Path }; SettingsLook.Button(b, 9, f.Name + (drive ? ", " + f.Free + " free" : "")); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Click += (s, e) => Chosen?.Invoke(f); b.MouseRightButtonUp += (s, e) => { e.Handled = true; Menu?.Invoke(f, b.PointToScreen(e.GetPosition(b))); };
            b.AllowDrop = true; b.DragOver += (s, e) => { e.Handled = true; e.Effects = e.AllowedEffects & FileActions.EffectFor(e.Data, f.Path, e.KeyStates); if (e.Effects != DragDropEffects.None) b.SetResourceReference(BackgroundProperty, "Hover"); }; b.DragLeave += (s, e) => b.Background = Brushes.Transparent; b.Drop += (s, e) => { e.Handled = true; b.Background = Brushes.Transparent; Dropped?.Invoke(e.Data, f.Path, e.AllowedEffects & FileActions.EffectFor(e.Data, f.Path, e.KeyStates)); }; return b;
        }
    }

    /// What is chosen, large, with a few facts.
    internal sealed class FilePreview : UserControl
    {
        int _turn; List<FileEntry> _now; double _w; public event Action<FileEntry> Open, Phone, CopyPath; public bool PhoneOn; readonly DispatcherTimer _wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        public FilePreview() { Focusable = false; IsTabStop = false; _wait.Tick += (s, e) => { _wait.Stop(); Draw(); }; SizeChanged += (s, e) => { if (_now != null && Math.Abs(e.NewSize.Width - _w) > 1) { _w = e.NewSize.Width; if (!_wait.IsEnabled) _wait.Start(); } }; }
        /// Waits a moment, so that holding an arrow key does not read every file it passes.
        public void Show(List<FileEntry> l, double w) { _turn++; _now = l == null || l.Count == 0 ? null : l; if (w > 0) _w = w; _wait.Stop(); if (_now == null) Content = Hint(); else _wait.Start(); }
        static UIElement Hint() { var t = Ui.Text("Choose a file to see it here", Theme.Current.SubB); t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; t.TextWrapping = TextWrapping.Wrap; t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(24); return t; }
        public void Colours() { if (_now != null) Draw(); else Content = Hint(); }
        async void Draw()
        {
            var l = _now; if (l == null) return; var turn = ++_turn; var t = Theme.Current; var f = l[0]; double w = Math.Max(120, _w - 48), k = VisualTreeHelper.GetDpi(this).DpiScaleX; var all = new StackPanel { Margin = new Thickness(24, 22, 24, 22) };
            if (l.Count > 1) { var bytes = l.Sum(x => Math.Max(0, x.Bytes)); all.Children.Add(Ui.Text(l.Count.ToString("N0") + " items", t.InkB, 18, FontWeights.SemiBold)); if (bytes > 0) { var s = Ui.Text(LookFile.Size(bytes) + (l.Any(x => x.Folder) ? " without the folders" : ""), t.SubB); s.Margin = new Thickness(0, 4, 0, 0); all.Children.Add(s); } Content = all; return; }
            if (f.Foreign) { Content = null; return; } var most = (int)(Math.Max(w, 320) * k); var look = await Task.Run(() => LookFile.Read(f.Path, most)); if (turn != _turn) return; ImageSource pic = look.Picture; if (pic == null && f.Picture) { pic = await Task.Run(() => { try { return AppCatalog.OnIconThread(() => FolderPopup.Thumbnail(f.Path, most)); } catch (Exception) { return null; } }); if (turn != _turn) return; }
            var high = Math.Max(140, Math.Min(ActualHeight * .5, 420));
            if (pic != null) { var i = new Image { Source = pic, Stretch = Stretch.Uniform, MaxHeight = high, MaxWidth = w, StretchDirection = StretchDirection.DownOnly }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); i.SizeChanged += (s, e) => i.Clip = new RectangleGeometry(new Rect(e.NewSize), 10, 10); all.Children.Add(i); }
            else if (look.Kind == LookKind.Text) { var x = new TextBlock { Text = look.Text.Length > 6000 ? look.Text.Substring(0, 6000) : look.Text, TextWrapping = TextWrapping.Wrap, Foreground = t.InkB, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = Ui.Pt(12) }; all.Children.Add(new Border { Background = t.HoverB, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12), MaxHeight = high, Child = x, ClipToBounds = true }); }
            else { var i = StartIcons.Picture(96); i.HorizontalAlignment = HorizontalAlignment.Left; i.Source = f.Icon; all.Children.Add(i); var px = (int)(96 * k); var ic = Task.Run(() => AppCatalog.GetFileIcon(f.Path, px)); ic.ContinueWith(x => Dispatcher.BeginInvoke(new Action(() => { if (x.Status == TaskStatus.RanToCompletion && x.Result != null) i.Source = x.Result; }))); }
            var name = Ui.Text(f.Name, t.InkB, 18, FontWeights.SemiBold); name.TextWrapping = TextWrapping.Wrap; name.MaxHeight = 76; name.Margin = new Thickness(0, 18, 0, 0); all.Children.Add(name); var sub = Ui.Text(f.Folder ? look.Info : f.Kind + (f.Bytes >= 0 ? ", " + f.Size : ""), t.SubB); sub.Margin = new Thickness(0, 2, 0, 14); all.Children.Add(sub);
            void Fact(string a, string b) { if (string.IsNullOrEmpty(b)) return; var r = new DockPanel { Margin = new Thickness(0, 3, 0, 3) }; var x = Ui.Text(a, t.SubB, 13); DockPanel.SetDock(x, Dock.Left); r.Children.Add(x); var y = Ui.Text(b, t.InkB, 13); y.TextAlignment = TextAlignment.Right; y.Margin = new Thickness(16, 0, 0, 0); r.Children.Add(y); all.Children.Add(r); }
            Fact("Changed", f.When); if (look.Picture != null) Fact("Size in pixels", look.W.ToString("N0") + " × " + look.H.ToString("N0")); Fact("Folder", Places_.Short(Path.GetDirectoryName(f.Path))); if (f.Online) Fact("Stored", "Online only");
            var row = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) }; void Do(string text, Action<FileEntry> run, bool main = false) { var b = new PanelButton(9, text) { Height = 36, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 8, 8), Content = Ui.Text(text, main ? t.KnobB : t.InkB) }; Brush back = main ? t.AccentB : t.HoverB; b.Background = back; b.MouseEnter += (s, e) => b.Background = main ? back : t.LineB; b.MouseLeave += (s, e) => b.Background = back; b.Click += (s, e) => run(f); row.Children.Add(b); }
            Do("Open", x => Open?.Invoke(x), true); if (PhoneOn && !f.Folder) Do("Send to iPhone", x => Phone?.Invoke(x)); Do("Copy path", x => CopyPath?.Invoke(x)); all.Children.Add(row); Content = all;
        }
    }
}
