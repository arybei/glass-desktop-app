using Border = GlassDesktop.Border; using System.Windows.Documents;
// Usage: SettingsTest ui | shot light|dark | idle
// Settings are saved next to the exe, and bin\ holds the real app: copy the exe to an empty folder and run it there. It refuses to run otherwise.
// Raises events only: no registry, no taskbar, no focus taken.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GlassDesktop;

static class SettingsTest
{
    static int _failed;
    static int Out(double sc) => Shadow.Reach(Elevation.Window, sc);
    static void Check(string what, bool ok) { if (!ok) _failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    static void Wait(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
    static T Pattern<T>(UIElement e, PatternInterface p) where T : class => UIElementAutomationPeer.CreatePeerForElement(e).GetPattern(p) as T;
    static void Click(SettingsWindow w, string name) => Pattern<IInvokeProvider>(w.ControlForTest<Button>(name), PatternInterface.Invoke).Invoke();
    static bool TopmostOf(IntPtr h) => (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0;

    [STAThread] static int Main(string[] a)
    {
        var dir = AppDomain.CurrentDomain.BaseDirectory; var saved = Path.Combine(dir, "settings.json");
        if (File.Exists(Path.Combine(dir, "GlassDesktop.exe")) || File.Exists(saved)) { Console.WriteLine("refused: run a copy in an empty folder"); return 2; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        new Thread(() => { Thread.Sleep(14500); Console.WriteLine("timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        var mode = a.Length > 0 ? a[0] : "ui"; Theme.Start(app.Dispatcher, a.Length > 1 ? a[1] : "dark");
        try { if (mode == "render") Render(a[2]); else if (mode == "shot") Shot(); else if (mode == "idle") Idle(); else UiTests(saved); }
        finally { foreach (var f in new[] { saved, saved + ".bak", saved + ".tmp" }) File.Delete(f); }
        return _failed;
    }

    static void UiTests(string saved)
    {
        var S = Settings.Current; var asked = new List<string>(); int restyles = 0, applies = 0; Theme.Changed += () => restyles++; Settings.Changed += () => applies++;
        var before = Native.GetForegroundWindow(); var w = new SettingsWindow { ShowActivated = false };
        w.ThemeRequested += m => { asked.Add(m); Theme.SetMode(m); }; w.TaskbarHiddenRequested += on => asked.Add("bar " + on); w.AutostartRequested += on => asked.Add("auto " + on);
        w.HotkeyRequested += c => asked.Add(c); w.QuitRequested += () => asked.Add("quit");
        Check("creating changes nothing", restyles + applies + asked.Count == 0);
        w.Open(); Wait(350);
        Check("open without taking the focus in this test", w.IsVisible && w.HasBlur && w.HwndForTest != Native.GetForegroundWindow());
        Check("stays in front, and so does its blur", TopmostOf(w.HwndForTest) && TopmostOf(w.BackingForTest));
        Native.RECT r, b; Native.GetWindowRect(w.HwndForTest, out r); Native.GetWindowRect(w.BackingForTest, out b); double sc; Native.PrimaryMonitor(out sc);
        Check("size and blur agree", Math.Abs(r.Width - 836 * sc) <= 1 && b.Width == r.Width + 2 * Out(sc) && b.Height == r.Height + 2 * Out(sc) && b.Left == r.Left - Out(sc) && b.Top == r.Top - Out(sc));
        Native.SetWindowPos(w.HwndForTest, IntPtr.Zero, r.Left + 30, r.Top + 20, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); Native.GetWindowRect(w.BackingForTest, out b);
        Check("blur follows a move", b.Left == r.Left + 30 - Out(sc) && b.Top == r.Top + 20 - Out(sc));
        Native.SetWindowPos(w.HwndForTest, IntPtr.Zero, r.Left, -2000, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); w.KeepOnScreen(); Native.GetWindowRect(w.HwndForTest, out b);
        Check("comes back on screen", b.Top >= -40 * sc);
        Console.WriteLine("      tallest page " + w.ContentHeightForTest); // Long pages scroll, so their height is only told.

        // Look: drag simulated by many value changes
        var clear = w.ControlForTest<SettingSlider>("Glass clearness"); w.PageForTest = 1; FocusManager.SetFocusedElement(w, clear); restyles = applies = 0;
        var t = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 100; i++) { clear.Go(i); Wait(8); } double secs = t.Elapsed.TotalSeconds; Wait(200);
        Console.WriteLine("      " + restyles + " restyles in " + secs.ToString("0.00") + " s"); Check("live and throttled to 15 a second", restyles >= 5 && restyles <= secs * 15 + 2 && applies == restyles);
        Check("last value arrives", S.GlassClear == 99 && clear.Value == 99);
        Check("restyle keeps controls, focus and page", ReferenceEquals(clear, w.ControlForTest<SettingSlider>("Glass clearness")) && PresentationSource.FromVisual(clear) != null && FocusManager.GetFocusedElement(w) == clear && w.PageForTest == 1);
        var held = Mouse.Capture(clear); Theme.Restyle(); Wait(50); if (held) Check("mouse capture survives a restyle", clear.IsMouseCaptured); else Console.WriteLine("skip  capture not available without focus"); Mouse.Capture(null); clear.Go(99); Wait(150);      // the real pointer may have moved it
        int n = applies; Wait(300); Check("nothing repeats afterwards", applies == n);
        var theme = w.ControlForTest<ListBox>("Theme"); theme.SelectedIndex = 1; Wait(50); Check("theme asked once and applied", asked.SequenceEqual(new[] { "light" }) && !Theme.Current.IsDark && theme.SelectedIndex == 1);
        Check("colours follow the theme", w.Resources["Ink"] is SolidColorBrush ink && ink.Color == Theme.Light.Ink);
        Theme.SetMode("dark"); Check("outside theme change shows, is not asked again", theme.SelectedIndex == 2 && asked.Count == 1);
        var accent = w.ControlForTest<ListBox>("Accent"); accent.SelectedIndex = 3; Wait(120); Check("accent", S.Accent == "orange" && Theme.Current.Accent == Theme.AccentFor("orange", true));
        Check("names", Theme.Accents.Length == accent.Items.Count && AutomationProperties.GetName((ListBoxItem)accent.Items[3]) == "Orange" && Pattern<IRangeValueProvider>(clear, PatternInterface.RangeValue).Value == 99);

        // Dock, top bar
        restyles = 0; var size = w.ControlForTest<SettingSlider>("Size"); size.Press(Key.End); Check("size upper end", S.DockSize == 110); size.Press(Key.Home); size.Press(Key.Right); size.Press(Key.PageUp); Wait(150);
        Check("size keys", S.DockSize == 61 && size.ValueAt(100, 200) == 80 && size.ValueAt(-5, 200) == 50 && size.ValueAt(900, 200) == 110);
        var mag = w.ControlForTest<SettingSlider>("Magnification"); mag.Press(Key.Home); Wait(100); Check("magnification off", S.DockMagnify == 0 && AutomationProperties.GetItemStatus(mag) == "Off" && restyles == 0);
        void Flip(string name, Func<bool> get) { var c = w.ControlForTest<SettingSwitch>(name); bool was = get(); int k = applies; Pattern<IToggleProvider>(c, PatternInterface.Toggle).Toggle(); Wait(90); Check("switch: " + name, get() == !was && c.IsChecked == !was && applies == k + 1); }
        Flip("Hide when a window is in the way", () => S.DockHidesForWindows); Flip("Show Recycle Bin", () => S.DockShowsBin); Flip("Show window title", () => S.TopBarShowsTitle);
        Flip("Show seconds in the clock", () => S.ClockSeconds); Flip("Keep maximized windows below the bar", () => S.TopBarReservesSpace); Flip("Windows key opens the Glass Start menu", () => S.WindowsKeyOpensStart);
        S.ClockSeconds = false; Settings.Apply(); Check("outside change shows", w.ControlForTest<SettingSwitch>("Show seconds in the clock").IsChecked == false);

        // Shortcut
        asked.Clear(); w.PageForTest = 6; Check("shows the current shortcut", w.RecorderTextForTest == "Alt + Space");
        Click(w, "Search shortcut"); Wait(50); Check("recording", w.RecordingForTest);
        w.Record(Key.LeftCtrl, ModifierKeys.Control); Check("a modifier alone waits", w.RecordingForTest); w.Record(Key.K, ModifierKeys.Shift); Check("Shift alone is refused", w.RecordingForTest && w.RecorderHelpForTest.StartsWith("Hold"));
        w.Record(Key.C, ModifierKeys.Control); w.Record(Key.F4, ModifierKeys.Alt); w.Record(Key.VolumeUp, ModifierKeys.Alt); Check("keys others need are refused", w.RecordingForTest && asked.Count == 0);
        w.Record(Key.K, ModifierKeys.Control | ModifierKeys.Alt); Check("asked", asked.SequenceEqual(new[] { "Ctrl+Alt+K" }) && !w.RecordingForTest && w.RecorderTextForTest == "Ctrl + Alt + K");
        w.SetHotkeyResult(false, "Alt+Space"); Check("taken", w.RecorderTextForTest == "Alt + Space" && w.RecorderHelpForTest == "Ctrl + Alt + K is already used by another app");
        w.StartRecording(); w.Record(Key.Space, ModifierKeys.Windows | ModifierKeys.Shift); w.SetHotkeyResult(true, "Shift+Win+Space"); Check("accepted", asked.Last() == "Shift+Win+Space" && w.RecorderTextForTest == "Shift + Win + Space" && !w.RecorderHelpForTest.StartsWith("Already"));
        w.StartRecording(); w.Record(Key.Escape, ModifierKeys.None); Check("Escape cancels only the recording", !w.RecordingForTest && w.IsVisible && asked.Count == 2);
        w.StartRecording(); Check("Tab leaves", !w.Record(Key.Tab, ModifierKeys.None) && !w.RecordingForTest); w.StartRecording(); w.PageForTest = 7; Check("changing page cancels", !w.RecordingForTest);
        string c1, y1; var bad = Enum.GetValues(typeof(Key)).Cast<Key>().Where(k => Shortcut.Read(k, ModifierKeys.Control | ModifierKeys.Alt, out c1, out y1) == Shortcut.Result.Done && !Hotkey.TryParse(c1, out _, out _)); Check("every accepted key registers as text", !bad.Any());

        // Tab order, asked from WPF itself without taking the focus
        var nav = typeof(KeyboardNavigation).GetProperty("Current", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null); var next = typeof(KeyboardNavigation).GetMethod("GetNextTab", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var group = typeof(KeyboardNavigation).GetMethod("GetGroupParent", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, new[] { typeof(DependencyObject), typeof(bool) }, null);
        var fld = typeof(KeyboardNavigation).GetField("_navigationProperty", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); Console.WriteLine("      probe field was " + fld.GetValue(nav)); var old = fld.GetValue(nav); fld.SetValue(nav, KeyboardNavigation.TabNavigationProperty);      // as a real Tab press does
        for (int p = 0; p < w.NavForTest.Items.Count; p++)
        {
            w.PageForTest = p; Wait(30); fld.SetValue(nav, KeyboardNavigation.TabNavigationProperty); var stops = new List<string>(); DependencyObject at = (ListBoxItem)w.NavForTest.SelectedItem, start = at;
            do { stops.Add(AutomationProperties.GetName(at) is string nm && nm != "" ? nm : (at as ListBoxItem)?.Content as string ?? at.GetType().Name); at = (DependencyObject)next.Invoke(nav, new object[] { at, group.Invoke(nav, new object[] { at, true }), false }); } while (at != null && at != start && stops.Count < 80);
            Console.WriteLine("      Tab: " + string.Join(" > ", stops)); Check("every control of page " + p + " is one Tab stop, then round again", at == start && stops.Count > 2);
        }

        fld.SetValue(nav, old);

        // System
        asked.Clear(); var bar = w.ControlForTest<SettingSwitch>("Hide the Windows taskbar"); var auto = w.ControlForTest<SettingSwitch>("Start with Windows");
        Pattern<IToggleProvider>(bar, PatternInterface.Toggle).Toggle(); Pattern<IToggleProvider>(auto, PatternInterface.Toggle).Toggle();
        Check("only asks; a refusal flips back", asked.SequenceEqual(new[] { "bar True", "auto True" }) && !S.HideWindowsTaskbar && !S.StartWithWindows && bar.IsChecked == false && auto.IsChecked == false);
        w.TaskbarHiddenRequested += on => S.HideWindowsTaskbar = on; Pattern<IToggleProvider>(bar, PatternInterface.Toggle).Toggle(); Check("granted stays on", bar.IsChecked == true);
        Click(w, "Reset looks to defaults"); Wait(200); var d = new Settings();
        Check("reset", S.GlassClear == d.GlassClear && S.Accent == d.Accent && S.DockSize == d.DockSize && S.DockMagnify == d.DockMagnify && clear.Value == d.GlassClear && w.ResetTextForTest == "Undo" && !S.DockShowsBin);
        Click(w, "Reset looks to defaults"); Wait(200); Check("undo", S.GlassClear == 99 && S.Accent == "orange" && S.DockSize == 61 && S.DockMagnify == 0 && w.ResetTextForTest == "Reset");
        Click(w, "Quit Gloop"); Wait(50); Check("quit asked", asked.Last() == "quit" && w.IsVisible);

        // Closing right after a change must not lose it
        size.Go(90); size.Go(91); n = applies; w.Close(); Check("pending change applied on close", applies == n + 1 && S.DockSize == 91); Theme.Restyle(); Settings.Apply();
        Wait(700); Check("saved next to the test only", File.Exists(saved) && File.ReadAllText(saved).Contains("\"DockSize\":91"));
        var again = new SettingsWindow { ShowActivated = false }; again.Open(); Wait(100); Check("opens again with the values", again.ControlForTest<SettingSlider>("Size").Value == 91); again.Open(); Click(again, "Close"); Wait(50); Check("close button", !again.IsVisible);
        Console.WriteLine(_failed == 0 ? "all passed" : _failed + " failed");
    }

    /// The ring only appears with real keyboard focus, so draw the same style where it would be.
    static void Ring(Control c) => System.Windows.Documents.AdornerLayer.GetAdornerLayer(c)?.Add(new RingAdorner(c));
    class RingAdorner : System.Windows.Documents.Adorner
    {
        readonly Control _c; public RingAdorner(Control c) : base(c) { IsHitTestVisible = false; _c = new Control { Style = c.FocusVisualStyle }; AddVisualChild(_c); }
        protected override int VisualChildrenCount => 1; protected override Visual GetVisualChild(int i) => _c;
        protected override Size ArrangeOverride(Size s) { _c.Arrange(new Rect(AdornedElement.RenderSize)); return s; }
    }

    /// Pictures of the pages without showing a window or reading the screen.
    static bool End => Environment.GetEnvironmentVariable("ST_END") != null;
    static void Render(string to)
    {
        var size = Environment.GetEnvironmentVariable("ST_SIZE"); if (size != null) Settings.Current.TextSize = int.Parse(size);
        var w = new SettingsWindow { ShowActivated = false }; typeof(SettingsWindow).GetMethod("Sync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(w, null);
        var c = (FrameworkElement)w.Content; w.Content = null; var host = new Border { Child = c, Resources = w.Resources, Background = Theme.B(Theme.Current.Solid), Width = (size == "120" ? 930 : 776), Height = 596 }; TextElement.SetForeground(host, Theme.Current.InkB); TextElement.SetFontFamily(host, w.FontFamily); c.Opacity = 1;
        for (int i = 0; i < w.NavForTest.Items.Count; i++)
        {
            w.PageForTest = i; if (End) { host.UpdateLayout(); foreach (var v in ((Grid)typeof(SettingsWindow).GetField("_pages", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(w)).Children) ((ScrollViewer)((DockPanel)v).Children[1]).ScrollToEnd(); } host.Measure(new Size((size == "120" ? 930 : 776), 596)); host.Arrange(new Rect(0, 0, (size == "120" ? 930 : 776), 596)); host.UpdateLayout(); Wait(80);
            var b = new System.Windows.Media.Imaging.RenderTargetBitmap((size == "120" ? 1163 : 970), 745, 120, 120, PixelFormats.Pbgra32); b.Render(host); var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using (var o = File.Create(to + i + ".png")) e.Save(o);
        }
    }

    static void Shot()
    {
        var w = new SettingsWindow { ShowActivated = false, Topmost = false }; w.ThemeRequested += Theme.SetMode; w.Open();
        Native.SetWindowPos(w.BackingForTest, Native.HWND_TOPMOST, 0, 0, 0, 0, 0x13); Native.SetWindowPos(w.HwndForTest, Native.HWND_TOPMOST, 0, 0, 0, 0, 0x13);      // only so the picture is not of someone's window
        double sc; Native.PrimaryMonitor(out sc); int m = (int)(28 * sc); Wait(300);
        for (int i = 0; i < 7; i++) { w.PageForTest = i; if (i == 6) w.SetHotkeyResult(false, "Alt+Space"); if (i == 2) foreach (var n in new[] { "Size", "Show Recycle Bin", "Close" }) Ring(w.ControlForTest<Control>(n)); if (i == 1) { Wait(50); Ring((Control)w.ControlForTest<ListBox>("Theme").Items[0]); Ring((Control)w.ControlForTest<ListBox>("Accent").Items[2]); } Wait(250); Native.RECT r; Native.GetWindowRect(w.HwndForTest, out r); Console.WriteLine("RECT " + (r.Left + m) + " " + (r.Top + m) + " " + (r.Width - 2 * m) + " " + (r.Height - 2 * m)); Wait(1900); }
    }

    static void Idle()
    {
        var w = new SettingsWindow { ShowActivated = false }; w.Open(); Wait(2500); var p = System.Diagnostics.Process.GetCurrentProcess(); var a = p.TotalProcessorTime; Wait(9000); p.Refresh();
        Console.WriteLine("cpu while open and idle, 9 s: " + (p.TotalProcessorTime - a).TotalMilliseconds + " ms"); w.Close();
    }
}
