using System;
using System.Collections.Generic;

namespace KolFax
{
    // One transmission speed. Every packet of a profile has the same length.
    public sealed class Profile
    {
        public int Id, Baud, Carrier, PreambleSymbols, BodyBytes;
        public bool HighRate;            // rate 3/4 instead of 1/2
        public int Sps, CodedBits, DataSymbols;
        public double[] PreI, PreQ;      // known symbols
        public float[] RefI, RefQ;       // known preamble waveform, both phases
        public double RefEnergy;
        public int[] Interleave;

        public Profile(int id, int baud, int carrier, int pre, int body, bool high)
        {
            Id = id; Baud = baud; Carrier = carrier; PreambleSymbols = pre; BodyBytes = body; HighRate = high;
            Sps = Modem.Rate / baud;
            int info = (body + 4) * 8 + 6;
            while (high && info % 3 != 0) info++;
            CodedBits = high ? info / 3 * 4 : info * 2;
            DataSymbols = CodedBits / 2;
            var rng = new Lfsr(0xACE1u + (uint)id * 7717u);
            PreI = new double[pre]; PreQ = new double[pre];
            for (int i = 0; i < pre; i++) { PreI[i] = rng.Bit() ? 1 : -1; PreQ[i] = rng.Bit() ? 1 : -1; }
            Interleave = new int[CodedBits];
            for (int i = 0; i < CodedBits; i++) Interleave[i] = i;
            for (int i = CodedBits - 1; i > 0; i--)
            {
                int j = (int)(rng.Next() % (uint)(i + 1));
                int t = Interleave[i]; Interleave[i] = Interleave[j]; Interleave[j] = t;
            }
            int n = pre * Sps;
            RefI = new float[n]; RefQ = new float[n];
            Modem.Shape(this, PreI, PreQ, RefI, RefQ, 0);
            for (int i = 0; i < n; i++) RefEnergy += RefI[i] * RefI[i];
        }
        public int InfoBits { get { return HighRate ? CodedBits / 4 * 3 : CodedBits / 2; } }
        public int PacketSamples { get { return (PreambleSymbols + DataSymbols) * Sps; } }
    }

    public sealed class Lfsr
    {
        uint x;
        public Lfsr(uint seed) { x = seed == 0 ? 1 : seed; }
        public uint Next() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
        public bool Bit() { return ((Next() >> 11) & 1) != 0; }
    }

    public sealed class Packet
    {
        public Profile Profile;
        public byte[] Body;      // null when the checksum failed
        public double Snr, Sync;
        public long Position;
    }

    public static class Modem
    {
        public const int Rate = 8000;
        const double Beta = 0.35;
        const int Span = 4;

        // 0 is for control messages; the rest carry data, slowest first.
        public static readonly Profile[] Profiles =
        {
            new Profile(0,  400, 1000, 40, 24, false),
            new Profile(1,  400, 1000, 40, 4 + 48, false),
            new Profile(2,  800, 1200, 64, 4 + 96, false),
            new Profile(3, 1000, 1300, 72, 4 + 144, false),
            new Profile(4, 1600, 1500, 96, 4 + 192, false),
            new Profile(5, 1600, 1500, 96, 4 + 288, true),
        };

        static double Rrc(double t)
        {
            if (Math.Abs(t) < 1e-7) return 1 + Beta * (4 / Math.PI - 1);
            if (Math.Abs(Math.Abs(4 * Beta * t) - 1) < 1e-7)
                return Beta / Math.Sqrt(2) * ((1 + 2 / Math.PI) * Math.Sin(Math.PI / 4 / Beta) + (1 - 2 / Math.PI) * Math.Cos(Math.PI / 4 / Beta));
            return (Math.Sin(Math.PI * t * (1 - Beta)) + 4 * Beta * t * Math.Cos(Math.PI * t * (1 + Beta)))
                 / (Math.PI * t * (1 - 16 * Beta * Beta * t * t));
        }

