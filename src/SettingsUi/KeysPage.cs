using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace GlassDesktop
{
    public partial class SettingsWindow
    {
        KeyDef _keyNow; readonly Dictionary<KeyDef, Button> _keyButtons = new Dictionary<KeyDef, Button>(); TextBlock _keyNote; const string KeyIdle = "Click a shortcut, then press the new keys. Delete leaves it without any";
        UIElement[] KeysPage()
        {
            _keyNote = SettingsLook.Text(KeyIdle, "Sub", 13); _keyNote.TextWrapping = TextWrapping.Wrap; _keyNote.Margin = new Thickness(12, 0, 12, 8); AutomationProperties.SetLiveSetting(_keyNote, AutomationLiveSetting.Polite);
            var l = new List<UIElement> { _keyNote, Row("Search", "Under Start and search", ButtonFor("Open", "Change the search shortcut", () => GoTo("Start and search"))) };
            foreach (var k in Keys.All)
            {
                var one = k; var b = new Button { Content = SettingsLook.Text("", "Ink", 13), MinWidth = 136 }; SettingsLook.Button(b, 6, one.Name + " shortcut"); SettingsLook.Raised(b); _controls[one.Name + " shortcut"] = b; _keyButtons[one] = b;
                b.Click += (s, e) => { if (_keyNow == one) StopKey(); else StartKey(one); }; b.LostKeyboardFocus += (s, e) => { if (_keyNow == one) StopKey(); }; _sync.Add(() => { if (_keyNow != one) ShowKey(one); }); l.Add(Row(one.Name, null, b));
            }
            l.Add(Row("Reset shortcuts", "Back to the ones it came with", ButtonFor("Reset", "Reset the shortcuts", () => { StopKey(); var d = new Settings(); foreach (var k in Keys.All) k.Set(Settings.Current, k.Get(d)); Apply(false); Sync(); KeyNote("Shortcuts reset"); }))); return l.ToArray();
        }
        void ShowKey(KeyDef k) { var s = Shortcut.Show(k.Get(Settings.Current)); var t = (TextBlock)_keyButtons[k].Content; if (t.Text != s) t.Text = s; AutomationProperties.SetItemStatus(_keyButtons[k], s); }
        void KeyNote(string s) { if (_keyNote.Text == s) return; _keyNote.Text = s; UIElementAutomationPeer.FromElement(_keyNote)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged); }
        void StartKey(KeyDef k) { StopKey(); StopRecording(); _keyNow = k; Keys.Paused = true; ((TextBlock)_keyButtons[k].Content).Text = "Press the keys"; KeyNote("Esc cancels, Delete leaves it without any"); }
        void StopKey(string note = KeyIdle) { if (_keyNow == null) return; var k = _keyNow; _keyNow = null; ShowKey(k); KeyNote(note); Keys.Paused = false; }
        /// False lets the key do its normal job.
        bool TakeKey(Key k, ModifierKeys m)
        {
            if (m == ModifierKeys.None && k == Key.Escape) { StopKey(); return true; } if ((m & ~ModifierKeys.Shift) == 0 && k == Key.Tab) { StopKey(); return false; }
            if (m == ModifierKeys.None && (k == Key.Delete || k == Key.Back)) { SetKey(""); return true; }
            string combo, why; switch (Shortcut.Read(k, m, out combo, out why))
            {
                case Shortcut.Result.Refused: KeyNote(why); break;
                case Shortcut.Result.Done:
                    var other = Keys.UsedBy(combo, _keyNow); if (other != null) { KeyNote(Shortcut.Show(combo) + " is already used for " + other); break; }
                    // Ours are let go of right now, so whatever still holds it is another app.
                    var probe = Hotkey.TryRegister(combo, () => { }); if (probe == null) { KeyNote(Shortcut.Show(combo) + " is already used by another app"); break; } probe.Dispose(); SetKey(combo); break;
            }
            return true;
        }
        void SetKey(string combo) { var k = _keyNow; k.Set(Settings.Current, combo); StopKey(combo.Length == 0 ? k.Name + " has no shortcut now" : k.Name + " is now " + Shortcut.Show(combo)); Apply(false); }
    }
}
