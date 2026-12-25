using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// "yt lo-fi" looks on YouTube. Only the browser goes there, and only on Enter.
    internal static class QuickWords
    {
        internal const string Globe = "M12 3.500a8.500 8.500 0 1 0 0 17a8.500 8.500 0 0 0 0 -17zM3.500 12h17M12 3.500c5 4.500 5 12.500 0 17c-5-4.500-5-12.500 0-17z";
        static readonly string[][] All = { new[] { "yt", "YouTube", "https://www.youtube.com/results?search_query=" }, new[] { "gh", "GitHub", "https://github.com/search?type=repositories&q=" }, new[] { "g", "Google", "https://www.google.com/search?q=" }, new[] { "maps", "Google Maps", "https://www.google.com/maps/search/?api=1&query=" }, new[] { "wiki", "Wikipedia", "https://en.wikipedia.org/w/index.php?search=" } };
        internal static bool Try(string text, out string what, out string where, out string url)
        {
            what = where = url = null; var i = text.IndexOf(' '); if (i < 1) return false; var w = All.FirstOrDefault(a => string.Equals(a[0], text.Substring(0, i), StringComparison.OrdinalIgnoreCase)); what = text.Substring(i + 1).Trim(); if (w == null || what.Length == 0) return false; where = w[1]; url = w[2] + Uri.EscapeDataString(what); return true;
        }
    }

    internal sealed class SteamGame { public string Id, Name; public MatchText Text; }
    /// The games installed with Steam, from the notes Steam keeps beside them.
    internal static class Steam
    {
        internal const string Run = "steam://rungameid/"; internal static string Folder = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        public static List<SteamGame> Games { get; private set; } = new List<SteamGame>(); static DateTime _at; static bool _busy;
        /// Looks again now and then, away from the UI thread.
        public static void Refresh() { if (_busy || !Settings.Current.SearchExtras || string.IsNullOrEmpty(Folder) || DateTime.UtcNow - _at < TimeSpan.FromMinutes(5)) return; _busy = true; Task.Run(() => { try { Games = Read(Folder); } catch (Exception e) { Log.Write("steam: " + e.GetType().Name); } _at = DateTime.UtcNow; _busy = false; }); }
        static string Value(string vdf, string key) { var m = Regex.Match(vdf, "\"" + key + "\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase); return m.Success ? Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1") : null; }
        internal static List<SteamGame> Read(string steam)
        {
            var list = Path.Combine(steam, "steamapps", "libraryfolders.vdf"); var places = new List<string> { steam }; if (File.Exists(list)) foreach (Match m in Regex.Matches(File.ReadAllText(list), "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"")) places.Add(Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1"));
            var found = new Dictionary<string, SteamGame>();
            foreach (var p in places.Select(p => Path.Combine(p.Replace('/', '\\'), "steamapps")).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists)) foreach (var f in Directory.EnumerateFiles(p, "appmanifest_*.acf"))
            {
                string t; try { t = File.ReadAllText(f, Encoding.UTF8); } catch (IOException) { continue; } string id = Value(t, "appid"), name = Value(t, "name"); int state;
                // 4 = completely installed. Runtimes and Proton are no games.
                if (id == null || !id.All(char.IsDigit) || string.IsNullOrEmpty(name) || !int.TryParse(Value(t, "StateFlags"), out state) || (state & 4) == 0 || Regex.IsMatch(name, @"^(Steamworks Common|Steam Linux Runtime|Proton )")) continue; found[id] = new SteamGame { Id = id, Name = name, Text = new MatchText(name) };
            }
            return found.Values.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        /// The small square picture Steam shows in its list, or Steam's own. Any thread.
        public static ImageSource Icon(string target, int px)
        {
            var id = target.Substring(Run.Length); var cache = Path.Combine(Folder ?? "", "appcache", "librarycache");
            try
            {
                var own = Path.Combine(cache, id); var old = Path.Combine(cache, id + "_icon.jpg"); var f = File.Exists(old) ? old : Directory.Exists(own) ? Directory.EnumerateFiles(own, "*.jpg").FirstOrDefault(x => Regex.IsMatch(Path.GetFileName(x), "^[0-9a-f]{40}\\.jpg$")) : null;
                if (f != null) { var b = new System.Windows.Media.Imaging.BitmapImage(); b.BeginInit(); b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; b.UriSource = new Uri(f); b.EndInit(); b.Freeze(); return b; }
            }
            catch (Exception e) when (e is IOException || e is NotSupportedException || e is UnauthorizedAccessException) { }
            var exe = Path.Combine((Folder ?? "").Replace('/', '\\'), "steam.exe"); return File.Exists(exe) ? AppCatalog.GetFileIcon(exe, px) : null;
        }
    }
}
