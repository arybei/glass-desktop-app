using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace GlassDesktop
{
    /// Which apps have the microphone or the camera open. Windows keeps a note of that for its own settings page; this waits for the note to change.
    internal static class Sensors
    {
        [DllImport("advapi32")] static extern int RegNotifyChangeKeyValue(SafeRegistryHandle k, bool all, int what, IntPtr ev, bool async);
        internal static string Notes = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
        public static List<string> Listening { get; private set; } = new List<string>(); public static List<string> Watching { get; private set; } = new List<string>(); public static event Action Changed;
        static int _users; static ManualResetEvent _end; static SynchronizationContext _ui;
        /// UI thread.
        public static void Start() { if (_users++ > 0) return; _ui = SynchronizationContext.Current; var end = _end = new ManualResetEvent(false); new Thread(() => Wait(end)) { IsBackground = true, Name = "Microphone and camera" }.Start(); }
        public static void Stop() { if (--_users > 0) return; _end.Set(); _end = null; }
        static void Wait(ManualResetEvent end)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Notes)) using (var news = new AutoResetEvent(false))
                {
                    if (k == null) return;
                    while (true)
                    {
                        RegNotifyChangeKeyValue(k.Handle, true, 5, news.SafeWaitHandle.DangerousGetHandle(), true); var mic = Users("microphone"); var cam = Users("webcam"); _ui?.Post(_ => { if (_users == 0 || mic.SequenceEqual(Listening) && cam.SequenceEqual(Watching)) return; Listening = mic; Watching = cam; Changed?.Invoke(); }, null);
                        // An app that crashed never says that it stopped, so look again while something is on.
                        if (WaitHandle.WaitAny(new WaitHandle[] { end, news }, mic.Count + cam.Count > 0 ? 5000 : Timeout.Infinite) == 0) return; if (end.WaitOne(150)) return;
                    }
                }
            }
            catch (Exception e) { Log.Write("microphone and camera: " + e.GetType().Name); }
        }
        /// Names of apps, in a steady order.
        internal static List<string> Users(string what)
        {
            var l = new List<string>(); using (var k = Registry.CurrentUser.OpenSubKey(Notes + "\\" + what)) { if (k == null) return l;
                foreach (var n in k.GetSubKeyNames()) if (n != "NonPackaged") using (var a = k.OpenSubKey(n)) if (InUse(a)) l.Add(Packaged(n));
                using (var plain = k.OpenSubKey("NonPackaged")) if (plain != null) foreach (var n in plain.GetSubKeyNames()) using (var a = plain.OpenSubKey(n)) if (InUse(a)) { var exe = n.Replace('#', '\\'); if (Runs(exe) && !exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) l.Add(NameOf(exe)); } }
            return l.Distinct().OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        static bool InUse(RegistryKey k) { if (k == null) return false; object a = k.GetValue("LastUsedTimeStart"), b = k.GetValue("LastUsedTimeStop"); return a is long && (long)a != 0 && b is long && (long)b == 0; }
        static bool Runs(string exe) { var me = Process.GetCurrentProcess().Id; var all = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)); try { return all.Any(p => p.Id != me); } finally { foreach (var p in all) p.Dispose(); } }
        static string Packaged(string family) { var a = AppCatalog.All.FirstOrDefault(x => x.Id.StartsWith(family + "!", StringComparison.OrdinalIgnoreCase)); if (a != null) return a.Name; var n = family.Split('_')[0]; return n.Substring(n.LastIndexOf('.') + 1); }
        static string NameOf(string exe) { var a = AppCatalog.All.FirstOrDefault(x => string.Equals(x.ExePath, exe, StringComparison.OrdinalIgnoreCase)); if (a != null) return a.Name; try { var d = FileVersionInfo.GetVersionInfo(exe).FileDescription; if (!string.IsNullOrWhiteSpace(d)) return d.Trim(); } catch (FileNotFoundException) { } return Path.GetFileNameWithoutExtension(exe); }
        internal static string Say() { string One(List<string> l, string what) => l.Count == 0 ? "" : string.Join(" and ", l) + (l.Count == 1 ? " uses the " : " use the ") + what; var a = One(Listening, "microphone"); var b = One(Watching, "camera"); return a + (a != "" && b != "" ? "\n" : "") + b; }
    }

    /// A microphone or a camera in the top bar while an app has it open. Gone the rest of the time.
    internal sealed class SensorItem : BarItem
    {
        internal const string Cam = "M4 7.500h9a2 2 0 0 1 2 2v5a2 2 0 0 1 -2 2h-9a2 2 0 0 1 -2 -2v-5a2 2 0 0 1 2 -2zM15 11l5-3v8l-5-3", Mic = "M12 4a2.500 2.500 0 0 1 2.500 2.500v5a2.500 2.500 0 0 1 -5 0v-5a2.500 2.500 0 0 1 2.500 -2.500zM6.500 11.500a5.500 5.500 0 0 0 11 0M12 17v3";
        FrameworkElement _mic, _cam; bool _running;
        public SensorItem() { Sensors.Changed += Update; Begin(); }
        protected override void Build()
        {
            var b = Theme.Current.IsDark ? Theme.B(Color.FromRgb(240, 165, 70)) : Theme.B(Color.FromRgb(178, 92, 8)); _mic = StartIcons.Draw(Mic, 17, b); _cam = StartIcons.Draw(Cam, 17, b); _cam.Margin = new Thickness(2, 0, 0, 0);
            Child = Button = new BarButton(new StackPanel { Orientation = Orientation.Horizontal, Children = { _mic, _cam } }, 24, new Thickness(6, 0, 6, 0), false, () => AppCatalog.Open(Sensors.Listening.Count > 0 ? "ms-settings:privacy-microphone" : "ms-settings:privacy-webcam"));
        }
        protected override void Configure() { var on = Settings.Current.TopBarSensors && !Disposed; if (on == _running) return; _running = on; if (on) Sensors.Start(); else Sensors.Stop(); }
        protected override void Update()
        {
            bool a = Sensors.Listening.Count > 0, b = Sensors.Watching.Count > 0; _mic.Visibility = a ? Visibility.Visible : Visibility.Collapsed; _cam.Visibility = b ? Visibility.Visible : Visibility.Collapsed; Visibility = _running && (a || b) ? Visibility.Visible : Visibility.Collapsed; var say = Sensors.Say(); Button.ToolTip = say; AutomationProperties.SetName(Button, say.Replace("\n", ", "));
        }
        protected override void Release() { if (_running) { _running = false; Sensors.Stop(); } Sensors.Changed -= Update; }
    }
}
