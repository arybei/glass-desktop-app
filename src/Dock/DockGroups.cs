using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;

namespace GlassDesktop
{
    public sealed class DockGroup { public string Id { get; set; } public string Name { get; set; } = "Group"; public List<string> Apps { get; set; } = new List<string>(); }

    /// Folders of apps in the dock. In the list of pins a group stands as "group:" and its id.
    internal static class DockGroups
    {
        const string Mark = "group:"; public static bool Is(string pin) => pin != null && pin.StartsWith(Mark, StringComparison.Ordinal);
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        /// Puts `app` onto `target` (an app or a group): changes both lists and returns the pin of the group, or null when nothing changed.
        public static string Join(List<string> pins, List<DockGroup> groups, string app, string target)
        {
            if (Is(app) || Same(app, target)) return null; var at = pins.FindIndex(p => Same(p, target)); if (at < 0 || !pins.Any(p => Same(p, app))) return null; DockGroup g;
            if (Is(target)) { g = Find(groups, target); if (g == null) return null; if (!g.Apps.Any(a => Same(a, app))) g.Apps.Add(app); }
            else { g = new DockGroup { Id = Guid.NewGuid().ToString("N").Substring(0, 8), Apps = { target, app } }; g.Name = FreeName(groups); groups.Add(g); pins[at] = Mark + g.Id; }
            pins.RemoveAll(p => Same(p, app)); return Mark + g.Id;
        }
        /// Takes an app out and puts it beside the group. A group of one becomes that app again.
        public static void Leave(List<string> pins, List<DockGroup> groups, string pin, string app)
        {
            var g = Find(groups, pin); var at = pins.IndexOf(pin); if (g == null || at < 0 || g.Apps.RemoveAll(a => Same(a, app)) == 0) return; if (!pins.Any(p => Same(p, app))) pins.Insert(at + 1, app); if (g.Apps.Count < 2) Dissolve(pins, groups, pin);
        }
        /// All its apps go back into the dock.
        public static void Dissolve(List<string> pins, List<DockGroup> groups, string pin)
        {
            var g = Find(groups, pin); var at = pins.IndexOf(pin); if (at < 0) return; pins.RemoveAt(at); if (g == null) return; groups.Remove(g); pins.InsertRange(at, g.Apps.Where(a => !pins.Any(p => Same(p, a))).ToList());
        }
        public static DockGroup Find(IEnumerable<DockGroup> groups, string pin) => Is(pin) ? groups?.FirstOrDefault(g => g != null && Mark + g.Id == pin) : null;
        static string FreeName(List<DockGroup> groups) { for (var n = 1; ; n++) { var name = n == 1 ? "Group" : "Group " + n; if (!groups.Any(g => g.Name == name)) return name; } }

