using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

/// Installs Gloop for this user, without administrator rights. The app starts it with /update to replace itself.
///   /quiet  no window     /update  replace the copy in /dir and start it again     /dir=X  another folder     /alone  leave running copies alone and start nothing (tests)
static class Setup
{
    static readonly string[] Files = { "GlassDesktop.exe", "GlassDesktop.exe.config", "GlassFiles.exe" }, Data = { "settings.json", "notes.json", "coins.json", "songs.json", "search-usage.json", "files.json" };
    const string Entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesktop"; static string _dir; static bool _alone, _update;
    static string Version { get { var v = Assembly.GetExecutingAssembly().GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; } }
    static string Exe => Path.Combine(_dir, Files[0]);

    [STAThread] static int Main(string[] a)
    {
        bool Has(string s) => a.Any(x => string.Equals(x, s, StringComparison.OrdinalIgnoreCase)); _alone = Has("/alone"); _update = Has("/update"); var to = a.FirstOrDefault(x => x.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase));
        _dir = Path.GetFullPath(to != null ? to.Substring(5).Trim('"') : Installed() ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Gloop")).TrimEnd('\\');
        if (Environment.OSVersion.Version.Build < 22000) { if (!Has("/quiet")) MessageBox.Show("Gloop needs Windows 11.", "Gloop"); return 4; }
        if (_update || Has("/quiet"))
        {
            try { Install(); if (!_alone) Open(); return 0; }
            catch (Exception x) { if (!_alone && File.Exists(Exe)) Open(); if (!Has("/quiet")) MessageBox.Show("The update did not work, the version you had is still there.\n\n" + Plain(x), "Gloop"); else Console.Error.WriteLine(x.Message); return 1; }
        }
        return new Application().Run(new SetupWindow());
    }
    static string Installed() { using (var k = Registry.CurrentUser.OpenSubKey(Entry)) { var d = k?.GetValue("InstallLocation") as string; return !string.IsNullOrEmpty(d) && Directory.Exists(d) ? d : null; } }
    static string Plain(Exception x) => x is UnauthorizedAccessException ? "Windows does not allow writing to that folder." : x.Message;
    static void Open() { using (Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true, WorkingDirectory = _dir })) { } }

    static List<Process> Running() => Process.GetProcessesByName("GlassDesktop").ToList();
    static string PathOf(Process p) { try { return p.MainModule.FileName; } catch (Exception) { return null; } }
    /// Asks a running copy to close and returns its folder.
    static string Quit()
    {
        var p = Running(); if (p.Count == 0) return null; var path = p.Select(PathOf).FirstOrDefault(x => x != null); if (path == null) throw new InvalidOperationException("Gloop is running. Quit it first, then try again.");
        using (var q = Process.Start(new ProcessStartInfo(path, "--quit") { UseShellExecute = false })) q.WaitForExit(10000);
        var until = Environment.TickCount + 25000; while (Running().Count > 0) { if (Environment.TickCount - until > 0) throw new InvalidOperationException("Gloop did not close. Quit it first, then try again."); System.Threading.Thread.Sleep(200); } return Path.GetDirectoryName(path);
    }
    static void Install()
    {
        var old = _alone ? null : Quit(); Directory.CreateDirectory(_dir);
        // Everything is written beside the old files first; then names are swapped, and swapped back if one refuses.
        var me = Assembly.GetExecutingAssembly(); foreach (var f in Files) using (var s = me.GetManifestResourceStream(f)) using (var t = File.Create(Path.Combine(_dir, f + ".new"))) s.CopyTo(t);
        var done = new List<string>();
        try { foreach (var f in Files) { var p = Path.Combine(_dir, f); File.Delete(p + ".old"); if (File.Exists(p)) Again(() => File.Move(p, p + ".old")); done.Add(p); File.Move(p + ".new", p); } }
        catch { foreach (var p in done) if (File.Exists(p + ".old")) { File.Delete(p); File.Move(p + ".old", p); } foreach (var f in Files) File.Delete(Path.Combine(_dir, f + ".new")); throw; }
        foreach (var f in Files) try { File.Delete(Path.Combine(_dir, f + ".old")); } catch (Exception) { }
        // A copy that ran from another folder: take over what was set there.
        if (old != null && !_update && !string.Equals(old, _dir, StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.Combine(_dir, Data[0]))) foreach (var f in Data) { var from = Path.Combine(old, f); if (File.Exists(from)) File.Copy(from, Path.Combine(_dir, f), true); }
        Register();
    }
    static void Again(Action a) { for (var i = 0; ; i++) try { a(); return; } catch (IOException) { if (i >= 25) throw; System.Threading.Thread.Sleep(200); } }
    static void Register()
    {
        // An update of a copy that was only unzipped somewhere stays that.
        if (_update && !string.Equals(Installed(), _dir, StringComparison.OrdinalIgnoreCase)) return;
        using (var k = Registry.CurrentUser.CreateSubKey(Entry))
        {
            k.SetValue("DisplayName", "Gloop"); k.SetValue("DisplayVersion", Version); k.SetValue("DisplayIcon", Exe); k.SetValue("Publisher", "arybei"); k.SetValue("InstallLocation", _dir); k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall"); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            k.SetValue("EstimatedSize", (int)(Files.Sum(f => new FileInfo(Path.Combine(_dir, f)).Length) / 1024));
        }
        try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Glass Desktop.lnk")); } catch (Exception) { }      // its name until 1.3
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); object Call(object o, string n, BindingFlags b, params object[] v) => o.GetType().InvokeMember(n, b, null, o, v);
        var link = Call(shell, "CreateShortcut", BindingFlags.InvokeMethod, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Gloop.lnk")); Call(link, "TargetPath", BindingFlags.SetProperty, Exe); Call(link, "WorkingDirectory", BindingFlags.SetProperty, _dir); Call(link, "Description", BindingFlags.SetProperty, "Dock, top bar and search"); Call(link, "Save", BindingFlags.InvokeMethod);
    }

    internal sealed class SetupWindow : Window
    {
        static Brush B(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
        static readonly Brush Back = B(30, 34, 37), Ink = B(238, 240, 241), Sub = B(170, 176, 180), Accent = B(110, 190, 205), Quiet = B(48, 53, 57), Dark = B(18, 24, 27);
        static TextBlock Text(string s, double size, Brush b, bool bold = false) => new TextBlock { Text = s, FontSize = size, Foreground = b, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
        static Button Button(string s, bool main)
        {
            var f = new FrameworkElementFactory(typeof(Border)); f.SetValue(Border.CornerRadiusProperty, new CornerRadius(8)); f.SetValue(Border.PaddingProperty, new Thickness(18, 0, 18, 0)); f.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent }); var c = new FrameworkElementFactory(typeof(ContentPresenter)); c.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center); c.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center); f.AppendChild(c);
            var t = new ControlTemplate(typeof(Button)) { VisualTree = f }; foreach (var p in new[] { IsMouseOverProperty, IsKeyboardFocusedProperty }) t.Triggers.Add(new Trigger { Property = p, Value = true, Setters = { new Setter(OpacityProperty, .85) } }); t.Triggers.Add(new Trigger { Property = IsEnabledProperty, Value = false, Setters = { new Setter(OpacityProperty, .45) } });
            var b = new Button { Template = t, Height = 36, Background = main ? Accent : Quiet, Content = Text(s, 14, main ? Dark : Ink, main), Margin = new Thickness(8, 0, 0, 0), IsDefault = main, IsCancel = !main }; AutomationProperties.SetName(b, s); return b;
        }
        public SetupWindow()
        {
            Title = "Install Gloop"; Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = Back; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            var had = File.Exists(Exe); var head = Text("Gloop " + Version, 20, Ink, true); var say = Text(had ? "Updates the copy on this PC. Your settings stay." : "A dock, top bar and search for Windows 11. It is installed only for you, in:", 14, Sub); say.Margin = new Thickness(0, 8, 0, 0); var where = Text(_dir, 13, Sub); where.Margin = new Thickness(0, 6, 0, 0); if (had) where.Visibility = Visibility.Collapsed;
            var note = Text("Playing games with a strict anti-cheat, such as VALORANT? Quit Gloop first.", 13, Sub); note.Margin = new Thickness(0, 16, 0, 0);
            var no = Button("Cancel", false); var yes = Button(had ? "Update" : "Install", true); var ok = false; no.Click += (s, e) => Close();
            yes.Click += async (s, e) =>
            {
                if (ok) { Close(); return; } yes.IsEnabled = no.IsEnabled = false; ((TextBlock)yes.Content).Text = "Installing"; Exception bad = null; await Task.Run(() => { var t = new System.Threading.Thread(() => { try { Install(); if (!_alone) Open(); } catch (Exception x) { bad = x; } }); t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start(); t.Join(); });
                yes.IsEnabled = true; if (bad != null) { no.IsEnabled = true; ((TextBlock)yes.Content).Text = "Try again"; say.Text = "That did not work. " + Plain(bad); return; }
                ok = true; no.Visibility = where.Visibility = Visibility.Collapsed; ((TextBlock)yes.Content).Text = "Done"; AutomationProperties.SetName(yes, "Done"); say.Text = "Installed and running. Open it again any time from the Windows search, that shows the settings.";
            };
            Closing += (s, e) => { if (!yes.IsEnabled) e.Cancel = true; };
            Content = new StackPanel { Margin = new Thickness(24, 20, 24, 24), Children = { head, say, where, note, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0), Children = { no, yes } } } };
        }
    }
}
