using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace GlassDesktop
{
    /// Small JSON file next to the exe, so nothing is left elsewhere on the PC.
    public sealed class Settings
    {
        public string Theme { get; set; } = "system";
        public string SearchHotkey { get; set; } = "Alt+Space";
        /// Finds every file on the PC by name, with GlassFiles.exe. Off: the Windows index, own folders only.
        public bool FastFileSearch { get; set; } = true;
        public string SearchHotkeyFallback { get; set; } = "Ctrl+Alt+Space";
        public bool TopBarReservesSpace { get; set; } = true;
        /// The dock slides away when a window is in its place; the bottom edge brings it back.
        public bool DockHidesForWindows { get; set; } = true;
        /// Hide the Windows taskbar on the primary monitor while the app runs.
        public bool HideWindowsTaskbar { get; set; }
        public bool StartWithWindows { get; set; }
        // Looks. 0..100 unless noted.
        public int GlassClear { get; set; } = 35;
        public int GlassColor { get; set; } = 65;
        /// Clear glass that bends what is behind it at the edges. Off: the frosted glass of Windows.
        public bool GlassLiquid { get; set; } = true;
        public int GlassFrost { get; set; } = 25;
        public int GlassBend { get; set; } = 50;
        public string Accent { get; set; } = "teal";
        public int DockSize { get; set; } = 72;             // percent of the original design, 50..110
        public int DockMagnify { get; set; } = 40;          // 0 = icons do not grow under the pointer
        public bool DockShowsBin { get; set; } = true;
        public bool TopBarShowsTitle { get; set; } = true;
        public bool ClockSeconds { get; set; }
        public bool WindowsKeyOpensStart { get; set; } = true;
        /// Bar and dock come along when Start opens over a full-screen window.
        public bool StartShowsBars { get; set; } = true;
        public bool DockPreviews { get; set; } = true;
        public bool DockBadges { get; set; } = true;
        /// Folders (full paths) shown in the dock before the bin. Null = first run: Downloads.
        public List<string> DockFolders { get; set; }
        public bool TopBarSong { get; set; } = true;
        public bool TopBarStats { get; set; } = true;
        /// Off until the user has typed a place. Only the place's name and coordinates go to the weather service.
        public bool TopBarWeather { get; set; } = true;
        public string WeatherPlace { get; set; } = "";
        public double WeatherLat { get; set; }
        public double WeatherLon { get; set; }
        public bool WeatherFahrenheit { get; set; }
        public bool OwnVolumePopup { get; set; } = true;
        public bool SecondMonitor { get; set; } = true;
        /// Kept in memory only, never on disk.
        public bool ClipboardHistory { get; set; } = true;
        public string ClipboardHotkey { get; set; } = "Ctrl+Alt+V";
        public string OverviewHotkey { get; set; } = "Ctrl+Alt+Up";
        /// Animations: "off", "slow", "normal" or "fast".
        public string AnimationSpeed { get; set; } = "normal";
        public int ShadowStrength { get; set; } = 100;
        public int TextSize { get; set; } = 100;            // percent, 90..120
        public int DockGap { get; set; } = 12;              // 2..24
        public int DockCorners { get; set; } = 20;          // 0..34
        /// A click on an app that is open: "auto", "minimize", "switch" or "windows".
        public string DockClick { get; set; } = "auto";
        public bool StatsCpu { get; set; } = true;
        public bool StatsMemory { get; set; } = true;
        public bool StatsDown { get; set; } = true;
        public bool StatsUp { get; set; } = true;
        public bool TopBarHides { get; set; }
        /// Left to right. Null = the usual order.
        public List<string> TopBarOrder { get; set; }
        /// What a screen corner does: "", "overview", "desktop" or "lock". Top left, top right, bottom left, bottom right.
        public List<string> Corners { get; set; }
        /// Full paths of programs. While one of them is in front, bar, dock and shortcuts are off.
        public List<string> GameApps { get; set; }
        /// Shift while dragging puts a window into a column.
        public bool ZonesOn { get; set; }
        public bool ZonesKeep { get; set; } = true;
        /// Opening one window brings those in the zones beside it along.
        public bool ZonesTogether { get; set; } = true;
        /// Linked by hand, "window:process,window:process".
        public List<string> LinkedWindows { get; set; }
        /// Prices stand at the left end of the top bar; off: among the items on the right.
        public bool CoinsLeft { get; set; } = true;
        public List<WidgetSpot> Widgets { get; set; }
        /// Widths of the columns, one text per screen, the main one first: "25,75".
        public List<string> ZoneLayouts { get; set; }
        public static readonly string[] BarOrder = { "song", "stats", "limits", "coins", "wallet", "weather", "search", "shelf", "sensors", "tray", "status", "clock" };
        /// The saved order, with whatever is missing or unknown put right.
        public static List<string> OrderOf(List<string> saved)
        {
            var o = new List<string>(); if (saved != null) foreach (var x in saved) if (Array.IndexOf(BarOrder, x) >= 0 && !o.Contains(x)) o.Add(x);
            // A new item goes beside its usual neighbour, not to the end behind the clock.
            for (var k = 0; k < BarOrder.Length; k++) if (!o.Contains(BarOrder[k])) { var after = -1; for (var j = k - 1; j >= 0 && after < 0; j--) after = o.IndexOf(BarOrder[j]); o.Insert(after + 1, BarOrder[k]); } return o;
        }
        public static string CornerAt(int k) { var c = Current.Corners; return c != null && k < c.Count && c[k] != null ? c[k] : ""; }

        public List<DockGroup> DockGroups { get; set; }
        public List<Coin> Coins { get; set; }
        public List<CoinAlert> CoinAlerts { get; set; }
        /// Time per app, kept on this PC. Only when the user wants it.
        public bool ScreenTime { get; set; }
        /// These two read what other programs note down on this PC, so they start off.
        public bool TopBarLimits { get; set; }
        public bool ClaudeDone { get; set; }
        public bool TopBarSensors { get; set; } = true;
        public bool ScreenLights { get; set; } = true;
        /// Icons hop until the app is there, and turn amber when it wants the user.
        public bool DockReacts { get; set; } = true;
        /// Steam games and "yt lo-fi" in the search.
        public bool SearchExtras { get; set; } = true;
        /// "Playing Gloop" in Discord. Others see it, so it starts off.
        public bool DiscordStatus { get; set; }
        public bool TodayPanel { get; set; } = true;
        /// The last day it came by itself.
        public string TodayShown { get; set; } = "";
        public bool Batteries { get; set; } = true;
        /// Our app on the iPhone may connect. Off until the user opens "iPhone".
        public bool PhoneLink { get; set; }
        public string PhoneName { get; set; } = "";
        /// The phone may show its screen here. It always starts on the phone.
        public bool PhoneScreen { get; set; } = true;
        /// The phone may play its sound here without its screen.
        public bool PhoneSound { get; set; } = true;
        /// We muted the phone's sound over Bluetooth and have not turned it on again yet.
        public bool PhoneBluetoothMuted { get; set; }
        /// How loud the phone plays here over Wi-Fi, 0 to 100.
        public int PhoneVolume { get; set; } = 50;
        public bool PhoneScreenSound { get; set; } = true;
        /// ask: a click in the top bar copies it, copy: at once, off: nothing looks for codes.
        public string LoginCodes { get; set; } = "ask";
        public bool GlassTrayMenus { get; set; } = true;
        public string TextHotkey { get; set; } = "Ctrl+Alt+O";
        public string TodayHotkey { get; set; } = "";
        /// Public addresses of Solana wallets whose balance is in the bar. WalletAddress is what there was before there could be several.
        public List<WalletSpot> Wallets { get; set; }
        public string WalletAddress { get; set; } = "";
        /// Seconds in one candle of the charts of Solana tokens.
        public int ChartSeconds { get; set; } = 5;
        /// Where the windows that stay open were left.
        public Dictionary<string, WindowSpot> Places { get; set; }
        public string RecentHotkey { get; set; } = "";
        /// The phone that plays through this PC, as Windows names the device; empty = none.
        public string PhoneAudio { get; set; } = "";
        /// Asks GitHub once a day for a newer version.
        public bool LookForUpdates { get; set; } = true;
        public bool StatsGpu { get; set; } = true;
        public bool StatsHeat { get; set; } = true;
        public bool SongLyrics { get; set; } = true;
        /// The line being sung, in the bar in place of the title.
        public bool BarLyrics { get; set; } = true;
        /// The line being sung in large letters over the desktop. FloatX and FloatY count only once it was moved.
        public bool FloatLyrics { get; set; }
        public bool FloatMoved { get; set; }
        public int FloatX { get; set; }
        public int FloatY { get; set; }
        public bool SongLike { get; set; } = true;
        public bool KeepSongs { get; set; } = true;
        public bool CoverColours { get; set; } = true;
        /// The middle of the top bar grows for news.
        public bool Island { get; set; } = true;
        public bool DropShelf { get; set; } = true;
        public bool DockDownloads { get; set; } = true;
        public bool DockWheel { get; set; } = true;
        /// A copied coin address is looked up at DexScreener.
        public bool CoinPaste { get; set; } = true;
        public bool CoinHover { get; set; } = true;
        public bool TradingKey { get; set; } = true;
        public string TradingHotkey { get; set; } = "Ctrl+Alt+T";
        public string ShortcutsHotkey { get; set; } = "Ctrl+Alt+H";
        public string StackHotkey { get; set; } = "";
        public string LyricsHotkey { get; set; } = "";
        /// Silenced by trading mode, to be given back.
        public List<string> TradingMuted { get; set; }
        /// Like LinkedWindows, the front one first.
        public List<string> Stacks { get; set; }
        public bool QuickLook { get; set; } = true;
        /// Folders open in our own file explorer. Off: in the one of Windows.
        public bool Files { get; set; } = true;
        /// How it looks: "columns" (with a preview) or "sidebar" (with tabs).
        public string FilesLayout { get; set; } = "columns";
        public bool NotificationPanel { get; set; } = true;
        /// Messages as a pill of glass. Off at first: Windows shows its own as well unless do not disturb is on.
        public bool MessagePill { get; set; }
        /// The same message from a second app, such as the phone, is not shown again.
        public bool HideRepeats { get; set; } = true;
        public bool QuickNotes { get; set; } = true;
        public string NotesHotkey { get; set; } = "Ctrl+Alt+N";
        public bool RecordSound { get; set; } = true;
        /// The last moments of a screen are kept in memory, to be saved with the shortcut. Uses the graphics card all the time, so it starts off.
        public bool Clips { get; set; }
        public int ClipSeconds { get; set; } = 30;
        public int ClipFps { get; set; } = 60;
        /// "0" is the main screen, "1" the next one, "all": each of them.
        public string ClipScreen { get; set; } = "0";
        public bool ClipMic { get; set; }
        public string ClipHotkey { get; set; } = "Alt+F8";
        /// Pictures in place of the icons of apps: id in small letters, file in the folder "icons".
        public Dictionary<string, string> AppIcons { get; set; }
        public bool OwnShowDesktop { get; set; } = true;
        public bool GlassAltTab { get; set; } = true;
        public List<Workspace> Workspaces { get; set; }
        /// Pinned in our Start menu. Null = first run.
        public List<string> StartPins { get; set; }
        /// App ids in dock order. Null = first run: take the taskbar pins.
        public List<string> DockApps { get; set; }

        static readonly string File_ = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
        public static Settings Current { get; private set; } = new Settings();
        /// The file explorer runs beside the main program and only reads: whatever is changed there stays in memory.
        internal static bool ReadOnly;
        /// The file was written by the main program. False: it cannot be read right now, everything stays as it is. Tells nobody.
        internal static bool Reload() => File.Exists(File_) && Read(File_);
        public static void Load()
        {
            if (!File.Exists(File_) && !File.Exists(File_ + ".bak")) return;
            if (Read(File_) || Read(File_ + ".bak")) return;
            LoadFailed = true; if (ReadOnly) return;
            try { File.Copy(File_, File_ + ".bad", true); } catch (Exception) { }
        }
        /// The file exists but could not be read: do not treat this as a first run.
        public static bool LoadFailed { get; private set; }
        static bool Read(string f)
        {
            try { var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(f)); if (s == null) return false; Current = Whole(s); return true; }
            catch (Exception x) { Log.Write("settings unreadable: " + x.GetType().Name); return false; }       // the message would quote the file
        }
        /// Raised on the UI thread after a setting was changed by the user.
        public static event Action Changed;
        static System.Windows.Threading.DispatcherTimer _later;
        /// Call after changing properties of Current: applies at once and saves half a second after the last change. UI thread.
        public static void Apply()
        {
            Changed?.Invoke(); SaveSoon();
        }
        /// Saves half a second after the last call, without telling anyone: nothing that others follow has changed.
        public static void SaveSoon()
        {
            if (_later == null) { _later = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; _later.Tick += (s, e) => { _later.Stop(); Save(); }; }
            _later.Stop(); _later.Start();
        }
        /// At exit: a change of the last half second is not lost.
        public static void Flush() { if (_later != null && _later.IsEnabled) { _later.Stop(); Save(); } }
        /// Raises Changed without saving: the caller saves by itself.
        public static void Tell() => Changed?.Invoke();
        /// Writes everything to a file of the user's choice.
        public static void Export(string file) => File.WriteAllText(file, new JavaScriptSerializer().Serialize(Current));
        /// Null when the file is not one of ours. Does not change anything yet.
        public static Settings ReadFrom(string file)
        {
            try
            {
                if (new FileInfo(file).Length > 2000000) return null; var text = File.ReadAllText(file); var raw = new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>;
                return raw == null || !raw.ContainsKey("GlassClear") || !raw.ContainsKey("SearchHotkey") ? null : Whole(new JavaScriptSerializer().Deserialize<Settings>(text));
            }
            catch (Exception x) { Log.Write("settings file unreadable: " + x.GetType().Name); return null; }
        }
        /// Keeps the settings of before beside the program, then takes over the new ones. The caller applies them.
        public static void Replace(Settings next) { Flush(); if (!ReadOnly) try { Export(File_ + ".before-load"); } catch (Exception x) { Log.Write("no copy of the old settings: " + x.GetType().Name); } Current = next; }
        /// A file edited by hand may hold null where the program counts on a text.
        static Settings Whole(Settings s)
        {
            var d = new Settings(); s.Theme = s.Theme ?? d.Theme; s.SearchHotkey = s.SearchHotkey ?? d.SearchHotkey; s.SearchHotkeyFallback = s.SearchHotkeyFallback ?? d.SearchHotkeyFallback; s.Accent = s.Accent ?? d.Accent; s.WeatherPlace = s.WeatherPlace ?? "";
            s.AnimationSpeed = s.AnimationSpeed ?? d.AnimationSpeed; s.ClipScreen = s.ClipScreen ?? d.ClipScreen; s.DockClick = s.DockClick ?? d.DockClick; if (s.FilesLayout != "sidebar") s.FilesLayout = d.FilesLayout;
            if (!string.IsNullOrEmpty(s.WalletAddress)) { if (s.Wallets == null || s.Wallets.Count == 0) s.Wallets = new List<WalletSpot> { new WalletSpot { Name = "Wallet 1", Address = s.WalletAddress } }; s.WalletAddress = ""; }
            foreach (var c in s.Coins ?? new List<Coin>()) if (c != null && c.Id == "pump-fun" && string.IsNullOrEmpty(c.Chain)) { c.Chain = "solana"; c.Id = "pumpCmXqMfrsAkQ5r49WcJnRayYRqmXz6ae8H7H9Dfn"; }
            return s;
        }
        static readonly object SaveLock = new object();
        public static void Save()
        {
            if (ReadOnly) return;
            lock (SaveLock) try { var t = File_ + ".tmp"; File.WriteAllText(t, new JavaScriptSerializer().Serialize(Current)); if (File.Exists(File_)) File.Replace(t, File_, File_ + ".bak", true); else File.Move(t, File_); }
            catch (Exception x) { Log.Write("settings not saved: " + x.GetType().Name); }
        }
    }
    public static class Log
    {
        static readonly object L = new object();
        static readonly string F = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, AppDomain.CurrentDomain.FriendlyName + ".log");
        /// Never log window titles, file names or search text.
        public static void Write(string s) { lock (L) { try { if (File.Exists(F) && new FileInfo(F).Length > 500000) File.Delete(F); File.AppendAllText(F, DateTime.Now.ToString("s") + " " + s + Environment.NewLine); } catch { } } Console.WriteLine(s); }
    }
}
