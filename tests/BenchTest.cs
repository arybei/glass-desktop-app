// One round of numbers about the whole PC, about 15 seconds: BenchTest on|off. tests/bench.sh runs it with and without Glass Desktop.
using System; using System.Collections.Generic; using System.Diagnostics; using System.Globalization; using System.Linq; using System.Runtime.InteropServices; using System.Threading; using System.Threading.Tasks; using System.Windows.Forms;
static class BenchTest
{
    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user); [DllImport("dwmapi")] static extern int DwmFlush(); [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f);
    [StructLayout(LayoutKind.Sequential)] struct MEM { public uint Length, Load; public ulong Total, Free, a, b, c, d, e; } [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref MEM m); [DllImport("winmm")] static extern int timeBeginPeriod(int p);
    sealed class F : Form { protected override bool ShowWithoutActivation => true; protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x080000A8; return p; } } }
    static double Cpu(string name) => Process.GetProcessesByName(name).Sum(p => { try { return p.TotalProcessorTime.TotalSeconds; } catch (Exception) { return 0; } });
    static double[] Gpu() { try { using (var p = Process.Start(new ProcessStartInfo("nvidia-smi", "--query-gpu=utilization.gpu,memory.used,power.draw --format=csv,noheader,nounits") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })) return p.StandardOutput.ReadToEnd().Trim().Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray(); } catch (Exception) { return new[] { -1.0, -1, -1 }; } }
    static double Spin(int ms) { var t = Stopwatch.StartNew(); double x = 1; long n = 0; while (t.ElapsedMilliseconds < ms) { for (var i = 0; i < 20000; i++) x = Math.Sqrt(x + i) * 1.0001; n++; } return x > 0 ? n * 1000.0 / t.ElapsedMilliseconds : 0; }
    static string N(double v, string f = "0.00") => v.ToString(f, CultureInfo.InvariantCulture);
    [STAThread] static void Main(string[] a)
    {
        timeBeginPeriod(1); var o = new List<string> { a[0] }; void Add(string k, double v, string f = "0.00") => o.Add(k + "=" + N(v, f)); long i0, k0, u0, i1, k1, u1;
        // at rest
        var g = new List<double[]>(); double ours = Cpu("GlassDesktop") + Cpu("GlassFiles"), dwm = Cpu("dwm"); GetSystemTimes(out i0, out k0, out u0); var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 7000) { Thread.Sleep(900); g.Add(Gpu()); } GetSystemTimes(out i1, out k1, out u1); var s = t.Elapsed.TotalSeconds;
        Add("restCpu%", 100 - 100.0 * (i1 - i0) / (k1 - k0 + u1 - u0)); Add("oursCpu%", (Cpu("GlassDesktop") + Cpu("GlassFiles") - ours) / s / Environment.ProcessorCount * 100, "0.000"); Add("gpu%", g.Average(x => x[0])); Add("vramMB", g.Average(x => x[1]), "0"); Add("watt", g.Average(x => x[2]));
        var m = new MEM { Length = 64 }; GlobalMemoryStatusEx(ref m); Add("usedMB", (m.Total - m.Free) / 1048576.0, "0"); Add("oursMB", Process.GetProcessesByName("GlassDesktop").Concat(Process.GetProcessesByName("GlassFiles")).Sum(p => p.PrivateMemorySize64) / 1048576.0, "0");
        // how evenly the screen is drawn while something moves
        var f = new F { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, BackColor = System.Drawing.Color.Gray, ShowInTaskbar = false }; f.Show(); var d = new List<double>(); t.Restart(); double last = 0; var n = 0; while (t.ElapsedMilliseconds < 4000) { SetWindowPos(f.Handle, new IntPtr(-1), 300 + n++ % 400, 700, 60, 60, 0x10); Application.DoEvents(); DwmFlush(); var now = t.Elapsed.TotalMilliseconds; d.Add(now - last); last = now; } f.Dispose();
        d.RemoveRange(0, 20); d.Sort(); var mid = d[d.Count / 2]; Add("fps", 1000 / d.Average(), "0.0"); Add("frame99ms", d[(int)(d.Count * .99)]); Add("frameMaxMs", d[d.Count - 1]); Add("late%", 100.0 * d.Count(x => x > mid * 1.8) / d.Count);
        // raw speed
        Add("oneCore", Enumerable.Range(0, 3).Max(_ => Spin(400)), "0"); var c = Environment.ProcessorCount; Add("allCores", Enumerable.Range(0, 2).Max(_ => { var r = new double[c]; var th = Enumerable.Range(0, c).Select(j => new Thread(() => r[j] = Spin(700))).ToList(); th.ForEach(x => x.Start()); th.ForEach(x => x.Join()); return r.Sum(); }), "0"); Console.WriteLine(string.Join(" ", o));
    }
}
