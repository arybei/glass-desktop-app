using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// Files parked at the top of the screen. Only their places are kept, and only until the app ends; the files themselves stay where they are.
    internal static class Shelf
    {
        public static readonly List<string> Files = new List<string>(); public static event Action Changed; public static ShelfWindow Window;
        public static void Add(IEnumerable<string> f) { foreach (var x in f) if (!Files.Contains(x, StringComparer.OrdinalIgnoreCase)) Files.Add(x); Changed?.Invoke(); }
        public static void Remove(IEnumerable<string> f) { foreach (var x in f.ToList()) Files.Remove(x); Changed?.Invoke(); }
        internal static string[] From(DragEventArgs e) { try { return e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null; } catch (Exception) { return null; } }
        /// Whoever lets go here must not lose the original, so it is never a move.
        internal static void Over(DragEventArgs e) { e.Effects = !Settings.Current.DropShelf || ShelfWindow.Dragging || !e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.None : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy; e.Handled = true; }
        /// The top bar takes files too.
        public static void Attach(TopBarWindow bar)
        {
            bar.AllowDrop = true; bar.DragEnter += (s, e) => { Over(e); if (e.Effects != DragDropEffects.None) Window?.Offer(bar.Area); }; bar.DragOver += (s, e) => Over(e); bar.DragLeave += (s, e) => Window?.Leave();
            bar.Drop += (s, e) => { Over(e); var f = e.Effects == DragDropEffects.None ? null : From(e); if (f != null) { Add(f); Window?.Offer(bar.Area); } };
        }
    }

    /// In the bar while something lies on the shelf.
    internal sealed class ShelfItem : BarItem
    {
        TextBlock _count; public event Action Clicked; public ShelfItem() { Shelf.Changed += Update; Begin(); }
        protected override void Build() { var t = Theme.Current; _count = Ui.Text("", t.InkB, 13); _count.Margin = new Thickness(6, 0, 0, 0); Child = Button = new BarButton(new StackPanel { Orientation = Orientation.Horizontal, Children = { StartIcons.Draw(ShelfWindow.Icon, 16, t.InkB), _count } }, 24, new Thickness(8, 0, 8, 0), false, () => Clicked?.Invoke()); }
        protected override void Update() { var n = Shelf.Files.Count; Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; _count.Text = n.ToString(); AutomationProperties.SetName(Button, "Shelf, " + n + (n == 1 ? " file" : " files")); }
        protected override void Release() => Shelf.Changed -= Update;
    }

    internal sealed class ShelfWindow : ToolWindow
    {
        internal const string Icon = "M4 13v4.500A1.500 1.500 0 0 0 5.500 19h13a1.500 1.500 0 0 0 1.500-1.500V13M4 13l2.500-7.500h11L20 13M4 13h4.500l1.200 2.500h4.600l1.200-2.500H20"; const double Tile = 92, Head = 44, Pad = 10; internal static bool Dragging;
        readonly DispatcherTimer _leave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) }; Native.RECT _bar; int _cols = 3, _rows = 1; Point _from; string[] _held;
        public ShelfWindow() : base(false, Elevation.Panel, 16, "Shelf")
        {
            Shelf.Window = this; Shelf.Changed += Again; AllowDrop = true; DragEnter += (s, e) => { _leave.Stop(); Shelf.Over(e); }; DragOver += (s, e) => { _leave.Stop(); Shelf.Over(e); }; DragLeave += (s, e) => Leave();
            Drop += (s, e) => { Shelf.Over(e); var f = e.Effects == DragDropEffects.None ? null : Shelf.From(e); if (f != null) Shelf.Add(f); }; _leave.Tick += (s, e) => { _leave.Stop(); if (Shelf.Files.Count == 0) Vanish(false); };
            MouseMove += (s, e) => Pull(e); MouseLeftButtonUp += (s, e) => _held = null; Rebuild();
        }
        void Again() { Rebuild(); if (IsOpen) Lay(); if (Shelf.Files.Count == 0 && IsOpen) Leave(); }
        public void Offer(Native.RECT bar) { _leave.Stop(); _bar = bar; if (IsOpen) Lay(); else Appear(); }
        public void Leave() { _leave.Stop(); _leave.Start(); }
        public void Toggle(Native.RECT bar) { if (IsOpen) Vanish(false); else Offer(bar); }
        protected override void Lay()
        {
            double s; var m = MonitorAt((_bar.Left + _bar.Right) / 2.0, _bar.Top + 1, out s).rcMonitor; double w = _cols * Tile + 2 * Pad + 4 /* slack: windows round down to whole pixels; too tight and a scroll bar pushes the last tile out of sight */, h = Head + _rows * Tile + Pad + 4; Fit(m.Left + (m.Width - w * s) / 2, _bar.Bottom + 8 * s, w, h, s);
        }
        protected override UIElement Build()
        {
            var t = Theme.Current; var f = Shelf.Files.ToList(); _cols = Math.Max(3, Math.Min(6, f.Count)); _rows = Math.Max(1, Math.Min(4, (f.Count + _cols - 1) / _cols));
            var title = Ui.Text(f.Count > 1 ? "Drag all " + f.Count : "Shelf", t.InkB, 13, FontWeights.SemiBold); var grip = new Border { Background = System.Windows.Media.Brushes.Transparent, Child = title, Padding = new Thickness(16, 0, 0, 0) }; if (f.Count > 1) { grip.Cursor = Cursors.Hand; Holds(grip, f.ToArray()); }
            var close = ToolButton.Make("m6 6 12 12M18 6 6 18", "Close the shelf", () => Vanish(false)); close.Margin = new Thickness(0, 0, 8, 0); var clear = ToolButton.Make(ToolIcons.Trash, "Clear the shelf. The files stay where they are", () => Shelf.Remove(Shelf.Files)); clear.Visibility = f.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var head = new DockPanel { Height = Head }; DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(clear, Dock.Right); head.Children.Add(close); head.Children.Add(clear); head.Children.Add(grip);
            FrameworkElement body; if (f.Count == 0) { body = Ui.Text("Drop files here", t.SubB, 13); body.HorizontalAlignment = HorizontalAlignment.Center; }
            else { var wrap = new WrapPanel { Margin = new Thickness(Pad, 0, Pad, Pad) }; foreach (var x in f) wrap.Children.Add(TileOf(x)); body = SlimScroll.Around(wrap); }
            var all = new DockPanel { Background = t.GlassB }; DockPanel.SetDock(head, Dock.Top); all.Children.Add(head); all.Children.Add(body); return new Border { CornerRadius = new CornerRadius(15), ClipToBounds = true, Child = all };
        }
        FrameworkElement TileOf(string path)
        {
            var t = Theme.Current; var name = Path.GetFileName(path.TrimEnd('\\')); if (name.Length == 0) name = path; var i = StartIcons.Picture(40); var text = Ui.Text(name, t.InkB, 12); text.HorizontalAlignment = HorizontalAlignment.Center; text.Margin = new Thickness(4, 6, 4, 0);
            var b = new Border { Width = Tile, Height = Tile, CornerRadius = new CornerRadius(10), Background = System.Windows.Media.Brushes.Transparent, ToolTip = name, Cursor = Cursors.Hand, Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { i, text } } };
            b.MouseEnter += (s, e) => b.Background = t.HoverB; b.MouseLeave += (s, e) => b.Background = System.Windows.Media.Brushes.Transparent; b.MouseRightButtonUp += (s, e) => { e.Handled = true; Shelf.Remove(new[] { path }); }; Holds(b, new[] { path }); AutomationProperties.SetName(b, name); Load(i, path); return b;
        }
        static async void Load(Image to, string path) { try { to.Source = await Task.Run(() => AppCatalog.GetFileIcon(path, 64)); } catch (Exception x) { Log.Write("shelf icon: " + x.GetType().Name); } }
        void Holds(UIElement e, string[] files) => e.MouseLeftButtonDown += (s, a) => { _from = a.GetPosition(this); _held = files; };
        void Pull(MouseEventArgs e)
        {
            if (_held == null) return; if (e.LeftButton != MouseButtonState.Pressed) { _held = null; return; } var p = e.GetPosition(this); if (Math.Abs(p.X - _from.X) + Math.Abs(p.Y - _from.Y) < 6) return;
            var f = _held.Where(x => File.Exists(x) || Directory.Exists(x)).ToArray(); var gone = _held.Except(f).ToList(); _held = null; if (gone.Count > 0) Shelf.Remove(gone); if (f.Length == 0) return;
            Dragging = true; try { if (DragDrop.DoDragDrop(this, new DataObject(DataFormats.FileDrop, f), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link) != DragDropEffects.None) Shelf.Remove(f); } catch (Exception x) { Log.Write("shelf drag: " + x.GetType().Name); } finally { Dragging = false; }
        }
        protected override void OnClosed(EventArgs e) { _leave.Stop(); Shelf.Changed -= Again; if (Shelf.Window == this) Shelf.Window = null; base.OnClosed(e); }
    }
}
