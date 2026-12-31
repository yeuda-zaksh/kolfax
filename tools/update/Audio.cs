// הופך קובץ עדכון לקובץ שמע, כמו "השמע למקליט" בתוכנה.  Audio.exe <עדכון.kfu> <פלט.wav> <מהירות 1-4>
using System;
using System.Collections.Generic;
using System.IO;
using FaksKol;

static class Audio
{
    static int Main(string[] a)
    {
        var packed = Link.PackBest(Path.GetFileName(a[0]), File.ReadAllBytes(a[0]));
        if (packed.Length > Link.MaxLetter)
        {
            Console.WriteLine("too big for a recording: {0} bytes", packed.Length);
            return 2;
        }
        var link = new Link();
        double seconds = link.QueueLetter(packed, int.Parse(a[2]));
        var samples = new List<float>();
        var block = new float[800];
        while (!link.Quiet) { link.Pull(block, block.Length); samples.AddRange(block); }
        using (var w = new BinaryWriter(File.Create(a[1])))       // WAV: ‏16 ביט, ערוץ אחד
        {
            int bytes = samples.Count * 2;
            w.Write("RIFF".ToCharArray()); w.Write(36 + bytes); w.Write("WAVEfmt ".ToCharArray());
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Modem.Rate); w.Write(Modem.Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(bytes);
            foreach (var s in samples) w.Write((short)Math.Round(Math.Max(-1f, Math.Min(1f, s)) * 32767));
        }
        Console.WriteLine("{0}: {1:0} seconds at speed {2}", a[1], seconds, a[2]);
        return 0;
    }
}
