using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassDesktop
{
    /// Choose the open windows that come to the front together.
    public sealed class LinkMenu : ToolWindow
    {
        const double W = 380, RowH = 40, Pad = 8, Head = 64, Foot = 56; const int Most = 10; internal Func<List<WinInfo>> Source = () => WindowTracker.Windows.ToList();
        List<WinInfo> _all = new List<WinInfo>(); readonly HashSet<IntPtr> _chosen = new HashSet<IntPtr>(); bool _linked; internal readonly List<Button> Rows = new List<Button>(); internal PanelButton Done, Unlink; IntPtr _from;
        readonly bool _stack; public LinkMenu() : this(false) { } public LinkMenu(bool stack) : base(true, Elevation.Panel, 16, stack ? "Stack windows" : "Link windows") { _stack = stack; Rebuild(); }
        internal override bool Stays => true;
        public void Toggle(IntPtr first) { if (IsOpen) { Dismiss(); return; } Open(first); Appear(); FocusOn(Rows.FirstOrDefault()); }
        internal void Open(IntPtr first)
        {
            _all = Source().Take(Most).ToList(); _chosen.Clear(); _from = first; var with = _stack ? WindowStacks.With(first) : WindowLinks.LinkedWith(first); _linked = with.Count > 0; if (_linked) foreach (var h in with) _chosen.Add(h); else if (_all.Any(w => w.Handle == first)) _chosen.Add(first);
            // Linked ones stand first, the rest by use.
            _all = _all.OrderBy(w => _chosen.Contains(w.Handle) ? 0 : 1).ToList(); Rebuild();
        }
        protected override void Lay() { double s; Native.POINT p; Native.GetCursorPos(out p); var m = MonitorAt(p.X, p.Y, out s).rcWork; double h = Head + Math.Max(1, _all.Count) * RowH + Foot + 2; Fit(m.Left + (m.Width - W * s) / 2, m.Top + (m.Height - h * s) / 3, W, h, s); }
        protected override UIElement Build()
        {
            var t = Theme.Current; Rows.Clear(); var all = new DockPanel(); var title = Ui.Text(_stack ? "Stack windows" : "Link windows", t.InkB, 14, FontWeights.SemiBold); var help = Ui.Text(_stack ? "They share one place, with tabs above them" : "Open one and the others come with it", t.SubB, 13);
            var head = new StackPanel { Height = Head, Children = { title, help } }; title.Margin = new Thickness(16, 14, 16, 0); help.Margin = new Thickness(16, 0, 16, 0); var close = ToolButton.Make("m6 6 12 12M18 6 6 18", "Close", Dismiss); close.HorizontalAlignment = HorizontalAlignment.Right; close.VerticalAlignment = VerticalAlignment.Top; close.Margin = new Thickness(0, 10, 10, 0); var top = new Grid { Children = { head, close } }; DockPanel.SetDock(top, Dock.Top); all.Children.Add(top);
            var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Height = Foot, Margin = new Thickness(0, 0, 16, 0) }; DockPanel.SetDock(foot, Dock.Bottom);
            PanelButton B(string s, Action a) { var b = new PanelButton(8, s) { Height = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Background = t.HoverB, Content = Ui.Text(s, t.InkB, 13) }; b.Click += (x, e) => a(); return b; }
            Unlink = B(_stack ? "Undo" : "Unlink", () => { Dismiss(); if (_stack) WindowStacks.Undo(_from); else WindowLinks.Undo(_from); }); Unlink.Visibility = _linked ? Visibility.Visible : Visibility.Collapsed; Done = B(_stack ? "Stack" : "Link", () => { if (_stack) { Dismiss(); WindowStacks.Set(_from, _all.Select(w => w.Handle).Where(_chosen.Contains)); return; } WindowLinks.Undo(_from); WindowLinks.Set(_chosen); Dismiss(); }); foot.Children.Add(Unlink); foot.Children.Add(Done); all.Children.Add(foot);
            var list = new StackPanel { Margin = new Thickness(Pad - 1, 0, Pad - 1, 0) }; foreach (var w in _all) list.Children.Add(RowFor(w)); if (_all.Count == 0) { var none = Ui.Text("No open windows", t.SubB, 13); none.Margin = new Thickness(9, 8, 0, 0); list.Children.Add(none); } all.Children.Add(list); Paint(); return all;
        }
        UIElement RowFor(WinInfo w)
        {
            var t = Theme.Current; var i = StartIcons.Picture(20); var name = Ui.Text(string.IsNullOrWhiteSpace(w.Title) ? w.AppName ?? "" : w.Title, t.InkB, 13); name.Margin = new Thickness(10, 0, 10, 0); var mark = new Border { Width = 20, Height = 20 };
            var g = new DockPanel { Children = { i, mark, name } }; DockPanel.SetDock(i, Dock.Left); DockPanel.SetDock(mark, Dock.Right); var b = new PanelButton(8, name.Text) { Height = RowH, Padding = new Thickness(10, 0, 10, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = g, Tag = w.Handle };
            void Show() { var on = _chosen.Contains(w.Handle); mark.Child = on ? BarIcons.Make("check", 16, t.AccentB) : null; AutomationProperties.SetItemStatus(b, on ? "Chosen" : "Not chosen"); }
            b.Click += (s, e) => { if (!_chosen.Remove(w.Handle)) _chosen.Add(w.Handle); Show(); Paint(); }; Show(); Rows.Add(b); Load(i, w.AppId); return b;
        }
        void Paint() { if (Done == null) return; Done.IsEnabled = _chosen.Count > 1; Done.Opacity = Done.IsEnabled ? 1 : .45; }
        static async void Load(Image to, string id) { try { to.Source = await Task.Run(() => DockHost.IsPath(id) ? AppCatalog.GetFileIcon(id, 40) : AppCatalog.GetIcon(id, 40)); } catch (Exception x) { Log.Write("link icon: " + x.GetType().Name); } }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } else base.OnPreviewKeyDown(e); }
    }
}
