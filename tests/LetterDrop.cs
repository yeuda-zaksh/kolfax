// המסמך מוקלט ומושמע בזמן שהרשת מורידה את איכות הדיבור. LetterDrop.exe make <מהירות> <פלט>  |  read <קלט> [קלט נוסף]
using System; using System.Collections.Generic; using System.IO; using FaksKol;
static class LetterDrop
{
    static byte[] Doc() { var d = new byte[4584]; new Random(5).NextBytes(d); return Link.Pack("a.bin", d); }
    static int Main(string[] a)
    {
        if (a[0] == "make")
        {
            var tx = new Link(); double sec = tx.QueueLetter(Doc(), int.Parse(a[1])); var o = new List<float>(); var f = new float[800];
            while (!tx.Quiet) { tx.Pull(f, 800); o.AddRange(f); }
            var r = new byte[o.Count * 4]; Buffer.BlockCopy(o.ToArray(), 0, r, 0, r.Length); File.WriteAllBytes(a[2], r); Console.WriteLine("letter {0:0}s", sec); return 0;
        }
        var rx = new Link(); bool got = false; int bad = 0, good = 0; string cut = "-";
        rx.FileReceived += delegate { got = true; }; rx.LetterCut += delegate(double p) { cut = p.ToString("0.00"); };
        rx.Log += delegate(string s) { if (s.StartsWith("heard")) { if (s.EndsWith("broken")) bad++; else good++; } };
        for (int k = 1; k < a.Length; k++)
        {
            var b = File.ReadAllBytes(a[k]); var x = new float[b.Length / 4 + 48000]; Buffer.BlockCopy(b, 0, x, 0, b.Length); var f = new float[800]; var idle = new float[800];
            for (int i = 0; i + 800 <= x.Length; i += 800) { Array.Copy(x, i, f, 0, 800); rx.Push(f, 800); rx.Pull(idle, 800); }
            Console.Write("[hearing {0}: good {1} broken {2} whole={3} cut={4} partly={5}] ", k, good, bad, got, cut, rx.Partly(Doc())); cut = "-"; good = bad = 0;
        }
        Console.WriteLine(got ? "PASS" : "MISSING"); return got ? 0 : 1;
    }
}
