// Phone audio as far as it goes without playing anything: lists, creates, lets go. Never connects to the phone. Prints no names.
using System; using System.IO; using System.Linq; using System.Reflection; using System.Threading.Tasks; using System.Windows; using System.Windows.Controls; using System.Windows.Media; using System.Windows.Media.Imaging; using System.Windows.Threading; using Windows.Media.Audio;
namespace GlassDesktop
{
    static class PhoneTest
    {
        static int _bad; static void Check(string s, bool ok) { if (!ok) _bad++; Console.WriteLine((ok ? "ok    " : "WRONG ") + s); }
        static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
        [STAThread] static int Main(string[] a)
        {
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher)); Theme.Start(Dispatcher.CurrentDispatcher, "dark");
            var t = PhoneAudio.Look(); for (var i = 0; i < 160 && !t.IsCompleted; i++) Pump(50); Check("asked Windows for phones, found " + PhoneAudio.All.Count, t.IsCompleted); if (PhoneAudio.All.Count == 0) { Console.WriteLine("no phone paired"); return _bad; }
            var p = PhoneAudio.All[0]; Console.WriteLine(p.Bare != 0 ? "paired, without sound yet" : "sound is set up"); var c = p.Bare != 0 ? null : AudioPlaybackConnection.TryCreateFromId(p.Id); if (p.Bare == 0) Check("Windows lets us be its speaker, closed until asked", c != null && c.State == AudioPlaybackConnectionState.Closed); c?.Dispose();
            var w = new QuickPanelWindow(); Pump(1200); var root = (Grid)typeof(QuickPanelWindow).GetField("_root", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(w); var box = (System.Collections.Generic.List<FrameworkElement>)typeof(QuickPanelWindow).GetField("_phoneRows", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(w);
            var fired = 0; PhoneAudio.Connected += x => fired++; var put = typeof(PhoneAudio).GetMethod("Put", BindingFlags.Static | BindingFlags.NonPublic); foreach (PhoneState s in Enum.GetValues(typeof(PhoneState))) { put.Invoke(null, new object[] { p.Id, s, s == PhoneState.Failed ? "Did not connect" : "" }); var row = (SwitchRow)box[0]; Check(s + ": \"" + row.StateText + "\", switch " + (row.IsChecked == true ? "on" : "off"), row.IsChecked == PhoneAudio.IsOn(p) && row.StateText.Length > 0); }
            Check("tells once when connected", fired == 1); put.Invoke(null, new object[] { p.Id, a.Length > 1 ? PhoneState.Waiting : PhoneState.On, "" });
            // only the rows from microphone to night light: nothing private is in the picture
            var r = (SwitchRow)box[0]; r.ToolTip = null; w.Content = null; root.Opacity = 1; root.Background = Theme.B(Theme.Current.Solid); root.Measure(new Size(356, 920)); root.Arrange(new Rect(0, 0, 356, 920)); root.UpdateLayout(); Pump(300); var at = r.TranslatePoint(new Point(), root);
            var b = new RenderTargetBitmap(420, 170, 120, 120, PixelFormats.Pbgra32); root.RenderTransform = null; root.BeginAnimation(UIElement.OpacityProperty, null); root.Opacity = 1; root.UpdateLayout(); b = new RenderTargetBitmap(445, 1150, 120, 120, PixelFormats.Pbgra32); b.Render(root); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(new CroppedBitmap(b, new Int32Rect(0, (int)((at.Y - 46) * 1.25), 445, 170)))); using (var f = File.Create(a[0])) e.Save(f);
            Console.WriteLine(_bad + " wrong"); w.Close(); return _bad;
        }
    }
}
