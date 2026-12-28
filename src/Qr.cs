using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Lumen
{
    /// QR-код із посилання. Усе рахується на цьому комп'ютері, посилання нікуди не йде.
    static class Qr
    {
        static readonly int[] Ecc = { 0, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 };
        static readonly int[] Blocks = { 0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25 };

        static int Raw(int v)
        {
            int r = (16 * v + 128) * v + 64;
            if (v >= 2) { int n = v / 7 + 2; r -= (25 * n - 10) * n - 55; if (v >= 7) r -= 36; }
            return r;
        }
        static int Room(int v) => Raw(v) / 8 - Ecc[v] * Blocks[v];

        /// true: темна клітинка. null, якщо текст задовгий.
        public static bool[,] Make(string text)
        {
            var data = Encoding.UTF8.GetBytes(text);
            int v = 1; while (v <= 40 && 4 + (v < 10 ? 8 : 16) + data.Length * 8 > Room(v) * 8) v++;
            if (v > 40) return null;

            var bits = new List<bool>();
            void Put(int x, int n) { for (int i = n - 1; i >= 0; i--) bits.Add((x >> i & 1) != 0); }
            Put(4, 4); Put(data.Length, v < 10 ? 8 : 16); foreach (var b in data) Put(b, 8);
            int cap = Room(v) * 8; Put(0, Math.Min(4, cap - bits.Count)); while (bits.Count % 8 != 0) bits.Add(false);
            for (int pad = 0xEC; bits.Count < cap; pad ^= 0xEC ^ 0x11) Put(pad, 8);
            var bytes = new byte[bits.Count / 8]; for (int i = 0; i < bits.Count; i++) if (bits[i]) bytes[i / 8] |= (byte)(1 << 7 - i % 8);

            // дані діляться на частини, до кожної дописуються коди виправлення
            int nb = Blocks[v], ec = Ecc[v], raw = Raw(v) / 8, small = nb - raw % nb, len = raw / nb; var div = Divisor(ec); var parts = new List<byte[]>();
            for (int i = 0, k = 0; i < nb; i++)
            {
                int n = len - ec + (i < small ? 0 : 1); var d = bytes.Skip(k).Take(n).ToArray(); k += n;
                var block = new byte[len + 1]; d.CopyTo(block, 0); Rest(d, div).CopyTo(block, len + 1 - ec); parts.Add(block);
            }
            var all = new List<byte>();
            for (int i = 0; i <= len; i++) for (int j = 0; j < nb; j++) if (i != len - ec || j >= small) all.Add(parts[j][i]);

            int size = v * 4 + 17; bool[,] m = new bool[size, size], fix = new bool[size, size];
            void Set(int x, int y, bool on) { m[y, x] = on; fix[y, x] = true; }
            for (int i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
            void Finder(int cx, int cy) { for (int y = -4; y <= 4; y++) for (int x = -4; x <= 4; x++) { int d = Math.Max(Math.Abs(x), Math.Abs(y)), a = cx + x, b = cy + y; if (a >= 0 && a < size && b >= 0 && b < size) Set(a, b, d != 2 && d != 4); } }
            Finder(3, 3); Finder(size - 4, 3); Finder(3, size - 4);
            var at = new List<int>();
            if (v > 1) { int n = v / 7 + 2, step = v == 32 ? 26 : (v * 4 + n * 2 + 1) / (n * 2 - 2) * 2; for (int i = 0; i < n - 1; i++) at.Insert(0, size - 7 - i * step); at.Insert(0, 6); }
            for (int i = 0; i < at.Count; i++) for (int j = 0; j < at.Count; j++)
            {
                if (i == 0 && j == 0 || i == 0 && j == at.Count - 1 || i == at.Count - 1 && j == 0) continue;
                for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++) Set(at[i] + x, at[j] + y, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
            }
            void Format(int mask)
            {
                int d = 1 << 3 | mask, r = d; for (int i = 0; i < 10; i++) r = r << 1 ^ (r >> 9) * 0x537; int f = (d << 10 | r) ^ 0x5412; bool Bit(int i) => (f >> i & 1) != 0;
                for (int i = 0; i <= 5; i++) Set(8, i, Bit(i)); Set(8, 7, Bit(6)); Set(8, 8, Bit(7)); Set(7, 8, Bit(8)); for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(i));
                for (int i = 0; i < 8; i++) Set(size - 1 - i, 8, Bit(i)); for (int i = 8; i < 15; i++) Set(8, size - 15 + i, Bit(i)); Set(8, size - 8, true);
            }
            Format(0);
            if (v >= 7) { int r = v; for (int i = 0; i < 12; i++) r = r << 1 ^ (r >> 11) * 0x1F25; int f = v << 12 | r; for (int i = 0; i < 18; i++) { bool on = (f >> i & 1) != 0; int a = size - 11 + i % 3, b = i / 3; Set(a, b, on); Set(b, a, on); } }

            int p = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int s = 0; s < size; s++) for (int j = 0; j < 2; j++)
                {
                    int x = right - j; bool up = (right + 1 & 2) == 0; int y = up ? size - 1 - s : s;
                    if (!fix[y, x] && p < all.Count * 8) { m[y, x] = (all[p >> 3] >> 7 - (p & 7) & 1) != 0; p++; }
                }
            }
            bool Mask(int k, int x, int y)
            {
                switch (k)
                {
                    case 0: return (x + y) % 2 == 0; case 1: return y % 2 == 0; case 2: return x % 3 == 0; case 3: return (x + y) % 3 == 0;
                    case 4: return (x / 3 + y / 2) % 2 == 0; case 5: return x * y % 2 + x * y % 3 == 0; case 6: return (x * y % 2 + x * y % 3) % 2 == 0; default: return ((x + y) % 2 + x * y % 3) % 2 == 0;
                }
            }
            void Flip(int k) { for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) if (!fix[y, x] && Mask(k, x, y)) m[y, x] = !m[y, x]; }
            int best = 0, low = int.MaxValue;
            for (int k = 0; k < 8; k++) { Flip(k); Format(k); int c = Cost(m, size); if (c < low) { low = c; best = k; } Flip(k); }
            Flip(best); Format(best);
            return m;
        }

        static int Cost(bool[,] m, int n)
        {
            int c = 0, dark = 0;
            for (int a = 0; a < n; a++) for (int way = 0; way < 2; way++)
            {
                int run = 0; bool was = false;
                for (int b = 0; b < n; b++) { bool v = way == 0 ? m[a, b] : m[b, a]; if (b > 0 && v == was) { run++; if (run == 5) c += 3; else if (run > 5) c++; } else { was = v; run = 1; } }
            }
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { if (m[y, x]) dark++; if (y > 0 && x > 0 && m[y, x] == m[y - 1, x] && m[y, x] == m[y, x - 1] && m[y, x] == m[y - 1, x - 1]) c += 3; }
            return c + Math.Abs(dark * 20 - n * n * 10) / (n * n) * 10;
        }

        static byte Mul(byte x, byte y) { int z = 0; for (int i = 7; i >= 0; i--) { z = z << 1 ^ (z >> 7) * 0x11D; z ^= (y >> i & 1) * x; } return (byte)z; }
        static byte[] Divisor(int n)
        {
            var r = new byte[n]; r[n - 1] = 1; byte root = 1;
            for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) { r[j] = Mul(r[j], root); if (j + 1 < n) r[j] ^= r[j + 1]; } root = Mul(root, 2); }
            return r;
        }
        static byte[] Rest(byte[] d, byte[] div)
        {
            var r = new byte[div.Length];
            foreach (var b in d) { byte f = (byte)(b ^ r[0]); Array.Copy(r, 1, r, 0, r.Length - 1); r[r.Length - 1] = 0; for (int i = 0; i < r.Length; i++) r[i] ^= Mul(div[i], f); }
            return r;
        }
    }
}
