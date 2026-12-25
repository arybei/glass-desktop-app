using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassDesktop
{
    internal sealed class FolderItem { public string Path, Name; public bool IsFolder, Picture; public DateTime When; public ImageSource Icon; }
    internal sealed class FolderContent { public string Problem; public List<FolderItem> Items = new List<FolderItem>(); public int More; }

    /// The newest things in a folder, above its icon in the dock.
    public sealed class FolderPopup : ToolWindow
    {
        internal const int MaxItems = 24; const double CellW = 100, CellH = 98, Pad = 10, Foot = 44, Empty = 72; const int Columns = 6;
        string _folder; double _x, _bottom; volatile int _turn; FolderContent _now; readonly DispatcherTimer _slow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        readonly Dictionary<FolderItem, Image> _images = new Dictionary<FolderItem, Image>(); internal readonly List<Button> Cells = new List<Button>(); Button _more;
        internal Action<string> OpenPath = AppCatalog.Open; internal FolderContent Now => _now;
        public FolderPopup() : base(true, Elevation.Panel, 16, "Folder") { _slow.Tick += (s, e) => { _slow.Stop(); Appear(); }; Rebuild(); }

        /// centre and bottom edge of the popup in physical pixels, on any monitor. The same folder again while open closes it.
        public void ShowFor(string folder, double centreXpx, double bottomYpx)
        {
            if (IsOpen && string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase)) { Dismiss(); return; }
            _folder = folder; _x = centreXpx; _bottom = bottomYpx; _now = null; var turn = ++_turn; Rebuild();
            _slow.Stop(); _slow.Start();        // most folders are read before anyone sees "Reading"
            Task.Run(() =>
            {
                var c = ReadFolder(folder, () => turn != _turn); if (turn != _turn) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (turn != _turn || !_slow.IsEnabled && !IsOpen) return;       // closed while still reading
                    _slow.Stop(); _now = c; Rebuild(); Appear(); FocusOn(Cells.FirstOrDefault() ?? _more); LoadIcons(c, turn);
                }));
            });
        }
        /// One pass over the folder that keeps only the newest, so size hardly matters. Any thread.
        internal static FolderContent ReadFolder(string folder, Func<bool> stop)
        {
            var r = new FolderContent(); var n = 0;
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) { r.Problem = "This folder is no longer there"; return r; }
                var best = new SortedSet<Tuple<DateTime, int, FileSystemInfo>>(Comparer<Tuple<DateTime, int, FileSystemInfo>>.Create((a, b) => a.Item1 != b.Item1 ? b.Item1.CompareTo(a.Item1) : a.Item2.CompareTo(b.Item2)));
                foreach (var f in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                {
                    if ((n & 255) == 0 && stop()) return r;
                    if ((f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue; n++;
                    // A download may carry an old date of its own; when it arrived is what counts.
                    var when = f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc;
                    if (best.Count == MaxItems && when <= best.Max.Item1) continue;
                    best.Add(Tuple.Create(when, n, f)); if (best.Count > MaxItems) best.Remove(best.Max);
                }
                foreach (var b in best)
                {
                    var f = b.Item3; var dir = (f.Attributes & FileAttributes.Directory) != 0; var ext = f.Extension.ToLowerInvariant();
                    var cloud = ((int)f.Attributes & (0x1000 | 0x40000 | 0x400000)) != 0;       // only online: a thumbnail would download it
                    r.Items.Add(new FolderItem { Path = f.FullName, Name = !dir && (ext == ".lnk" || ext == ".url") ? Path.GetFileNameWithoutExtension(f.Name) : f.Name, IsFolder = dir, When = b.Item1, Picture = !dir && !cloud && Pictures.Contains(ext) });
                }
                r.More = n - r.Items.Count;
            }
            catch (UnauthorizedAccessException) { r.Problem = "You have no access to this folder"; }
            catch (Exception x) { Log.Write("folder unreadable: " + x.GetType().Name); r.Problem = "This folder cannot be read"; }
            return r;
        }
        static readonly HashSet<string> Pictures = new HashSet<string> { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff" };

        void LoadIcons(FolderContent c, int turn)
        {
            double s; MonitorAt(_x, _bottom - 1, out s); int px = (int)Math.Round(48 * s), big = (int)Math.Round(64 * s);
            Task.Run(() =>
            {
                void Put(FolderItem f, ImageSource i) { if (i != null) Dispatcher.BeginInvoke(new Action(() => { f.Icon = i; Image to; if (_images.TryGetValue(f, out to)) to.Source = i; })); }
                foreach (var pictures in new[] { false, true }) foreach (var f in c.Items)
                {
                    if (turn != _turn) return; if (pictures && !f.Picture) continue;
                    try { Put(f, pictures ? AppCatalog.OnIconThread(() => Thumbnail(f.Path, big)) : AppCatalog.GetFileIcon(f.Path, px)); } catch (Exception x) { Log.Write("folder icon failed: " + x.GetType().Name); }
                }
            });
        }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IImages { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bmp); }
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr h);
        /// The picture Explorer shows, from its cache when it has one. Icon thread. Null when there is none.
        internal static ImageSource Thumbnail(string path, int px)
        {
            var it = Shell.Parse(path); if (it == null) return null; var bmp = IntPtr.Zero;
            try
            {
                if (((IImages)it).GetImage(new SIZE { W = px, H = px }, 8 /* thumbnail only */, out bmp) != 0 || bmp == IntPtr.Zero) return null;
                var raw = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); int w = raw.PixelWidth, h = raw.PixelHeight;
                if (raw.Format.BitsPerPixel != 32) { raw.Freeze(); return raw; }
                var b = new byte[w * h * 4]; raw.CopyPixels(b, w * 4, 0); var alpha = false; for (var i = 3; i < b.Length && !alpha; i += 4) alpha = b[i] != 0;
                var r = BitmapSource.Create(w, h, 96, 96, alpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, b, w * 4); r.Freeze(); return r;
            }
            finally { if (bmp != IntPtr.Zero) DeleteObject(bmp); Marshal.ReleaseComObject(it); }
        }

        protected override void Lay()
        {
            double s; var m = MonitorAt(_x, _bottom - 1, out s).rcMonitor; var n = _now?.Items.Count ?? 0; var cols = Math.Max(3, Math.Min(Columns, n));
            double w = cols * CellW + 2 * Pad + 2, h = (n == 0 ? Empty : (n + cols - 1) / cols * CellH + Pad) + (_now?.Problem == null ? Foot : 0) + 2;
            Fit(Clamp(_x - w * s / 2, m.Left + 8 * s, m.Right - (w + 8) * s), Math.Max(m.Top + 8 * s, _bottom - h * s), w, h, s);
        }
        protected override void OnHidden() { _turn++; _now = null; Rebuild(); }
        void Run(string path) { Vanish(false); OpenPath(path); }

        protected override UIElement Build()
        {
            var t = Theme.Current; _images.Clear(); Cells.Clear(); _more = null; var all = new DockPanel();
            if (_now?.Problem == null)
            {
                var row = new DockPanel(); if (_now != null && _now.More > 0) { var rest = Ui.Text(_now.More.ToString("N0") + " more", t.SubB, 13); DockPanel.SetDock(rest, Dock.Right); row.Children.Add(rest); }
                row.Children.Add(Ui.Text("Open in File Explorer", t.InkB, 13)); _more = new PanelButton(6, "Open in File Explorer") { Height = 32, Margin = new Thickness(Pad, 5, Pad, 6), Padding = new Thickness(10, 0, 10, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = row };
                _more.Click += (s, e) => { if (_folder != null) Run(_folder); }; var line = new Border { Height = 1, Background = t.LineB }; DockPanel.SetDock(_more, Dock.Bottom); DockPanel.SetDock(line, Dock.Bottom); all.Children.Add(_more); all.Children.Add(line);
            }
            if (_now == null || _now.Items.Count == 0) { var none = Ui.Text(_now == null ? "Reading the folder" : _now.Problem ?? "Nothing in this folder", t.SubB); none.HorizontalAlignment = HorizontalAlignment.Center; all.Children.Add(none); return all; }
            var grid = new WrapPanel { Margin = new Thickness(Pad, Pad, Pad, 0) }; foreach (var f in _now.Items) grid.Children.Add(Cell(f)); all.Children.Add(grid);
            KeyboardNavigation.SetDirectionalNavigation(all, KeyboardNavigationMode.Contained); KeyboardNavigation.SetTabNavigation(all, KeyboardNavigationMode.Cycle); return all;
        }
        Button Cell(FolderItem f)
        {
            var i = StartIcons.Picture(48); i.Width = 64; i.StretchDirection = StretchDirection.DownOnly; i.Source = f.Icon; i.Margin = new Thickness(0, 8, 0, 0); _images[f] = i;
            var name = Ui.Text(f.Name, Theme.Current.InkB, 12); name.TextAlignment = TextAlignment.Center; name.Margin = new Thickness(6, 8, 6, 0);
            var b = new PanelButton(10, f.IsFolder ? f.Name + ", folder" : f.Name) { Width = CellW, Height = CellH - 4, Margin = new Thickness(0, 0, 0, 4), ToolTip = f.Name, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, Content = new StackPanel { Children = { i, name }, IsHitTestVisible = false } };
            b.Click += (s, e) => Run(f.Path); Point from = default(Point); var armed = false;
            b.PreviewMouseLeftButtonDown += (s, e) => { from = e.GetPosition(this); armed = true; };
            b.PreviewMouseMove += (s, e) =>
            {
                if (!armed || e.LeftButton != MouseButtonState.Pressed) { armed = false; return; }
                var d = e.GetPosition(this) - from; if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                armed = false; e.Handled = true; b.ReleaseMouseCapture(); Held = true; var dropped = DragDropEffects.None;
                try { dropped = DragDrop.DoDragDrop(b, DragData(f.Path), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); } catch (Exception x) { Log.Write("drag failed: " + x.GetType().Name); } finally { Held = false; }
                if (dropped != DragDropEffects.None || !IsActive) Vanish(false);
            };
            Cells.Add(b); return b;
        }
        internal static DataObject DragData(string path) { var d = new DataObject(); d.SetFileDropList(new System.Collections.Specialized.StringCollection { path }); return d; }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } else base.OnPreviewKeyDown(e); }
        protected override void OnClosed(EventArgs e) { _turn++; _slow.Stop(); base.OnClosed(e); }
    }
}
