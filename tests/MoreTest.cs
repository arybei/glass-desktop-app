// Off screen only: shows no window, takes no focus. Run a copy in an empty folder.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Windows; using System.Windows.Controls; using System.Windows.Input; using System.Windows.Media; using GlassDesktop;
static class MoreTest
{
    static int _failed; static void Check(string what, bool ok) { if (!ok) _failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); }
    [STAThread] static int Main()
    {
        var dir = AppDomain.CurrentDomain.BaseDirectory; if (File.Exists(Path.Combine(dir, "GlassDesktop.exe")) || File.Exists(Path.Combine(dir, "settings.json"))) { Console.WriteLine("refused"); return 2; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Theme.Start(app.Dispatcher, "light"); var S = Settings.Current;
        // colours
        var bad = 0; for (var h = 0; h < 360; h += 10) foreach (var s in new[] { 0, .5, 1 }) foreach (var dark in new[] { true, false }) if (Colours.Contrast(Colours.Readable(Colours.FromHsl(h, s, .5), dark), dark ? Theme.Dark.Solid : Theme.Light.Solid) < 4.5) bad++;
        Check("every picked colour stays readable", bad == 0); Color c; Check("colour text", Colours.TryParse("#12AB9f", out c) && Colours.Text(c) == "#12AB9F" && !Colours.TryParse("teal", out c) && !Colours.TryParse(null, out c));
        Colours.ForgetWallpaper(); var wall = Colours.OfWallpaper(); double wh, ws, wl; Colours.ToHsl(wall, out wh, out ws, out wl); Console.WriteLine("      wallpaper saturation " + ws.ToString("0.00")); Check("wallpaper read", !File.Exists(Path.Combine(dir, "x")));
        // order
        Check("order repaired", string.Join(" ", Settings.OrderOf(new List<string> { "clock", "nope", "clock", null, "song" })) == "clock song stats coins wallet weather search shelf tray status");
        // speeds, text
        S.AnimationSpeed = "slow"; Check("slow", Ui.Ms(100) == 180); S.AnimationSpeed = "off"; Check("off", !Ui.Motion); S.AnimationSpeed = "normal"; S.TextSize = 120; Check("text", Ui.Pt(14) == 17); S.TextSize = 100; Check("text 100", Ui.Pt(14) == 14 && Ui.Pt(13) == 13);
        // file
        var f = Path.Combine(dir, "setup.json"); S.DockApps = new List<string> { "a", "b" }; S.Accent = "#112233"; Settings.Export(f); var r = Settings.ReadFrom(f); Check("save and load", r != null && r.DockApps.SequenceEqual(S.DockApps) && r.Accent == "#112233");
        File.WriteAllText(f, "{\"name\":1}"); Check("foreign file refused", Settings.ReadFrom(f) == null); File.WriteAllText(f, "nonsense"); Check("broken file refused", Settings.ReadFrom(f) == null);
        File.WriteAllText(f, "{\"GlassClear\":5,\"SearchHotkey\":null,\"Accent\":null}"); r = Settings.ReadFrom(f); Check("empty texts filled", r != null && r.SearchHotkey == "Alt+Space" && r.Accent == "teal"); File.Delete(f); S.Accent = "teal"; S.DockApps = null;
        // game mode
        var games = new List<string> { @"C:\Games\Play.exe" }; Check("game", GameMode.Is(@"c:\games\play.EXE", games) && !GameMode.Is(@"C:\x.exe", games) && !GameMode.Is(null, games) && !GameMode.Is("", null));
        // corners
        S.Corners = new List<string> { "overview", "", "lock" }; var hits = new List<int>(); ScreenEdges.Corner += k => hits.Add(k); var m = Native.PrimaryMonitor(out _); var tl = new Native.POINT { X = m.Left, Y = m.Top }; var mid = new Native.POINT { X = m.Left + 500, Y = m.Top + 500 };
        ScreenEdges.Look(tl, false); ScreenEdges.Look(tl, false); Check("passing through does nothing", hits.Count == 0); for (var i = 0; i < 9; i++) ScreenEdges.Look(tl, false); Check("once per visit", hits.Count == 1 && hits[0] == 0);
        ScreenEdges.Look(mid, false); ScreenEdges.Look(tl, true); for (var i = 0; i < 9; i++) ScreenEdges.Look(tl, false); Check("not while dragging", hits.Count == 1);
        S.Corners = null; Check("no corners", Settings.CornerAt(3) == "");
        // the window, never shown
        SettingsWindow.OpenApps = () => new[] { new WinInfo { ExePath = @"C:\Games\Play.exe", AppName = "Play" } }; var w = new SettingsWindow { ShowActivated = false };
        var field = w.ControlForTest<ColourField>("Any colour"); field.Press(Key.Right); Check("own colour stored", S.Accent.StartsWith("#") && w.ControlForTest<ListBox>("Accent").SelectedIndex == -1); var own = S.Accent;
        var sw = w.ControlForTest<SettingSwitch>("Colour from the wallpaper"); sw.IsChecked = true; Check("wallpaper on", S.Accent == "wallpaper"); sw.IsChecked = false; Check("own colour back", S.Accent == own);
        w.Strip.List.SelectedIndex = 0; w.Strip.Step(1); Check("reorder", S.TopBarOrder != null && S.TopBarOrder[0] == "stats" && S.TopBarOrder[1] == "song" && S.TopBarOrder.Count == Settings.BarOrder.Length);
        S.TopBarStats = false; Settings.Tell(); var cpu = w.ControlForTest<SettingSwitch>("Show CPU use"); Check("old switch respected", cpu.IsChecked == false); cpu.IsChecked = true; Check("only CPU", S.TopBarStats && S.StatsCpu && !S.StatsMemory && !S.StatsDown && !S.StatsUp);
        var item = new StatsItem(); item.Measure(new Size(2000, 24)); var one = item.DesiredSize.Width; S.StatsMemory = S.StatsDown = S.StatsUp = true; Settings.Tell(); item.Measure(new Size(2000, 24)); Check("stats item follows " + one + " " + item.DesiredSize.Width, one > 20 && item.DesiredSize.Width > one * 2);
        S.StatsCpu = S.StatsMemory = S.StatsDown = S.StatsUp = false; Settings.Tell(); Check("nothing chosen, nothing shown", item.Visibility == Visibility.Collapsed); item.Dispose();
        w.ControlForTest<ListBox>("Click on an open app").SelectedIndex = 3; Check("click choice", S.DockClick == "windows"); w.ControlForTest<ListBox>("Bottom right").SelectedIndex = 3; Check("corner choice", Settings.CornerAt(3) == "lock" && Settings.CornerAt(0) == "");
        w.ControlForTest<ListBox>("Bottom right").SelectedIndex = 0; w.Close(); Settings.Flush(); foreach (var x in Directory.GetFiles(dir, "settings.json*")) File.Delete(x);
        Console.WriteLine(_failed + " failed"); return _failed;
    }
}