        // Symbol k is centred on sample offset + k*sps + sps/2.
        internal static void Shape(Profile p, double[] si, double[] sq, float[] outI, float[] outQ, int offset)
        {
            double w = 2 * Math.PI * p.Carrier / Rate;
            for (int k = 0; k < si.Length; k++)
            {
                int c = offset + k * p.Sps + p.Sps / 2;
                for (int j = -Span * p.Sps; j <= Span * p.Sps; j++)
                {
                    int i = c + j;
                    if (i < 0 || i >= outI.Length) continue;
                    double h = Rrc((double)j / p.Sps);
                    double a = w * (i - offset), cs = Math.Cos(a), sn = Math.Sin(a);
                    outI[i] += (float)(h * (si[k] * cs - sq[k] * sn));
                    if (outQ != null) outQ[i] += (float)(h * (si[k] * sn + sq[k] * cs));
                }
            }
        }

        // ---- transmit ----
        public static float[] Send(Profile p, byte[] body)
        {
            if (body.Length != p.BodyBytes) throw new ArgumentException("body size");
            bool[] coded = Encode(p, body);
            const int lead = 8, tail = 4;    // padding symbols let the voice codec settle
            int n = lead + p.PreambleSymbols + p.DataSymbols + tail;
            var si = new double[n]; var sq = new double[n];
            var pad = new Lfsr(99);
            for (int i = 0; i < n; i++) { si[i] = pad.Bit() ? 1 : -1; sq[i] = pad.Bit() ? 1 : -1; }
            Array.Copy(p.PreI, 0, si, lead, p.PreambleSymbols);
            Array.Copy(p.PreQ, 0, sq, lead, p.PreambleSymbols);
            for (int i = 0; i < p.DataSymbols; i++)
            {
                si[lead + p.PreambleSymbols + i] = coded[2 * i] ? 1 : -1;
                sq[lead + p.PreambleSymbols + i] = coded[2 * i + 1] ? 1 : -1;
            }
            var x = new float[n * p.Sps];
            Shape(p, si, sq, x, null, 0);
            for (int i = 0; i < x.Length; i++) x[i] *= 0.20f;
            return x;
        }

        static bool[] Encode(Profile p, byte[] body)
        {
            var full = new byte[body.Length + 4];
            Array.Copy(body, full, body.Length);
            uint crc = Crc32(body, body.Length);
            for (int i = 0; i < 4; i++) full[body.Length + i] = (byte)(crc >> (8 * i));
            var bits = new bool[p.InfoBits];
            var scr = new Lfsr(0x5A5Au + (uint)p.Id);
            for (int i = 0; i < full.Length * 8; i++) bits[i] = (((full[i >> 3] >> (i & 7)) & 1) != 0) ^ scr.Bit();
            return Code(p, bits);
        }

        // Convolutional code, constraint 7, polynomials 133/171, punctured for rate 3/4.
        static bool[] Code(Profile p, bool[] bits)
        {
            var o = new bool[p.CodedBits];
            int st = 0, n = 0;
            for (int i = 0; i < bits.Length; i++)
            {
                int r = ((bits[i] ? 1 : 0) << 6) | st;
                bool a = Parity(r & 0x5B), b = Parity(r & 0x79);
                if (KeepA(p, i)) o[p.Interleave[n++]] = a;
                if (KeepB(p, i)) o[p.Interleave[n++]] = b;
                st = r >> 1;
            }
            return o;
        }
        static bool KeepA(Profile p, int i) { return !p.HighRate || i % 3 != 2; }
        static bool KeepB(Profile p, int i) { return !p.HighRate || i % 3 != 1; }
        static bool Parity(int v) { v ^= v >> 4; v ^= v >> 2; v ^= v >> 1; return (v & 1) != 0; }

