using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace GlassDesktop
{
    /// The readable parts of a mail, which may be cut off at the end. Bytes travel as Latin-1 characters until the character set is known.
    internal static class Mime
    {
        static readonly Encoding Raw = Encoding.GetEncoding(28591); static readonly TimeSpan Late = TimeSpan.FromMilliseconds(500);
        public static string[] Texts(byte[] mail)
        {
            var plain = new List<string>(); var html = new List<string>(); var m = Raw.GetString(mail); var subject = Words(Header(Head(m), "Subject")); try { Part(m, 0, plain, html); } catch (RegexMatchTimeoutException) { }
            return new[] { subject + "\n" + string.Join("\n", plain), subject + "\n" + string.Join("\n", html.Select(Strip)) };
        }
        static string Head(string m) { var i = m.IndexOf("\r\n\r\n", StringComparison.Ordinal); return i < 0 ? m : m.Substring(0, i); }
        static string Header(string head, string name) { var h = Regex.Match(head, @"(?:^|\r\n)" + name + @":[ \t]*((?:[^\r\n]|\r\n[ \t])*)", RegexOptions.IgnoreCase, Late); return h.Success ? Regex.Replace(h.Groups[1].Value, @"\r\n[ \t]", " ") : ""; }
        static void Part(string m, int deep, List<string> plain, List<string> html)
        {
            if (deep > 6) return; var head = Head(m); var body = m.Length > head.Length + 4 ? m.Substring(head.Length + 4) : ""; var type = Header(head, "Content-Type"); var kind = type.Split(';')[0].Trim().ToLowerInvariant(); if (kind.Length == 0) kind = "text/plain";
            if (kind.StartsWith("multipart/")) { var b = Value(type, "boundary"); if (b.Length == 0) return; foreach (var p in ("\r\n" + body).Split(new[] { "\r\n--" + b }, StringSplitOptions.None).Skip(1).Take(20)) { if (p.StartsWith("--")) break; Part(p.StartsWith("\r\n") ? p.Substring(2) : p, deep + 1, plain, html); } return; }
            if (kind != "text/plain" && kind != "text/html" || Header(head, "Content-Disposition").TrimStart().StartsWith("attachment", StringComparison.OrdinalIgnoreCase)) return;
            var how = Header(head, "Content-Transfer-Encoding").Trim().ToLowerInvariant(); var bytes = how == "base64" ? Base64(body) : how == "quoted-printable" ? Quoted(body, false) : Raw.GetBytes(body); (kind == "text/html" ? html : plain).Add(Set(Value(type, "charset")).GetString(bytes));
        }
        static string Value(string header, string name) { var v = Regex.Match(header, name + @"\s*=\s*(?:""([^""]*)""|([^;\s]+))", RegexOptions.IgnoreCase, Late); return v.Groups[1].Success ? v.Groups[1].Value : v.Groups[2].Value; }
        static Encoding Set(string name) { try { return name.Length == 0 ? Encoding.UTF8 : Encoding.GetEncoding(name); } catch (ArgumentException) { return Encoding.UTF8; } }
        static byte[] Base64(string s) { var c = new string(s.Where(x => x < 128 && (char.IsLetterOrDigit(x) || x == '+' || x == '/')).ToArray()); try { return Convert.FromBase64String(c.Substring(0, c.Length / 4 * 4) + (c.Length % 4 > 1 ? c.Substring(c.Length / 4 * 4).PadRight(4, '=') : "")); } catch (FormatException) { return new byte[0]; } }
        static byte[] Quoted(string s, bool word)
        {
            var o = new List<byte>(s.Length); for (var i = 0; i < s.Length; i++)
            {
                if (s[i] == '=' && i + 2 < s.Length) { if (s[i + 1] == '\r' && s[i + 2] == '\n') { i += 2; continue; } if (Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2])) { o.Add(Convert.ToByte(s.Substring(i + 1, 2), 16)); i += 2; continue; } } o.Add(word && s[i] == '_' ? (byte)' ' : (byte)s[i]);
            }
            return o.ToArray();
        }
        static string Words(string s) => Regex.Replace(Regex.Replace(s, @"\?=\s+=\?", "?==?"), @"=\?([^?]+)\?([BbQq])\?([^?]*)\?=", w => Set(w.Groups[1].Value).GetString(w.Groups[2].Value.ToUpperInvariant() == "B" ? Base64(w.Groups[3].Value) : Quoted(w.Groups[3].Value, true)), RegexOptions.None, Late);
        internal static string Strip(string h)
        {
            h = Regex.Replace(h, @"<!--.*?-->|<(style|script|head|title)\b.*?</\1\s*>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline, Late); h = Regex.Replace(h, @"<(?:br|/p|/div|/td|/tr|/h\d)\b[^>]*>", "\n", RegexOptions.IgnoreCase, Late);
            h = WebUtility.HtmlDecode(Regex.Replace(h, @"<[^>]*>", "", RegexOptions.None, Late)); return Regex.Replace(Regex.Replace(h, @"[\u200B-\u200F\u034F\u00AD\uFEFF]", ""), @"[\s\u00A0]+", " ", RegexOptions.None, Late).Trim();
        }
    }
}
