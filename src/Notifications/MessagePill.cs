using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// A notification as a drop that comes out of the top bar and spreads into a pill of glass, top right. It never takes the keyboard, and does not appear in recordings or shared screens. Nothing in it is kept or logged.
    internal sealed class MessagePill : DropWindow
    {
        const double Wide = 440, High = 68, Gap = 8, Edge = 12, Side = 26, Below = 30; const int StayMs = 6000, Most = 3;
        [System.Runtime.InteropServices.DllImport("user32")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        static readonly MessagePill[] Places_ = new MessagePill[Most]; internal static int MonitorForTest; internal static bool Seen;
        /// People write through these: the title is a person. In other apps it is a headline, so the app's own icon says more.
        static readonly string[] Chats = { "discord", "whatsapp", "telegram", "signal", "slack", "teams", "messenger", "instagram", "phonelink", "yourphone", "mobilesms", "skype", "chrome", "msedge", "brave", "firefox", "opera", "vivaldi", "mail", "outlook", "thunderbird", "snapchat" };
        internal static bool IsChat(Notice n) { var a = ((n.AppId ?? "") + " " + (n.App ?? "")).ToLowerInvariant().Replace(" ", ""); return n.Title.Length > 0 && !string.Equals(n.Title, n.App, StringComparison.OrdinalIgnoreCase) && Chats.Any(a.Contains); }
        static readonly Color[] Tints = { Color.FromRgb(176, 84, 78), Color.FromRgb(158, 104, 44), Color.FromRgb(74, 122, 78), Color.FromRgb(40, 120, 124), Color.FromRgb(66, 104, 166), Color.FromRgb(118, 90, 160), Color.FromRgb(160, 78, 122) };
        internal static Border Person(string name, double size)
        {
            var c = (name ?? "").FirstOrDefault(char.IsLetterOrDigit); var sum = 0; foreach (var x in name ?? "") sum = (sum * 31 + x) & 0xFFFF; var l = Ui.Text(c == 0 ? "?" : char.ToUpper(c).ToString(), Brushes.White, size * .42, FontWeights.SemiBold); l.HorizontalAlignment = HorizontalAlignment.Center; l.VerticalAlignment = VerticalAlignment.Center; l.TextTrimming = TextTrimming.None;
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Theme.B(Tints[sum % Tints.Length]), Child = l, VerticalAlignment = VerticalAlignment.Center };
        }

        /// UI thread.
        public static void Show(Notice n)
        {
            if (GameMode.Active || WindowTracker.FullScreenOn(0)) return; var at = Array.FindIndex(Places_, p => p == null || !p.IsOpen); if (at < 0) at = Array.IndexOf(Places_, Places_.OrderBy(p => p._since).First());
            (Places_[at] ?? (Places_[at] = new MessagePill(at))).Put(n);
        }
        public static void End() { for (var i = 0; i < Most; i++) { Places_[i]?.Close(); Places_[i] = null; } }
        internal static MessagePill At(int i) => Places_[i];

        readonly int _at; readonly DispatcherTimer _stay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(StayMs) }; Notice _n = new Notice { App = "", Title = "", Body = "" }; DateTime _since; bool _closed;
        public bool IsOpen { get; private set; } internal IntPtr HwndForTest => Hwnd;
        MessagePill(int at) : base(new Drop(Wide, High, Side, Edge, at == 0 ? Edge : Gap, Below, at == 0))
        {
            _at = at; Title = "Message";
            _stay.Tick += (s, e) => { if (IsMouseOver) return; Away(); }; Theme.Changed += OnTheme; Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplay;
        }
        void OnTheme() { if (IsOpen) { Build(); Draw(); } }
        void OnDisplay(object s, EventArgs e) => Dispatcher.BeginInvoke(new Action(() => { if (IsOpen) { Put_(); Draw(); } }));
        void Put(Notice n)
        {
            _n = n; _since = DateTime.UtcNow; Build(); _drop.Attached = _at == 0 || Places_[_at - 1] != null && Places_[_at - 1].IsOpen; new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            if (!IsOpen) { IsOpen = true; if (!Seen) { SetWindowDisplayAffinity(Hwnd, 0x11); SetWindowDisplayAffinity(Backing, 0x11); } Come(Put_); } else Shake();
            _stay.Stop(); _stay.Start(); if (System.Windows.Automation.Peers.AutomationPeer.ListenerExists(System.Windows.Automation.Peers.AutomationEvents.Notification)) System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseNotificationEvent(System.Windows.Automation.AutomationNotificationKind.Other, System.Windows.Automation.AutomationNotificationProcessing.All, n.App + ", " + n.Title, "message");
        }
        internal void Away() { _stay.Stop(); if (!IsOpen || _drop.Leaving) return; if (!Ui.Motion) { Gone(); return; } _drop.Attached = _at == 0 || Places_[_at - 1] != null && Places_[_at - 1].IsOpen; _drop.Leave(); Run(true); }
        protected override void Gone() { IsOpen = false; Run(false); if (!_closed) Hide(); _n = new Notice { App = "", Title = "", Body = "" }; _inside.Child = null; }
        void Put_()
        {
            var m = Native.MonitorAt(MonitorForTest, out _s); var top = _at == 0 ? Math.Max(Bar(m), m.Top + TopBarWindow.BarHeight * _s) : m.Top + TopBarWindow.BarHeight * _s; if (_at > 0) top = Math.Max(Bar(m), top) + (Edge + High + (_at - 1) * (High + Gap)) * _s; Place(m.Right - _drop.Width * _s, top, _drop.Width * _s, _drop.Height * _s);
        }
        double Bar(Native.RECT m) { double s; return ToolWindow.MonitorAt(m.Left + 1, m.Top + 1, out s).rcWork.Top; }

        void Build() { Foreground = Theme.Current.InkB; _inside.Child = Inside(); }
        UIElement Inside()
        {
            var t = Theme.Current; var n = _n; var chat = IsChat(n); var badge = new Image { Width = chat ? 20 : 36, Height = chat ? 20 : 36 }; RenderOptions.SetBitmapScalingMode(badge, BitmapScalingMode.HighQuality); Icon(badge, n.AppId, chat ? 40 : 72);
            var face = new Grid { Width = 44, Height = 44, Margin = new Thickness(0, 0, 12, 0) }; if (chat) { var p = Person(n.Title, 40); p.HorizontalAlignment = HorizontalAlignment.Left; p.VerticalAlignment = VerticalAlignment.Top; face.Children.Add(p); badge.HorizontalAlignment = HorizontalAlignment.Right; badge.VerticalAlignment = VerticalAlignment.Bottom; } face.Children.Add(badge); DockPanel.SetDock(face, Dock.Left);
            var head = Ui.Text(n.Title.Length > 0 ? n.Title : n.App, t.InkB, 14, FontWeights.SemiBold); var sub = Ui.Text(n.Body.Length > 0 ? n.Body.Replace("\r", "").Replace("\n", " ") : n.Title.Length > 0 ? n.App : "", t.SubB, 13); sub.Margin = new Thickness(0, 2, 0, 0);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { head } }; if (sub.Text.Length > 0) texts.Children.Add(sub);
            var x = ToolButton.Make("m7 7 10 10M17 7 7 17", "Close message", Away); x.Margin = new Thickness(0, 0, 12, 0); x.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(x, Dock.Right);
            var open = new PanelButton(20, n.App + ". " + n.Title + ". " + n.Body) { Padding = new Thickness(14, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = new DockPanel { Children = { face, texts } } }; open.Click += (s, e) => Go();
            Face = face; Words = texts; Extra = x; return new DockPanel { Children = { x, open } };
        }
        void Go()
        {
            var n = _n; Away(); if (string.IsNullOrEmpty(n.AppId)) return; Task.Run(() => NoticeService.Remove(n.Id)); var w = WindowTracker.Windows.FirstOrDefault(x => string.Equals(x.AppId, n.AppId, StringComparison.OrdinalIgnoreCase)); if (w != null) WindowTracker.Activate(w.Handle); else AppCatalog.Launch(n.AppId);
        }
        static async void Icon(Image to, string app, int px) { if (string.IsNullOrEmpty(app)) return; try { to.Source = await Task.Run(() => AppCatalog.GetIcon(app, px)); } catch (Exception x) { Log.Write("message icon: " + x.GetType().Name); } }
        protected override void OnClosed(EventArgs e) { _closed = true; IsOpen = false; _stay.Stop(); Theme.Changed -= OnTheme; Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplay; base.OnClosed(e); }
    }
}
