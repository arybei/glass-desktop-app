using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GlassDesktop
{
    /// A QR code for up to 213 bytes: byte mode, middle error correction, versions 1 to 10 (ISO/IEC 18004).
    internal static class QrCode
    {
        static readonly int[] Total = { 26, 44, 70, 100, 134, 172, 196, 242, 292, 346 }, Extra = { 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 }, Blocks = { 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };
        static int Data(int v) => Total[v - 1] - Extra[v - 1] * Blocks[v - 1];
        /// True is dark; [row, column], without the empty edge.
        public static bool[,] Make(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text); var v = Enumerable.Range(1, 10).FirstOrDefault(x => bytes.Length * 8 + 4 + (x < 10 ? 8 : 16) <= Data(x) * 8); if (v == 0) throw new ArgumentException("too long for the code");
            var bits = new List<bool>(); void Put(int value, int n) { for (var i = n - 1; i >= 0; i--) bits.Add((value >> i & 1) != 0); } Put(4, 4); Put(bytes.Length, v < 10 ? 8 : 16); foreach (var b in bytes) Put(b, 8);
            var room = Data(v) * 8; for (var i = 0; i < 4 && bits.Count < room; i++) bits.Add(false); while (bits.Count % 8 != 0) bits.Add(false); for (var pad = 0xEC; bits.Count < room; pad ^= 0xEC ^ 0x11) Put(pad, 8);
            var data = Enumerable.Range(0, Data(v)).Select(i => (byte)Enumerable.Range(0, 8).Aggregate(0, (a, k) => a << 1 | (bits[i * 8 + k] ? 1 : 0))).ToArray(); var all = Interleave(data, v); bool[,] best = null; var least = int.MaxValue; for (var mask = 0; mask < 8; mask++) { var m = Draw(all, v, mask); var p = Penalty(m); if (p < least) { least = p; best = m; } } return best;
        }
        static byte Times(int x, int y) { var z = 0; for (var i = 7; i >= 0; i--) { z = z << 1 ^ (z >> 7) * 0x11D; z ^= (y >> i & 1) * x; } return (byte)z; }
        static byte[] Interleave(byte[] data, int v)
        {
            int e = Extra[v - 1], n = Blocks[v - 1], total = Total[v - 1], shorts = n - total % n, len = total / n - e; var g = new byte[e]; g[e - 1] = 1; var root = 1; for (var i = 0; i < e; i++) { for (var j = 0; j < e; j++) { g[j] = Times(g[j], root); if (j + 1 < e) g[j] ^= g[j + 1]; } root = Times(root, 2); }
            var parts = new List<byte[]>(); var checks = new List<byte[]>(); var at = 0; for (var b = 0; b < n; b++) { var d = data.Skip(at).Take(len + (b < shorts ? 0 : 1)).ToArray(); at += d.Length; var r = new byte[e]; foreach (var x in d) { var f = x ^ r[0]; Array.Copy(r, 1, r, 0, e - 1); r[e - 1] = 0; for (var i = 0; i < e; i++) r[i] ^= Times(g[i], f); } parts.Add(d); checks.Add(r); }
            var o = new List<byte>(); for (var i = 0; i <= len; i++) foreach (var d in parts) if (i < d.Length) o.Add(d[i]); for (var i = 0; i < e; i++) foreach (var c in checks) o.Add(c[i]); return o.ToArray();
        }
        static bool[,] Draw(byte[] all, int v, int mask)
        {
            var n = v * 4 + 17; var m = new bool[n, n]; var used = new bool[n, n]; void Set(int r, int c, bool on) { if (r < 0 || c < 0 || r >= n || c >= n) return; m[r, c] = on; used[r, c] = true; }
            for (var i = 0; i < n; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
            foreach (var f in new[] { new[] { 3, 3 }, new[] { 3, n - 4 }, new[] { n - 4, 3 } }) for (var y = -4; y <= 4; y++) for (var x = -4; x <= 4; x++) { var d = Math.Max(Math.Abs(x), Math.Abs(y)); Set(f[0] + y, f[1] + x, d != 2 && d != 4); }
            if (v > 1) { var k = v / 7 + 2; var step = k == 2 ? 0 : (v * 4 + k * 2 + 1) / (k * 2 - 2) * 2; var spots = new int[k]; spots[0] = 6; for (var i = k - 1; i > 0; i--) spots[i] = n - 7 - (k - 1 - i) * step; for (var i = 0; i < k; i++) for (var j = 0; j < k; j++) { if (i == 0 && j == 0 || i == 0 && j == k - 1 || i == k - 1 && j == 0) continue; for (var y = -2; y <= 2; y++) for (var x = -2; x <= 2; x++) Set(spots[i] + y, spots[j] + x, Math.Max(Math.Abs(x), Math.Abs(y)) != 1); } }
            var rest = mask; for (var i = 0; i < 10; i++) rest = rest << 1 ^ (rest >> 9) * 0x537; var form = (mask << 10 | rest) ^ 0x5412; bool F(int i) => (form >> i & 1) != 0;
            for (var i = 0; i <= 5; i++) Set(i, 8, F(i)); Set(7, 8, F(6)); Set(8, 8, F(7)); Set(8, 7, F(8)); for (var i = 9; i < 15; i++) Set(8, 14 - i, F(i)); for (var i = 0; i < 8; i++) Set(8, n - 1 - i, F(i)); for (var i = 8; i < 15; i++) Set(n - 15 + i, 8, F(i)); Set(n - 8, 8, true);
            if (v >= 7) { rest = v; for (var i = 0; i < 12; i++) rest = rest << 1 ^ (rest >> 11) * 0x1F25; var ver = v << 12 | rest; for (var i = 0; i < 18; i++) { var on = (ver >> i & 1) != 0; Set(n - 11 + i % 3, i / 3, on); Set(i / 3, n - 11 + i % 3, on); } }
            var bit = 0; for (var right = n - 1; right >= 1; right -= 2) { if (right == 6) right = 5; for (var up = 0; up < n; up++) for (var j = 0; j < 2; j++) { int x = right - j, y = (right + 1 & 2) == 0 ? n - 1 - up : up; if (used[y, x]) continue; var on = bit < all.Length * 8 && (all[bit >> 3] >> (7 - (bit & 7)) & 1) != 0; bit++; m[y, x] = on ^ Masked(mask, x, y); } }
            return m;
        }
        static bool Masked(int k, int x, int y) => k == 0 ? (x + y) % 2 == 0 : k == 1 ? y % 2 == 0 : k == 2 ? x % 3 == 0 : k == 3 ? (x + y) % 3 == 0 : k == 4 ? (x / 3 + y / 2) % 2 == 0 : k == 5 ? x * y % 2 + x * y % 3 == 0 : k == 6 ? (x * y % 2 + x * y % 3) % 2 == 0 : ((x + y) % 2 + x * y % 3) % 2 == 0;
        /// Long runs, 2 by 2 blocks and too much of one colour. Any mask can be read; this picks an easy one.
        static int Penalty(bool[,] m)
        {
            var n = m.GetLength(0); int p = 0, dark = 0; for (var i = 0; i < n; i++) for (var way = 0; way < 2; way++) { var run = 0; var was = false; for (var j = 0; j < n; j++) { var on = way == 0 ? m[i, j] : m[j, i]; if (j > 0 && on == was) { run++; if (run == 5) p += 3; else if (run > 5) p++; } else run = 1; was = on; if (way == 0 && on) dark++; } }
            for (var y = 0; y < n - 1; y++) for (var x = 0; x < n - 1; x++) if (m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) p += 3; return p + Math.Abs(dark * 20 / (n * n) - 10) * 10;
        }
    }
}
