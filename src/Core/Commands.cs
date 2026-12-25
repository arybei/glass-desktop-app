using System;
using System.Collections.Generic;
using System.Linq;

namespace GlassDesktop
{
    /// Things Glass Desktop itself can do, for the search. The list is asked for anew each time.
    internal sealed class Command { public string Id, Name, Info, Icon = StartIcons.Settings; public string[] Words = new string[0]; public Action Run; }
    internal static class Commands
    {
        public static Func<IEnumerable<Command>> All = () => new Command[0];
        /// Any thread.
        public static System.Windows.Media.ImageSource Picture(string path, System.Windows.Media.Brush ink)
        {
            var pen = new System.Windows.Media.Pen(ink, 1.3) { StartLineCap = System.Windows.Media.PenLineCap.Round, EndLineCap = System.Windows.Media.PenLineCap.Round, LineJoin = System.Windows.Media.PenLineJoin.Round };
            var g = new System.Windows.Media.DrawingGroup(); g.Children.Add(new System.Windows.Media.GeometryDrawing(System.Windows.Media.Brushes.Transparent, null, new System.Windows.Media.RectangleGeometry(new System.Windows.Rect(0, 0, 24, 24)))); g.Children.Add(new System.Windows.Media.GeometryDrawing(null, pen, System.Windows.Media.Geometry.Parse(path)));
            var i = new System.Windows.Media.DrawingImage(g); i.Freeze(); return i;
        }
        public static double Score(Command c, MatchText q)
        {
            var s = Matcher.Score(q, new MatchText(c.Name)); if (s >= Matcher.Strong) return s;
            if (q.Tight.Length >= 3) foreach (var k in c.Words) if (Matcher.Score(q, new MatchText(k)) >= 800) return 720;
            return q.Tight.Length >= 3 && s > 0 ? s : 0;
        }
    }
}
