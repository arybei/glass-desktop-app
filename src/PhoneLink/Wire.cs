using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace GlassDesktop
{
    /// One message between the phone and the PC: a few named values and a block of bytes. The same in ios/Shared/Wire.swift.
    internal sealed class WireMessage
    {
        public Dictionary<string, object> Head = new Dictionary<string, object>(); public byte[] Body = new byte[0];
        public string Text(string k) { object v; return Head.TryGetValue(k, out v) ? v as string ?? "" : ""; }
        public long Number(string k) { object v; if (!Head.TryGetValue(k, out v)) return 0; return v is int ? (int)v : v is long ? (long)v : v is decimal ? (long)(decimal)v : v is double ? (long)(double)v : v is bool ? ((bool)v ? 1 : 0) : 0; }
        public byte[] Pack() { var j = Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = 1 << 23 }.Serialize(Head)); var r = new byte[4 + j.Length + Body.Length]; Wire.Size(j.Length).CopyTo(r, 0); j.CopyTo(r, 4); Body.CopyTo(r, 4 + j.Length); return r; }
        public static WireMessage Unpack(byte[] b) { if (b.Length < 4) throw new InvalidDataException(); var n = Wire.Size(b, 0); if (n < 0 || n > b.Length - 4) throw new InvalidDataException(); return new WireMessage { Head = new JavaScriptSerializer { MaxJsonLength = 1 << 23 }.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(b, 4, n)) ?? new Dictionary<string, object>(), Body = b.Skip(4 + n).ToArray() }; }
    }

    /// Seals messages with a key only the two devices have (AES-256-CBC, then HMAC-SHA256). The PC opens every connection with 16 random bytes. They, the direction and a count
    /// go into the signature, so nothing can be read, changed, replayed or put in another order.
    internal sealed class Wire
    {
        internal const int Most = 2 << 20, KeyLength = 32, HelloLength = 16; const byte Version = 1; readonly byte[] _code, _sign, _hello;
        public Wire(byte[] key, byte[] hello) { if (key.Length != KeyLength || hello.Length != HelloLength) throw new ArgumentException(); _code = Hmac(key, Encoding.ASCII.GetBytes("glass desktop code")); _sign = Hmac(key, Encoding.ASCII.GetBytes("glass desktop sign")); _hello = hello; }
        static byte[] Hmac(byte[] key, byte[] data) { using (var h = new HMACSHA256(key)) return h.ComputeHash(data); }
        /// For the part of the app that sends the screen: made from the pairing key, but not the other way round.
        internal static byte[] ScreenKey(byte[] key) => Hmac(key, Encoding.ASCII.GetBytes("glass desktop screen"));
        internal static byte[] Random(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
        internal static byte[] Size(int n) => new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n }; internal static int Size(byte[] b, int at) => b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3];
        byte[] Signature(bool fromPhone, int count, byte[] sealed_, int length) { using (var h = new HMACSHA256(_sign)) { var first = new[] { (byte)(fromPhone ? 'q' : 'r') }.Concat(_hello).Concat(Size(count)).ToArray(); h.TransformBlock(first, 0, first.Length, null, 0); h.TransformFinalBlock(sealed_, 0, length); return h.Hash; } }
        public byte[] Seal(byte[] plain, bool fromPhone, int count, byte[] iv = null)
        {
            iv = iv ?? Random(16); using (var a = Aes.Create()) using (var e = a.CreateEncryptor(_code, iv)) { var c = e.TransformFinalBlock(plain, 0, plain.Length); var r = new byte[1 + 16 + c.Length + 32]; r[0] = Version; iv.CopyTo(r, 1); c.CopyTo(r, 17); Signature(fromPhone, count, r, 17 + c.Length).CopyTo(r, 17 + c.Length); return r; }
        }
        /// Null when it was not sealed with our key for this place.
        public byte[] Open(byte[] b, bool fromPhone, int count)
        {
            if (b.Length < 65 || b[0] != Version || (b.Length - 49) % 16 != 0) return null; var n = b.Length - 32; var want = Signature(fromPhone, count, b, n); var off = 0; for (var i = 0; i < 32; i++) off |= want[i] ^ b[n + i]; if (off != 0) return null;
            using (var a = Aes.Create()) using (var d = a.CreateDecryptor(_code, b.Skip(1).Take(16).ToArray())) try { return d.TransformFinalBlock(b, 17, n - 17); } catch (CryptographicException) { return null; }
        }
    }
}
