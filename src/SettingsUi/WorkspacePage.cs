using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassDesktop
{
    public partial class SettingsWindow
    {
        /// The app closes this window first, then opens the windows.
        public event Action<Workspace> WorkspaceRequested;
        internal static Func<Workspace> SaveOpenWindows = Workspaces.SaveOpen; internal static Func<string, Workspace> CaptureWindows = Workspaces.Capture;
        StackPanel _spaces; string _spacesShown; TextBlock _spacesNote;

        UIElement[] WorkspacePage()
        {
            var about = SettingsLook.Text("A workspace remembers which apps are open and where. Opening it starts what is missing and puts every window back. You can also find it by name in the search.", "Sub", 13); about.TextWrapping = TextWrapping.Wrap; about.Margin = new Thickness(12, 0, 12, 8);
            var save = ButtonFor("Save", "Save the open windows as a workspace", () => { var w = SaveOpenWindows(); _spacesNote.Text = w == null ? "No open windows to save" : "Saved as " + w.Name; if (w != null) { Apply(false); ShowSpaces(); } });
            _spaces = new StackPanel(); _sync.Add(ShowSpaces); return new UIElement[] { about, Row("Open windows", "Minimized ones are left out", save, out _spacesNote), _spaces };
        }
        void ShowSpaces()
        {
            var all = Settings.Current.Workspaces ?? new List<Workspace>(); var key = string.Join("|", all.Select(w => w.Name + ":" + string.Join(",", w.Windows.Select(x => x.App + x.L + x.R + x.T + x.Device)))); if (key == _spacesShown) return; _spacesShown = key; _spaces.Children.Clear();
            foreach (var one in all)
            {
                var w = one; var name = Box("Name of the workspace", 200, w.Name, t => { if (t.Length > 0 && !all.Any(x => x != w && string.Equals(x.Name, t, StringComparison.CurrentCultureIgnoreCase))) { w.Name = t; _spacesShown = null; Apply(false); } else ShowSpacesAgain(); });
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                buttons.Children.Add(ButtonFor("Open", "Open " + w.Name, () => WorkspaceRequested?.Invoke(w)));
                buttons.Children.Add(Next(ButtonFor("Update", "Replace " + w.Name + " with the windows open now", () =>
                {
                    var now = CaptureWindows(w.Name); if (now.Windows.Count == 0) { _spacesNote.Text = "No open windows to save"; return; }
                    foreach (var n in now.Windows) { var old = w.Windows.FirstOrDefault(o => o.App == n.App && !string.IsNullOrEmpty(o.Page) && WorkspaceMath.Alike(o.Marks, n.Marks) >= .15); if (old != null) n.Page = old.Page; }
                    w.Windows = now.Windows; _spacesNote.Text = w.Name + " updated"; Apply(false); ShowSpaces();
                })));
                buttons.Children.Add(Next(ButtonFor("Remove", "Remove " + w.Name, () => { Settings.Current.Workspaces = all.Where(x => x != w).ToList(); _spacesNote.Text = w.Name + " removed"; Apply(false); ShowSpaces(); })));
                var head = new DockPanel { Margin = new Thickness(12, 16, 12, 4), Height = 34 }; DockPanel.SetDock(buttons, Dock.Right); head.Children.Add(buttons); name.HorizontalAlignment = HorizontalAlignment.Left; head.Children.Add(name); _spaces.Children.Add(head);
                foreach (var i in w.Windows) _spaces.Children.Add(WindowRow(w, i));
            }
        }
        void ShowSpacesAgain() { _spacesShown = null; ShowSpaces(); }
        static Button Next(Button b) { b.Margin = new Thickness(8, 0, 0, 0); return b; }

        UIElement WindowRow(Workspace w, WorkspaceWindow i)
        {
            var g = new DockPanel { Margin = new Thickness(20, 0, 12, 0), Height = 36 };
            var x = ButtonFor("Leave out", "Leave " + i.Name + " out of " + w.Name, () => { w.Windows = w.Windows.Where(o => o != i).ToList(); if (w.Windows.Count == 0) Settings.Current.Workspaces = Settings.Current.Workspaces.Where(o => o != w).ToList(); Apply(false); ShowSpaces(); }); x.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(x, Dock.Right); g.Children.Add(x); var exe = AppCatalog.Find(i.App)?.ExePath ?? i.App;
            if (WorkspaceMath.IsBrowser(exe))
            {
                Border b = null; b = Box("Page that " + i.Name + " opens", 164, i.Page, t => { var web = t.Length == 0 ? "" : WorkspaceMath.Web(t); if (web == null) _spacesNote.Text = "That is not a web address"; else { i.Page = web; Apply(false); } }, "Page to open"); b.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(b, Dock.Right); g.Children.Add(b);
            }
            var place = SettingsLook.Text(PlaceOf(i), "Sub", 13); place.Margin = new Thickness(8, 0, 8, 0); var name = SettingsLook.Text(i.Name, "Ink"); DockPanel.SetDock(name, Dock.Left); g.Children.Add(name); g.Children.Add(place); return g;
        }
        internal static string PlaceOf(WorkspaceWindow i)
        {
            var screen = i.Screen == 0 ? "main screen" : i.Screen == 1 ? "second screen" : "screen " + (i.Screen + 1); if (i.Zoomed || (i.L < .02 && i.R > .98 && i.T < .02 && i.B > .98)) return "full, " + screen;
            var x = (i.L + i.R) / 2; return (x < .4 ? "left, " : x > .6 ? "right, " : "middle, ") + screen;
        }

        /// A text field; done runs with the trimmed text on Enter and when the field is left.
        Border Box(string name, double width, string text, Action<string> done, string hint = null)
        {
            var b = new TextBox { Width = width, Height = 30, FontSize = Ui.Pt(13), Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), Background = Brushes.Transparent, MaxLength = 500, Text = text ?? "" };
            b.SetResourceReference(Control.ForegroundProperty, "Ink"); b.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Ink"); AutomationProperties.SetName(b, name); _controls[name] = b; var was = b.Text;
            void End() { var t = b.Text.Trim(); if (t == was) return; was = t; done(t); }
            b.LostKeyboardFocus += (s, e) => End(); b.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; End(); } }; Closing += (s, e) => End();
            var g = new Grid { Children = { b } }; if (hint != null) { var h = SettingsLook.Text(hint, "Sub", 13); h.Margin = new Thickness(10, 0, 8, 0); h.IsHitTestVisible = false; void See() => h.Visibility = b.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; b.TextChanged += (s, e) => See(); See(); g.Children.Add(h); }
            var f = new Border { CornerRadius = new CornerRadius(6), Child = g, VerticalAlignment = VerticalAlignment.Center }; f.SetResourceReference(Border.BackgroundProperty, "Line"); return f;
        }
    }
}
