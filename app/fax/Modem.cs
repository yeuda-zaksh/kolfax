using System;
using System.Collections.Generic;

namespace FaksKol
{
    // One transmission speed. Every packet of a profile has the same length.
    public sealed class Profile
    {
        public int Id, Baud, Carrier, PreambleSymbols, BodyBytes;
        public double Rate;              // information bits per coded bit
        public int Sps, CodedBits, DataSymbols;
        public double[] PreI, PreQ;      // known symbols
        public float[] RefI, RefQ;       // known preamble waveform, both phases
        public double RefEnergy;
        public int[] Interleave;

        public Profile(int id, int baud, int carrier, int pre, int body, double rate)
        {
            Id = id; Baud = baud; Carrier = carrier; PreambleSymbols = pre; BodyBytes = body; Rate = rate;
            Sps = Modem.Rate / baud;
            InfoBits = (body + 4) * 8;
            CodedBits = Math.Min(InfoBits * 3 + 12, (int)Math.Ceiling(InfoBits / rate / 2) * 2 + 12);
            DataSymbols = CodedBits / 2; Symbols = pre + DataSymbols + (DataSymbols - 1) / Every;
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
            KnownI = new double[Symbols]; KnownQ = new double[Symbols]; At = new int[DataSymbols];
            Array.Copy(PreI, KnownI, pre); Array.Copy(PreQ, KnownQ, pre);
            for (int k = pre, d = 0; k < Symbols; k++)
                if ((k - pre) % (Every + 1) == Every) { KnownI[k] = rng.Bit() ? 1 : -1; KnownQ[k] = rng.Bit() ? 1 : -1; } else At[d++] = k;
            int n = pre * Sps;
            RefI = new float[n]; RefQ = new float[n];
            Modem.Shape(this, PreI, PreQ, RefI, RefQ, 0);
            for (int i = 0; i < n; i++) RefEnergy += RefI[i] * RefI[i];
        }
        const int Every = 15;            // data symbols between two known ones
        public int Symbols; public double[] KnownI, KnownQ; public int[] At;     // 0 where data goes; place of each data symbol
        public int InfoBits; Turbo turbo;
        public Turbo Code { get { lock (this) return turbo ?? (turbo = new Turbo(InfoBits, CodedBits, (uint)Id)); } }
        public int PacketSamples { get { return Symbols * Sps; } }
    }

    public sealed class Lfsr
    {
        uint x;
        public Lfsr(uint seed) { x = seed == 0 ? 1 : seed; }
        public uint Next() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
        public bool Bit() { return ((Next() >> 11) & 1) != 0; }
    }

