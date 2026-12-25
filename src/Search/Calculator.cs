using System;
using System.Globalization;

namespace GlassDesktop
{
    /// Recursive-descent arithmetic: + - * / % ^ and parentheses. No code generation, no names, bounded depth.
    /// % is a percentage after a number ("20%", "80 + 10%" = 88) and a remainder between two numbers ("17 % 5" = 2).
    static class Calculator
    {
        /// False unless the text is a complete calculation with at least one operator and a finite result.
        public static bool TryEvaluate(string text, out string result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 200) return false;
            text = text.Trim(); if (text[0] == '=') text = text.Substring(1);
            var p = new Parser(text);
            if (!p.Run(out var v) || double.IsNaN(v) || double.IsInfinity(v)) return false;
            // 15 digits hides binary noise such as 0.1 + 0.2 = 0.30000000000000004
            var s = v.ToString("G15", CultureInfo.InvariantCulture); if (s == "-0") s = "0";
            var dec = text.IndexOf('.') >= 0 ? "." : text.IndexOf(',') >= 0 ? "," : CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
            result = s.Replace(".", dec);
            return true;
        }

        sealed class Parser
        {
            readonly string s; int i, ops, depth; bool ok = true;
            public Parser(string text) { s = text; }
            public bool Run(out double v) { v = Sum(); Space(); return ok && i == s.Length && ops > 0; }

            void Space() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
            char Peek()
            {
                Space(); if (i >= s.Length) return '\0';
                var c = s[i]; return c == '\u00D7' ? '*' : c == '\u00F7' ? '/' : c == '\u2212' ? '-' : c;
            }
            double Fail() { ok = false; return 0; }

            double Sum()
            {
                if (++depth > 64) return Fail();
                var v = Product(out _);
                while (ok)
                {
                    var c = Peek(); if (c != '+' && c != '-') break;
                    i++; ops++;
                    var r = Product(out var percent); if (percent) r *= v;
                    v = c == '+' ? v + r : v - r;
                }
                depth--; return v;
            }
            double Product(out bool percent)
            {
                var v = Signed(out percent);
                while (ok)
                {
                    var c = Peek(); if (c != '*' && c != '/' && c != '%') break;
                    i++; ops++; percent = false;
                    var r = Signed(out _);
                    v = c == '*' ? v * r : c == '/' ? v / r : v % r;
                }
                return v;
            }
            double Signed(out bool percent)
            {
                percent = false;
                if (++depth > 64) return Fail();
                double v; var c = Peek();
                if (c == '-') { i++; v = -Signed(out percent); }
                else if (c == '+') { i++; v = Signed(out percent); }
                else
                {
                    v = Atom();
                    if (ok && Peek() == '^') { i++; ops++; v = Math.Pow(v, Signed(out _)); }
                    if (ok && Peek() == '%' && !OperandAfterPercent()) { i++; ops++; v /= 100; percent = true; }
                }
                depth--; return v;
            }
            bool OperandAfterPercent()
            {
                var j = i + 1; while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
                return j < s.Length && (s[j] == '(' || s[j] == '.' || s[j] == ',' || (s[j] >= '0' && s[j] <= '9'));
            }
            double Atom()
            {
                if (Peek() == '(')
                {
                    i++; var v = Sum();
                    if (!ok || Peek() != ')') return Fail();
                    i++; return v;
                }
                var from = i; while (i < s.Length && ((s[i] >= '0' && s[i] <= '9') || s[i] == '.' || s[i] == ',')) i++;
                return Number(s.Substring(from, i - from), out var n) ? n : Fail();
            }
            /// A single separator is the decimal point. With both kinds, or a repeated one, the others group thousands.
            static bool Number(string t, out double v)
            {
                v = 0; if (t.Length == 0) return false;
                int dot = t.LastIndexOf('.'), comma = t.LastIndexOf(','), point = Math.Max(dot, comma);
                if (point >= 0)
                {
                    var mark = t[point]; var repeated = t.IndexOf(mark) != point;
                    if (repeated && dot >= 0 && comma >= 0) return false;
                    var whole = repeated ? t : t.Substring(0, point); var rest = repeated ? "" : t.Substring(point + 1);
                    var group = repeated ? mark : mark == '.' ? ',' : '.';
                    var parts = whole.Split(group);
                    for (var k = 0; k < parts.Length && parts.Length > 1; k++) if (k == 0 ? parts[0].Length < 1 || parts[0].Length > 3 : parts[k].Length != 3) return false;
                    whole = string.Concat(parts); if (whole.Length + rest.Length == 0) return false;
                    t = (whole.Length == 0 ? "0" : whole) + "." + (rest.Length == 0 ? "0" : rest);
                }
                return double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v);
            }
        }
    }
}
