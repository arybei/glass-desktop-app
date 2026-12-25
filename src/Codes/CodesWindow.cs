using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassDesktop
{
    /// Where login codes come from: notifications by themselves, SMS through a shortcut on the iPhone, mail with an app password.
    internal sealed class CodesWindow : ToolWindow
    {
        const double W = 400; string _say = ""; internal override bool Stays => true;
        readonly TextBox _mail = new TextBox { MaxLength = 200, Height = 34, BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) }; readonly PasswordBox _key = new PasswordBox { MaxLength = 200, Height = 34, BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) };
        public CodesWindow() : base(true, Elevation.Window, 16, "Login codes")
        {
            AutomationProperties.SetName(_mail, "Email address"); AutomationProperties.SetName(_key, "App password"); foreach (var c in new Control[] { _mail, _key }) c.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Connect(); } }; MailWatch.Changed += Again; Rebuild();
        }
        void Again() { if (IsOpen) Rebuild(); }
        public void Toggle() { if (Returned()) return; if (IsOpen) { Dismiss(); return; } _say = ""; Rebuild(); Appear(); }
        protected override void OnHidden() => _key.Clear();
        protected override void OnClosed(EventArgs e) { MailWatch.Changed -= Again; base.OnClosed(e); }
        protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } else base.OnPreviewKeyDown(e); }
        protected override void Lay() { double s; var m = Native.PanelMonitor(out s); Surface.Width = W; Surface.Height = double.NaN; Surface.Measure(new Size(W, double.PositiveInfinity)); var h = Math.Min(Math.Ceiling(Surface.DesiredSize.Height), m.Height / s - 80); Fit(m.Left + (m.Width - W * s) / 2, m.Top + (m.Height - h * s) / 3, W, h, s); }
        void Connect()
        {
            var a = _mail.Text.Trim(); var host = a.IndexOf('@') > 0 ? MailAccount.HostOf(a) : null; var p = _key.Password.Replace(" ", ""); _say = host == null ? "This works with Gmail and iCloud addresses" : p.Length == 0 ? "Enter the app password" : ""; if (_say.Length == 0) foreach (var c in a + p) if (c < 33 || c > 126) { _say = "The app password only has letters and numbers"; break; }
            if (_say.Length == 0) try { MailWatch.Use(new MailAccount { Address = a, Password = p, Host = host }); _key.Clear(); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { Log.Write("mail account: " + x.GetType().Name); _say = "Could not save it"; }
            Rebuild();
        }
        static TextBlock Title(string s) { var t = Ui.Text(s, Theme.Current.InkB, 13, FontWeights.SemiBold); t.Margin = new Thickness(0, 16, 0, 4); return t; }
        static UIElement Field(string label, Control c) { var t = Theme.Current; c.Foreground = t.InkB; c.FontSize = Ui.Pt(14); var l = Ui.Text(label, t.SubB, 12); l.Margin = new Thickness(0, 8, 0, 4); return new StackPanel { Children = { l, new Border { CornerRadius = new CornerRadius(8), Background = t.HoverB, Child = c } } }; }
        protected override UIElement Build()
        {
            foreach (var c in new Control[] { _mail, _key }) { var b = c.Parent as Border; if (b != null) b.Child = null; } _mail.CaretBrush = _key.CaretBrush = Theme.Current.InkB;
            var all = new StackPanel { Margin = new Thickness(18, 0, 18, 18) }; all.Children.Add(DailyParts.Quiet(LoginCodes.On ? "New codes appear in the top bar." : "Login codes are off in Settings, Tools."));
            all.Children.Add(Title("Notifications")); all.Children.Add(DailyParts.Quiet("Codes in Windows notifications are found by themselves, also those of an iPhone connected with Phone Link."));
            all.Children.Add(Title("SMS without Bluetooth")); all.Children.Add(DailyParts.Quiet("In Shortcuts on the iPhone, add an automation for messages that contain \u201Ccode\u201D, choose Run Immediately, and pick the action \u201CSend login code to PC\u201D."));
            all.Children.Add(Title("Email")); if (MailWatch.Address.Length > 0)
            {
                var who = Ui.Text(MailWatch.Address, Theme.Current.InkB, 13); all.Children.Add(who); var st = DailyParts.Quiet(MailWatch.State); st.Margin = new Thickness(0, 2, 0, 10); all.Children.Add(st); var r = DailyParts.Button("Remove", MailWatch.Remove); r.HorizontalAlignment = HorizontalAlignment.Left; all.Children.Add(r);
            }
            else
            {
                all.Children.Add(DailyParts.Quiet("Gmail and iCloud need an app password, not your normal one. It is stored encrypted on this PC. The inbox is only read, never changed.")); all.Children.Add(Field("Email address", _mail)); all.Children.Add(Field("App password", _key));
                if (_say.Length > 0) { var s = DailyParts.Quiet(_say); s.Margin = new Thickness(0, 8, 0, 0); all.Children.Add(s); }
                all.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Children = { DailyParts.Button("Connect", Connect), DailyParts.Button("Get an app password", () => AppCatalog.Open(MailAccount.HostOf(_mail.Text) == "imap.mail.me.com" ? "https://account.apple.com" : "https://myaccount.google.com/apppasswords")) } });
            }
            var head = DailyParts.Head("Login codes", ToolButton.Make(DailyParts.Cross, "Close", Dismiss)); DockPanel.SetDock(head, Dock.Top); return new Border { Background = Brushes.Transparent, Child = new DockPanel { Children = { head, all } } };
        }
    }
}
