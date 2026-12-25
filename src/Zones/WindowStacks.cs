using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Several windows in one place with a row of tabs above them. The strip takes its height from the windows, so together they fill what one
    /// window filled before. UI thread.
    internal static class WindowStacks
    {
        [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h, int cmd); internal const double Strip = 32;
        internal sealed class Stack { public List<KeyValuePair<IntPtr, uint>> Of = new List<KeyValuePair<IntPtr, uint>>(); public IntPtr Front; public Native.RECT Body, Seen; public int Still, Tries; public StackBar Bar; public bool Has(IntPtr h) => Of.Any(x => x.Key == h); }
        static readonly List<Stack> All = new List<Stack>(); static DispatcherTimer _tick;
        static uint Pid(IntPtr h) { uint p; Win.GetWindowThreadProcessId(h, out p); return p; }
        public static bool Has(IntPtr h) => All.Any(s => s.Has(h)); public static List<IntPtr> With(IntPtr h) => All.FirstOrDefault(s => s.Has(h))?.Of.Select(x => x.Key).ToList() ?? new List<IntPtr>();

        /// Puts exactly these into one stack where the first one stands; fewer than two undo it.
        public static void Set(IntPtr first, IEnumerable<IntPtr> windows)
        {
            var n = windows.Where(Win.IsWindow).Distinct().ToList(); foreach (var s in All.Where(s => s.Has(first) || n.Any(s.Has)).ToList()) { s.Of.RemoveAll(x => n.Contains(x.Key) || s.Has(first)); if (s.Of.Count < 2) End(s); } if (n.Count < 2) { Write(); return; }
            if (!n.Contains(first)) first = n[0]; var m = Native.MonitorFromWindow(first, 2); double scale; Native.Area(m, out scale); var r = Win.IsZoomed(first) ? Win.Monitor(m).rcWork : Win.RestingRect(first); r.Top += (int)Math.Round(Strip * scale);
            var one = new Stack { Of = n.Select(h => new KeyValuePair<IntPtr, uint>(h, Pid(h))).ToList(), Front = first, Body = r }; All.Add(one); foreach (var h in n) Put(one, h, m); Win.Activate(first); Run(); Write();
        }
        public static void Undo(IntPtr h) { foreach (var s in All.Where(s => s.Has(h)).ToList()) End(s); Write(); }
        public static void TakeOut(IntPtr h) { foreach (var s in All.Where(s => s.Has(h)).ToList()) { s.Of.RemoveAll(x => x.Key == h); Whole(s, h); if (s.Of.Count < 2) End(s); else if (s.Front == h) Show(s, s.Of[0].Key); } Write(); }
        static void End(Stack s) { All.Remove(s); s.Bar?.Close(); s.Bar = null; foreach (var x in s.Of) if (Win.IsWindow(x.Key) && !Win.IsIconic(x.Key)) Whole(s, x.Key); if (All.Count == 0) _tick?.Stop(); }
        /// Back to the height it had without the strip.
        static void Whole(Stack s, IntPtr h) { if (!Win.IsWindow(h)) return; WindowZones.Corners(h, false); if (Win.IsZoomed(h) || Win.IsIconic(h)) return; var m = Native.MonitorFromWindow(h, 2); double scale; Native.Area(m, out scale); var r = s.Body; r.Top -= (int)Math.Round(Strip * scale); WindowArranger.Put(h, m, r); }
        static void Put(Stack s, IntPtr h, IntPtr monitor) { if (Win.IsHungAppWindow(h)) return; if (Win.IsIconic(h)) ShowWindowAsync(h, 4); WindowZones.Corners(h, true); WindowArranger.Put(h, monitor, s.Body); }
        public static void Show(Stack s, IntPtr h) { if (!Win.IsWindow(h)) return; Put(s, h, Native.MonitorFromWindow(s.Front, 2)); s.Front = h; s.Seen = Win.Frame(h); s.Still = 2; Win.Activate(h); s.Bar?.Refresh(); }
        public static void Step(Stack s, int by) { var i = s.Of.FindIndex(x => x.Key == s.Front); if (i >= 0) Show(s, s.Of[((i + by) % s.Of.Count + s.Of.Count) % s.Of.Count].Key); }

        // Numbers only, as with linked windows: they survive a restart of this app, not of the PC.
        static void Write() { Settings.Current.Stacks = All.Select(s => string.Join(",", s.Of.OrderBy(x => x.Key == s.Front ? 0 : 1).Select(x => x.Key.ToInt64() + ":" + x.Value))).ToList(); Settings.Apply(); }
        public static void Start()
        {
            foreach (var line in Settings.Current.Stacks ?? new List<string>())
            {
                var s = new Stack(); foreach (var p in (line ?? "").Split(',')) { var a = p.Split(':'); long h; uint pid; if (a.Length == 2 && long.TryParse(a[0], out h) && uint.TryParse(a[1], out pid) && Win.IsWindow(new IntPtr(h)) && Pid(new IntPtr(h)) == pid) s.Of.Add(new KeyValuePair<IntPtr, uint>(new IntPtr(h), pid)); }
                if (s.Of.Count < 2) continue; s.Front = s.Of[0].Key; foreach (var x in s.Of) WindowZones.Corners(x.Key, true); s.Body = Win.RestingRect(s.Front); All.Add(s);
            }
            if (All.Count > 0) Run();
        }
        public static void Stop() { _tick?.Stop(); foreach (var s in All) s.Bar?.Close(); All.Clear(); }
        static void Run() { if (_tick == null) { _tick = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(100) }; _tick.Tick += (o, e) => { foreach (var s in All.ToList()) Look(s); }; } _tick.Start(); }
        static bool Same(Native.RECT a, Native.RECT b) => Math.Abs(a.Left - b.Left) <= 2 && Math.Abs(a.Top - b.Top) <= 2 && Math.Abs(a.Right - b.Right) <= 2 && Math.Abs(a.Bottom - b.Bottom) <= 2;
        static void Look(Stack s)
        {
            if (s.Of.RemoveAll(x => !Win.IsWindow(x.Key) || Pid(x.Key) != x.Value) > 0) { if (s.Of.Count < 2) { End(s); Write(); return; } if (!s.Has(s.Front)) Show(s, s.Of[0].Key); s.Bar?.Refresh(); Write(); }
            var fg = Native.GetForegroundWindow(); if (fg != s.Front && s.Has(fg) && !Win.IsIconic(fg)) { var m0 = Native.MonitorFromWindow(s.Front, 2); s.Front = fg; Put(s, fg, m0); s.Bar?.Refresh(); }
            var f = s.Front; if (GameMode.Active || Win.IsIconic(f) || !Win.IsWindowVisible(f)) { s.Bar?.Away(); return; }
            var m = Native.MonitorFromWindow(f, 2); double scale; var area = Native.Area(m, out scale); var work = Win.Monitor(m).rcWork; var now = Win.Frame(f); var zoomed = Win.IsZoomed(f); var strip = (int)Math.Round(Strip * scale);
            if (!zoomed && now.Width >= area.Width && now.Height >= area.Height) { s.Bar?.Away(); return; }
            if (!Same(now, s.Seen)) { s.Seen = now; s.Still = 0; if (!Same(now, s.Body)) s.Bar?.Away(); return; } if (s.Still < 2) { s.Still++; return; }
            // It stands somewhere new: the others follow, with room for the strip.
            var want = zoomed ? work : now; if (want.Top - strip < work.Top) want.Top = work.Top + strip;
            if (zoomed || !Same(now, s.Body) || !Same(want, now)) { if (!Same(now, want) && s.Tries++ < 3) { s.Body = want; foreach (var x in s.Of) if (!Win.IsIconic(x.Key)) Put(s, x.Key, m); s.Seen = Win.Frame(f); return; } if (!Same(s.Body, now)) { s.Body = now; foreach (var x in s.Of) if (x.Key != f && !Win.IsIconic(x.Key)) Put(s, x.Key, m); } }
            else s.Tries = 0;
            if (s.Bar == null) s.Bar = new StackBar(s); s.Bar.Stand(new Native.RECT { Left = now.Left, Top = now.Top - strip, Right = now.Right, Bottom = now.Top }, scale);
        }
        internal static void Menu(IntPtr h, Native.POINT p) => new DockMenu(new List<MenuEntry> { new MenuEntry { Text = "Take out of the stack", Leaves = true, Run = () => TakeOut(h) }, new MenuEntry { Text = "Undo the stack", Leaves = true, Run = () => Undo(h) } }, p.X, p.Y + 90).Show();
    }

    /// The tabs. Not on top of everything: it lies right behind its front window, so whatever covers that covers the strip.
    internal sealed class StackBar : ToolWindow
    {
        readonly WindowStacks.Stack _s; Native.RECT _at; double _scale = 1; string _shown;
        public StackBar(WindowStacks.Stack s) : base(false, Elevation.None, 0, "Window stack") { _s = s; Topmost = false; MouseWheel += (o, e) => { e.Handled = true; WindowStacks.Step(_s, e.Delta > 0 ? -1 : 1); }; Rebuild(); }
        static string Name(IntPtr h, out string app) { var w = WindowTracker.Windows.FirstOrDefault(x => x.Handle == h); app = w?.AppId; return string.IsNullOrWhiteSpace(w?.Title) ? w?.AppName ?? "Window" : w.Title; }
        string Now() { string a; return _s.Front + "|" + string.Join("|", _s.Of.Select(x => x.Key + Name(x.Key, out a))); }
        public void Refresh() { if (Now() != _shown) Rebuild(); }
        public void Away() => Vanish(false, true);
        public void Stand(Native.RECT at, double scale)
        {
            var moved = at.Left != _at.Left || at.Top != _at.Top || at.Right != _at.Right || at.Bottom != _at.Bottom || scale != _scale; _at = at; _scale = scale; Refresh(); if (!IsOpen) { Appear(); SetTopmost(false); Behind(); return; } if (moved) Lay();
            var z = Win.Stack(); int a, b; if (z.TryGetValue(_s.Front, out a) && z.TryGetValue(Hwnd, out b) && (b < a || b > a + 3)) Behind();
        }
        void Behind() { const uint f = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x200; Native.SetWindowPos(Hwnd, _s.Front, 0, 0, 0, 0, f); Native.SetWindowPos(Backing, Hwnd, 0, 0, 0, 0, f); }
        protected override void Lay() => Fit(_at.Left, _at.Top, _at.Width / _scale, _at.Height / _scale, _scale);
        protected override UIElement Build()
        {
            var t = Theme.Current; _shown = Now(); var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 }; foreach (var x in _s.Of) { var h = x.Key; string app; var title = Name(h, out app); var on = h == _s.Front; var i = StartIcons.Picture(16); var text = Ui.Text(title, on ? t.InkB : t.SubB, 12, on ? FontWeights.SemiBold : FontWeights.Normal); text.Margin = new Thickness(8, 0, 4, 0);
                var row = new DockPanel { Children = { i, text } }; DockPanel.SetDock(i, Dock.Left); var b = new PanelButton(6, title) { Margin = new Thickness(3, 3, 3, 3), Padding = new Thickness(8, 0, 6, 0), Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = row, ToolTip = title }; if (on) b.Background = t.HoverB;
                b.Click += (s, e) => WindowStacks.Show(_s, h); b.MouseRightButtonUp += (s, e) => { e.Handled = true; Native.POINT p; Native.GetCursorPos(out p); WindowStacks.Menu(h, p); }; AutomationProperties.SetItemStatus(b, on ? "In front" : ""); g.Children.Add(b); Load(i, app); }
            return new Border { Background = t.GlassB, Child = g };
        }
        static async void Load(Image to, string id) { if (id == null) return; try { to.Source = await Task.Run(() => DockHost.IsPath(id) ? AppCatalog.GetFileIcon(id, 32) : AppCatalog.GetIcon(id, 32)); } catch (Exception x) { Log.Write("stack icon: " + x.GetType().Name); } }
    }
}
