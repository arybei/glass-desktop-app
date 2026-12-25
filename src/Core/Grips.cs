using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassDesktop
{
    /// Where a window was and how large. X and Y in physical pixels, W and H in DIPs; 0 = its own size.
    public sealed class WindowSpot { public double X { get; set; } public double Y { get; set; } public double W { get; set; } public double H { get; set; } }
    internal static class Places
    {
        public static WindowSpot Of(string window) { WindowSpot s = null; Settings.Current.Places?.TryGetValue(window, out s); return s; }
        public static void Keep(string window, double x, double y, double w, double h) { if (Settings.Current.Places == null) Settings.Current.Places = new System.Collections.Generic.Dictionary<string, WindowSpot>(); Settings.Current.Places[window] = new WindowSpot { X = x, Y = y, W = w, H = h }; Settings.SaveSoon(); }
    }
    /// The right edge, the lower edge and the corner between them change the size of a window that has no frame.
    internal static class Grips
    {
        public static Grid Around(UIElement content, Func<Size> size, Func<double> scale, Action<double, double> set, Action done)
        {
            var g = new Grid { Children = { content } };
            void Add(bool x, bool y)
            {
                var b = new Border { Background = Brushes.Transparent, Cursor = x && y ? Cursors.SizeNWSE : x ? Cursors.SizeWE : Cursors.SizeNS, HorizontalAlignment = x ? HorizontalAlignment.Right : HorizontalAlignment.Stretch, VerticalAlignment = y ? VerticalAlignment.Bottom : VerticalAlignment.Stretch }; if (x) b.Width = y ? 14 : 5; if (y) b.Height = x ? 14 : 5;
                var from = new Native.POINT(); var was = new Size(); b.MouseLeftButtonDown += (s, e) => { e.Handled = true; Native.GetCursorPos(out from); was = size(); b.CaptureMouse(); };
                b.MouseMove += (s, e) => { if (!b.IsMouseCaptured) return; Native.POINT p; Native.GetCursorPos(out p); var k = scale(); set(was.Width + (x ? (p.X - from.X) / k : 0), was.Height + (y ? (p.Y - from.Y) / k : 0)); };
                b.MouseLeftButtonUp += (s, e) => { if (!b.IsMouseCaptured) return; e.Handled = true; b.ReleaseMouseCapture(); }; b.LostMouseCapture += (s, e) => done(); g.Children.Add(b);
            }
            Add(true, false); Add(false, true); Add(true, true); return g;
        }
    }
}
