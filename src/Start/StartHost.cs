using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace GlassDesktop
{
    internal enum PowerChoice { Lock, Sleep, SignOut, Restart, ShutDown }

    /// Everything the Start menu does to the PC goes through here. Tests derive from it, so they start nothing and switch nothing off.
    internal class StartHost
    {
        public virtual IReadOnlyList<AppEntry> Apps => AppCatalog.All;
        public virtual AppEntry Find(string id) => AppCatalog.Find(id);
        /// Any thread but the UI thread.
        public virtual ImageSource Icon(string id, int px) => AppCatalog.GetIcon(id, px);
        public virtual List<string> TaskbarPins() => AppCatalog.OnIconThread(() => AppCatalog.TaskbarPins()).ToList();
        public virtual void Listen(Action changed) => AppCatalog.Changed += changed;
        public virtual void Unlisten(Action changed) => AppCatalog.Changed -= changed;
        public virtual void Launch(string id) { if (FilesApp.On && id == FilesApp.Explorer) FilesApp.Open(null); else AppCatalog.Launch(id); }
        public virtual void Open(string target) => AppCatalog.Open(target);
        public virtual void ApplySettings() => Settings.Apply();
        public virtual void Power(PowerChoice what) => PowerActions.Run(what);

        public virtual void LaunchAsAdmin(string id)
        {
            var app = Find(id); var exe = app?.ExePath ?? (DockHost.IsPath(id) ? id : null);
            var t = new Thread(() =>
            {
                try { using (Process.Start(new ProcessStartInfo { FileName = exe ?? @"shell:AppsFolder\" + id, Arguments = exe == null ? "" : app?.Args ?? "", Verb = "runas", UseShellExecute = true })) { } }
                catch (Win32Exception x) when (x.NativeErrorCode == 1223) { }       // the user said no to the UAC prompt
                catch (Exception x) { Log.Write("start: not available as administrator, starting normally: 0x" + x.HResult.ToString("X8")); AppCatalog.Launch(id); }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct UserInfo10 { public string Name, Comment, UserComment, FullName; }
        [DllImport("netapi32", CharSet = CharSet.Unicode)] static extern int NetUserGetInfo(string server, string user, int level, out IntPtr buffer);
        [DllImport("netapi32")] static extern int NetApiBufferFree(IntPtr buffer);
        /// Full name from this PC's own account list; never asks a domain or the network.
        public virtual string UserName()
        {
            try
            {
                if (NetUserGetInfo(null, Environment.UserName, 10, out var p) == 0 && p != IntPtr.Zero)
                    try { var full = Marshal.PtrToStructure<UserInfo10>(p).FullName; if (!string.IsNullOrWhiteSpace(full)) return full.Trim(); } finally { NetApiBufferFree(p); }
            }
            catch (Exception x) { Log.Write("start: no display name: " + x.GetType().Name); }
            return Environment.UserName;
        }
    }

    /// Only reached through StartHost.Power. Nothing here forces: apps with unsaved work can object.
    internal static class PowerActions
    {
        [DllImport("user32", SetLastError = true)] static extern bool LockWorkStation();
        [DllImport("user32", SetLastError = true)] static extern bool ExitWindowsEx(uint flags, uint reason);
        [DllImport("powrprof", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool noWake);
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct Privilege { public int Count; public long Luid; public int Attributes; }
        [DllImport("advapi32", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValue(string system, string name, out long luid);
        [DllImport("advapi32", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr token, bool none, ref Privilege p, int size, IntPtr old, IntPtr oldSize);
        [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);

        /// Returns at once: sleeping blocks its thread until the PC wakes up.
        public static void Run(PowerChoice what) => Task.Run(() =>
        {
            try
            {
                switch (what)
                {
                    case PowerChoice.Lock: Need(LockWorkStation()); break;
                    case PowerChoice.Sleep: AllowShutdown(); Need(SetSuspendState(false, false, false)); break;
                    case PowerChoice.SignOut: Need(ExitWindowsEx(0, 0x80000000)); break;       // EWX_LOGOFF, planned
                    // A wait longer than 0 would imply /f, which closes apps without asking.
                    case PowerChoice.Restart: Shutdown("/r /t 0"); break;
                    case PowerChoice.ShutDown: Shutdown("/s /t 0"); break;
                }
            }
            catch (Exception x) { Log.Write("start: " + what + " failed: " + x.GetType().Name + " 0x" + x.HResult.ToString("X8")); }
        });
        static void Need(bool ok) { if (!ok) throw new Win32Exception(); }
        static void Shutdown(string args) { using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), args) { UseShellExecute = false, CreateNoWindow = true })) { } }
        static void AllowShutdown()
        {
            if (!OpenProcessToken(GetCurrentProcess(), 0x28, out var token)) return;
            try { var p = new Privilege { Count = 1, Attributes = 2 }; if (LookupPrivilegeValue(null, "SeShutdownPrivilege", out p.Luid)) AdjustTokenPrivileges(token, false, ref p, 0, IntPtr.Zero, IntPtr.Zero); }
            finally { CloseHandle(token); }
        }
    }

    /// One line of "All apps": a letter or an app.
    internal sealed class StartLine { public string Letter; public AppEntry App; }

    internal static class StartLists
    {
        /// "A".."Z" (accents dropped, other alphabets as they are); everything else is "#".
        public static string LetterOf(string name)
        {
            var c = (name ?? "").FirstOrDefault(char.IsLetterOrDigit);
            if (!char.IsLetter(c)) return "#";
            var plain = c.ToString().Normalize(NormalizationForm.FormD)[0]; return char.ToUpper(plain, CultureInfo.CurrentCulture).ToString();
        }
        public static List<StartLine> Lines(IEnumerable<AppEntry> apps)
        {
            var list = new List<StartLine>();
            foreach (var g in apps.Where(a => !string.IsNullOrWhiteSpace(a?.Name)).GroupBy(a => LetterOf(a.Name)).OrderBy(g => g.Key == "#" ? 0 : 1).ThenBy(g => g.Key, StringComparer.CurrentCulture))
            {
                list.Add(new StartLine { Letter = g.Key });
                list.AddRange(g.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(a => new StartLine { App = a }));
            }
            return list;
        }
        /// Moves id in front of another entry, or to the end. Entries that are not shown (uninstalled) keep their place.
        public static List<string> Move(IEnumerable<string> ids, string id, string before)
        {
            var list = ids.Where(x => !Same(x, id)).ToList(); var at = before == null ? -1 : list.FindIndex(x => Same(x, before));
            list.Insert(at < 0 ? list.Count : at, id); return list;
        }
        public static List<string> With(IEnumerable<string> ids, string id, bool on) { var list = ids.Where(x => !Same(x, id)).ToList(); if (on) list.Add(id); return list; }
        public static bool Has(IEnumerable<string> ids, string id) => ids != null && ids.Any(x => Same(x, id));
        public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
