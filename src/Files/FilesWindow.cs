using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// A window of the file explorer. It runs in a process of its own (FilesApp), so it is an ordinary window with a frame of our own.
    /// Two layouts share everything but the head: "columns", and "sidebar" with tabs.
    public sealed class FilesWindow : Window
    {
        sealed class Tab { public FilePane Main, Second; public bool Two; public FilePane Now; }
        [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m); [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int L, R, T, B; } [DllImport("user32")] static extern IntPtr DefWindowProc(IntPtr h, int m, IntPtr w, IntPtr l);
        readonly List<Tab> _tabs = new List<Tab>(); Tab _tab; readonly Border _root = new Border(); readonly PlacesView _places; readonly ContentControl _bar = new ContentControl { Focusable = false }, _middle = new ContentControl { Focusable = false }, _strip = new ContentControl { Focusable = false }; readonly TextBlock _count, _free; readonly StackPanel _message = new StackPanel { Orientation = Orientation.Horizontal }; readonly FrameworkElement _sizeRow; TextBox _seek; QuickLook _look; readonly DispatcherTimer _quiet; string _layout; bool _phone, _typing; DockMenu _menu; static int _opened;
        FilePane P => _tab?.Now; bool Sidebar => _layout == "sidebar"; IntPtr Hwnd => new WindowInteropHelper(this).Handle; internal FilePane PaneForTest => P;
        /// Tests: what a file opens with.
        internal static Action<string> OpenFile = AppCatalog.Open;

        /// folder: null = the home page. select: a file in it to choose, or null.
        public FilesWindow(string folder, string select)
        {
            var st = FilesState.Now; Title = "Files"; MinWidth = 560; MinHeight = 380; WindowStyle = WindowStyle.SingleBorderWindow; Background = Brushes.Transparent; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = Ui.Pt(14); UseLayoutRounding = true; SnapsToDevicePixels = true; TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal); TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
            var by = _opened++ % 6 * 28; if (st.W > 0) { WindowStartupLocation = WindowStartupLocation.Manual; Width = st.W; Height = st.H; Left = Math.Max(SystemParameters.VirtualScreenLeft, Math.Min(st.X + by, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 200)); Top = Math.Max(SystemParameters.VirtualScreenTop, Math.Min(st.Y + by, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 200)); if (st.Max) WindowState = WindowState.Maximized; } else { WindowStartupLocation = WindowStartupLocation.CenterScreen; Width = 1220; Height = 752; }
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 54, GlassFrameThickness = new Thickness(-1), CornerRadius = new CornerRadius(0), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false });
            Paint(); _layout = Settings.Current.FilesLayout == "sidebar" ? "sidebar" : "columns"; if (st.Layout != _layout) { st.Layout = _layout; st.View = Sidebar ? "list" : "columns"; }
            _count = SettingsLook.Text("", "Sub", 13); _free = SettingsLook.Text("", "Sub", 13); var size = new VolumeSlider { Value = st.Tile, Width = 120, Height = 28, Margin = new Thickness(10, 0, 0, 0) }; AutomationProperties.SetName(size, "Size of the pictures"); size.ValueChanged += (s, e) => { FilesState.Now.Tile = size.Value; FilesState.Save(); foreach (var t in _tabs) { t.Main.Tiles(); t.Second?.Tiles(); } }; _sizeRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { SettingsLook.Text("Size", "Sub", 13), size } };
            _places = new PlacesView(); _places.Chosen += f => { if (f.Foreign) OpenFile(f.Path); else if (f.Glyph != null) SendPhone(P.Chosen); else P.Go(f.Path); }; _places.Dropped += (d, to, how) => Drop(d, to, how); _places.Menu += PlaceMenu;
            _quiet = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) }; _quiet.Tick += (s, e) => { _quiet.Stop(); _message.Children.Clear(); };
            Content = _root; NewTab(folder ?? Places_.Start, select); Build();
            Theme.Changed += OnTheme; Settings.Changed += OnSettings; FileActions.CutChanged += OnCut; FilesState.PinsChanged += Pins; StateChanged += (s, e) => Edge(); SizeChanged += (s, e) => { if (Tight != _tight) { _tight = Tight; Build(); } }; Activated += (s, e) => { _places.Load(); Phone(); if (P.Home) P.Reload(); }; Phone(); if (!st.Imported) FromWindows(false);
        }
        // ---- the window itself
        void Paint()
        {
            var t = Theme.Current; SettingsLook.Colours(Resources, t); Resources["Solid"] = t.IsDark ? Theme.B(Color.FromRgb(38, 45, 50)) : Brushes.White; Resources["Thumb"] = Theme.B(Color.FromArgb(90, t.Sub.R, t.Sub.G, t.Sub.B)); Resources["Chosen"] = t.HoverB; Foreground = t.InkB;
            var clear = Math.Max(0, Math.Min(100, Settings.Current.GlassClear)) / 100.0; var glass = SystemParameters.HighContrast ? 1 : t.IsDark ? .80 - .35 * clear : .78 - .35 * clear; var c = t.IsDark ? Color.FromRgb(20, 27, 32) : Color.FromRgb(238, 244, 246); c.A = (byte)(255 * glass); _root.Background = Theme.B(c); Dwm();
        }
        void Dwm() { var h = Hwnd; if (h == IntPtr.Zero) return; int dark = Theme.Current.IsDark ? 1 : 0, acrylic = 3, round = 2; Native.DwmSetWindowAttribute(h, 20, ref dark, 4); Native.DwmSetWindowAttribute(h, 33, ref round, 4); if (Native.DwmSetWindowAttribute(h, 38, ref acrylic, 4) != 0) { var c = ((SolidColorBrush)_root.Background).Color; c.A = 255; _root.Background = Theme.B(c); } }
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e); var s = HwndSource.FromHwnd(Hwnd); s.CompositionTarget.BackgroundColor = Colors.Transparent; s.AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) =>
            {
                // Without the system menu Windows draws no buttons of its own behind ours; WPF sets the style again now and then.
                // Windows turns the blur of a window behind others into a flat colour; ours stays glass.
                if (m == 0x7C && (int)w == -16) { Marshal.WriteInt32(l, 4, Marshal.ReadInt32(l, 4) & ~0x80000); return IntPtr.Zero; }
                if (m == 0x86) { done = true; DefWindowProc(h, m, new IntPtr(1), new IntPtr(-1)); return new IntPtr(1); } return IntPtr.Zero;
            }); Native.SetWindowLong(Hwnd, -16, Native.GetWindowLong(Hwnd, -16) & ~0x80000); var g = new MARGINS { L = -1, R = -1, T = -1, B = -1 }; DwmExtendFrameIntoClientArea(Hwnd, ref g); Dwm(); Edge();
        }
        /// A maximised window reaches a little over the edge of the screen; keep the content on it.
        void Edge() { _root.Padding = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0); Build(); }
        void OnTheme() { Paint(); foreach (var t in _tabs) { t.Main.Colours(); t.Second?.Colours(); } Build(); }
        void OnSettings() { var l = Settings.Current.FilesLayout == "sidebar" ? "sidebar" : "columns"; if (l == _layout) return; _layout = l; var st = FilesState.Now; st.Layout = l; st.View = Sidebar ? "list" : "columns"; FilesState.Save(); if (!Sidebar) while (_tabs.Count > 1) CloseTab(_tabs.First(t => t != _tab)); _tab.Two = false; _tab.Now = _tab.Main; P.Show(st.View); Build(); }
        void Pins() { _places.Load(); foreach (var t in _tabs) { if (t.Main.Home) t.Main.Reload(); if (t.Second?.Home == true) t.Second.Reload(); } } void OnCut() { foreach (var t in _tabs) { t.Main.Colours(); t.Second?.Colours(); } }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e); if (e.Cancel) return;
            // Windows' progress window belongs to this one: while something is copied, this one only hides and closes afterwards.
            if (FileActions.Running > 0) { e.Cancel = true; Hide(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) }; t.Tick += (s2, e2) => { if (FileActions.Running > 0) return; t.Stop(); Close(); }; t.Start(); return; }
            var r = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds; var s = FilesState.Now; if (!r.IsEmpty && r.Width > 0) { s.X = r.X; s.Y = r.Y; s.W = r.Width; s.H = r.Height; } s.Max = WindowState == WindowState.Maximized; s.Last = P?.Folder; FilesState.SaveNow();
        }
        protected override void OnClosed(EventArgs e) { Theme.Changed -= OnTheme; Settings.Changed -= OnSettings; FileActions.CutChanged -= OnCut; FilesState.PinsChanged -= Pins; _quiet.Stop(); _look?.Close(); foreach (var t in _tabs) { t.Main.Close(); t.Second?.Close(); } base.OnClosed(e); }

        // ---- tabs and panes
        /// Another folder, in a new tab or in place, when somebody asks for it while the window is open.
        public void Go(string folder, string select) { if (Sidebar) { NewTab(folder, select); Build(); } else P.Go(folder, select); Activate(); }
        FilePane Make(string folder, string select, string view)
        {
            var p = new FilePane { RootOf = f => Places_.RootOf(f, _places.Roots) }; p.Show(view); p.Went += () => { if (p == P) { _typing = false; Build(); Look(); } }; p.Picked += () => { if (p == P) { Count(); Look(); } }; p.Touched += () => { if (_tab.Now != p) { _tab.Now = p; Build(); } }; p.Opened += Open; p.Menu += Menu_; p.PlaceMenu += PlaceMenu; p.Dropped += Drop;
            p.Renamed += async (f, n) => { var bad = FileActions.NameProblem(n); if (bad != null) { Say(bad); return; } var to = await FileActions.Rename(f.Path, n, Hwnd); if (to != null && !p.Home) p.Expect(new[] { to }); else p.Reload(); }; p.Preview.Open += Open; p.Preview.Phone += f => SendPhone(new List<FileEntry> { f }); p.Preview.CopyPath += f => CopyPath(new List<FileEntry> { f }); p.Preview.PhoneOn = _phone; if (folder != null) p.Go(folder, select); return p;
        }
        void NewTab(string folder, string select) { var v = FilesState.Now.View ?? (Sidebar ? "list" : "columns"); var two = v == "two"; if (!Places_.IsStart(folder) && !Directory.Exists(folder)) folder = Places_.Start; var t = new Tab { Main = Make(folder, select, two ? "list" : v) }; t.Now = t.Main; _tabs.Add(t); _tab = t; if (two) Split(true); }
        void CloseTab(Tab t) { if (_tabs.Count == 1) { Close(); return; } var i = _tabs.IndexOf(t); _tabs.Remove(t); t.Main.Close(); t.Second?.Close(); if (_tab == t) _tab = _tabs[Math.Min(i, _tabs.Count - 1)]; Build(); }
        void Split(bool on) { _tab.Main.Side = !on; if (on) { if (_tab.Second == null) { _tab.Second = Make(_tab.Main.Folder, null, "list"); _tab.Second.Side = false; _tab.Second.Room(); } _tab.Main.Show("list"); _tab.Two = true; } else { _tab.Two = false; _tab.Now = _tab.Main; } _tab.Main.Room(); }
        void View(string v) { FilesState.Now.View = v; FilesState.Save(); Split(v == "two"); if (v != "two") _tab.Main.Show(v); Build(); P.Focus_(); }
        /// A narrow window: a shorter search field, and the places give their room to the files.
        bool Tight => ActualWidth > 0 && ActualWidth < 760; bool _tight;
        string ViewNow => _tab.Two ? "two" : P.View;

        // ---- head, tabs, footer
        const string BackIcon = "m15 5-7 7 7 7", AheadIcon = "m9 5 7 7-7 7", UpIcon = "M12 19V5M6 11l6-6 6 6", CloseIcon = "m6 6 12 12M18 6 6 18", ListIcon = "M4 7h16M4 12h16M4 17h16", GridIcon = "M5 5h5v5H5zM14 5h5v5h-5zM5 14h5v5H5zM14 14h5v5h-5z", ColumnsIcon = "M4 5h16v14H4zM9.500 5v14M14.500 5v14", TwoIcon = "M4 5h16v14H4zM12 5v14", SeekIcon = "M4 11a7 7 0 1 0 14 0a7 7 0 1 0 -14 0z M20 20l-4-4";
        static T Hit<T>(T e) where T : UIElement { WindowChrome.SetIsHitTestVisibleInChrome(e, true); return e; }
        Button Ico(string icon, string name, Action run, bool on = false, bool can = true) { var b = new Button { Width = 34, Height = 34, Content = SettingsLook.Icon(icon, 18, on ? "Ink" : "Sub"), ToolTip = name, IsEnabled = can, Opacity = can ? 1 : .4 }; SettingsLook.Button(b, 8, name); if (on) b.SetResourceReference(BackgroundProperty, "Hover"); b.Click += (s, e) => run(); return Hit(b); }
        void Build()
        {
            if (_tab == null || _count == null || _bar == null) return; var typing = _seek != null && _seek.IsKeyboardFocused; var caret = _seek?.CaretIndex ?? 0; Title = (P.Text.Length > 0 ? "Search" : Places_.NameOf(P.Folder)) + " - Files"; var head = WindowChrome.GetWindowChrome(this); if (head != null) head.CaptionHeight = Sidebar ? 48 : 54;
            if (_root.Child == null || (string)_root.Tag != _layout) Frame(); if (_places.Parent is Border beside) beside.Visibility = Tight ? Visibility.Collapsed : Visibility.Visible; _places.Mark(P.Text.Length > 0 ? null : P.Folder);
            var row = new DockPanel { Height = Sidebar ? 46 : 53, Margin = new Thickness(12, 0, Sidebar ? 14 : 8, 0) }; void Left(UIElement e) { DockPanel.SetDock(e, Dock.Left); row.Children.Add(e); } void Right(UIElement e) { DockPanel.SetDock(e, Dock.Right); row.Children.Add(e); }
            if (!Sidebar) Right(Caption()); var v = ViewNow; Left(Ico(BackIcon, "Back", P.Back, false, P.CanBack || P.Text.Length > 0)); Left(Ico(AheadIcon, "Forward", P.Ahead, false, P.CanAhead)); if (v != "two" && (Sidebar || v != "columns")) Left(Ico(UpIcon, "Folder above", P.Up, false, P.Above != null)); var seek = Seek(); Right(seek); var views = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }; views.Children.Add(Ico(ListIcon, "List", () => View("list"), v == "list")); views.Children.Add(Ico(GridIcon, "Pictures", () => View("grid"), v == "grid")); views.Children.Add(Ico(ColumnsIcon, "Columns", () => View("columns"), v == "columns")); views.Children.Add(Ico(TwoIcon, "Two folders", () => View("two"), v == "two")); if (P.Text.Length == 0) Right(views); if (v != "two" && (v != "columns" || P.Home || P.Text.Length > 0) && !Tight) { var side = Ico("M4 5h16v14H4zM15 5v14M17.500 9h.5M17.500 12h.5", FilesState.Now.Preview ? "Hide the preview (Alt+P)" : "Show the preview (Alt+P)", TogglePreview, FilesState.Now.Preview); side.VerticalAlignment = VerticalAlignment.Center; if (P.Text.Length > 0) side.Margin = new Thickness(0, 0, 10, 0); Right(side); }
            if (P.Text.Length > 0) { var t = SettingsLook.Text("Results for “" + P.Text + "”", "Ink", 14, FontWeights.SemiBold); t.Margin = new Thickness(8, 0, 8, 0); row.Children.Add(t); } else row.Children.Add(_typing ? PathBox() : v == "two" ? new Border() : Crumbs(P)); _tab.Main.Front = P == _tab.Main; if (_tab.Second != null) _tab.Second.Front = P == _tab.Second;
            _bar.Content = row; _strip.Content = Sidebar ? Strip() : null; Middle(); Count(); if (typing && _seek != null) { _seek.Focus(); _seek.CaretIndex = Math.Min(caret, _seek.Text.Length); }
        }
        void Frame()
        {
            _root.Child = null; foreach (var c in new FrameworkElement[] { _bar, _strip, _middle, _places, _count, _message, _free, _sizeRow }) { (c.Parent as Panel)?.Children.Remove(c); if (c.Parent is Decorator d) d.Child = null; } _root.Tag = _layout; _places.Plain = !Sidebar;
            var all = new DockPanel(); var foot = new DockPanel { Height = 36, Margin = new Thickness(18, 0, 18, 0) }; _free.Margin = new Thickness(16, 0, 0, 0); foreach (var e in new FrameworkElement[] { _free, _sizeRow }) { DockPanel.SetDock(e, Dock.Right); foot.Children.Add(e); } DockPanel.SetDock(_count, Dock.Left); foot.Children.Add(_count); _message.Margin = new Thickness(18, 0, 0, 0); foot.Children.Add(_message); var footer = Lined(foot, 0, 1, 0, 0);
            var side = Lined(_places, 0, 0, 1, 0); side.Width = Math.Round((Sidebar ? 216 : 200) * Math.Max(1, Ui.Pt(14) / 14)); DockPanel.SetDock(side, Dock.Left);
            if (Sidebar) { var strip = Lined(_strip, 0, 0, 0, 1); DockPanel.SetDock(strip, Dock.Top); all.Children.Add(strip); all.Children.Add(side); DockPanel.SetDock(footer, Dock.Bottom); all.Children.Add(footer); DockPanel.SetDock(_bar, Dock.Top); all.Children.Add(_bar); }
            else { var top = Lined(_bar, 0, 0, 0, 1); DockPanel.SetDock(top, Dock.Top); all.Children.Add(top); DockPanel.SetDock(footer, Dock.Bottom); all.Children.Add(footer); all.Children.Add(side); }
            all.Children.Add(_middle); _root.Child = all;
        }
        static Border Lined(UIElement e, double l, double t, double r, double b) { var x = new Border { Child = e, BorderThickness = new Thickness(l, t, r, b) }; x.SetResourceReference(Border.BorderBrushProperty, "Line"); return x; }
        StackPanel Caption()
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }; s.Children.Add(Ico("M6 12h12", "Minimise", () => WindowState = WindowState.Minimized)); s.Children.Add(Ico(WindowState == WindowState.Maximized ? "M8.500 8.500V6h9.500v9.500h-2.500M6 8.500h9.500V18H6z" : "M6.500 6.500h11v11h-11z", WindowState == WindowState.Maximized ? "Restore" : "Maximise", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized)); s.Children.Add(Ico(CloseIcon, "Close", Close)); return s;
        }
        UIElement Strip()
        {
            var row = new DockPanel { Height = 47, Margin = new Thickness(12, 0, 8, 0) }; var cap = Caption(); DockPanel.SetDock(cap, Dock.Right); row.Children.Add(cap); var add = Ico("M12 5v14M5 12h14", "New tab", () => { NewTab(Places_.Start, null); Build(); }); add.Margin = new Thickness(4, 0, 0, 0); var bar = new DockPanel { LastChildFill = false }; var room = Math.Max(90, Math.Min(190, (ActualWidth - 220) / Math.Max(1, _tabs.Count)));
            foreach (var t in _tabs)
            {
                var on = t == _tab; var name = Places_.NameOf(t.Now.Folder); var i = StartIcons.Picture(18); IconOf(i, t.Now.Folder); var text = SettingsLook.Text(name, on ? "Ink" : "Sub"); text.Margin = new Thickness(8, 0, 0, 0); var inside = new DockPanel(); var x = Ico(CloseIcon, "Close " + name, () => CloseTab(t)); x.Width = x.Height = 26; x.Content = SettingsLook.Icon(CloseIcon, 14, "Sub"); DockPanel.SetDock(x, Dock.Right); if (on || _tabs.Count < 6) inside.Children.Add(x); DockPanel.SetDock(i, Dock.Left); inside.Children.Add(i); inside.Children.Add(text);
                var b = new Button { Height = 34, Width = room, Content = inside, Padding = new Thickness(10, 0, 4, 0), Margin = new Thickness(0, 0, 4, 0), ToolTip = t.Now.Folder }; SettingsLook.Button(b, 9, name + ", tab"); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; if (on) b.SetResourceReference(BackgroundProperty, "Hover"); b.Click += (s, e) => { _tab = t; Build(); P.Focus_(); }; b.PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; CloseTab(t); } };
                b.AllowDrop = true; b.DragEnter += (s, e) => { if (_tab != t) { _tab = t; Dispatcher.BeginInvoke(new Action(Build)); } }; bar.Children.Add(Hit(b));
            }
            bar.Children.Add(add); row.Children.Add(bar); return row;
        }
        static void IconOf(Image i, string path) { var ui = i.Dispatcher; Task.Run(() => { var s = AppCatalog.GetFileIcon(Places_.IconPath(path), 40); ui.BeginInvoke(new Action(() => i.Source = s)); }); }
        UIElement Crumbs(FilePane p)
        {
            var row = new DockPanel { Background = Brushes.Transparent, LastChildFill = false, ClipToBounds = true, Margin = new Thickness(4, 0, 8, 0) }; var root = Places_.RootOf(p.Folder, _places.Roots); var chain = Places_.Chain(p.Folder, root); if (chain.Count > 4) chain = chain.Take(1).Concat(chain.Skip(chain.Count - 3)).ToList(); if (!Sidebar) { var i = StartIcons.Picture(22); IconOf(i, p.Folder); i.Margin = new Thickness(4, 0, 2, 0); row.Children.Add(i); }
            for (var n = 0; n < chain.Count; n++) { var to = chain[n]; var last = n == chain.Count - 1; if (n > 0) row.Children.Add(SettingsLook.Icon("m9 6 6 6-6 6", 14, "Sub")); var t = SettingsLook.Text(Places_.NameOf(to), last ? "Ink" : "Sub", last && !Sidebar ? 16 : 14, last ? FontWeights.SemiBold : FontWeights.Normal); t.MaxWidth = 260; var b = new Button { Content = t, Height = 32, Padding = new Thickness(6, 0, 6, 0) }; SettingsLook.Button(b, 7, Places_.NameOf(to)); b.Click += (s, e) => p.Go(to); b.AllowDrop = true; b.DragOver += (s, e) => { e.Handled = true; e.Effects = e.AllowedEffects & FileActions.EffectFor(e.Data, to, e.KeyStates); }; b.Drop += (s, e) => { e.Handled = true; Drop(e.Data, to, FileActions.EffectFor(e.Data, to, e.KeyStates)); }; row.Children.Add(Hit(b)); }
            return row;
        }
        UIElement PathBox()
        {
            var b = new TextBox { Text = P.Home ? "" : P.Folder, Height = 34, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), Background = Brushes.Transparent }; b.SetResourceReference(ForegroundProperty, "Ink"); b.SetResourceReference(TextBoxBase.CaretBrushProperty, "Ink"); AutomationProperties.SetName(b, "Folder path");
            b.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; _typing = false; Build(); P.Focus_(); } else if (e.Key == Key.Enter) { e.Handled = true; var t = Environment.ExpandEnvironmentVariables(b.Text.Trim().Trim('"')); t = FolderBrowser.PathOf(t) ?? t; if (Directory.Exists(t)) { _typing = false; P.Go(t); Build(); } else if (File.Exists(t)) { _typing = false; P.Go(Path.GetDirectoryName(t), t); Build(); } else Say("This folder does not exist"); } }; b.LostKeyboardFocus += (s, e) => { if (_typing) { _typing = false; Dispatcher.BeginInvoke(new Action(Build)); } };
            b.Loaded += (s, e) => { b.Focus(); b.SelectAll(); }; var f = new Border { CornerRadius = new CornerRadius(9), Child = b, Height = 34, Margin = new Thickness(6, 0, 8, 0) }; f.SetResourceReference(Border.BackgroundProperty, "Line"); return Hit(f);
        }
        UIElement Seek()
        {
            var had = P.Text; var here = P; _seek = new TextBox { Text = had, Height = 34, FontSize = Ui.Pt(14), Padding = new Thickness(32, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), Background = Brushes.Transparent, MaxLength = 200 }; var box = _seek; _seek.SetResourceReference(ForegroundProperty, "Ink"); _seek.SetResourceReference(TextBoxBase.CaretBrushProperty, "Ink"); AutomationProperties.SetName(_seek, "Search files"); var hint = SettingsLook.Text("Search", "Sub"); hint.Margin = new Thickness(35, 0, 0, 0); hint.IsHitTestVisible = false; hint.Visibility = had.Length == 0 ? Visibility.Visible : Visibility.Collapsed; var glass = SettingsLook.Icon(SeekIcon, 16, "Sub"); glass.HorizontalAlignment = HorizontalAlignment.Left; glass.Margin = new Thickness(11, 0, 0, 0);
            _seek.TextChanged += (s, e) => { hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; if (box == _seek && here.Text != box.Text.Trim()) here.Find(box.Text, here.Everywhere); }; _seek.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; if (box.Text.Length > 0) box.Text = ""; P.Focus_(); } else if (e.Key == Key.Down || e.Key == Key.Enter) { e.Handled = true; var l = P.Active; if (l != null && l.Items.Count > 0 && l.One == null) l.Box.SelectedIndex = 0; if (e.Key == Key.Enter && l?.One != null && P.Text.Length > 0) Open(l.One); else P.Focus_(); } };
            var f = new Border { CornerRadius = new CornerRadius(9), Width = Tight ? 150 : had.Length > 0 ? 340 : 220, Height = 34, Child = new Grid { Children = { glass, _seek, hint } } }; f.SetResourceReference(Border.BackgroundProperty, "Line"); return Hit(f);
        }
        void Middle()
        {
            foreach (var t in _tabs) foreach (var p in new[] { t.Main, t.Second }) { if (p == null) continue; if (p.Parent is Panel g) g.Children.Remove(p); }
            if (_tab.Two && P.Text.Length == 0)
            {
                var two = new Grid(); two.ColumnDefinitions.Add(new ColumnDefinition()); two.ColumnDefinitions.Add(new ColumnDefinition()); var n = 0;
                foreach (var p in new[] { _tab.Main, _tab.Second }) { var pane = p; var side = new DockPanel(); var head = new DockPanel { Height = 40, Margin = new Thickness(8, 0, 8, 0) }; var up = Ico(UpIcon, "Folder above", () => { _tab.Now = pane; pane.Up(); }, false, pane.Above != null); DockPanel.SetDock(up, Dock.Left); head.Children.Add(up); head.Children.Add(Crumbs(pane)); var line = new Border { Height = 2 }; if (pane == P) line.SetResourceReference(Border.BackgroundProperty, "Accent"); DockPanel.SetDock(line, Dock.Top); side.Children.Add(line); DockPanel.SetDock(head, Dock.Top); side.Children.Add(head); side.Children.Add(pane); var b = Lined(side, n == 1 ? 1 : 0, 0, 0, 0); Grid.SetColumn(b, n++); two.Children.Add(b); }
                _middle.Content = two; return;
            }
            var one = new DockPanel(); if (P.Text.Length > 0) { var c = Chips(); DockPanel.SetDock(c, Dock.Top); one.Children.Add(c); } one.Children.Add(P); _middle.Content = one;
        }
        UIElement Chips()
        {
            var row = new WrapPanel { Margin = new Thickness(12, 6, 12, 4) }; void Chip(string t, bool on, Action run, bool there = true) { if (!there) return; var b = new Button { Content = SettingsLook.Text(t, on ? "Ink" : "Sub"), Height = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 2, 0) }; SettingsLook.Button(b, 8, t + (on ? ", chosen" : "")); if (on) b.SetResourceReference(BackgroundProperty, "Hover"); b.Click += (s, e) => run(); row.Children.Add(b); }
            Chip("Whole PC", P.Everywhere, () => { P.Find(P.Text, true); Build(); }); Chip("This folder", !P.Everywhere, () => { P.Find(P.Text, false); Build(); }, !Places_.IsStart(P.Folder)); var l = new Border { Width = 1, Height = 18, Margin = new Thickness(10, 0, 10, 0) }; l.SetResourceReference(Border.BackgroundProperty, "Edge"); row.Children.Add(l); foreach (var g in new[] { "All", "Folders", "Pictures", "Videos", "Documents" }) { var x = g; Chip(g, P.Group == g, () => P.Only(x)); } return row;
        }
        void Count()
        {
            var c = P.Chosen; var n = P.Count; var bytes = c.Sum(f => Math.Max(0, f.Bytes)); _count.Text = P.Text.Length > 0 ? n + (n == 1 ? " result" : n >= 500 ? " results, the best ones" : " results") : n.ToString("N0") + (P.Home ? n == 1 ? " recent file" : " recent files" : n == 1 ? " item" : " items") + (c.Count == 0 ? "" : ", " + c.Count.ToString("N0") + " selected" + (bytes > 0 ? ", " + LookFile.Size(bytes) : ""));
            var drive = _places.Drives.FirstOrDefault(d => Places_.Inside(P.Folder, d.Path)); var tiles = P.View == "grid" && P.Text.Length == 0 && !P.Home; _free.Text = tiles || drive == null ? "" : drive.Free + " free on " + drive.Name; _free.Visibility = tiles ? Visibility.Collapsed : Visibility.Visible; _sizeRow.Visibility = tiles ? Visibility.Visible : Visibility.Collapsed;
        }
        void Say(string text, string action = null, Action run = null)
        {
            _message.Children.Clear(); _message.Children.Add(SettingsLook.Text(text, "Ink", 13)); if (action != null) { var b = new Button { Content = SettingsLook.Text(action, "Accent", 13, FontWeights.SemiBold), Height = 26, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(8, 0, 0, 0) }; SettingsLook.Button(b, 6, action); b.Click += (s, e) => { _message.Children.Clear(); run(); }; _message.Children.Add(b); } _quiet.Stop(); _quiet.Start();
        }

        // ---- doing things
        void Open(FileEntry f) { if (f.Folder && !f.Foreign) P.Into(f); else OpenFile(f.Path); }
        async void Drop(IDataObject d, string to, DragDropEffects how) { if (how == DragDropEffects.None) return; var paths = (d.GetData(DataFormats.FileDrop) as string[]) ?? new string[0]; var no = FileActions.PlaceProblem(paths, to); if (no != null) { Say(no); return; } if (await FileActions.Drop(d, to, how, Hwnd)) Done(how == DragDropEffects.Move ? "Moved " : "Copied ", paths.Length, to); }
        void Done(string did, int n, string to = null) => Say(did + (n == 1 ? "1 item" : n.ToString("N0") + " items") + (to == null ? "" : " to " + Places_.NameOf(to)), FileActions.CanUndo ? "Undo" : null, Undo);
        async void Undo() { if (FileActions.CanUndo && await FileActions.Undo(Hwnd)) Say("Undone"); }
       
        List<string> Paths(List<FileEntry> l) => l.Where(f => !f.Foreign).Select(f => f.Path).ToList();
        async void Delete(bool forGood) { var l = Paths(P.Chosen); if (l.Count == 0) return; if (forGood) { if (await FileActions.DeleteForever(l, Hwnd)) Done("Deleted ", l.Count); } else if (await FileActions.Recycle(l, Hwnd)) Done("Moved ", l.Count, null); }
        void Clip(bool cut) { var l = Paths(P.Chosen); if (l.Count == 0) return; FileActions.ToClipboard(l, cut); Say((cut ? "Cut " : "Copied ") + (l.Count == 1 ? "1 item" : l.Count.ToString("N0") + " items")); }
        async void Paste() { if (FileActions.CanPaste && !P.Home) await FileActions.Paste(P.Folder, Hwnd); }
        async void Create(bool folder) { if (P.Home) return; var p = folder ? await FileActions.NewFolder(P.Folder, Hwnd) : await FileActions.NewTextFile(P.Folder, Hwnd); if (p != null) P.Expect(new[] { p }, true); }
        void CopyPath(List<FileEntry> l) { for (var i = 0; i < 5; i++) try { Clipboard.SetText(string.Join(Environment.NewLine, Paths(l))); Say(l.Count == 1 ? "Path copied" : "Paths copied"); return; } catch (COMException) { System.Threading.Thread.Sleep(30); } Say("The clipboard is busy"); }
        async void SendPhone(List<FileEntry> l) { var f = l.Where(x => !x.Folder).ToList(); if (f.Count == 0) { Say("Choose a file first, then send it to the iPhone"); return; } Say(await FilesLink.SendToPhone(Paths(f)) ? (f.Count == 1 ? "Sent to the iPhone" : f.Count.ToString("N0") + " files sent to the iPhone") : "The iPhone cannot be reached"); }
        async void Phone() { var on = await FilesLink.PhoneOn(); if (on == _phone) return; _phone = on; _places.Phone = on; foreach (var t in _tabs) { t.Main.Preview.PhoneOn = on; if (t.Second != null) t.Second.Preview.PhoneOn = on; } }
        void NewWindow(string folder) => FilesApp.Open(Places_.IsStart(folder) ? null : folder);

        void TogglePreview() { FilesState.Now.Preview = !FilesState.Now.Preview; FilesState.Save(); foreach (var t in _tabs) { t.Main.Room(); t.Second?.Room(); } Build(); }

        // ---- quick look
        void Look() { if (_look == null || !_look.IsOpen) return; var f = P.Chosen.FirstOrDefault(); if (f != null && !f.Foreign) _look.Look(f.Path); }
        void ToggleLook() { if (_look != null && _look.IsOpen) { _look.Shut(); return; } var f = P.Chosen.FirstOrDefault(); if (f == null || f.Foreign) return; if (_look == null) _look = new QuickLook(); _look.Look(f.Path); }

        // ---- menus
        void Pop(List<MenuEntry> l, Point p)
        {
            _menu?.Dismiss(false); double s; var a = Native.Area(Native.MonitorFromPoint(new Native.POINT { X = (int)p.X, Y = (int)p.Y }, 2), out s); var high = l.Sum(e => e.Text == null ? 15 : 32) + 20; var below = p.Y + high * s < a.Bottom; _menu = new DockMenu(l, p.X + 104 * s, p.Y) { Below = below }; _menu.Show(); _menu.Activate();
        }
        static MenuEntry E(string t, Action run, bool off = false, bool tick = false) => new MenuEntry { Text = t, Run = run, Off = off, Ticked = tick }; static MenuEntry Line => new MenuEntry();
        void Menu_(Point p)
        {
            ShellMenu.RenameAsked = x => { var f = P.Active?.Items.FirstOrDefault(i => Places_.Same(i.Path, x)); if (f != null) P.Active.Rename(f); };
            var c = P.Chosen; var pane = P; var l = new List<MenuEntry>(); if (c.Count == 0 && P.Home) return; if (c.Count == 0) { l.Add(E("New folder", () => Create(true))); l.Add(E("New text file", () => Create(false))); l.Add(Line); l.Add(E("Paste", Paste, !FileActions.CanPaste)); if (FileActions.CanUndo) l.Add(E(FileActions.UndoText, Undo)); l.Add(Line); foreach (var s in new[] { "Name", "Changed", "Size", "Kind" }) { var by = s.ToLower(); l.Add(E("Sort by " + by, () => pane.Order(by), false, pane.Sort == by)); } l.Add(Line); l.Add(E("Show hidden files", Hidden, false, FilesState.Now.Hidden)); l.Add(E(FilesState.IsPinned(P.Folder) ? "Unpin this folder" : "Pin this folder", () => FilesState.Pin(P.Folder, !FilesState.IsPinned(P.Folder)))); l.Add(E("Properties", () => FileActionsProps(new List<string> { P.Folder }))); l.Add(E("More from Windows", () => ShellMenu.ShowForFolder(P.Folder, Hwnd, (int)p.X, (int)p.Y))); Pop(l, p); return; }
            var one = c.Count == 1 ? c[0] : null; if (one != null) l.Add(E("Open", () => Open(one))); if (one != null && !one.Folder) l.Add(E("Quick look", ToggleLook)); if (one != null && one.Folder) { l.Add(Sidebar ? E("Open in new tab", () => { NewTab(one.Path, null); Build(); }) : E("Open in new window", () => NewWindow(one.Path))); l.Add(E(FilesState.IsPinned(one.Path) ? "Unpin" : "Pin", () => FilesState.Pin(one.Path, !FilesState.IsPinned(one.Path)))); } if ((P.Text.Length > 0 || P.Home) && one != null) l.Add(E("Show in its folder", () => P.Go(Path.GetDirectoryName(one.Path), one.Path))); if (l.Count > 0) l.Add(Line);
            if (_phone && c.Any(f => !f.Folder)) l.Add(E("Send to iPhone", () => SendPhone(c))); l.Add(E("Cut", () => Clip(true))); l.Add(E("Copy", () => Clip(false))); if (one != null && one.Folder) l.Add(E("Paste into this folder", async () => await FileActions.Paste(one.Path, Hwnd), !FileActions.CanPaste)); l.Add(E(c.Count == 1 ? "Copy path" : "Copy paths", () => CopyPath(c))); if (one != null) l.Add(E("Rename", () => P.Active.Rename(one))); l.Add(Line); l.Add(E("Move to Recycle Bin", () => Delete(false))); l.Add(Line); l.Add(E("Properties", () => FileActionsProps(Paths(c)))); l.Add(E("More from Windows", () => ShellMenu.Show(Paths(c), Hwnd, (int)p.X, (int)p.Y))); Pop(l, p);
        }
        async void FromWindows(bool tell) { var n = await FilesState.FromWindows(); if (tell) Say(n == 0 ? "All pinned folders are here already" : n == 1 ? "1 folder added" : n + " folders added"); }
        void FileActionsProps(List<string> l) => ShellMenu.Properties(l, Hwnd);
        void PlaceMenu(FileEntry f, Point p) { if (f.Glyph != null || Places_.IsStart(f.Path)) return; var l = new List<MenuEntry>(); if (f.Foreign) { l.Add(E("Open", () => OpenFile(f.Path))); Pop(l, p); return; } l.Add(E("Open", () => P.Go(f.Path))); l.Add(E("Open in new window", () => NewWindow(f.Path))); if (FilesState.IsPinned(f.Path) && f.Kind != "Drive") { l.Add(Line); l.Add(E("Move up", () => FilesState.Move(f.Path, -1))); l.Add(E("Move down", () => FilesState.Move(f.Path, 1))); l.Add(E("Unpin", () => FilesState.Pin(f.Path, false))); l.Add(E("Add pinned folders from Windows", () => FromWindows(true))); } l.Add(Line); l.Add(E("Properties", () => FileActionsProps(new List<string> { f.Path }))); Pop(l, p); }
        void Hidden() { FilesState.Now.Hidden = !FilesState.Now.Hidden; FilesState.Save(); foreach (var t in _tabs) { t.Main.Reload(); t.Second?.Reload(); } }

        // ---- keyboard
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e); if (e.Handled) return; var m = Keyboard.Modifiers; var k = e.Key == Key.System ? e.SystemKey : e.Key; var text = Keyboard.FocusedElement is TextBoxBase; Action a = null;
            if (m == ModifierKeys.Control) switch (k)
                {
                    case Key.F: a = () => { _seek.Focus(); _seek.SelectAll(); }; break; case Key.L: a = () => { _typing = true; Build(); }; break; case Key.N: a = () => NewWindow(P.Folder); break; case Key.W: a = () => CloseTab(_tab); break; case Key.T: a = () => { if (Sidebar) { NewTab(Places_.Start, null); Build(); } else NewWindow(Places_.Start); }; break; case Key.H: a = Hidden; break;
                    case Key.Tab: a = () => { _tab = _tabs[(_tabs.IndexOf(_tab) + 1) % _tabs.Count]; Build(); P.Focus_(); }; break; case Key.D1: a = () => View("list"); break; case Key.D2: a = () => View("grid"); break; case Key.D3: a = () => View("columns"); break; case Key.D4: a = () => View("two"); break;
                    case Key.C: if (!text) a = () => Clip(false); break; case Key.X: if (!text) a = () => Clip(true); break; case Key.V: if (!text) a = Paste; break; case Key.Z: if (!text) a = Undo; break; case Key.Enter: if (!text && (P.Text.Length > 0 || P.Home) && P.Active?.One != null) a = () => { var f = P.Active.One; P.Go(Path.GetDirectoryName(f.Path), f.Path); }; break;
                }
            else if (m == (ModifierKeys.Control | ModifierKeys.Shift)) { if (k == Key.N) a = () => Create(true); else if (k == Key.C && !text) a = () => CopyPath(P.Chosen); }
            else if (m == ModifierKeys.Alt) { if (k == Key.Left) a = P.Back; else if (k == Key.Right) a = P.Ahead; else if (k == Key.Up) a = P.Up; else if (k == Key.P) a = TogglePreview; else if (k == Key.Enter && !text && P.Chosen.Count > 0) a = () => FileActionsProps(Paths(P.Chosen)); }
            else if (m == ModifierKeys.Shift) { if (k == Key.Delete && !text) a = () => Delete(true); }
            else if (m == ModifierKeys.None) { if (k == Key.F5) a = P.Reload; else if (!text) { var inList = P.Active != null && P.Active.Box.IsKeyboardFocusWithin; if (k == Key.Back) a = P.Up; else if (k == Key.F2) a = () => { var f = P.Active?.One; if (f != null) P.Active.Rename(f); }; else if (k == Key.Delete) a = () => Delete(false); else if (k == Key.Space && inList && !P.Active.Typing) a = ToggleLook; else if (k == Key.Enter && inList && P.Active.One != null) a = () => Open(P.Active.One); else if (k == Key.Apps) a = () => Menu_(PointToScreen(new Point(ActualWidth / 2, ActualHeight / 3))); else if (k == Key.Escape && _look != null && _look.IsOpen) a = () => _look.Shut(); else if (k == Key.Escape && P.Text.Length > 0) a = () => { P.Find("", P.Everywhere); }; } }
            if (a != null) { e.Handled = true; a(); }
        }
        protected override void OnPreviewMouseDown(MouseButtonEventArgs e) { base.OnPreviewMouseDown(e); if (e.ChangedButton == MouseButton.XButton1) { e.Handled = true; P.Back(); } else if (e.ChangedButton == MouseButton.XButton2) { e.Handled = true; P.Ahead(); } }
    }

    /// The places at the left: pinned folders, drives, the iPhone and the Recycle Bin.
    internal sealed class PlacesView : UserControl
    {
        readonly StackPanel _all = new StackPanel { Margin = new Thickness(8, 4, 8, 8) }; string _at; bool _plain, _phone; int _turn; public List<FileEntry> Drives { get; private set; } = new List<FileEntry>(); List<FileEntry> _pins = Places_.Pinned();
        public event Action<FileEntry> Chosen; public event Action<IDataObject, string, DragDropEffects> Dropped; public event Action<FileEntry, Point> Menu;
        public IEnumerable<string> Roots => _pins.Concat(Drives).Select(f => f.Path); public bool Plain { get => _plain; set { _plain = value; Draw(); } } public bool Phone { set { if (_phone == value) return; _phone = value; Draw(); } }
        public PlacesView() { Focusable = false; IsTabStop = false; Content = SlimScroll.Around(_all); KeyboardNavigation.SetDirectionalNavigation(_all, KeyboardNavigationMode.Contained); KeyboardNavigation.SetTabNavigation(_all, KeyboardNavigationMode.Once); Load(); }
        string _was; public void Load() { var n = ++_turn; _pins = Places_.Pinned(); Draw(); Task.Run(() => { var d = Places_.Drives(); Dispatcher.BeginInvoke(new Action(() => { if (n != _turn) return; Drives = d; Draw(); })); }); }
        public void Mark(string folder) { var r = folder == null ? null : _plain || Places_.IsStart(folder) ? Places_.RootOf(folder, Roots) : Roots.FirstOrDefault(x => Places_.Same(x, folder)); if (r == _at) return; _at = r; Draw(); }
        void Draw()
        {
            var key = _plain + "|" + _phone + "|" + _at + "|" + Theme.Current.IsDark + Theme.Current.Accent + string.Join("|", _pins.Concat(Drives).Select(f => f.Path + f.Free)); if (key == _was) return; _was = key; var focus = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string; _all.Children.Clear(); void Head(string t) { if (_plain) return; var x = SettingsLook.Text(t, "Sub", 13); x.Margin = new Thickness(10, 12, 0, 6); _all.Children.Add(x); }
            _all.Children.Add(Row(Begin)); Head("Pinned"); foreach (var f in _pins) _all.Children.Add(Row(f)); Head("Drives"); foreach (var f in Drives) _all.Children.Add(Row(f)); Head("Elsewhere"); if (_phone) _all.Children.Add(Row(new FileEntry { Name = "iPhone", Path = "iphone", Glyph = "M8 3h8a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-8a2 2 0 0 1 -2 -2v-14a2 2 0 0 1 2 -2zM11 18h2" })); _all.Children.Add(Row(Places_.Bin)); if (focus != null && IsKeyboardFocusWithin) _all.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == focus)?.Focus();
        }
        static readonly FileEntry Begin = new FileEntry { Path = Places_.Start, Name = "Home", Folder = true };
        UIElement Row(FileEntry f)
        {
            var on = _at != null && Places_.Same(_at, f.Path); var begin = Places_.IsStart(f.Path); var name = SettingsLook.Text(f.Name, "Ink"); name.Margin = new Thickness(10, 0, 0, 0); var row = new DockPanel(); FrameworkElement pic; if (f.Glyph != null) pic = SettingsLook.Icon(f.Glyph, 20, "Sub"); else { var i = StartIcons.Picture(20); pic = i; var ui = Dispatcher; Task.Run(() => { var s = AppCatalog.GetFileIcon(Places_.IconPath(f.Path), 40); ui.BeginInvoke(new Action(() => i.Source = s)); }); }
            DockPanel.SetDock(pic, Dock.Left); row.Children.Add(pic); if (_plain && !f.Foreign && f.Glyph == null && !begin) { var a = SettingsLook.Icon("m9 6 6 6-6 6", 14, "Sub"); DockPanel.SetDock(a, Dock.Right); row.Children.Add(a); } var drive = !_plain && f.Used >= 0; if (drive) { var free = SettingsLook.Text(f.Free, "Sub", 13); free.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(free, Dock.Right); row.Children.Add(free); } row.Children.Add(name); UIElement inside = row;
            if (drive) { var g = new Grid { Height = 3, Margin = new Thickness(30, 5, 0, 0) }; var back = new Border { CornerRadius = new CornerRadius(1.5) }; back.SetResourceReference(Border.BackgroundProperty, "Edge"); var full = new Border { CornerRadius = new CornerRadius(1.5) }; full.SetResourceReference(Border.BackgroundProperty, "Accent"); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(.01, f.Used), GridUnitType.Star) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(.01, 1 - f.Used), GridUnitType.Star) }); Grid.SetColumnSpan(back, 2); g.Children.Add(back); g.Children.Add(full); inside = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { row, g } }; }
            var b = new Button { Content = inside, Tag = f.Path, Height = drive ? 44 : FileList.RowH - 1, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 0, 1), ToolTip = f.Foreign || f.Glyph != null || begin ? null : drive ? f.Free + " free" : f.Path }; SettingsLook.Button(b, 8, f.Name + (drive ? ", " + f.Free + " free" : "")); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; if (on) b.SetResourceReference(BackgroundProperty, "Hover"); b.Click += (s, e) => Chosen?.Invoke(f); b.MouseRightButtonUp += (s, e) => { e.Handled = true; Menu?.Invoke(f, b.PointToScreen(e.GetPosition(b))); };
            if (!f.Foreign && f.Glyph == null && !begin) { b.AllowDrop = true; b.DragOver += (s, e) => { e.Handled = true; e.Effects = e.AllowedEffects & FileActions.EffectFor(e.Data, f.Path, e.KeyStates); if (e.Effects != DragDropEffects.None) b.SetResourceReference(BackgroundProperty, "Chosen"); }; b.DragLeave += (s, e) => { if (on) b.SetResourceReference(BackgroundProperty, "Hover"); else b.Background = Brushes.Transparent; }; b.Drop += (s, e) => { e.Handled = true; Dropped?.Invoke(e.Data, f.Path, FileActions.EffectFor(e.Data, f.Path, e.KeyStates)); _was = null; Draw(); }; } return b;
        }
    }
}
