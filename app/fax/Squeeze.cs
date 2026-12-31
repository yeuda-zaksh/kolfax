using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace FaksKol
{
    // Compression made for short documents. Bits are predicted from several context
    // lengths, mixed, and arithmetic coded; the model first "reads" a sample of the
    // parts that nearly every Word file repeats, so those cost almost nothing to send.
    // Integer arithmetic only: both PCs must reach exactly the same predictions.
    public static class Squeeze
    {
        // מה שנפרס מהצד השני לא עובר את הגודל הזה: קובץ זדוני קטן היה תופס מעבד וזיכרון לדקות
        public const int MaxOpen = 25 << 20;

        // ---- Word files: a zip whose parts are packed together ----
        public static byte[] PackZip(byte[] zip)
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms, Encoding.UTF8);
            using (var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                w.Write((ushort)z.Entries.Count);
                foreach (var e in z.Entries)
                {
                    if (ms.Length + e.Length > MaxOpen) return null;
                    var part = new MemoryStream(); using (var s = e.Open()) s.CopyTo(part);
                    w.Write(e.FullName); w.Write((int)part.Length); w.Write(part.ToArray());
                    if (ms.Length > MaxOpen) return null;
                }
            }
            return Pack(ms.ToArray());
        }
        public static byte[] UnpackZip(byte[] packed) { return BuildZip(Unpack(packed)); }
        public static byte[] BuildZip(byte[] parts)
        {
            var r = new BinaryReader(new MemoryStream(parts), Encoding.UTF8); var o = new MemoryStream();
            using (var z = new ZipArchive(o, ZipArchiveMode.Create, true))
                for (int n = r.ReadUInt16(); n > 0; n--)
                {
                    var e = z.CreateEntry(r.ReadString(), CompressionLevel.Optimal);
                    byte[] part = r.ReadBytes(r.ReadInt32()); using (var s = e.Open()) s.Write(part, 0, part.Length);
                }
            return o.ToArray();
        }
        // Every part identical, in the same order.
        public static bool SameParts(byte[] a, byte[] b)
        {
            using (var x = new ZipArchive(new MemoryStream(a))) using (var y = new ZipArchive(new MemoryStream(b)))
            {
                if (x.Entries.Count != y.Entries.Count) return false;
                for (int i = 0; i < x.Entries.Count; i++)
                {
                    if (x.Entries[i].FullName != y.Entries[i].FullName || x.Entries[i].Length != y.Entries[i].Length) return false;
                    var p = new MemoryStream(); var q = new MemoryStream();
                    using (var s = x.Entries[i].Open()) s.CopyTo(p); using (var s = y.Entries[i].Open()) s.CopyTo(q);
                    byte[] c = p.ToArray(), d = q.ToArray(); if (c.Length != d.Length) return false;
                    for (int k = 0; k < c.Length; k++) if (c[k] != d[k]) return false;
                }
            }
            return true;
        }

        // ---- plain bytes ----
        public static byte[] Pack(byte[] data)
        {
            var m = new Model(data.Length); m.Learn();
            var o = new MemoryStream(); o.Write(BitConverter.GetBytes(data.Length), 0, 4);
            uint lo = 0, hi = 0xFFFFFFFF;
            foreach (byte b in data)
                for (int i = 7; i >= 0; i--)
                {
                    int bit = b >> i & 1; uint mid = lo + (uint)((ulong)(hi - lo) * (uint)m.P >> 16);
                    if (bit != 0) hi = mid; else lo = mid + 1;
                    while (((lo ^ hi) & 0xFF000000) == 0) { o.WriteByte((byte)(hi >> 24)); lo <<= 8; hi = hi << 8 | 255; }
                    m.Update(bit);
                }
            for (int i = 0; i < 4; i++) { o.WriteByte((byte)(hi >> 24)); hi <<= 8; }
            return o.ToArray();
        }
        public static byte[] Unpack(byte[] z)
        {
            int n = BitConverter.ToInt32(z, 0), at = 4; if (n < 0 || n > MaxOpen) throw new InvalidDataException("size");
            var m = new Model(n); m.Learn(); var data = new byte[n];
            uint lo = 0, hi = 0xFFFFFFFF, x = 0;
            for (int i = 0; i < 4; i++) x = x << 8 | (at < z.Length ? z[at++] : (byte)0);
            for (int k = 0; k < n; k++)
            {
                int c = 1;
                while (c < 256)
                {
                    uint mid = lo + (uint)((ulong)(hi - lo) * (uint)m.P >> 16); int bit = x <= mid ? 1 : 0;
                    if (bit != 0) hi = mid; else lo = mid + 1;
                    while (((lo ^ hi) & 0xFF000000) == 0) { lo <<= 8; hi = hi << 8 | 255; x = x << 8 | (at < z.Length ? z[at++] : (byte)0); }
                    m.Update(bit); c = c << 1 | bit;
                }
                data[k] = (byte)c;
            }
            return data;
        }

        static byte[] sample;
        static byte[] Sample()
        {
            if (sample != null) return sample;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("word.bin"))
            {
                if (s == null) throw new InvalidOperationException("word.bin is missing from the build");
                var o = new MemoryStream(); using (var z = new DeflateStream(s, CompressionMode.Decompress)) z.CopyTo(o); return sample = o.ToArray();
            }
        }

        sealed class Model
        {
            const int Orders = 7, Inputs = Orders + 3, Bits = 21, Mask = (1 << Bits) - 1;
            public int P = 32768;                       // chance of a 1, of 65536
            readonly uint[][] table = new uint[Orders][];   // 22 bits of probability, 10 of count
            readonly int[] slot = new int[Orders]; readonly uint[] hash = new uint[Orders];
            readonly int[] x = new int[Inputs]; readonly int[] weights; int set;
            readonly byte[] past; int n; readonly int[] seen = new int[1 << 18];
            int match, length, expected = -1; readonly uint[] trust = new uint[64 * 2]; int trustSlot;
            int c0 = 1; uint word; int mixed;

            public Model(int size)
            {
                past = new byte[size + Sample().Length + 1];
                for (int i = 0; i < Orders; i++) { table[i] = new uint[1 << Bits]; for (int k = 0; k <= Mask; k++) table[i][k] = 1u << 31; }
                weights = new int[Inputs * 8 * 3]; for (int i = 0; i < weights.Length; i++) weights[i] = 20000;
                for (int i = 0; i < trust.Length; i++) trust[i] = 1u << 31;
                Contexts(); Predict();
            }
            public void Learn() { foreach (byte b in Sample()) for (int i = 7; i >= 0; i--) Update(b >> i & 1); }

            static readonly int[] Rate = Rates();
            static int[] Rates() { var r = new int[1024]; for (int i = 0; i < 1024; i++) r[i] = (int)(65536 / (i + 1.6)); return r; }
            static void Adapt(ref uint t, int bit, int limit)
            {
                int c = (int)(t & 1023), p = (int)(t >> 10);
                p += (int)((long)((bit << 22) - bit - p) * Rate[c] >> 16);
                t = (uint)p << 10 | (uint)(c < limit ? c + 1 : c);
            }

            public void Update(int bit)
            {
                int err = ((bit << 16) - bit - mixed) * 6;
                for (int i = 0; i < Inputs; i++) weights[set + i] += (int)((long)x[i] * err + (1 << 15) >> 16);
                for (int i = 0; i < Orders; i++) Adapt(ref table[i][slot[i]], bit, i < 2 ? 250 : 60);
                if (expected >= 0) { Adapt(ref trust[trustSlot], bit == expected ? 1 : 0, 250); if (bit != expected) length = 0; }
                c0 = c0 << 1 | bit;
                if (c0 >= 256) { Byte((byte)c0); c0 = 1; }
                Predict();
            }

            void Byte(byte b)
            {
                past[n++] = b;
                word = b >= 128 || char.IsLetterOrDigit((char)b) ? (word + b + 1) * 0x2F0B4C47 : 0;
                if (length > 0) { match++; if (length < 400) length++; }
                if (n >= 5)
                {
                    uint h = 0; for (int i = 1; i <= 5; i++) h = (h + past[n - i] + 1) * 0x2C1B3C6D;
                    h >>= 14;
                    if (length == 0) { match = seen[h]; if (match > 0) while (length < 400 && length < match && past[match - 1 - length] == past[n - 1 - length]) length++; }
                    seen[h] = n;
                }
                Contexts();
            }
            void Contexts()
            {
                uint h = 0; int k = 0;
                for (int i = 0; i <= 6; i++)
                {
                    if (i != 5) hash[k++] = (h + (uint)i) * 0x9E3779B1;
                    h = (h + (n > i ? past[n - 1 - i] : 0u) + 1) * 0x2F0B4C47 ^ h >> 15;
                }
                hash[k] = (word ^ 0x55555555) * 0x9E3779B1 + (n > 0 && word == 0 ? past[n - 1] : 0u);
            }

            void Predict()
            {
                int sure = 0;
                for (int i = 0; i < Orders; i++)
                {
                    uint h = (hash[i] + (uint)c0 * 0x3D4D51CBu); h ^= h >> 15; h *= 0x85EBCA6B;
                    slot[i] = (int)(h >> 32 - Bits); uint t = table[i][slot[i]]; int c = (int)(t & 1023);
                    x[i] = c == 0 ? 0 : Stretch((int)(t >> 16)) * (c > 3 ? 4 : c + 1) / 4;
                    if (c > 0 && i >= 2) sure++;
                }
                expected = -1; int lengthClass = 0; x[Orders] = 0;
                if (length > 0 && match < n)
                {
                    int e = past[match] | 256;
                    int have = BitCount(c0);
                    if (e >> 8 - have == c0)
                    {
                        expected = e >> 7 - have & 1; trustSlot = Math.Min(63, length < 32 ? length : 32 + (length - 32) / 12);
                        int s = Stretch((int)(trust[trustSlot] >> 16)); x[Orders] = expected != 0 ? s : -s;
                        lengthClass = length < 24 ? 1 : 2;
                    }
                }
                x[Orders + 1] = 256; x[Orders + 2] = x[Orders] / 2 + x[4] / 2;
                set = (lengthClass * 8 + sure) * Inputs;
                long sum = 0; for (int i = 0; i < Inputs; i++) sum += (long)x[i] * weights[set + i];
                mixed = Squash((int)Math.Max(-3000, Math.Min(3000, sum >> 16)));
                P = Math.Max(24, Math.Min(65536 - 24, mixed));
            }
            static int BitCount(int c) { int k = 0; while (c > 1) { c >>= 1; k++; } return k; }
        }

        // Logistic function and its inverse as integer tables. stretch is in 1/256 units.
        static readonly int[] squashTable = MakeSquash(); static readonly short[] stretchTable = MakeStretch();
        static int[] MakeSquash()
        {
            // e^(1/256) in 2^-60 steps would round differently on other maths units, so build it from integers.
            var t = new int[6001]; decimal step = 1.0039138893383475734436096039m, e = 1m;
            for (int i = 0; i <= 3000; i++) { t[3000 + i] = (int)(65536m * e / (1 + e)); t[3000 - i] = 65536 - t[3000 + i]; e *= step; }
            return t;
        }
        static short[] MakeStretch() { var t = new short[4096]; int k = 0; for (int i = 0; i < 4096; i++) { while (k < 6000 && squashTable[k] < i * 16 + 8) k++; t[i] = (short)(k - 3000); } return t; }
        static int Squash(int v) { return squashTable[v + 3000]; }
        static int Stretch(int p16) { return stretchTable[p16 >> 4]; }
    }
}