        static bool[] Viterbi(Profile p, double[] llr)
        {
            int n = p.InfoBits, k = 0;
            var m = new double[64]; var next = new double[64];
            for (int s = 1; s < 64; s++) m[s] = -1e18;
            var from = new byte[n, 64];
            for (int i = 0; i < n; i++)
            {
                double la = KeepA(p, i) ? llr[p.Interleave[k++]] : 0;
                double lb = KeepB(p, i) ? llr[p.Interleave[k++]] : 0;
                for (int s = 0; s < 64; s++)
                {
                    int bit = s >> 5;
                    double best = double.NegativeInfinity; byte arg = 0;
                    for (int low = 0; low < 2; low++)
                    {
                        int prev = ((s << 1) & 63) | low;
                        int r = (bit << 6) | prev;
                        double v = m[prev] + (OutA[r] ? la : -la) + (OutB[r] ? lb : -lb);
                        if (v > best) { best = v; arg = (byte)prev; }
                    }
                    next[s] = best; from[i, s] = arg;
                }
                var t = m; m = next; next = t;
            }
            var bits = new bool[n];
            int st = 0;                                     // for a padded tail the end state is still 0
            for (int i = n - 1; i >= 0; i--) { bits[i] = (st >> 5) != 0; st = from[i, st]; }
            return bits;
        }
        static readonly bool[] OutA = Table(0x5B), OutB = Table(0x79);
        static bool[] Table(int poly) { var t = new bool[128]; for (int i = 0; i < 128; i++) t[i] = Parity(i & poly); return t; }

        // ---- receive ----
        const int Taps = 13;     // equaliser taps, two per symbol

        // start: sample index in x of the first preamble symbol slot
        public static Packet Decode(Profile p, float[] x, int start)
        {
            int total = p.PreambleSymbols + p.DataSymbols, half = Taps / 2;
            int m = 2 * total + 2 * half;
            var yi = new double[m]; var yq = new double[m];
            double w = 2 * Math.PI * p.Carrier / Rate;
            for (int k = 0; k < m; k++)
            {
                double t = start + p.Sps / 2 + (k - half) * p.Sps / 2.0;
                int a = Math.Max(0, (int)Math.Ceiling(t - Span * p.Sps)), b = Math.Min(x.Length - 1, (int)Math.Floor(t + Span * p.Sps));
                double re = 0, im = 0;
                for (int i = a; i <= b; i++)
                {
                    double h = Rrc((i - t) / p.Sps) * x[i], ph = w * (i - start);
                    re += h * Math.Cos(ph); im -= h * Math.Sin(ph);
                }
                yi[k] = re / p.Sps; yq[k] = im / p.Sps;
            }

            var di = new double[total]; var dq = new double[total];
            Array.Copy(p.PreI, di, p.PreambleSymbols); Array.Copy(p.PreQ, dq, p.PreambleSymbols);
            var zi = new double[total]; var zq = new double[total];
            var result = new Packet { Profile = p };
            Equalise(yi, yq, di, dq, 0, p.PreambleSymbols, 0, total, zi, zq);
            Track(p, zi, zq);
            for (int pass = 0; pass < 4; pass++)
            {
                double snr;
                bool[] bits = Viterbi(p, Soft(p, zi, zq, di, dq, pass > 0, out snr));
                result.Snr = snr;
                byte[] body = Check(p, bits);
                if (body != null) { result.Body = body; return result; }
                // Re-encode the best guess and use it to train the equaliser over the whole packet.
                bool[] coded = Code(p, bits);
                for (int i = 0; i < p.DataSymbols; i++)
                {
                    di[p.PreambleSymbols + i] = coded[2 * i] ? 1 : -1;
                    dq[p.PreambleSymbols + i] = coded[2 * i + 1] ? 1 : -1;
                }
                int block = 160;
                for (int s = 0; s < total; s += block)      // local training follows clock drift
                    Equalise(yi, yq, di, dq, Math.Max(0, s - block), Math.Min(total, s + 2 * block), s, Math.Min(total, s + block), zi, zq);
            }
            return result;
        }

