using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace GlassDesktop
{
    /// A typed path lists that folder: C:\Users\me\ shows what is inside, C:\Users\me\do only what matches "do".
    static class FolderBrowser
    {
        const int Most = 300;
        [DllImport("shlwapi", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
        sealed class Natural : IComparer<string> { public int Compare(string a, string b) => StrCmpLogicalW(a, b); }

        /// Null when the text is not a path. Quotes, forward slashes, %NAMES% and ~ are fine.
        public static string PathOf(string text)
        {
            text = (text ?? "").Trim().Trim('"').Replace('/', '\\');
            if (text.StartsWith("~\\") || text == "~") text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + text.Substring(1) + (text == "~" ? "\\" : "");
            else if (text.StartsWith("%")) text = Environment.ExpandEnvironmentVariables(text);
            if (text.Length < 2 || text[1] != ':' || !(text[0] >= 'a' && text[0] <= 'z' || text[0] >= 'A' && text[0] <= 'Z') || (text.Length > 2 && text[2] != '\\')) return null;
            return text.Length == 2 ? text + "\\" : text;
        }

        /// Blocking. Folders first, by name; then what matches deeper inside, when the file finder runs.
        public static List<FileHit> Find(string path, Func<bool> stale = null)
        {
            var hits = new List<FileHit>(); var cut = path.LastIndexOf('\\'); var folder = path.Substring(0, cut + 1); var rest = path.Substring(cut + 1).Trim();
            DirectoryInfo d;
            try
            {
                d = new DirectoryInfo(folder); if (!d.Exists) return hits;
                foreach (var i in d.EnumerateFileSystemInfos())
                {
                    if (stale != null && stale()) return new List<FileHit>();
                    var at = rest.Length == 0 ? 0 : i.Name.IndexOf(rest, StringComparison.CurrentCultureIgnoreCase); if (at < 0) continue;
                    if ((i.Attributes & FileAttributes.Hidden) != 0 && (rest.Length == 0 || (i.Attributes & FileAttributes.System) != 0)) continue;
                    var isFolder = (i.Attributes & FileAttributes.Directory) != 0; hits.Add(Hit(i.FullName, i.Name, isFolder, i.LastWriteTime, isFolder ? "Folder" : i.LastWriteTime.ToString("d"), at == 0 ? 2 : 1));
                }
            }
            catch (Exception x) when (x is UnauthorizedAccessException || x is IOException || x is ArgumentException || x is NotSupportedException || x is System.Security.SecurityException) { if (hits.Count == 0) return hits; d = new DirectoryInfo(folder); }
            hits = hits.OrderByDescending(h => h.Score).ThenByDescending(h => h.Folder).ThenBy(h => h.Name, new Natural()).Take(Most).ToList();
            if (rest.Length == 0) hits.Insert(0, Hit(d.FullName, d.Parent == null ? d.FullName : d.Name, true, DateTime.MinValue, "Open this folder", 3));
            else if (rest.Length > 1)
            {
                var root = d.FullName.TrimEnd('\\'); var known = new HashSet<string>(hits.Select(h => h.Path), StringComparer.OrdinalIgnoreCase);
                foreach (var h in FastFiles.Find(rest, root, 50) ?? new List<FileHit>())
                {
                    if (known.Contains(h.Path) || h.Path.Length <= root.Length + 1) continue;
                    var inside = Path.GetDirectoryName(h.Path); h.Where = inside.Length > root.Length ? inside.Substring(root.Length + 1) : ""; hits.Add(h);
                }
            }
            return hits;
        }
        static FileHit Hit(string path, string name, bool folder, DateTime time, string where, double score) => new FileHit { Path = path, Name = name, Text = new MatchText(name), Folder = folder, Modified = time, Where = where, Score = score };
    }
}
