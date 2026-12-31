// שליחה דו-כיוונית בקו עם רעש, השהיה וקפיצות של דגימה אחת (כמו בשיחה אמיתית). TwoWay.exe <רעש> <קפיצות לשנייה> [בתים]
using System; using System.Collections.Generic; using FaksKol;
static class TwoWay
{
    sealed class Line
    {
        readonly Queue<float> q = new Queue<float>(); readonly Random r; readonly double noise, slips; float last;
        public Line(int seed, double noise, double slips) { r = new Random(seed); this.noise = noise; this.slips = slips; for (int i = 0; i < 2400; i++) q.Enqueue(0); }
        public void Put(float[] x)
        {
            foreach (float v in x) { double d = r.NextDouble() * 8000; if (d < slips / 2 && q.Count > 2000) continue; q.Enqueue(v); if (d > 8000 - slips / 2) q.Enqueue(v); }
        }
        public float[] Take(int n)
        {
            var y = new float[n];
            for (int i = 0; i < n; i++) { if (q.Count > 0) last = q.Dequeue(); y[i] = last + (float)(noise * Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble())); }
            return y;
        }
    }
    static int Main(string[] a)
    {
        double noise = double.Parse(a[0], System.Globalization.CultureInfo.InvariantCulture), slips = double.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture); int size = a.Length > 2 ? int.Parse(a[2]) : 4584;
        var doc = new byte[size]; new Random(3).NextBytes(doc); Link x = new Link(), y = new Link(); Line go = new Line(1, noise, slips), back = new Line(2, noise, slips);
        bool same = false, done = false; string line = "";
        y.FileReceived += delegate(string n, byte[] d) { same = d.Length == size; for (int i = 0; same && i < size; i++) same = d[i] == doc[i]; };
        x.SendFinished += delegate(bool ok, string why) { done = ok; }; x.Log += delegate(string s) { if (s.StartsWith("line ")) line = s; };
        x.SendFile("a.bin", doc); int t = 0; var f = new float[160];
        for (; t < 50 * 400 && x.Sending; t++) { x.Pull(f, 160); go.Put(f); y.Push(go.Take(160), 160); y.Pull(f, 160); back.Put(f); x.Push(back.Take(160), 160); }
        Console.WriteLine("noise {0} slips {1}: {2} in {3}s, {4} ... p{5}", noise, slips, same && done ? "PASS" : "FAIL", t / 50, line, x.CurrentProfile); return same && done ? 0 : 1;
    }
}
