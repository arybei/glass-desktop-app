using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;

namespace GlassDesktop
{
    /// Finds the login code in a text.
    internal static class LoginCode
    {
        const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant; static readonly TimeSpan Late = TimeSpan.FromMilliseconds(300);
        static readonly Regex Other = new Regex(@"\b(?:promo(?:tion)?|discount|coupon|voucher|gift|referral|zip|postal|area|country|source|qr|bar|rabatt|gutschein|aktions|vorteils|empfehlungs)[ -]?codes?\b|\bpostcode\b", O, Late);
        static readonly Regex Word = new Regex(@"\b(?:\w*code|passcode|otp|c[o\u00F3]digo|codice|einmal(?:passwort|kennwort)|one[- ]time (?:password|pin)|(?-i:(?:m|sms-?|push|chip)?TAN)|(?-i:PIN))\b", O, Late);
        static readonly Regex Some = new Regex(@"(?<![\w/+\u20AC$\u00A3\-])(?<!\d[.,:])(?<!\d{3} )(?:(?-i:[A-Z]{1,3})-)?(?<c>\d{3}[ -]\d{3}|\d{4,8}|(?-i:(?=[A-Z]*\d)(?=\d*[A-Z])[A-Z0-9]{5,8}))(?![\w/:\u20AC$\u00A3%\-]|[.,]\d| \d{3}|\s?(?:\u20AC|\$|\u00A3|EUR\b|USD\b|Uhr\b))", O, Late);
        static readonly Regex Ending = new Regex(@"(?:ending(?: in| with)?|ends (?:in|with)|endet auf|endend auf|endziffern?|[*x\u2022]{2,})\s*$", O, Late), Web = new Regex(@"https?://\S+|\S+@\S+\.\w+", O, Late), Bound = new Regex(@"^@[\w.\-]+ #(?<c>[A-Za-z0-9]{4,10})\s*$", O | RegexOptions.Multiline, Late);
        /// loose: the text is known to be about a code, so a lone number will do. Null when there is none.
        public static string Find(string text, bool loose = false)
        {
            if (string.IsNullOrEmpty(text)) return null; if (text.Length > 20000) text = text.Substring(0, 20000);
            try
            {
                var fixedOne = Bound.Match(text); if (fixedOne.Success) return fixedOne.Groups["c"].Value;     // the form Apple and Google agreed on
                text = Other.Replace(Web.Replace(text, " "), " "); var words = Word.Matches(text).Cast<Match>().ToList(); string best = null; var least = int.MaxValue; var lone = new List<string>();
                foreach (Match m in Some.Matches(text))
                {
                    var g = m.Groups["c"]; var c = Regex.Replace(g.Value, "[ -]", ""); var digits = c.All(char.IsDigit); var before = text.Substring(Math.Max(0, m.Index - 24), Math.Min(24, m.Index)); if (Ending.IsMatch(before)) continue; var date = c.Length == 4 && (c.StartsWith("19") || c.StartsWith("20")) || c.Length == 8 && Regex.IsMatch(c, @"^20\d\d[01]\d[0-3]\d$");
                    if (digits && !date && !lone.Contains(c)) lone.Add(c);
                    foreach (var w in words)
                    {
                        int after = m.Index - (w.Index + w.Length), ahead = w.Index - (m.Index + m.Length); if (after < 0 && ahead < 0) continue; if (after > 120 || ahead > 60 || date && (after < 0 || after > 12)) continue;
                        var far = (after >= 0 ? after : ahead + 20) + (digits ? 0 : 25) - (c.Length == 6 ? 15 : 0); if (far < least) { least = far; best = c; }
                    }
                }
                return best ?? (loose && lone.Count == 1 ? lone[0] : null);
            }
            catch (RegexMatchTimeoutException) { return null; }
        }
    }

    /// Codes from the phone and from mail: shows the newest in the top bar to click, or copies it at once. Kept in memory for ten minutes, never written or logged. UI thread.
    internal static class LoginCodes
    {
        internal const string Icon = "M7 11V8a5 5 0 0 1 10 0v3M6 11h12a1 1 0 0 1 1 1v8a1 1 0 0 1 -1 1h-12a1 1 0 0 1 -1 -1v-8a1 1 0 0 1 1 -1zM12 15v2";
        internal static Action<string, string, Action, int> Tell; internal static Func<DateTime> Now = () => DateTime.UtcNow; static string _code = ""; static DateTime _at;
        public static bool On => Settings.Current.LoginCodes != "off"; public static string Last => _code.Length > 0 && (Now() - _at).TotalMinutes < 10 ? _code : null;
        public static bool Came(string from, bool loose, params string[] texts)
        {
            if (!On) return false; var c = texts.Select(t => LoginCode.Find(t, loose)).FirstOrDefault(x => x != null); if (c == null) return false; if (c == _code && (Now() - _at).TotalMinutes < 2) return true;
            _code = c; _at = Now(); if (Settings.Current.LoginCodes == "copy" && Copy(c)) Tell?.Invoke(c, "Copied, from " + from, null, 5000); else Tell?.Invoke(c, "From " + from + ". Click to copy", () => CopyLast(), 20000); return true;
        }
        public static void CopyLast() { var c = Last; if (c != null && Copy(c)) Tell?.Invoke(c, "Copied", null, 2500); }
        /// Copied like a password: clipboard histories and the cloud leave it alone.
        internal static Func<string, bool> Copy = c =>
        {
            var d = new DataObject(); d.SetText(c); d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4])); d.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4])); d.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
            try { Clipboard.SetDataObject(d, true); return true; } catch (ExternalException) { return false; }
        };
    }
}
