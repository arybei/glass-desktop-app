using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GlassDesktop
{
    /// One system-wide key combination, delivered to its own message-only window. Create and dispose on the UI thread.
    public sealed class Hotkey : IDisposable
    {
        [DllImport("user32", SetLastError = true)] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32", SetLastError = true)] static extern bool UnregisterHotKey(IntPtr h, int id);
        const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8, NoRepeat = 0x4000;
        const int WM_HOTKEY = 0x312, Id = 1;
        static readonly Dictionary<string, uint> Named = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            { "Space", 0x20 }, { "Enter", 0x0D }, { "Return", 0x0D }, { "Tab", 0x09 }, { "Esc", 0x1B }, { "Escape", 0x1B }, { "Backspace", 0x08 },
            { "Insert", 0x2D }, { "Delete", 0x2E }, { "Home", 0x24 }, { "End", 0x23 }, { "PageUp", 0x21 }, { "PageDown", 0x22 },
            { "Left", 0x25 }, { "Up", 0x26 }, { "Right", 0x27 }, { "Down", 0x28 }, { "Pause", 0x13 },
        };

        HwndSource _window; readonly Action _pressed;

        Hotkey(Action pressed)
        {
            _pressed = pressed;
            _window = new HwndSource(new HwndSourceParameters("Glass hotkey") { ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0 });
            _window.AddHook(Hook);
        }

        /// Null when the combination is already taken or cannot be understood.
        public static Hotkey TryRegister(string combo, Action pressed)
        {
            if (pressed == null) throw new ArgumentNullException(nameof(pressed));
            if (!TryParse(combo, out var mods, out var vk)) { Log.Write("hotkey not understood"); return null; }
            var k = new Hotkey(pressed);
            if (RegisterHotKey(k._window.Handle, Id, mods | NoRepeat, vk)) return k;
            Log.Write("hotkey unavailable: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
            k._window.Dispose(); k._window = null;
            return null;
        }

        /// "Ctrl+Alt+Space" style: at least one modifier and exactly one other key.
        internal static bool TryParse(string combo, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            if (string.IsNullOrWhiteSpace(combo)) return false;
            foreach (var raw in combo.Split('+'))
            {
                var p = raw.Trim(); uint mod = 0, key = 0;
                switch (p.ToLowerInvariant())
                {
                    case "alt": mod = Alt; break;
                    case "ctrl": case "control": mod = Ctrl; break;
                    case "shift": mod = Shift; break;
                    case "win": case "windows": mod = Win; break;
                    default: key = KeyCode(p); if (key == 0) return false; break;
                }
                if (mod != 0) { if ((mods & mod) != 0) return false; mods |= mod; }
                else { if (vk != 0) return false; vk = key; }
            }
            return mods != 0 && vk != 0;
        }
        static uint KeyCode(string p)
        {
            if (p.Length == 0) return 0;
            if (p.Length == 1) { var c = char.ToUpperInvariant(p[0]); return (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') ? c : 0u; }
            if ((p[0] == 'F' || p[0] == 'f') && int.TryParse(p.Substring(1), System.Globalization.NumberStyles.None, null, out var n) && n >= 1 && n <= 24) return (uint)(0x6F + n);
            return Named.TryGetValue(p, out var v) ? v : 0;
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                handled = true;
                try { _pressed(); } catch (Exception x) { Log.Write("hotkey action failed: " + x.GetType().Name); }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_window == null) return;
            UnregisterHotKey(_window.Handle, Id); _window.Dispose(); _window = null;
        }
    }
}
