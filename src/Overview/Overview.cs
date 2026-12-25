using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// All open windows side by side, each monitor with its own. UI thread. Everything is made on opening and thrown away on closing,
    /// so a closed overview costs nothing.
    ///
    /// Two windows per monitor: a plain one that the compositor fills with live pictures (the wallpaper first, then the windows), and
    /// above it a see-through WPF one with icons, titles and the highlight. That one is not a layered window: a layered one of a whole
    /// monitor would be copied through main memory on every change.
    public sealed class Overview
    {
        sealed class Card
        {
            public WinInfo Info; public Thumbnail Picture; public Layouts.Cell At; public Native.RECT From; public double L, T, W, H;     // current rectangle, screen pixels
            public Screen On; public Button Button; public Border Ring; public Image Icon;
            public void Now(Native.RECT r) { L = r.Left; T = r.Top; W = r.Width; H = r.Height; }
        }
        sealed class Screen { public Native.RECT Area; public double Scale; public IntPtr Host; public Thumbnail Wall; public Labels Top; public readonly List<Card> Cards = new List<Card>(); }

        readonly List<Screen> _screens = new List<Screen>(); readonly Tween _open = new Tween(), _settle = new Tween(1);
        Card _sel; Theme _look; bool _hooked, _closing; Dispatcher _ui;

        public bool IsOpen { get; private set; }
        /// Opened or closed.
        public event Action Changed;

        // Seams for the tests, which may not cover the user's screen or show the user's windows.
        internal Func<IEnumerable<WinInfo>> Source = () => WindowTracker.Windows;
        internal Func<List<KeyValuePair<Native.RECT, double>>> Monitors = () => Win.Monitors().Select(m => new KeyValuePair<Native.RECT, double>(Win.Monitor(m).rcMonitor, Win.Scale(m))).ToList();
        internal Func<IntPtr> Wallpaper = () => FindWindow("Progman", null);
        internal bool TakesFocus = true, Cloaked = false; internal double OpenMs, FrameMs; internal int Frames;

        public void Toggle() { if (IsOpen) Dismiss(); else Open(); }
        public void Dismiss() => Close(null);

        // ---- open and close

        void Open()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew(); if (_screens.Count > 0) TearDown();
            _ui = Dispatcher.CurrentDispatcher; _look = Theme.Current; IsOpen = true; _closing = false; _sel = null; Frames = 0; FrameMs = 0;
            try
            {
                if (TakesFocus) FocusReturn.Remember();
                foreach (var m in Monitors()) _screens.Add(new Screen { Area = m.Key, Scale = m.Value });
                if (_screens.Count == 0) { IsOpen = false; return; }
                var stack = Win.Stack(); int Depth(IntPtr h) { int d; return stack.TryGetValue(h, out d) ? d : int.MaxValue; }
                // Minimized windows have no live picture and stay in the dock, as on a Mac.
                foreach (var w in Source().Where(w => Win.IsWindow(w.Handle) && Win.IsWindowVisible(w.Handle) && !Win.IsIconic(w.Handle)).OrderByDescending(w => Depth(w.Handle)))
                { var r = Win.Frame(w.Handle); var c = new Card { Info = w, From = r, On = ScreenOf(r) }; c.Now(r); c.On.Cards.Add(c); }
                foreach (var s in _screens)
                {
                    s.Host = MakeHost(s.Area, _look); if (Cloaked) Cloak(s.Host, true);
                    s.Wall = Thumbnail.Create(s.Host, Wallpaper());
                    foreach (var c in s.Cards) c.Picture = Thumbnail.Create(s.Host, c.Info.Handle);        // back to front
                    foreach (var c in s.Cards.Where(c => c.Picture == null).ToList()) s.Cards.Remove(c);
                    Arrange(s);
                }
                _open.Set(0); _open.To(1, 200); _settle.Set(1); Draw();
                foreach (var s in _screens) ShowWindow(s.Host, 8);
                foreach (var s in _screens) { s.Top = new Labels(this, s, _look); s.Top.Show(); }
                WindowTracker.Changed += Refresh; SystemEvents.DisplaySettingsChanged += DisplayChanged; Theme.Changed += Gone;
                if (TakesFocus)
                {
                    Native.POINT p; Native.GetCursorPos(out p); var s = _screens.FirstOrDefault(x => Inside(x.Area, p.X, p.Y)) ?? _screens[0];
                    foreach (var x in _screens) ClickAway.Watch(x.Top, Dismiss);
                    FocusReturn.Take(s.Top.Handle); s.Top.Focus();
                }
                Wake();
            }
            catch (Exception x) { Log.Write("overview: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); IsOpen = false; TearDown(); return; }
            OpenMs = clock.Elapsed.TotalMilliseconds; Changed?.Invoke();
        }
        static bool Inside(Native.RECT r, int x, int y) => x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
        /// The monitor with the largest part of the window, else the nearest.
        Screen ScreenOf(Native.RECT r)
        {
            double Part(Native.RECT a) => Math.Max(0, Math.Min(a.Right, r.Right) - Math.Max(a.Left, r.Left)) * (double)Math.Max(0, Math.Min(a.Bottom, r.Bottom) - Math.Max(a.Top, r.Top));
            double Far(Native.RECT a) => Math.Abs(a.Left + a.Right - r.Left - r.Right) + Math.Abs(a.Top + a.Bottom - r.Top - r.Bottom);
            return _screens.OrderByDescending(s => Part(s.Area)).ThenBy(s => Far(s.Area)).First();
        }
        static void Arrange(Screen s)
        {
            double k = s.Scale, side = Math.Min(48 * k, s.Area.Width * .05), top = Math.Min(48 * k, s.Area.Height * .06); var a = s.Area; a.Left += (int)side; a.Right -= (int)side; a.Top += (int)top; a.Bottom -= (int)(top / 2);
            var cells = Layouts.Spread(s.Cards.Select(c => c.From).ToList(), a, 22 * k, 36 * k, 130 * k); for (var i = 0; i < cells.Length; i++) s.Cards[i].At = cells[i];
        }

        void Choose(Card c) { if (IsOpen && c != null) Close(c); }
        void Close(Card chosen)
        {
            if (!IsOpen) return; IsOpen = false; _closing = true;
            WindowTracker.Changed -= Refresh; SystemEvents.DisplaySettingsChanged -= DisplayChanged; Theme.Changed -= Gone;
            foreach (var s in _screens)
            {
                s.Top?.HideLabels();
                foreach (var c in s.Cards) if (Win.IsWindow(c.Info.Handle) && !Win.IsIconic(c.Info.Handle)) c.From = Win.Frame(c.Info.Handle);        // it may have moved meanwhile
            }
            if (chosen != null)
            {
                // Registered last = drawn on top, like the real window from now on.
                var again = Thumbnail.Create(chosen.On.Host, chosen.Info.Handle); if (again != null) { chosen.Picture.Dispose(); chosen.Picture = again; }
                Win.Activate(chosen.Info.Handle);
            }
            else if (TakesFocus) FocusReturn.Now();
            _open.To(0, 200); Draw(); Wake(); Changed?.Invoke();
        }
        void Gone() => Close(null);
        void DisplayChanged(object s, EventArgs e) => _ui.BeginInvoke(new Action(() => { if (IsOpen) { Close(null); TearDown(); } }));
        void TearDown()
        {
            Unhook(); _closing = false; WindowTracker.Changed -= Refresh; SystemEvents.DisplaySettingsChanged -= DisplayChanged; Theme.Changed -= Gone;
            foreach (var s in _screens)
            {
                foreach (var c in s.Cards) c.Picture?.Dispose(); s.Wall?.Dispose();
                try { s.Top?.Close(); } catch (Exception x) { Log.Write("overview close: " + x.GetType().Name); }
                if (s.Host != IntPtr.Zero) DestroyWindow(s.Host);
            }
            _screens.Clear(); _sel = null;
        }

        /// A window was closed or minimized while the overview is open: the others move up.
        internal void Refresh()
        {
            if (!IsOpen) return; var any = false;
            foreach (var s in _screens)
            {
                var gone = s.Cards.Where(c => !Win.IsWindow(c.Info.Handle) || !Win.IsWindowVisible(c.Info.Handle) || Win.IsIconic(c.Info.Handle)).ToList(); if (gone.Count == 0) continue;
                any = true; foreach (var c in gone) { c.Picture?.Dispose(); s.Cards.Remove(c); if (_sel == c) _sel = null; }
                foreach (var c in s.Cards) c.From = new Native.RECT { Left = (int)c.L, Top = (int)c.T, Right = (int)(c.L + c.W), Bottom = (int)(c.T + c.H) };
                var before = s.Cards.Select(c => c.From).ToList(); foreach (var c in s.Cards) c.From = Win.Frame(c.Info.Handle); Arrange(s); for (var i = 0; i < before.Count; i++) s.Cards[i].From = before[i];
                s.Top?.HideLabels();
            }
            if (any) { _open.Set(1); _settle.Set(0); _settle.To(1, 180); Draw(); Wake(); }
        }

        // ---- frames, only while something moves

        void Wake() { if (_hooked) return; _hooked = true; CompositionTarget.Rendering += Frame; }
        void Unhook() { if (_hooked) { _hooked = false; CompositionTarget.Rendering -= Frame; } }
        void Frame(object s, EventArgs e)
        {
            var clock = System.Diagnostics.Stopwatch.GetTimestamp(); var now = ((RenderingEventArgs)e).RenderingTime; _open.Step(now); _settle.Step(now); Draw();
            Frames++; FrameMs = Math.Max(FrameMs, (System.Diagnostics.Stopwatch.GetTimestamp() - clock) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            if (_open.Active || _settle.Active) return;
            Unhook(); if (_closing) { TearDown(); return; }
            foreach (var x in _screens) x.Top?.ShowLabels();
        }
        static Native.RECT Local(Native.RECT r, Native.RECT a) => new Native.RECT { Left = r.Left - a.Left, Top = r.Top - a.Top, Right = r.Right - a.Left, Bottom = r.Bottom - a.Top };
        void Draw()
        {
            double k = _open.Value * _settle.Value, dim = _look.IsDark ? .34 : .4;
            foreach (var s in _screens)
            {
                if (s.Wall != null)
                {
                    // The desktop window spans all monitors; take the part that lies on this one.
                    Native.RECT d; Native.GetWindowRect(Wallpaper(), out d); var part = Local(s.Area, d); var size = s.Wall.SourceSize;
                    var full = new Native.RECT { Right = s.Area.Width, Bottom = s.Area.Height };
                    if (part.Left >= 0 && part.Top >= 0 && part.Right <= size.X && part.Bottom <= size.Y) s.Wall.Set(full, 1 + (dim - 1) * _open.Value, part); else s.Wall.Set(full, 1 + (dim - 1) * _open.Value);
                }
                foreach (var c in s.Cards)
                {
                    var to = c.At.Thumb; c.L = c.From.Left + (to.Left - c.From.Left) * k; c.T = c.From.Top + (to.Top - c.From.Top) * k; c.W = c.From.Width + (to.Width - c.From.Width) * k; c.H = c.From.Height + (to.Height - c.From.Height) * k;
                    int l = (int)Math.Round(c.L) - s.Area.Left, t = (int)Math.Round(c.T) - s.Area.Top; c.Picture?.Set(new Native.RECT { Left = l, Top = t, Right = l + (int)Math.Round(c.W), Bottom = t + (int)Math.Round(c.H) }, 1);
                }
            }
        }

        // ---- choosing

        List<Card> All => _screens.SelectMany(s => s.Cards).ToList();
        void Select(Card c)
        {
            if (c == _sel || !IsOpen) return; if (_sel?.Ring != null) _sel.Ring.Visibility = Visibility.Hidden;
            _sel = c; if (c?.Ring != null) c.Ring.Visibility = Visibility.Visible;
        }
        internal bool Key_(Key key)
        {
            if (!IsOpen) return false; int dx = key == Key.Left ? -1 : key == Key.Right ? 1 : 0, dy = key == Key.Up ? -1 : key == Key.Down ? 1 : 0;
            if (key == Key.Escape) { Dismiss(); return true; }
            if (key == Key.Enter || key == Key.Space) { Choose(_sel); return true; }
            if (dx == 0 && dy == 0 && key != Key.Tab) return false;
            var all = All; if (all.Count == 0) return true; int at = all.IndexOf(_sel), next;
            if (key == Key.Tab)
            {
                var order = Enumerable.Range(0, all.Count).OrderBy(i => _screens.IndexOf(all[i].On)).ThenBy(i => all[i].At.Box.Bottom).ThenBy(i => all[i].At.Box.Left).ToList();
                next = order[at < 0 ? 0 : (order.IndexOf(at) + ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? all.Count - 1 : 1)) % all.Count];
            }
            else if (at < 0) next = Enumerable.Range(0, all.Count).OrderBy(i => _screens.IndexOf(all[i].On)).ThenBy(i => all[i].At.Box.Top + all[i].At.Box.Left).First();
            else next = Layouts.Next(all.Select(c => c.At.Thumb).ToList(), at, dx, dy);
            Select(all[next]); if (TakesFocus) _sel.Button?.Focus();       // for screen readers
            return true;
        }

        // ---- icons, titles, highlight

        sealed class Labels : Window
        {
            readonly Overview _o; readonly Screen _s; readonly Theme _t; readonly Canvas _root = new Canvas(); internal IntPtr Handle;
            public Labels(Overview o, Screen s, Theme t)
            {
                _o = o; _s = s; _t = t; Title = "Window overview"; AutomationProperties.SetName(this, "Window overview");
                WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; WindowStartupLocation = WindowStartupLocation.Manual; Background = Brushes.Transparent;
                Left = Top = -32000; Width = Height = 10; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); UseLayoutRounding = true; Focusable = true; FocusVisualStyle = null;
                TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal); TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
                _root.Background = Brushes.Transparent; _root.Visibility = Visibility.Hidden; Content = new Grid { Background = Brushes.Transparent, Children = { _root } };
                new WindowInteropHelper(this).Owner = s.Host;
                PreviewKeyDown += (x, e) => { if (_o.Key_(e.Key)) e.Handled = true; };
                MouseLeftButtonUp += (x, e) => _o.Dismiss();       // the pictures handle theirs, so this is empty space
                Deactivated += (x, e) => Dispatcher.BeginInvoke(new Action(() => { if (_o.IsOpen && _o.TakesFocus && !_o._screens.Any(q => q.Top != null && q.Top.IsActive)) _o.Dismiss(); }));
            }
            protected override void OnSourceInitialized(EventArgs e)
            {
                base.OnSourceInitialized(e); Handle = new WindowInteropHelper(this).Handle;
                // Unseen until its first frame is there: before that it would be black.
                Cloak(Handle, true); if (!_o.Cloaked) ContentRendered += (s, a) => Cloak(Handle, false);
                Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, (Native.GetWindowLong(Handle, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | (_o.TakesFocus ? 0 : Native.WS_EX_NOACTIVATE)) & ~Native.WS_EX_APPWINDOW);
                HwndSource.FromHwnd(Handle).CompositionTarget.BackgroundColor = Colors.Transparent;
                var all = new Native.MARGINS { L = -1, R = -1, T = -1, B = -1 }; Native.DwmExtendFrameIntoClientArea(Handle, ref all);
                int square = 1, none = unchecked((int)0xFFFFFFFE); Native.DwmSetWindowAttribute(Handle, 33, ref square, 4); Native.DwmSetWindowAttribute(Handle, 34, ref none, 4);
                Put();
            }
            void Put() { var a = _s.Area; Native.SetWindowPos(Handle, Native.HWND_TOPMOST, a.Left, a.Top, a.Width, a.Height, Native.SWP_NOACTIVATE); }
            protected override void OnDpiChanged(DpiScale a, DpiScale b) { base.OnDpiChanged(a, b); Dispatcher.BeginInvoke(new Action(() => { if (Handle != IntPtr.Zero) Put(); })); }

            public void HideLabels() => _root.Visibility = Visibility.Hidden;
            public void ShowLabels()
            {
                _root.Children.Clear(); double k = VisualTreeHelper.GetDpi(this).DpiScaleX; int px = (int)Math.Ceiling(20 * k); var a = _s.Area;
                if (_o._screens.All(s => s.Cards.Count == 0) && _o._screens[0] == _s)
                {
                    var none = Ui.Text("No open windows", _t.InkB, 20); none.Width = a.Width / k; none.TextAlignment = TextAlignment.Center; Canvas.SetTop(none, a.Height / k / 2 - 14); _root.Children.Add(none);
                }
                foreach (var c in _s.Cards.OrderBy(c => c.At.Box.Bottom).ThenBy(c => c.At.Box.Left)) Add(c, k, px);
                _root.Visibility = Visibility.Visible;
            }
            void Add(Card c, double k, int px)
            {
                double X(int v) => (v - _s.Area.Left) / k; double Y(int v) => (v - _s.Area.Top) / k; Native.RECT b = c.At.Box, t = c.At.Thumb;
                c.Ring = new Border { Width = t.Width / k + 10, Height = t.Height / k + 10, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(3), BorderBrush = _t.AccentB, Visibility = _o._sel == c ? Visibility.Visible : Visibility.Hidden, IsHitTestVisible = false };
                Canvas.SetLeft(c.Ring, X(t.Left) - 5); Canvas.SetTop(c.Ring, Y(t.Top) - 5); _root.Children.Add(c.Ring);
                c.Icon = new Image { Width = 20, Height = 20, Margin = new Thickness(0, 0, 7, 0) }; RenderOptions.SetBitmapScalingMode(c.Icon, BitmapScalingMode.HighQuality);
                var title = Ui.Text(c.Info.Title ?? "", _t.InkB, 13); var line = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Height = 20, Margin = new Thickness(2, 0, 2, 4), Children = { c.Icon, title } };
                c.Button = new Button { Template = WindowPreviews.Bare, FocusVisualStyle = null, IsTabStop = false, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = line, Width = b.Width / k, Height = b.Height / k };
                AutomationProperties.SetName(c.Button, c.Info.Title ?? ""); Canvas.SetLeft(c.Button, X(b.Left)); Canvas.SetTop(c.Button, Y(b.Top)); _root.Children.Add(c.Button);
                c.Button.Click += (s, e) => _o.Choose(c); c.Button.MouseEnter += (s, e) => _o.Select(c); c.Button.MouseLeave += (s, e) => { if (_o._sel == c) _o.Select(null); };
                LoadIcon(c, px);
            }
            static async void LoadIcon(Card c, int px)
            {
                try { var id = c.Info.AppId; var i = await Task.Run(() => AppCatalog.GetIcon(id, px)); if (i != null) c.Icon.Source = i; else c.Icon.Visibility = Visibility.Collapsed; }
                catch (Exception x) { Log.Write("overview icon: " + x.GetType().Name); }
            }
        }

        // ---- the window that holds the pictures

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WndClass { public int Size, Style; public IntPtr Proc; public int ClsExtra, WndExtra; public IntPtr Inst, Icon, Cursor, Back; public string Menu, Name; public IntPtr Small; }
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClassEx(ref WndClass c);
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
        [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
        [DllImport("user32", EntryPoint = "LoadCursorW")] static extern IntPtr LoadCursor(IntPtr inst, IntPtr id);
        [DllImport("gdi32")] static extern IntPtr CreateSolidBrush(int bgr);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr m, string n);
        static void Cloak(IntPtr h, bool on) { int v = on ? 1 : 0; Native.DwmSetWindowAttribute(h, 13, ref v, 4); }
        static readonly HashSet<string> Classes = new HashSet<string>();
        /// Filled with the solid colour of the theme, which is what the wallpaper fades towards. No managed code in its window procedure.
        static IntPtr MakeHost(Native.RECT a, Theme t)
        {
            var c = t.Solid; var name = "GlassOverview" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); var me = GetModuleHandle(null);
            if (Classes.Add(name))
            {
                var k = new WndClass { Size = Marshal.SizeOf(typeof(WndClass)), Proc = GetProcAddress(GetModuleHandle("user32.dll"), "DefWindowProcW"), Inst = me, Name = name, Cursor = LoadCursor(IntPtr.Zero, new IntPtr(32512)), Back = CreateSolidBrush(c.R | c.G << 8 | c.B << 16) };
                if (RegisterClassEx(ref k) == 0) Log.Write("overview class: " + Marshal.GetLastWin32Error());
            }
            var h = CreateWindowEx(0x08000000 | 0x80 | 8, name, "Window overview", unchecked((int)0x80000000), a.Left, a.Top, a.Width, a.Height, IntPtr.Zero, IntPtr.Zero, me, IntPtr.Zero);   // NOACTIVATE | TOOLWINDOW | TOPMOST, popup
            if (h == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(); return h;
        }

        // ---- for tests
        internal IList<Native.RECT> Thumbs => All.Select(c => c.At.Thumb).ToList();
        internal int Selected => All.IndexOf(_sel);
        internal bool Settled => _screens.Count > 0 && !_hooked;
        internal bool TornDown => _screens.Count == 0;
        internal IntPtr HostForTest => _screens[0].Host;
        internal IntPtr TopForTest => _screens[0].Top.Handle;
        internal void ClickForTest(int i) => All[i].Button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        internal void EmptyClickForTest() => _screens[0].Top.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
    }
}
