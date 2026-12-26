using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using Microsoft.Win32;

namespace GlassDesktop
{
    /// "GlassDesktop.exe --uninstall", which Windows runs from its list of installed apps. Deletes only files we know, never a whole folder.
    internal static class Removal
    {
        internal const string Entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDesktop";
        static readonly string[] Own = { "GlassDesktop.exe.config", "GlassFiles.exe", "GlassDesktop.exe.log", "GlassDesktop.exe.old", "GlassDesktop.exe.config.old", "GlassFiles.exe.old" };
        static readonly string[] Data = { "settings.json", "settings.json.bak", "settings.json.bad", "settings.json.before-load", "notes.json", "notes.json.bak", "coins.json", "songs.json", "reminders.json", "phone.key", "mail.key", "screentime.json", "search-usage.json", "files.json" };
        static bool SamePath(string a, string b) => a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        /// alone: do not touch a running copy (for tests).
        public static int Run(bool quiet, bool data, bool alone)
        {
            var exe = Assembly.GetExecutingAssembly().Location; var dir = Path.GetDirectoryName(exe);
            using (var k = Registry.CurrentUser.OpenSubKey(Entry)) if (k == null || !SamePath(k.GetValue("InstallLocation") as string, dir)) { if (!quiet) MessageBox.Show("This copy was not installed. Quit it and delete its folder.", "Gloop"); return 1; }
            if (!quiet)
            {
                if (MessageBox.Show("Remove Gloop from this PC?", "Gloop", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return 2;
                data = MessageBox.Show("Also delete your settings and notes?", "Gloop", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
            }
            if (!alone)
            {
                using (var p = Process.Start(new ProcessStartInfo(exe, "--quit") { UseShellExecute = false })) p.WaitForExit(10000); var me = Process.GetCurrentProcess().Id; var until = Environment.TickCount + 20000;
                while (Process.GetProcessesByName("GlassDesktop").Any(p => p.Id != me)) { if (Environment.TickCount - until > 0) { if (!quiet) MessageBox.Show("Gloop is still running. Quit it, then try again.", "Gloop"); return 3; } System.Threading.Thread.Sleep(200); }
            }
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null && SamePath((k.GetValue("GlassDesktop") as string ?? "").Trim('"'), exe)) k.DeleteValue("GlassDesktop", false);
            var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Gloop.lnk"); foreach (var f in new[] { link, Path.Combine(Path.GetDirectoryName(link), "Glass Desktop.lnk") }.Concat((data ? Own.Concat(Data) : Own).Select(n => Path.Combine(dir, n)))) try { File.Delete(f); } catch (Exception) { }
            Registry.CurrentUser.DeleteSubKey(Entry, false); if (data) try { var icons = Path.Combine(dir, "icons"); if (Directory.Exists(icons)) { foreach (var f in Directory.GetFiles(icons, "*.png").Where(f => { Guid g; return Guid.TryParseExact(Path.GetFileNameWithoutExtension(f), "N", out g); })) File.Delete(f); Directory.Delete(icons); } } catch (IOException) { }
            var assets = Path.Combine(dir, "assets"); try { if (Directory.Exists(assets)) Directory.Delete(assets); } catch (IOException) { }
            // The program itself goes once it has ended; the folder only when it is empty.
            Process.Start(new ProcessStartInfo("cmd.exe", "/d /c ping -n 3 127.0.0.1 >nul & del /q \"" + exe + "\" & rmdir \"" + dir + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() })?.Dispose();
            if (!quiet) MessageBox.Show("Gloop was removed." + (data ? "" : " Your settings and notes are still in " + dir), "Gloop"); return 0;
        }
    }
}
