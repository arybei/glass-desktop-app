// Two test windows side by side over a magenta one: no magenta may show at the top, between them or at the bottom. Takes about two seconds.
using System; using System.Collections.Generic; using System.Linq; using System.Runtime.InteropServices; using System.Windows.Forms;
namespace GlassDesktop
{
    static class SeamTest
    {
        [DllImport("user32")] static extern IntPtr GetDC(IntPtr h); [DllImport("gdi32")] static extern uint GetPixel(IntPtr d, int x, int y);
        sealed class F : Form { protected override bool ShowWithoutActivation => true; protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000088; return p; } } }
        static F Make(System.Drawing.Color c, bool frame) { var f = new F { BackColor = c, FormBorderStyle = frame ? FormBorderStyle.Sizable : FormBorderStyle.None, StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.None }; f.Show(); return f; }
        static void Wait(int ms) { var e = Environment.TickCount + ms; while (Environment.TickCount < e) { Application.DoEvents(); System.Threading.Thread.Sleep(5); } }
        static int _bad; static void Check(string s, bool ok) { if (!ok) _bad++; Console.WriteLine((ok ? "ok    " : "WRONG ") + s); }
        /// Pixels that let the magenta through.
        static int Through(int x, int y, int dx, int dy, int n) { var d = GetDC(IntPtr.Zero); var c = 0; for (var i = 0; i < n; i++) { var p = GetPixel(d, x + i * dx, y + i * dy); int r = (int)(p & 255), g = (int)(p >> 8 & 255), b = (int)(p >> 16 & 255); if (r - g > 25 && b - g > 25) c++; } return c; }
        static string Say(Native.RECT r) => r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom;
        [STAThread] static int Main()
        {
            foreach (var at in new[] { 60, 2620 })
            {
                var bg = Make(System.Drawing.Color.Magenta, false); Native.SetWindowPos(bg.Handle, new IntPtr(-1), at, 100, 480, 260, 0x10); var a = Make(System.Drawing.Color.White, true); var b = Make(System.Drawing.Color.White, true); var z = new Native.RECT { Left = at + 20, Top = 120, Right = at + 460, Bottom = 340 };
                var s = new WindowZones.Screen { Handle = Native.MonitorFromWindow(bg.Handle, 2), Device = "test", Area = z, Work = z, Zones = ZoneMath.Split(z, new[] { .5, .5 }) }; WindowZones.Snap(a.Handle, s, 0, 0); WindowZones.Snap(b.Handle, s, 1, 1); Wait(350); var mid = s.Zones[0].Right;
                Check(at + " top", Through(at + 120, 120, 0, 1, 5) == 0 && Through(at + 340, 120, 0, 1, 5) == 0); Check(at + " between", Through(mid - 6, 280, 1, 0, 12) == 0); Check(at + " bottom", Through(at + 120, 335, 0, 1, 5) == 0); Check(at + " outer sides", Through(at + 20, 280, 1, 0, 5) == 0 && Through(at + 455, 280, 1, 0, 5) == 0);
                Check(at + " fills its column exactly " + Say(Win.Frame(a.Handle)), Say(Win.Frame(a.Handle)) == Say(s.Zones[0]) && Say(Win.Frame(b.Handle)) == Say(s.Zones[1])); WindowZones.Corners(a.Handle, false); Wait(80); Check(at + " its line is back when it leaves", !Win.Flat.Contains(a.Handle)); a.Dispose(); b.Dispose(); bg.Dispose(); WindowZones.Known.Clear();
            }
            Console.WriteLine(_bad + " wrong"); return _bad;
        }
    }
}
