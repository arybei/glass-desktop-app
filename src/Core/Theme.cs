using System;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// Colour tokens from the approved mockup. Read Theme.Current when drawing and redraw on Theme.Changed.
    public sealed class Theme
    {
        public bool IsDark;
        public Color Ink, Sub, Mute, Glass, Line, Edge, Hover, Accent, Knob, Off, Key;
        public Brush InkB => B(Ink); public Brush SubB => B(Sub); public Brush MuteB => B(Mute); public Brush GlassB => B(Glass);
        public Brush LineB => B(Line); public Brush EdgeB => B(Edge); public Brush HoverB => B(Hover); public Brush AccentB => B(Accent);
        public Brush KnobB => B(Knob); public Brush OffB => B(Off); public Brush KeyB => B(Key);
        public static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static Color C(double a, byte r, byte g, byte b) => Color.FromArgb((byte)Math.Round(a * 255), r, g, b);

        /// A surface that must be readable without any blur behind it.
        public Color Solid => Color.FromRgb(Glass.R, Glass.G, Glass.B);

        public static readonly Theme Light = new Theme { Ink = C(1, 26, 28, 30), Sub = C(1, 77, 83, 88), Mute = C(1, 95, 102, 108), Glass = C(.74, 244, 246, 247), Line = C(.10, 20, 28, 34), Edge = C(.14, 20, 28, 34), Hover = C(.06, 20, 28, 34), Accent = C(1, 15, 102, 120), Knob = C(1, 255, 255, 255), Off = C(1, 125, 133, 139), Key = C(1, 255, 255, 255) };
        public static readonly Theme Dark = new Theme { IsDark = true, Ink = C(1, 236, 238, 239), Sub = C(1, 177, 183, 187), Mute = C(1, 151, 158, 163), Glass = C(.62, 30, 33, 36), Line = C(.09, 236, 238, 239), Edge = C(.13, 236, 238, 239), Hover = C(.07, 236, 238, 239), Accent = C(1, 111, 188, 203), Knob = C(1, 23, 25, 26), Off = C(1, 141, 148, 153), Key = C(.10, 236, 238, 239) };

        public static Theme Current { get; private set; } = Light;
        /// Raised on the UI thread.
        public static event Action Changed;
        /// "system" (follow Windows), "light" or "dark".
        public static string Mode { get; private set; } = "system";

        public static void Start(Dispatcher ui, string mode)
        {
            SystemEvents.UserPreferenceChanged += (s, e) => { if (e.Category == UserPreferenceCategory.General) ui.BeginInvoke(new Action(Refresh)); };
            SystemEvents.UserPreferenceChanged += (s, e) => { if (e.Category == UserPreferenceCategory.Desktop) ui.BeginInvoke(new Action(() => { Colours.ForgetWallpaper(); if (Settings.Current.Accent == "wallpaper") Restyle(); })); };
            SetMode(mode);
        }
        public static void SetMode(string mode) { Mode = mode == "light" || mode == "dark" ? mode : "system"; Refresh(); }
        static void Refresh()
        {
            var next = (Mode == "system" ? SystemIsDark() : Mode == "dark") ? Dark : Light;
            if (_ready && ReferenceEquals(next, Current)) return;
            Current = next; Restyle();
        }
        static bool _ready;
        /// Applies theme, glass and accent settings. UI thread.
        public static void Restyle()
        {
            var s = Settings.Current; var t = Current; _ready = true;
            GlassWindow.Init(t.IsDark, Math.Max(0, Math.Min(100, s.GlassClear)) / 100.0, Math.Max(0, Math.Min(100, s.GlassColor)) / 100.0);
            GlassWindow.SetLiquid(s.GlassLiquid && !System.Windows.SystemParameters.HighContrast ? new Liquid.Look { Dark = t.IsDark, Clear = Math.Max(0, Math.Min(100, s.GlassClear)) / 100.0, Vivid = Math.Max(0, Math.Min(100, s.GlassColor)) / 100.0, Frost = Math.Max(0, Math.Min(100, s.GlassFrost)) / 100.0 * 12, Bend = Math.Max(0, Math.Min(100, s.GlassBend)) / 50.0 } : null);
            // With the filter the glass has its colour already; the last bit of tint only makes it catch the pointer.
            t.Glass.A = GlassWindow.Filtered ? (byte)8 : t.IsDark ? (byte)190 : (byte)205;
            GlassWindow.ShadowsChanged(); t.Accent = AccentFor(s.Accent, t.IsDark);
            Changed?.Invoke();
        }
        /// Name, light, dark. Both shades keep 3:1 against their glass.
        public static readonly string[][] Accents =
        {
            new[] { "teal", "#0F6678", "#6FBCCB" }, new[] { "blue", "#1F5FBF", "#7FB0F2" }, new[] { "green", "#2C6E3F", "#7FC492" }, new[] { "orange", "#A8520E", "#EBA061" },
            new[] { "red", "#B02E37", "#F08C8F" }, new[] { "pink", "#A13670", "#E794BC" }, new[] { "grey", "#4D5358", "#C3C9CD" },
        };
        public static Color AccentFor(string name, bool dark)
        {
            Color own; if (name == "wallpaper") return Colours.Readable(Colours.OfWallpaper(), dark); if (Colours.TryParse(name, out own)) return Colours.Readable(own, dark);
            var a = Array.Find(Accents, x => x[0] == name) ?? Accents[0]; return (Color)ColorConverter.ConvertFromString(a[dark ? 2 : 1]);
        }
        static bool SystemIsDark()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return k != null && k.GetValue("SystemUsesLightTheme") is int v && v == 0;
        }
    }
}