        // Least squares: train on [a,b), apply on [c,d).
        static void Equalise(double[] yi, double[] yq, double[] di, double[] dq, int a, int b, int c, int d, double[] zi, double[] zq)
        {
            int n = Taps;
            var R = new double[2 * n, 2 * n + 1];
            var u = new double[2 * n]; var v = new double[2 * n];
            for (int k = a; k < b; k++)
            {
                for (int t = 0; t < n; t++)
                {
                    u[t] = yi[2 * k + t]; u[n + t] = -yq[2 * k + t];
                    v[t] = yq[2 * k + t]; v[n + t] = yi[2 * k + t];
                }
                for (int i = 0; i < 2 * n; i++)
                {
                    for (int j = i; j < 2 * n; j++) R[i, j] += u[i] * u[j] + v[i] * v[j];
                    R[i, 2 * n] += u[i] * di[k] + v[i] * dq[k];
                }
            }
            double tr = 0;
            for (int i = 0; i < 2 * n; i++) tr += R[i, i];
            for (int i = 0; i < 2 * n; i++) { R[i, i] += 0.03 * tr / (2 * n) + 1e-12; for (int j = 0; j < i; j++) R[i, j] = R[j, i]; }
            double[] g = Solve(R, 2 * n);
            for (int k = c; k < d; k++)
            {
                double re = 0, im = 0;
                for (int t = 0; t < n; t++)
                {
                    double A = yi[2 * k + t], B = yq[2 * k + t];
                    re += g[t] * A - g[n + t] * B; im += g[t] * B + g[n + t] * A;
                }
                zi[k] = re; zq[k] = im;
            }
        }