        /// Up to four icons on a tile. Any thread.
        public static ImageSource Picture(IEnumerable<ImageSource> icons, bool dark)
        {
            var d = new DrawingGroup(); using (var c = d.Open())
            {
                c.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 100, 100)); c.DrawRoundedRectangle(Theme.B(dark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(30, 20, 28, 34)), new Pen(Theme.B(dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(34, 20, 28, 34)), 1.6), new Rect(5.8, 5.8, 88.4, 88.4), 21, 21); var n = 0;
                foreach (var i in icons.Take(4)) { if (i != null) c.DrawImage(i, new Rect(17 + n % 2 * 35, 17 + n / 2 * 35, 31, 31)); n++; }
            }
            RenderOptions.SetBitmapScalingMode(d, BitmapScalingMode.HighQuality); var r = new DrawingImage(d); r.Freeze(); return r;
        }
    }

    /// The apps of a group, above its icon in the dock.
    public sealed class GroupPopup : ToolWindow
    {
        const double CellW = 92, CellH = 94, Pad = 10, Head = 44; string _pin; double _x, _bottom; readonly Dictionary<string, Image> _images = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase); internal readonly List<Button> Cells = new List<Button>(); TextBox _name;
        internal Action<string> Launch = id => { var w = WindowTracker.Windows.FirstOrDefault(x => string.Equals(x.AppId, id, StringComparison.OrdinalIgnoreCase)); if (w != null) WindowTracker.Activate(w.Handle); else if (FilesApp.On && id == FilesApp.Explorer) FilesApp.Open(null); else if (DockHost.IsPath(id)) AppCatalog.Open(id); else AppCatalog.Launch(id); };
        /// Changes the lists; the app saves them and shows the dock anew.
        internal Action<Action<List<string>, List<DockGroup>>> Change; internal static Func<string, string> NameOf = id => AppCatalog.Find(id)?.Name ?? System.IO.Path.GetFileNameWithoutExtension(id);
        public GroupPopup() : base(true, Elevation.Panel, 16, "Group") { Settings.Changed += Again; Rebuild(); }
        DockGroup Now => DockGroups.Find(Settings.Current.DockGroups, _pin); internal TextBox NameBox => _name;
        public void ShowFor(string pin, double centreXpx, double bottomYpx) { if (IsOpen && pin == _pin) { Dismiss(); return; } _pin = pin; _x = centreXpx; _bottom = bottomYpx; if (Now == null) return; Rebuild(); Appear(); FocusOn(Cells.FirstOrDefault()); }
        void Again() { if (!IsOpen || _name != null && _name.IsKeyboardFocused) return; if (Now == null) Vanish(false); else Rebuild(); }
        protected override void OnClosed(EventArgs e) { Settings.Changed -= Again; base.OnClosed(e); } protected override void OnHidden() { Rename(); }
        protected override void Lay() { var g = Now; if (g == null) return; double s; var m = MonitorAt(_x, _bottom - 1, out s).rcMonitor; int n = Math.Max(1, g.Apps.Count), cols = Math.Max(2, Math.Min(5, n)); double w = cols * CellW + 2 * Pad + 2, h = Head + (n + cols - 1) / cols * CellH + Pad + 2; Fit(Clamp(_x - w * s / 2, m.Left + 8 * s, m.Right - (w + 8) * s), Math.Max(m.Top + 8 * s, _bottom - h * s), w, h, s); }
        void Rename() { var g = Now; if (g == null || _name == null) return; var t = _name.Text.Trim(); if (t.Length > 0 && t != g.Name) { var pin = _pin; Change?.Invoke((p, gs) => { var x = DockGroups.Find(gs, pin); if (x != null) x.Name = t; }); } }
        protected override UIElement Build()
        {
            var t = Theme.Current; Cells.Clear(); _images.Clear(); _name = null; var g = Now; if (g == null) return new Border(); var all = new DockPanel();
            _name = new TextBox { Text = g.Name, MaxLength = 40, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = t.InkB, CaretBrush = t.InkB, SelectionBrush = t.AccentB, FontSize = Ui.Pt(14), FontWeight = FontWeights.SemiBold, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Height = Head - 6, Margin = new Thickness(Pad, 6, Pad, 0), ToolTip = "Click to rename" }; AutomationProperties.SetName(_name, "Name of the group"); _name.LostKeyboardFocus += (s, e) => Rename(); _name.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Rename(); FocusOn(Cells.FirstOrDefault()); } };
            DockPanel.SetDock(_name, Dock.Top); all.Children.Add(_name); var grid = new WrapPanel { Margin = new Thickness(Pad, 0, Pad, Pad) }; foreach (var a in g.Apps) grid.Children.Add(Cell(a)); all.Children.Add(grid); Icons(g.Apps.ToList()); return all;
        }
        UIElement Cell(string id)
        {
            var t = Theme.Current; var i = StartIcons.Picture(44); i.Margin = new Thickness(0, 10, 0, 0); _images[id] = i; var text = Ui.Text(NameOf(id), t.InkB, 12); text.TextAlignment = TextAlignment.Center; text.Margin = new Thickness(6, 8, 6, 0);
            var b = new PanelButton(10, NameOf(id)) { Width = CellW, Height = CellH - 4, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, Content = new StackPanel { Children = { i, text } } }; b.Click += (s, e) => { Vanish(false); Launch(id); }; Cells.Add(b);
            var x = ToolButton.Make("m7 7 10 10M17 7 7 17", "Take out of the group", () => { var pin = _pin; Change?.Invoke((p, gs) => DockGroups.Leave(p, gs, pin, id)); }, 22); x.HorizontalAlignment = HorizontalAlignment.Right; x.VerticalAlignment = VerticalAlignment.Top; x.Margin = new Thickness(0, 4, 4, 0); x.Opacity = 0; x.Background = Theme.B(t.Solid);
            var g = new Grid { Width = CellW, Height = CellH, Children = { b, x } }; g.MouseEnter += (s, e) => x.Opacity = 1; g.MouseLeave += (s, e) => x.Opacity = x.IsKeyboardFocused ? 1 : 0; x.GotKeyboardFocus += (s, e) => x.Opacity = 1; x.LostKeyboardFocus += (s, e) => x.Opacity = 0; return g;
        }
        async void Icons(List<string> ids)
        {
            double s; MonitorAt(_x, _bottom - 1, out s); var px = (int)Math.Round(44 * s); foreach (var id in ids) { ImageSource i = null; try { i = await Task.Run(() => DockHost.IsPath(id) ? AppCatalog.GetFileIcon(id, px) : AppCatalog.GetIcon(id, px)); } catch (Exception x) { Log.Write("group icon: " + x.GetType().Name); } Image to; if (_images.TryGetValue(id, out to)) to.Source = i; }
        }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } else base.OnPreviewKeyDown(e); }
    }
}
