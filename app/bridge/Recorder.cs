// מקליט שיחה: מה שנשמע ברמקול יחד עם המיקרופון, לקובץ WAV אחד. פועל רק כשהמשתמש לוחץ "הקלטה".
// מקבל בקלט mute / unmute, ושורת stop או סגירת הקלט מסיימות. בסוף מדווח את עוצמת שני הצדדים.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevices
{
    void EnumAudioEndpoints(int flow, int mask, out IntPtr list);
    void GetDefaultAudioEndpoint(int flow, int role, out IDevice d);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice d);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevice
{
    void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    void OpenPropertyStore(int access, out IntPtr s);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IClient
{
    void Initialize(int share, uint flags, long buffer, long period, ref WaveFormat f, IntPtr session);
    void GetBufferSize(out uint n);
    void GetStreamLatency(out long t);
    void GetCurrentPadding(out uint n);
    [PreserveSig] int IsFormatSupported(int share, ref WaveFormat f, out IntPtr closest);
    void GetMixFormat(out IntPtr f);
    void GetDevicePeriod(out long a, out long b);
    void Start();
    void Stop();
    void Reset();
    void SetEventHandle(IntPtr h);
    void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ICapture
{
    [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out long pos, out long time);
    void ReleaseBuffer(uint frames);
    void GetNextPacketSize(out uint frames);
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
struct WaveFormat { public short Tag, Channels; public int Rate, Bytes; public short Align, Bits, Extra; }

static class Recorder
{
    public const int Rate = 16000;

    public class Source
    {
        IClient client; ICapture capture;
        readonly Queue<short> queue = new Queue<short>();
        public float Peak;
        public bool Failed;
        public bool Running;
        public bool Quiet;

        public Source(IDevice d, bool loopback)
        {
            object o; Guid a = typeof(IClient).GUID, b = typeof(ICapture).GUID;
            d.Activate(ref a, 23, IntPtr.Zero, out o);
            client = (IClient)o;
            var f = new WaveFormat { Tag = 1, Channels = 1, Rate = Rate, Bytes = Rate * 2, Align = 2, Bits = 16 };
            // Windows ממיר לבד לפורמט שלנו
            client.Initialize(0, 0x88000000u | (loopback ? 0x20000u : 0), 5000000, 0, ref f, IntPtr.Zero);
            client.GetService(ref b, out o);
            capture = (ICapture)o;
            client.Start();
            Running = true;
        }

        public void Pull()
        {
            if (Failed) return;
            try
            {
                while (true)
                {
                    IntPtr p; uint n, flags; long x, y;
                    int hr = capture.GetBuffer(out p, out n, out flags, out x, out y);
                    if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                    if (n == 0) break;
                    var buf = new short[n];
                    if ((flags & 2) == 0) Marshal.Copy(p, buf, 0, (int)n);
                    capture.ReleaseBuffer(n);
                    foreach (short s in buf)
                    {
                        short v = Quiet ? (short)0 : s;
                        Peak = Math.Max(Peak, Math.Abs((int)v) / 32768f);
                        queue.Enqueue(v);
                    }
                }
                while (queue.Count > Rate / 2) queue.Dequeue();     // לא לצבור פיגור
            }
            catch (Exception) { Failed = true; }        // למשל אוזניות שנותקו באמצע
        }

        public void Trim(int most) { while (queue.Count > most) queue.Dequeue(); }
        public int Next() { return queue.Count > 0 ? queue.Dequeue() : 0; }
        public void Stop() { try { client.Stop(); } catch (Exception) { } }
    }

    static void Header(FileStream f)
    {
        long at = f.Position; int data = (int)Math.Min(f.Length - 44, int.MaxValue - 44);
        f.Position = 0;
        var w = new BinaryWriter(f);
        w.Write(0x46464952); w.Write(data + 36); w.Write(0x45564157); w.Write(0x20746D66); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(0x61746164); w.Write(data); w.Flush();
        f.Position = at; f.Flush();
    }

    static Source Open(IDevices en, int flow, int role, List<string> ids)
    {
        try
        {
            IDevice d; string id;
            en.GetDefaultAudioEndpoint(flow, role, out d);
            d.GetId(out id);
            if (ids.Contains(id)) return null;
            ids.Add(id);
            return new Source(d, flow == 0);
        }
        catch (Exception ex) { Console.Error.WriteLine((flow == 0 ? "speaker: " : "mic: ") + ex.Message); return null; }
    }

    public static int Run(string path)
    {
        var en = (IDevices)new DeviceEnumerator();
        var ids = new List<string>();
        var far = new List<Source>();
        foreach (int role in new[] { 2, 0 })        // רמקול לשיחות, והרמקול הרגיל אם הוא אחר
        {
            var s = Open(en, 0, role, ids);
            if (s != null) far.Add(s);
        }
        var mic = Open(en, 1, 2, ids);
        if (far.Count == 0 && mic == null) return 3;

        bool stop = false;
        new Thread(() =>
        {
            string line;
            while ((line = Console.In.ReadLine()) != null && line != "stop")
                if (mic != null && line.EndsWith("mute")) mic.Quiet = line == "mute";
            stop = true;
        }) { IsBackground = true }.Start();

        using (var f = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
        {
            f.Write(new byte[44], 0, 44);
            Header(f);
            Console.Out.WriteLine("started"); Console.Out.Flush();
            var clock = Stopwatch.StartNew();
            long done = 0, saved = 0;
            while (!stop)
            {
                Thread.Sleep(20);
                foreach (var s in far) s.Pull();
                if (mic != null) mic.Pull();
                // רמקול ששותק לא שולח כלום, לכן השעון קובע כמה לכתוב. עיכוב של 0.2 שנייה מחליק הפרעות
                long goal = (long)(clock.Elapsed.TotalSeconds * Rate) - Rate / 5;
                if (goal <= done) continue;
                var buf = new byte[(goal - done) * 2];
                for (int i = 0; i < buf.Length; i += 2)
                {
                    int v = mic == null ? 0 : mic.Next();
                    foreach (var s in far) v += s.Next();
                    v = Math.Max(-32768, Math.Min(32767, v));
                    buf[i] = (byte)v; buf[i + 1] = (byte)(v >> 8);
                }
                f.Write(buf, 0, buf.Length);
                done = goal;
                if (done - saved > Rate * 5) { Header(f); saved = done; }       // גם אם המחשב נכבה, הקובץ נשאר תקין
            }
            Header(f);
        }
        float peak = 0;
        foreach (var s in far) { peak = Math.Max(peak, s.Peak); s.Stop(); }
        if (mic != null) mic.Stop();
        Console.Out.WriteLine("done far=" + peak.ToString("0.0000", CultureInfo.InvariantCulture)
            + " mic=" + (mic == null ? "none" : mic.Failed ? "failed" : mic.Peak.ToString("0.0000", CultureInfo.InvariantCulture)));
        Console.Out.Flush();
        return 0;
    }
}