        static double[] Solve(double[,] a, int n)
        {
            for (int c = 0; c < n; c++)
            {
                int best = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[best, c])) best = r;
                if (best != c) for (int j = c; j <= n; j++) { double t = a[c, j]; a[c, j] = a[best, j]; a[best, j] = t; }
                for (int r = c + 1; r < n; r++)
                {
                    double f = a[r, c] / a[c, c];
                    if (f != 0) for (int j = c; j <= n; j++) a[r, j] -= f * a[c, j];
                }
            }
            var x = new double[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double s = a[r, n];
                for (int j = r + 1; j < n; j++) s -= a[r, j] * x[j];
                x[r] = s / a[r, r];
            }
            return x;
        }

        // Slow decision-directed phase and gain tracking for the first pass.
        static void Track(Profile p, double[] zi, double[] zq)
        {
            double gr = 1, gi = 0;
            for (int k = 0; k < zi.Length; k++)
            {
                double re = zi[k] * gr - zq[k] * gi, im = zi[k] * gi + zq[k] * gr;
                bool known = k < p.PreambleSymbols;
                double a = known ? p.PreI[k] : Math.Sign(re), b = known ? p.PreQ[k] : Math.Sign(im);
                double er = a - re, ei = b - im, pw = zi[k] * zi[k] + zq[k] * zq[k] + 0.5;
                gr += 0.03 * (er * zi[k] + ei * zq[k]) / pw;
                gi += 0.03 * (ei * zi[k] - er * zq[k]) / pw;
                zi[k] = re; zq[k] = im;
            }
        }

        // Soft bits, weighted by how noisy each neighbourhood of the packet is.
        static double[] Soft(Profile p, double[] zi, double[] zq, double[] di, double[] dq, bool decided, out double snr)
        {
            int n = zi.Length, r = 12;
            var cum = new double[n + 1];
            for (int k = 0; k < n; k++)
            {
                bool known = decided || k < p.PreambleSymbols;
                double a = known ? di[k] : Math.Sign(zi[k]), b = known ? dq[k] : Math.Sign(zq[k]);
                cum[k + 1] = cum[k] + (zi[k] - a) * (zi[k] - a) + (zq[k] - b) * (zq[k] - b);
            }
            double mean = cum[n] / n;
            snr = 10 * Math.Log10(2 / (mean + 1e-9));
            var llr = new double[p.CodedBits];
            for (int i = 0; i < p.DataSymbols; i++)
            {
                int k = p.PreambleSymbols + i, a = Math.Max(0, k - r), b = Math.Min(n, k + r + 1);
                double g = 1 / (0.5 * (cum[b] - cum[a]) / (b - a) + 0.5 * mean + 0.02);
                llr[2 * i] = g * Math.Max(-2, Math.Min(2, zi[k]));
                llr[2 * i + 1] = g * Math.Max(-2, Math.Min(2, zq[k]));
            }
            return llr;
        }

        static byte[] Check(Profile p, bool[] bits)
        {
            var full = new byte[p.BodyBytes + 4];
            var scr = new Lfsr(0x5A5Au + (uint)p.Id);
            for (int i = 0; i < full.Length * 8; i++) if (bits[i] ^ scr.Bit()) full[i >> 3] |= (byte)(1 << (i & 7));
            uint crc = Crc32(full, p.BodyBytes);
            for (int i = 0; i < 4; i++) if (full[p.BodyBytes + i] != (byte)(crc >> (8 * i))) return null;
            var body = new byte[p.BodyBytes];
            Array.Copy(full, body, body.Length);
            return body;
        }

        public static uint Crc32(byte[] d, int n)
        {
            uint c = 0xFFFFFFFF;
            for (int i = 0; i < n; i++)
            {
                c ^= d[i];
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320u : c >> 1;
            }
            return ~c;
        }
    }

    // Finds packets in a continuous stream of 8 kHz samples.
    public sealed class Receiver
    {
        const double Threshold = 0.45;
        const int Tail = 64;                    // filter tail needed past the packet
        readonly Profile[] profiles;
        float[] buf = new float[0];
        long origin;                            // stream position of buf[0]
        int scan;                               // next index to test for a preamble
        readonly int longest;

        public Receiver() : this(Modem.Profiles) { }
        public Receiver(Profile[] use)
        {
            profiles = use;
            foreach (var p in use) longest = Math.Max(longest, p.RefI.Length);
        }

        public bool Busy { get; private set; }  // a packet has started and is still arriving

        public List<Packet> Push(float[] x, int n)
        {
            var found = new List<Packet>();
            var b = new float[buf.Length + n];
            Array.Copy(buf, b, buf.Length); Array.Copy(x, 0, b, buf.Length, n);
            buf = b;
            Busy = false;
            while (true)
            {
                int look = 40 * Modem.Rate / 1000;      // keep looking this far for a better match
                int at = -1; Profile best = null; double top = Threshold;
                int limit = buf.Length - longest - look;
                for (; scan < limit; scan++)
                {
                    foreach (var p in profiles) { double c = Match(p, scan); if (c > top) { top = c; best = p; at = scan; } }
                    if (best != null) break;
                }
                if (best == null) break;
                for (int s = at + 1; s < scan + look; s++)
                    foreach (var p in profiles) { double c = Match(p, s); if (c > top) { top = c; best = p; at = s; } }
                if (at + best.PacketSamples + Tail > buf.Length) { Busy = true; break; }
                var pk = Modem.Decode(best, buf, at);
                pk.Sync = top; pk.Position = origin + at;
                found.Add(pk);
                scan = at + (pk.Body != null ? best.PacketSamples - 2 * best.Sps : best.RefI.Length / 2);
            }
            int drop = Math.Max(0, scan - 400);
            if (drop > 0)
            {
                var c = new float[buf.Length - drop];
                Array.Copy(buf, drop, c, 0, c.Length);
                buf = c; origin += drop; scan -= drop;
            }
            return found;
        }

        double Match(Profile p, int s)
        {
            float[] ri = p.RefI, rq = p.RefQ, b = buf;
            double a = 0, q = 0, e = 0;
            // Quick look at every 4th sample first; most positions stop here.
            for (int i = 0; i < ri.Length; i += 3) { float v = b[s + i]; a += v * ri[i]; q += v * rq[i]; e += v * v; }
            if (e < 1e-6 || (a * a + q * q) < 0.10 * e * p.RefEnergy / 3) return 0;
            a = q = e = 0;
            for (int i = 0; i < ri.Length; i++) { float v = b[s + i]; a += v * ri[i]; q += v * rq[i]; e += v * v; }
            return Math.Sqrt((a * a + q * q) / (e * p.RefEnergy));
        }
    }
}
