using System;
using System.Linq;

namespace GlassDesktop
{
    sealed class SettingsPage
    {
        public string Uri, Name; public MatchText Text; public MatchText[] Keywords;

        static SettingsPage P(string uri, string name, string keywords) => new SettingsPage
        {
            Uri = "ms-settings:" + uri, Name = name, Text = new MatchText(name), Keywords = keywords.Split(',').Select(k => new MatchText(k)).ToArray()
        };
        public const string Ours = "glassdesktop:settings";
        public static readonly SettingsPage[] All =
        {
            new SettingsPage { Uri = Ours, Name = "Glass Desktop settings", Text = new MatchText("Glass Desktop settings"), Keywords = new[] { "dock", "top bar", "zones", "hot corners" }.Select(k => new MatchText(k)).ToArray() },
            P("network-wifi", "Wi-Fi", "wireless,internet,network"),
            P("network-airplanemode", "Flight mode", "airplane mode,aeroplane"),
            P("network-ethernet", "Ethernet", "lan,cable,network"),
            P("network-vpn", "VPN", "private network"),
            P("network-proxy", "Proxy", "network"),
            P("network-mobilehotspot", "Mobile hotspot", "tethering,share internet"),
            P("network-status", "Network and internet", "connection,ip address"),
            P("bluetooth", "Bluetooth and devices", "headphones,pair,add device"),
            P("printers", "Printers and scanners", "print,scan"),
            P("mousetouchpad", "Mouse", "pointer speed,cursor,scroll"),
            P("devices-touchpad", "Touchpad", "trackpad,gestures"),
            P("typing", "Typing", "keyboard,autocorrect,spelling"),
            P("usb", "USB", "devices"),
            P("display", "Display", "resolution,brightness,scale,monitor,screen,refresh rate,hdr"),
            P("nightlight", "Night light", "blue light,warm,screen colour,screen color"),
            P("sound", "Sound", "audio,volume,speakers,microphone,output,input"),
            P("apps-volume", "Volume mixer", "app volume,audio,sound"),
            P("notifications", "Notifications", "alerts,do not disturb,focus"),
            P("powersleep", "Power and sleep", "battery,screen timeout,energy"),
            P("batterysaver", "Battery", "energy saver,charge"),
            P("storagesense", "Storage", "disk space,clean up,drive,free space"),
            P("multitasking", "Multitasking", "snap windows,virtual desktops,alt tab"),
            P("clipboard", "Clipboard", "clipboard history,copy,paste"),
            P("remotedesktop", "Remote desktop", "rdp"),
            P("about", "About this PC", "system info,specs,rename pc,windows version,memory,processor"),
            P("personalization", "Personalisation", "personalization,themes,look"),
            P("personalization-background", "Background", "wallpaper,desktop picture"),
            P("colors", "Colours", "colors,dark mode,light mode,accent,transparency"),
            P("lockscreen", "Lock screen", "screen saver"),
            P("taskbar", "Taskbar", "tray icons,system tray"),
            P("personalization-start", "Start menu", "start"),
            P("fonts", "Fonts", "typeface"),
            P("appsfeatures", "Installed apps", "uninstall,remove program,programs,apps and features"),
            P("defaultapps", "Default apps", "default browser,file types,open with"),
            P("startupapps", "Startup apps", "autostart,run at startup,boot"),
            P("optionalfeatures", "Optional features", "windows features"),
            P("yourinfo", "Your account", "profile picture,user"),
            P("signinoptions", "Sign-in options", "password,pin,windows hello,fingerprint,face"),
            P("dateandtime", "Date and time", "clock,time zone"),
            P("regionlanguage", "Language and region", "keyboard layout,locale,country"),
            P("gaming-gamemode", "Game mode", "gaming,performance"),
            P("easeofaccess-display", "Text size", "accessibility,bigger text"),
            P("easeofaccess-visualeffects", "Visual effects", "animations,transparency,accessibility"),
            P("privacy", "Privacy and security", "permissions,location,camera,microphone"),
            P("windowsdefender", "Windows Security", "antivirus,defender,firewall,virus"),
            P("windowsupdate", "Windows Update", "check for updates,patch"),
            P("recovery", "Recovery", "reset pc,restore,advanced startup"),
            P("troubleshoot", "Troubleshoot", "fix problems,help"),
        };

        /// Apps win ties, and equally good pages keep the order above. One letter finds pages by the start of their name only;
        /// keywords count from three letters, so short queries do not fill the list with settings.
        public double Score(MatchText q)
        {
            var s = Math.Ceiling(Matcher.Score(q, Text) / 10) * 10 - 30;
            if (q.Tight.Length == 1) return s >= 800 ? s : 0;
            if (s >= Matcher.Strong) return s;
            if (q.Tight.Length >= 3) foreach (var k in Keywords) if (Matcher.Score(q, k) >= 800) return 705;
            return q.Tight.Length >= 3 && s > 0 ? s : 0;
        }
    }
}
