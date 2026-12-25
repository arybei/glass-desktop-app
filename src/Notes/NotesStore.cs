using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace GlassDesktop
{
    public sealed class QuickNote { public string Text { get; set; } = ""; public DateTime When { get; set; } public string Name { get { var l = (Text ?? "").Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? "New note"; return l.Length > 60 ? l.Substring(0, 60) : l; } } }

    /// The notes, in one file next to the settings. Written to a second file first, so a crash never leaves half a file.
    internal sealed class NotesStore
    {
        /// For the note on the desktop.
        internal static event Action<NotesStore> Saved;
        readonly string _file; public List<QuickNote> All = new List<QuickNote>(); bool _locked;
        public NotesStore(string file = null) { _file = file ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "notes.json"); Load(); }
        void Load()
        {
            foreach (var f in new[] { _file, _file + ".bak" })
                try { if (!File.Exists(f)) continue; var l = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<QuickNote>>(File.ReadAllText(f, Encoding.UTF8)); if (l == null) continue; All = l.Where(n => n != null).ToList(); foreach (var n in All) { n.When = n.When.ToLocalTime(); if (n.Text == null) n.Text = ""; } _locked = false; return; }
                catch (Exception x) { Log.Write("notes not read: " + x.GetType().Name); _locked = true; }
            // Neither can be read: keep what is there under another name instead of writing over it.
            if (_locked) try { File.Copy(_file, _file + ".unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")); _locked = false; } catch (Exception x) { Log.Write("notes not kept aside: " + x.GetType().Name); }
        }
        public bool Save()
        {
            if (_locked) return false;
            try
            {
                var tmp = _file + ".tmp"; File.WriteAllText(tmp, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(All.Where(n => n.Text.Trim().Length > 0).ToList()), new UTF8Encoding(false));
                if (File.Exists(_file)) File.Replace(tmp, _file, _file + ".bak"); else File.Move(tmp, _file); Saved?.Invoke(this); return true;
            }
            catch (Exception x) { Log.Write("notes not saved: " + x.GetType().Name); return false; }
        }
    }
}