    // Parallel concatenated code (two 8-state recursive coders, generators 13/15), decoded by
    // iteration. On a line squeezed to the lowest voice quality it needs about 2.5 dB less than
    // the ordinary convolutional code used before, which is the difference between some and none.
    public sealed class Turbo
    {
        readonly int k, n; readonly int[] pi;       // interleaver
        readonly int[] kind, where;                 // what each coded bit is: 0 data, 1 first parity, 2 second, 3 tails
        static readonly int[,] Next = new int[8, 2], Par = new int[8, 2];
        static Turbo()
        {
            for (int s = 0; s < 8; s++) for (int u = 0; u < 2; u++)
            {
                int a = s >> 2 & 1, b = s >> 1 & 1, c = s & 1, fb = u ^ b ^ c;      // a is the newest bit
                Par[s, u] = fb ^ a ^ c; Next[s, u] = fb << 2 | a << 1 | b;
            }
        }
        public Turbo(int info, int coded, uint seed)
        {
            k = info; n = coded; pi = new int[k];
            var rng = new Lfsr(0x1357u + seed * 911u); int spread = (int)Math.Sqrt(k / 2.0) * 3 / 4;
            // S-random: neighbours before stay far apart after
            for (; ; spread--)
            {
                var left = new List<int>(); for (int i = 0; i < k; i++) left.Add(i);
                for (int i = k - 1; i > 0; i--) { int j = (int)(rng.Next() % (uint)(i + 1)), t = left[i]; left[i] = left[j]; left[j] = t; }
                int at = 0;
                for (; at < k; at++)
                {
                    int f = -1;
                    for (int c = 0; c < left.Count && f < 0; c++) { f = c; for (int d = 1; d <= spread && d <= at; d++) if (Math.Abs(pi[at - d] - left[c]) < spread) { f = -1; break; } }
                    if (f < 0) break;
                    pi[at] = left[f]; left.RemoveAt(f);
                }
                if (at == k) break;
            }
            kind = new int[n]; where = new int[n]; int o = 0, parity = n - 12 - k;
            for (int i = 0; i < k; i++) where[o++] = i;
            for (int i = 0; i < parity; i++) { int q = (int)((long)i * k / ((parity + 1) / 2)); if ((i & 1) == 0) q = (int)((long)(i / 2) * k / ((parity + 1) / 2)); else q = (int)(((long)(i / 2) * k + k / 2) / Math.Max(1, parity / 2)) % k; kind[o] = 1 + (i & 1); where[o++] = q; }
            for (int i = 0; i < 12; i++) { kind[o] = 3; where[o++] = i; }
        }
        static void Run(bool[] u, bool[] p, bool[] tail, int at)
        {
            int s = 0;
            for (int i = 0; i < u.Length; i++) { int b = u[i] ? 1 : 0; p[i] = Par[s, b] != 0; s = Next[s, b]; }
            for (int i = 0; i < 3; i++) { int b = (s >> 1 & 1) ^ (s & 1); tail[at + 2 * i] = b != 0; tail[at + 2 * i + 1] = Par[s, b] != 0; s = Next[s, b]; }
        }
        public bool[] Encode(bool[] u)
        {
            var v = new bool[k]; for (int i = 0; i < k; i++) v[i] = u[pi[i]];
            var p1 = new bool[k]; var p2 = new bool[k]; var t = new bool[12]; Run(u, p1, t, 0); Run(v, p2, t, 6);
            var r = new bool[n];
            for (int i = 0; i < n; i++) r[i] = (kind[i] == 0 ? u : kind[i] == 1 ? p1 : kind[i] == 2 ? p2 : t)[where[i]];
            return r;
        }
        // llr: positive means one. Gives the bits, and what every coded bit now looks like.
        public bool[] Decode(double[] llr, int rounds, double[] posterior)
        {
            var s = new double[k + 3]; var p1 = new double[k + 3]; var p2 = new double[k + 3]; var s2 = new double[k + 3];
            for (int i = 0; i < n; i++)
            {
                int w = where[i]; double v = llr[i];
                if (kind[i] == 0) s[w] += v; else if (kind[i] == 1) p1[w] += v; else if (kind[i] == 2) p2[w] += v;
                else { var a = w < 6 ? s : s2; var b = w < 6 ? p1 : p2; ((w & 1) == 0 ? a : b)[k + (w % 6) / 2] = v; }
            }
            for (int i = 0; i < k; i++) s2[i] = s[pi[i]];
            var e1 = new double[k + 3]; var e2 = new double[k + 3]; var q1 = new double[k + 3]; var q2 = new double[k + 3]; var apr = new double[k + 3];
            for (int r = 0; r < rounds; r++)
            {
                for (int i = 0; i < k; i++) apr[pi[i]] = 0.75 * e2[i];
                Bcjr(s, p1, apr, e1, q1);
                for (int i = 0; i < k; i++) apr[i] = 0.75 * e1[pi[i]];
                Bcjr(s2, p2, apr, e2, q2);
            }
            var bits = new bool[k]; var all = new double[k];
            for (int i = 0; i < k; i++) { int w = pi[i]; all[w] = s[w] + 0.75 * e1[w] + 0.75 * e2[i]; bits[w] = all[w] > 0; }
            for (int i = 0; i < n; i++) posterior[i] = kind[i] == 0 ? all[where[i]] : kind[i] == 1 ? q1[where[i]] : kind[i] == 2 ? q2[where[i]] : llr[i];
            return bits;
        }
        // Max-log. ext: what the code adds about each data bit; par: the parity bits after decoding.
        void Bcjr(double[] s, double[] p, double[] apr, double[] ext, double[] par)
        {
            int m = k + 3; var A = new double[m + 1, 8]; var B = new double[m + 1, 8];
            for (int i = 1; i < 8; i++) { A[0, i] = -1e15; B[m, i] = -1e15; }
            for (int i = 0; i < m; i++)
            {
                double x = (s[i] + apr[i]) / 2, y = p[i] / 2; for (int j = 0; j < 8; j++) A[i + 1, j] = double.NegativeInfinity;
                for (int j = 0; j < 8; j++) for (int u = 0; u < 2; u++) { double v = A[i, j] + (u == 1 ? x : -x) + (Par[j, u] == 1 ? y : -y); int t = Next[j, u]; if (v > A[i + 1, t]) A[i + 1, t] = v; }
            }
            for (int i = m - 1; i >= 0; i--)
            {
                double x = (s[i] + apr[i]) / 2, y = p[i] / 2, u0 = -1e30, u1 = -1e30, c0 = -1e30, c1 = -1e30;
                for (int j = 0; j < 8; j++)
                {
                    double b0 = B[i + 1, Next[j, 0]] - x + (Par[j, 0] == 1 ? y : -y), b1 = B[i + 1, Next[j, 1]] + x + (Par[j, 1] == 1 ? y : -y);
                    B[i, j] = Math.Max(b0, b1); double v0 = A[i, j] + b0, v1 = A[i, j] + b1;
                    if (v0 > u0) u0 = v0; if (v1 > u1) u1 = v1;
                    if (Par[j, 0] == 1) { if (v0 > c1) c1 = v0; if (v1 > c0) c0 = v1; } else { if (v0 > c0) c0 = v0; if (v1 > c1) c1 = v1; }
                }
                ext[i] = u1 - u0 - 2 * x; par[i] = c1 - c0;
            }
        }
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

        // 0 is for control messages; the rest carry data, slowest first. Speed 1 is made for the
        // lowest voice quality a phone network has (AMR 4.75 at both ends), heard on a real call.
        public static readonly Profile[] Profiles =
        {
            new Profile(0,  500, 1100, 48, 24, 1 / 3.0),
            new Profile(1,  500, 1100, 64, 4 + 96, 0.5),
            new Profile(2,  800, 1200, 64, 4 + 144, 0.5),
            new Profile(3, 1000, 1300, 72, 4 + 192, 0.5),
            new Profile(4, 1600, 1500, 96, 4 + 240, 0.5),
            new Profile(5, 1600, 1500, 96, 4 + 288, 0.75),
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
            int n = lead + p.Symbols + tail;
            var si = new double[n]; var sq = new double[n];
            var pad = new Lfsr(99);
            for (int i = 0; i < n; i++) { si[i] = pad.Bit() ? 1 : -1; sq[i] = pad.Bit() ? 1 : -1; }
            for (int i = 0; i < p.Symbols; i++) if (p.KnownI[i] != 0) { si[lead + i] = p.KnownI[i]; sq[lead + i] = p.KnownQ[i]; }
            for (int i = 0; i < p.DataSymbols; i++) { si[lead + p.At[i]] = coded[2 * i] ? 1 : -1; sq[lead + p.At[i]] = coded[2 * i + 1] ? 1 : -1; }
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

        static bool[] Code(Profile p, bool[] bits)
        {
            bool[] c = p.Code.Encode(bits); var o = new bool[p.CodedBits];
            for (int i = 0; i < c.Length; i++) o[p.Interleave[i]] = c[i];
            return o;
        }

        // ---- receive ----
        const int Taps = 13;     // equaliser taps, two per symbol

        // A real call between a phone and a PC gains or loses one sample now and then, up to once a
        // second: two clocks that are kept together by force. One sample turns the carrier by some
        // 50 degrees, so everything after it is unreadable. The receiver therefore follows, symbol by
        // symbol, how many samples were lost or gained so far (Shifts each way), with a hidden Markov
        // model that leans on the known symbols strewn over the packet and on what the code says.
        const int Shifts = 5, Ways = 2 * Shifts + 1; const double SlipChance = 0.0015;

        // start: sample index in x of the first preamble symbol slot
        public static Packet Decode(Profile p, float[] x, int start)
        {
            int total = p.Symbols, half = Taps / 2, m = 2 * total + 2 * half, reach = Span * p.Sps;
            var Y = new double[Ways][]; var Q = new double[Ways][];
            double w = 2 * Math.PI * p.Carrier / Rate;
            var pulse = new double[2][];                    // for whole and for half-sample centres
            for (int o = 0; o < 2; o++) { pulse[o] = new double[2 * reach + 2]; for (int j = 0; j < pulse[o].Length; j++) pulse[o][j] = Rrc((j - reach - o * 0.5) / p.Sps) / p.Sps; }
            for (int v = 0; v < Ways; v++)
            {
                var yi = Y[v] = new double[m]; var yq = Q[v] = new double[m]; int from = start + v - Shifts;
                for (int k = 0; k < m; k++)
                {
                    int twice = 2 * (p.Sps / 2) + (k - half) * p.Sps, whole = twice >> 1; double[] h = pulse[twice & 1];
                    double re = 0, im = 0, cs = Math.Cos(w * (whole - reach)), sn = Math.Sin(w * (whole - reach)), c1 = Math.Cos(w), s1 = Math.Sin(w);
                    for (int j = 0; j < h.Length; j++)
                    {
                        int i = from + whole - reach + j; double a = i >= 0 && i < x.Length ? h[j] * x[i] : 0;
                        re += a * cs; im -= a * sn; double t = cs * c1 - sn * s1; sn = sn * c1 + cs * s1; cs = t;
                    }
                    yi[k] = re; yq[k] = im;
                }
            }

            var di = (double[])p.KnownI.Clone(); var dq = (double[])p.KnownQ.Clone();
            var path = new int[total]; for (int k = 0; k < total; k++) path[k] = Shifts;
            var result = new Packet { Profile = p };
            var g = new double[total / Block + 1][]; double[] first = Train(Y, Q, path, di, dq, 0, p.PreambleSymbols, FirstPull);
            for (int b = 0; b < g.Length; b++) g[b] = first;
            double noise = -1; var soft = new double[p.CodedBits]; var after = new double[p.CodedBits];
            for (int pass = 0; pass < Passes; pass++)
            {
                double[] llr = Follow(p, Y, Q, g, di, dq, path, ref noise, pass == 0 ? 3 : 1);
                for (int i = 0; i < soft.Length; i++) soft[i] = llr[p.Interleave[i]];
                bool[] bits = p.Code.Decode(soft, 6, after);
                result.Snr = 10 * Math.Log10(1 / noise);
                byte[] body = Check(p, bits);
                if (body != null) { result.Body = body; result.Snr = True(p, bits, Y, Q, path, di, dq); return result; }
                // What the code makes of the packet so far trains the equaliser over all of it.
                for (int i = 0; i < soft.Length; i++)
                {
                    int at = p.Interleave[i], sym = p.At[at / 2]; double v = Math.Tanh(after[i] / 2);
                    if ((at & 1) == 0) di[sym] = v; else dq[sym] = v;
                }
                for (int b = 0; b < g.Length; b++)          // local training follows slow changes
                    g[b] = Train(Y, Q, path, di, dq, Math.Max(0, (b - 1) * Block), Math.Min(total, (b + 2) * Block), NextPull);
            }
            return result;
        }
        public static int Passes = 8, Block = 160; public static double FirstPull = 1, NextPull = 0.03;

        // Soft bits, over all the ways the samples may have slipped, each as likely as it looks.
        static double[] Follow(Profile p, double[][] Y, double[][] Q, double[][] g, double[] di, double[] dq, int[] path, ref double noise, int rounds)
        {
            int n = p.Symbols; var zi = new double[n, Ways]; var zq = new double[n, Ways]; var like = new double[n, Ways];
            for (int k = 0; k < n; k++) for (int v = 0; v < Ways; v++) { double a, b; Apply(g[k / Block], Y[v], Q[v], k, out a, out b); zi[k, v] = a; zq[k, v] = b; }
            var up = new double[n, Ways]; var down = new double[n, Ways]; var post = new double[n, Ways];
            var own = new double[n];
            for (int round = 0; round < rounds; round++)
            {
                if (noise < 0) noise = 0.7;                 // both dimensions share it equally
                double s2 = Math.Max(0.02, noise), odd = Math.Log(0.1 * Math.Min(1, s2));     // a piece the link lost says nothing about slips
                for (int k = 0; k < n; k++) for (int v = 0; v < Ways; v++)
                    like[k, v] = Add(odd, p.KnownI[k] != 0 ? -(Sq(zi[k, v] - di[k]) + Sq(zq[k, v] - dq[k])) / (2 * s2) : Mix(zi[k, v], di[k], s2) + Mix(zq[k, v], dq[k], s2));
                double stay = Math.Log(1 - 2 * SlipChance), slip = Math.Log(SlipChance);
                for (int v = 0; v < Ways; v++) up[0, v] = v == Shifts ? 0 : -50;
                for (int k = 1; k < n; k++) for (int v = 0; v < Ways; v++)
                {
                    double t = up[k - 1, v] + like[k - 1, v] + stay;
                    if (v > 0) t = Add(t, up[k - 1, v - 1] + like[k - 1, v - 1] + slip);
                    if (v < Ways - 1) t = Add(t, up[k - 1, v + 1] + like[k - 1, v + 1] + slip);
                    up[k, v] = t;
                }
                for (int k = n - 2; k >= 0; k--) for (int v = 0; v < Ways; v++)
                {
                    double t = down[k + 1, v] + like[k + 1, v] + stay;
                    if (v > 0) t = Add(t, down[k + 1, v - 1] + like[k + 1, v - 1] + slip);
                    if (v < Ways - 1) t = Add(t, down[k + 1, v + 1] + like[k + 1, v + 1] + slip);
                    down[k, v] = t;
                }
                double error = 0; Array.Clear(own, 0, n);
                for (int k = 0; k < n; k++)
                {
                    double top = double.NegativeInfinity, sum = 0; int best = 0;
                    for (int v = 0; v < Ways; v++) { double t = up[k, v] + down[k, v] + like[k, v]; post[k, v] = t; if (t > top) { top = t; best = v; } }
                    path[k] = best;
                    for (int v = 0; v < Ways; v++) sum += post[k, v] = Math.Exp(post[k, v] - top);
                    for (int v = 0; v < Ways; v++)
                    {
                        post[k, v] /= sum; if (post[k, v] < 1e-4) continue; double a = zi[k, v], b = zq[k, v], ea, eb;
                        if (p.KnownI[k] != 0) { ea = Sq(a - di[k]); eb = Sq(b - dq[k]); }
                        else { ea = a * a + 1 - 2 * a * Guess(a, di[k], s2); eb = b * b + 1 - 2 * b * Guess(b, dq[k], s2); }
                        own[k] += post[k, v] * (ea + eb) / 2;
                    }
                    error += own[k];
                }
                noise = error / n;
            }
            var llr = new double[p.CodedBits]; 
            var cum = new double[n + 1]; for (int k = 0; k < n; k++) cum[k + 1] = cum[k] + own[k];
            for (int i = 0; i < p.DataSymbols; i++) for (int v = 0; v < Ways; v++)
            {
                // Each neighbourhood counts by how clear it is: links lose short pieces.
                int from = Math.Max(0, p.At[i] - 5), to = Math.Min(n, p.At[i] + 6); double w = post[p.At[i], v] * 2 / Math.Max(0.02, 0.4 * noise + 0.6 * (cum[to] - cum[from]) / (to - from)); llr[2 * i] += w * Math.Max(-2.5, Math.Min(2.5, zi[p.At[i], v])); llr[2 * i + 1] += w * Math.Max(-2.5, Math.Min(2.5, zq[p.At[i], v]));
            }
            return llr;
        }
        static double Sq(double a) { return a * a; }
        static double Add(double a, double b) { double d = a - b; return d > 30 ? a : d < -30 ? b : Math.Max(a, b) + Math.Log(1 + Math.Exp(-Math.Abs(d))); }
        static double Mix(double z, double d, double s2) { double q = Math.Max(0.02, Math.Min(0.98, (1 + d) / 2)); return Add(Math.Log(q) - Sq(z - 1) / (2 * s2), Math.Log(1 - q) - Sq(z + 1) / (2 * s2)); }
        static double Guess(double z, double d, double s2) { double q = Math.Max(0.02, Math.Min(0.98, (1 + d) / 2)); return Math.Tanh(z / s2 + 0.5 * Math.Log(q / (1 - q))); }

        // How clear a packet really was, once every symbol of it is known.
        static double True(Profile p, bool[] bits, double[][] Y, double[][] Q, int[] path, double[] di, double[] dq)
        {
            bool[] c = Code(p, bits); int n = p.Symbols; double e = 0;
            for (int i = 0; i < p.DataSymbols; i++) { di[p.At[i]] = c[2 * i] ? 1 : -1; dq[p.At[i]] = c[2 * i + 1] ? 1 : -1; }
            double[] g = Train(Y, Q, path, di, dq, 0, n, 0.003);
            for (int k = 0; k < n; k++) { double a, b; Apply(g, Y[path[k]], Q[path[k]], k, out a, out b); e += Sq(a - di[k]) + Sq(b - dq[k]); }
            double m = Math.Min(0.99, e / (2 * n) + 1e-6); return 10 * Math.Log10((1 - m) / m);
        }
        static void Apply(double[] g, double[] yi, double[] yq, int k, out double re, out double im)
        {
            re = im = 0; int n = Taps;
            for (int t = 0; t < n; t++) { double A = yi[2 * k + t], B = yq[2 * k + t]; re += g[t] * A - g[n + t] * B; im += g[t] * B + g[n + t] * A; }
        }

        // Least squares over the symbols a to b.
        static double[] Train(double[][] Y, double[][] Q, int[] path, double[] di, double[] dq, int a, int b, double pull)
        {
            int n = Taps;
            var R = new double[2 * n, 2 * n + 1];
            var u = new double[2 * n]; var v = new double[2 * n];
            for (int k = a; k < b; k++)
            {
                double[] yi = Y[path[k]], yq = Q[path[k]];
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
            // Pulled towards doing nothing but one gain and turn, which few known symbols can already show.
            double ga = 0, gb = 0, gp = 1e-12;
            for (int k = a; k < b; k++) { double A = Y[path[k]][2 * k + n / 2], B = Q[path[k]][2 * k + n / 2]; ga += di[k] * A + dq[k] * B; gb += dq[k] * A - di[k] * B; gp += A * A + B * B; }
            double l = pull * tr / (2 * n); R[n / 2, 2 * n] += l * ga / gp; R[n + n / 2, 2 * n] += l * gb / gp;
            for (int i = 0; i < 2 * n; i++) { R[i, i] += l + 1e-12; for (int j = 0; j < i; j++) R[i, j] = R[j, i]; }
            return Solve(R, 2 * n);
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
        const double Threshold = 0.45, SlowThreshold = 0.36;     // the slow speeds have a long preamble and are read through more noise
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

        volatile bool busy; public bool Busy { get { return busy; } private set { busy = value; } }  // a packet has started and is still arriving

        public List<Packet> Push(float[] x, int n)
        {
            var found = new List<Packet>();
            var b = new float[buf.Length + n];
            Array.Copy(buf, b, buf.Length); Array.Copy(x, 0, b, buf.Length, n);
            buf = b;
            bool arriving = false;
            while (true)
            {
                int look = 40 * Modem.Rate / 1000;      // keep looking this far for a better match
                int at = -1; Profile best = null; double top = Threshold;
                int limit = buf.Length - longest - look;
                for (; scan < limit; scan++)
                {
                    foreach (var p in profiles) { double c = Match(p, scan); if (c > (p.Id < 2 && best == null ? SlowThreshold : top)) { top = c; best = p; at = scan; } }
                    if (best != null) break;
                }
                if (best == null) break;
                for (int s = at + 1; s < scan + look; s++)
                    foreach (var p in profiles) { double c = Match(p, s); if (c > top) { top = c; best = p; at = s; } }
                if (at + best.PacketSamples + Tail > buf.Length) { arriving = true; break; }
                var pk = Modem.Decode(best, buf, at);
                pk.Sync = top; pk.Position = origin + at;
                found.Add(pk);
                scan = at + (pk.Body != null ? best.PacketSamples - 2 * best.Sps : best.RefI.Length / 2);
            }
            Busy = arriving;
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
