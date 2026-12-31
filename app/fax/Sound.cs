using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace FaksKol
{
    public sealed class SoundDevice
    {
        public string Id, Name;
        public bool Output;
        // The name Windows gives a phone for which this PC is the hands-free unit.
        public bool IsPhone { get { return Name.IndexOf("Hands-Free HF", StringComparison.OrdinalIgnoreCase) >= 0; } }
        public override string ToString() { return Name; }
    }

    // Listens to the call where Windows already plays it, on the PC speakers (loopback),
    // and never opens the phone's microphone endpoint: doing that made the phone take the
    // call's sound back. The phone's speaker endpoint is opened only while there is
    // something to send. Shared mode at 8 kHz mono; Windows converts.
    public sealed class Sound : IDisposable
    {
        const int Shared = 0, Convert = unchecked((int)0x80000000), GoodQuality = 0x08000000, LoopbackFlag = 0x00020000;
        const long BufferTime = 2000000;            // 200 ms
        const int KeepOpen = 15000;                 // ms after the last sound sent

        // Ways to open the phone: stream category, raw flag. The first is a plain stream,
        // which is how KosherPhone plays a file to the other side.
        static readonly int[][] Ways = { new[] { 0, 0 }, new[] { 3, 0 } };
        public int Way;                             // index into Ways
        public static int WayCount { get { return Ways.Length; } }

        readonly SoundDevice speakers; readonly Func<SoundDevice> findOutput;
        public volatile SoundDevice Output;         // set while sending
        readonly Link link; readonly object gate;
        readonly float gain;
        Thread play, record, read; volatile bool stop;
        public string MicFile;                      // notes which microphones were muted, until they are given back
        public volatile string Failure;
        public Action<string> Log = delegate { };
        public volatile float PeakIn, PeakOut;
        public volatile bool Transmitting;          // the phone's endpoint is open
        public long FramesIn, FramesOut;

        // True when Windows itself is passing sound to this device, as it does during a call.
        public static bool InUse(SoundDevice device)
        {
            Guid g = typeof(IManager).GUID; object o; ISessions all; int n, me = System.Diagnostics.Process.GetCurrentProcess().Id;
            if (Get(device.Id).Activate(ref g, 23, IntPtr.Zero, out o) < 0) return false;
            try
            {
            if (((IManager)o).GetSessionEnumerator(out all) < 0) return false;
            all.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                object s; int state, pid;
                if (all.GetSession(i, out s) < 0 || ((ISession)s).GetState(out state) < 0 || state != 1) continue;
                ((ISession)s).GetProcessId(out pid);
                if (pid != me) return true;
            }
            return false;
            }
            finally { Marshal.ReleaseComObject(o); }
        }

        // The phone, if Windows is carrying a call for it right now. Asked only when sending.
        public static SoundDevice PhoneInCall()
        {
            SoundDevice p = Devices().Find(delegate(SoundDevice d) { return d.Output && d.IsPhone; });
            return p != null && InUse(p) ? p : null;
        }

        public static SoundDevice DefaultSpeakers()
        {
            IDevice d; string id;
            if (((IEnumerator)new Enumerator()).GetDefaultAudioEndpoint(0, 2, out d) < 0) return null;
            Ok(d.GetId(out id));
            IStore st; Value v; string name = id;
            var key = new Key { Set = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
            if (d.OpenPropertyStore(0, out st) >= 0 && st.GetValue(ref key, out v) >= 0) { if (v.Type == 31) name = Marshal.PtrToStringUni(v.Pointer); PropVariantClear(ref v); }
            return new SoundDevice { Id = id, Name = name, Output = true };
        }

        public Sound(Func<SoundDevice> findOutput, SoundDevice speakers, Link link, object gate, float gain)
        {
            this.findOutput = findOutput; this.speakers = speakers; this.link = link; this.gate = gate; this.gain = gain;
        }

        public void Start()
        {
            play = Run(PlayLoop, "play"); read = Run(ReadLoop, "read"); record = Run(RecordLoop, "record");
        }
        Thread Run(Action body, string name)
        {
            var t = new Thread(delegate() { try { body(); } catch (Exception e) { if (!stop) Failure = name + ": " + e.Message; } });
            t.IsBackground = true; t.Name = name; t.Priority = ThreadPriority.AboveNormal; t.SetApartmentState(ApartmentState.MTA); t.Start();
            return t;
        }
        public void Dispose()
        {
            stop = true;
            if (play != null) play.Join(1500);
            if (record != null) record.Join(1500);
            lock (heardNow) Monitor.PulseAll(heardNow); if (read != null) read.Join(1500);
            link.Behind = false;
            RecordTo(null);
        }

        // Recording runs only while a line test asks for it.
        readonly object files = new object(); Wave sent, heard;
        public void RecordTo(string folder)
        {
            lock (files)
            {
                if (sent != null) { sent.Dispose(); heard.Dispose(); sent = heard = null; }
                if (folder != null) { sent = new Wave(Path.Combine(folder, "sent.wav")); heard = new Wave(Path.Combine(folder, "heard.wav")); }
            }
        }

        void PlayLoop()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew(); long idle = 0;
            var f = new float[Modem.Rate];
            while (!stop)
            {
                bool wanted; lock (gate) wanted = !link.Quiet;
                if (wanted) { Transmit(); idle = clock.ElapsedMilliseconds * Modem.Rate / 1000; continue; }
                // Nothing to play: only keep the link's clock running.
                int due = (int)Math.Min(f.Length, clock.ElapsedMilliseconds * Modem.Rate / 1000 - idle);
                if (due > 0) { idle += due; lock (gate) if (link.Quiet) link.Pull(f, due); }
                Thread.Sleep(10);
            }
        }

        void Transmit()
        {
            SoundDevice output = findOutput();
            if (output == null) { lock (gate) link.Silence(); Log("nothing sent: no call on the PC"); return; }
            Output = output;
            IDevice d = Get(output.Id); int[] way = Ways[Way];
            IClient c = Client(d, 0, output.IsPhone ? way[0] : 0, output.IsPhone ? way[1] : 0);
            Muter muter = output.IsPhone ? new Muter(d) : null; bool told = false;
            try
            {
                int size; Ok(c.GetBufferSize(out size));
                Guid g = typeof(IRender).GUID; object o; Ok(c.GetService(ref g, out o)); var r = (IRender)o;
                var f = new float[size]; var s = new short[size];
                Ok(c.Start()); Transmitting = true;
                int n = 0, last = Environment.TickCount;
                while (!stop && Environment.TickCount - last < KeepOpen)
                {
                    int pad; Ok(c.GetCurrentPadding(out pad));
                    int room = size - pad;
                    if (room >= 160)
                    {
                        bool active;
                        lock (gate) { link.Pull(f, room); active = link.Active; if (!link.Quiet) last = Environment.TickCount; }
                        float peak = 0;
                        for (int i = 0; i < room; i++) { float v = f[i] * gain; peak = Math.Max(peak, Math.Abs(v)); s[i] = (short)Math.Max(-32768, Math.Min(32767, v * 32767)); }
                        IntPtr p; Ok(r.GetBuffer(room, out p)); Marshal.Copy(s, 0, p, room); Ok(r.ReleaseBuffer(room, 0));
                        PeakOut = peak; FramesOut += room;
                        lock (files) if (sent != null) sent.Add(s, room);
                        // The PC microphone is mixed into the same call. Keep it out during a transfer.
                        if (muter != null && (n++ % 10 == 0 || active != muter.On))
                        {
                            bool turn = active != muter.On; muter.Set(active);
                            if (turn) try { if (active) Microphone.Take(MicFile); else Microphone.GiveBack(MicFile); } catch (Exception e) { Log("microphone: " + e.Message); }
                            if (active && !told) { told = true; Log(string.Format("kept out: {0} other sounds, microphone {1}", muter.Count, Microphone.Silent() ? "off" : "ON")); }
                        }
                    }
                    Thread.Sleep(10);
                }
                c.Stop();
            }
            finally { Transmitting = false; Output = null; if (muter != null) { try { Microphone.GiveBack(MicFile); } catch (Exception e) { Log("microphone: " + e.Message); } muter.Set(false); } Marshal.ReleaseComObject(c); }
        }

        void RecordLoop()
        {
            IClient c = Client(Get(speakers.Id), LoopbackFlag, 0, 0);
            {
                Guid g = typeof(ICapture).GUID; object o; Ok(c.GetService(ref g, out o)); var r = (ICapture)o;
                Ok(c.Start());
                while (!stop)
                {
                    int next; Ok(r.GetNextPacketSize(out next));
                    while (next > 0)
                    {
                        IntPtr p; int n, flags; long a, b;
                        Ok(r.GetBuffer(out p, out n, out flags, out a, out b));
                        var s = new short[n]; var f = new float[n];
                        if ((flags & 2) == 0) Marshal.Copy(p, s, 0, n);
                        Ok(r.ReleaseBuffer(n));
                        float peak = 0;
                        for (int i = 0; i < n; i++) { f[i] = s[i] / 32768f; peak = Math.Max(peak, Math.Abs(f[i])); }
                        PeakIn = peak; FramesIn += n;
                        lock (files) if (heard != null) heard.Add(s, n);
                        if ((flags & 1) != 0 && FramesIn > n) Gaps++;
                        lock (heardNow) { heardNow.Enqueue(f); link.Behind = true; Monitor.Pulse(heardNow); }
                        Ok(r.GetNextPacketSize(out next));
                    }
                    Thread.Sleep(10);
                }
                c.Stop();
            }
        }

        readonly Queue<float[]> heardNow = new Queue<float[]>();
        public int Gaps;                            // times that Windows itself lost some of the sound
        void ReadLoop()
        {
            while (true)
            {
                float[] f;
                lock (heardNow) { while (heardNow.Count == 0) { link.Behind = false; if (stop) return; Monitor.Wait(heardNow, 500); } if (stop) return; f = heardNow.Dequeue(); }
                link.Hear(f, f.Length, gate);
            }
        }

        static IClient Client(IDevice d, int extra, int category, int options)
        {
            Guid g = typeof(IClient2).GUID; object o; Ok(d.Activate(ref g, 23, IntPtr.Zero, out o));
            if (category != 0 || options != 0)
            {
                var pr = new Properties { Size = Marshal.SizeOf(typeof(Properties)), Category = category, Options = options };
                Ok(((IClient2)o).SetClientProperties(ref pr));
            }
            var fmt = new Format { Tag = 1, Channels = 1, Rate = Modem.Rate, Bytes = Modem.Rate * 2, Align = 2, Bits = 16 };
            Ok(((IClient2)o).Initialize(Shared, Convert | GoodQuality | extra, BufferTime, 0, ref fmt, IntPtr.Zero));
            return (IClient)o;
        }

        // Windows leaves the endpoints of a hands-free phone out of its normal device
        // list, though they open fine by id. The registry holds the ids of all endpoints.
        public static List<SoundDevice> Devices(int states = 1)
        {
            var r = new List<SoundDevice>();
            var e = (IEnumerator)new Enumerator();
            using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                for (int flow = 0; flow < 2; flow++)
                    using (var all = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" + (flow == 0 ? "Render" : "Capture")))
                    {
                        if (all == null) continue;
                        foreach (string guid in all.GetSubKeyNames())
                        {
                            string id = "{0.0." + flow + ".00000000}." + guid;
                            IDevice d; int state; IStore st; Value v;
                            if (e.GetDevice(id, out d) < 0 || d.GetState(out state) < 0 || (state & states) == 0) continue;
                            if (d.OpenPropertyStore(0, out st) < 0) continue;
                            var key = new Key { Set = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
                            if (st.GetValue(ref key, out v) < 0) continue;
                            r.Add(new SoundDevice { Id = id, Name = (v.Type == 31 ? Marshal.PtrToStringUni(v.Pointer) : null) ?? id, Output = flow == 0 });
                            PropVariantClear(ref v);
                        }
                    }
            return r;
        }
        static IDevice Get(string id) { IDevice d; Ok(((IEnumerator)new Enumerator()).GetDevice(id, out d)); return d; }
        static void Ok(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        // Mutes the other programs' streams into the phone, and puts back only what it muted.
        sealed class Muter
        {
            readonly IManager m; readonly List<ISimpleVolume> mine = new List<ISimpleVolume>();
            public bool On { get; private set; }
            public int Count { get { return mine.Count; } }
            public Muter(IDevice d) { Guid g = typeof(IManager).GUID; object o; if (d.Activate(ref g, 23, IntPtr.Zero, out o) >= 0) m = (IManager)o; }
            public void Set(bool on)
            {
                On = on; if (m == null) return;
                Guid none = Guid.Empty;
                if (!on) { foreach (var v in mine) v.SetMute(false, ref none); mine.Clear(); return; }
                ISessions all; if (m.GetSessionEnumerator(out all) < 0) return;
                int n; all.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    object o; if (all.GetSession(i, out o) < 0) continue;
                    int pid; ((ISession)o).GetProcessId(out pid);
                    if (pid == System.Diagnostics.Process.GetCurrentProcess().Id) continue;
                    var v = (ISimpleVolume)o; bool muted;
                    if (v.GetMute(out muted) >= 0 && !muted && v.SetMute(true, ref none) >= 0) mine.Add(v);
                }
            }
        }

        // ---- COM declarations ----
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] internal class Enumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr all);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice d);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice d);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int OpenPropertyStore(int access, out IStore s);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }
        [StructLayout(LayoutKind.Sequential)] internal struct Key { public Guid Set; public int Id; }
        [StructLayout(LayoutKind.Sequential)] internal struct Value { public ushort Type, R1, R2, R3; public IntPtr Pointer, More; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value v);
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IStore { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out Key k); [PreserveSig] int GetValue(ref Key k, out Value v); }
        [StructLayout(LayoutKind.Sequential, Pack = 2)] struct Format { public short Tag, Channels; public int Rate, Bytes; public short Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)] struct Properties { public int Size, Offload, Category, Options; }
        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient
        {
            [PreserveSig] int Initialize(int mode, int flags, long buffer, long period, ref Format f, IntPtr session);
            [PreserveSig] int GetBufferSize(out int n);
            [PreserveSig] int GetStreamLatency(out long t);
            [PreserveSig] int GetCurrentPadding(out int n);
            [PreserveSig] int U1(); [PreserveSig] int U2(); [PreserveSig] int U3();
            [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr h);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }
        [ComImport, Guid("726778CD-F60A-4eda-82DE-E47610CD78AA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient2
        {
            [PreserveSig] int Initialize(int mode, int flags, long buffer, long period, ref Format f, IntPtr session);
            [PreserveSig] int GetBufferSize(out int n);
            [PreserveSig] int GetStreamLatency(out long t);
            [PreserveSig] int GetCurrentPadding(out int n);
            [PreserveSig] int U1(); [PreserveSig] int U2(); [PreserveSig] int U3();
            [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr h);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int IsOffloadCapable(int category, out int yes);
            [PreserveSig] int SetClientProperties(ref Properties p);
        }
        [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IRender { [PreserveSig] int GetBuffer(int n, out IntPtr p); [PreserveSig] int ReleaseBuffer(int n, int flags); }
        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICapture
        {
            [PreserveSig] int GetBuffer(out IntPtr p, out int n, out int flags, out long pos, out long qpc);
            [PreserveSig] int ReleaseBuffer(int n); [PreserveSig] int GetNextPacketSize(out int n);
        }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IManager { [PreserveSig] int U1(); [PreserveSig] int U2(); [PreserveSig] int GetSessionEnumerator(out ISessions s); }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessions { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
        [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISession
        {
            [PreserveSig] int GetState(out int s);
            [PreserveSig] int U1(); [PreserveSig] int U2(); [PreserveSig] int U3(); [PreserveSig] int U4(); [PreserveSig] int U5();
            [PreserveSig] int U6(); [PreserveSig] int U7(); [PreserveSig] int U8(); [PreserveSig] int U9(); [PreserveSig] int U10();
            [PreserveSig] int GetProcessId(out int pid);
        }
        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISimpleVolume
        {
            [PreserveSig] int SetMasterVolume(float v, ref Guid c); [PreserveSig] int GetMasterVolume(out float v);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid c); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }
    }

    // Turns the PC microphone off while sounds are being sent, so that the room does not get mixed
    // into them. What was turned off is written down first: if the program dies, the next run of it
    // turns the microphone back on. One that the user had muted stays muted.
    // Speakers does the same for what the user hears while a document arrives. Windows still hands the
    // sound to the loopback capture; where a driver does not, Sound notices and turns it back on.
    public static class Microphone
    {
        static readonly Off off = new Off(1);
        public static bool Silent() { return off.Silent(); }
        public static void Take(string file) { off.Take(file); }
        public static void GiveBack(string file) { off.GiveBack(file); }
    }
    public static class Speakers
    {
        static readonly Off off = new Off(0);
        public static bool Silent() { return off.Silent(); }
        public static void Take(string file) { off.Take(file); }
        public static void GiveBack(string file) { off.GiveBack(file); }
    }
    sealed class Off
    {
        readonly int flow; public Off(int flow) { this.flow = flow; }
        readonly object Lock = new object();
        List<string> Defaults()
        {
            var r = new List<string>(); var e = (Sound.IEnumerator)new Sound.Enumerator();
            for (int role = 0; role < 3; role++) { Sound.IDevice d; string id; if (e.GetDefaultAudioEndpoint(flow, role, out d) >= 0 && d.GetId(out id) >= 0 && !r.Contains(id)) r.Add(id); }
            return r;
        }
        static IVolume Of(string id)
        {
            Sound.IDevice d; object o; Guid g = typeof(IVolume).GUID;
            return ((Sound.IEnumerator)new Sound.Enumerator()).GetDevice(id, out d) >= 0 && d.Activate(ref g, 23, IntPtr.Zero, out o) >= 0 ? (IVolume)o : null;
        }
        static bool Muted(string id) { bool m; var v = Of(id); return v == null || v.GetMute(out m) < 0 || m; }
        static bool Set(string id, bool on) { Guid none = Guid.Empty; var v = Of(id); return v != null && v.SetMute(on, ref none) >= 0; }
        public bool Silent() { foreach (string id in Defaults()) if (!Muted(id)) return false; return true; }

        public void Take(string file)
        {
            lock (Lock)
            {
                // רשימה שנשארה מקודם (כיבוי או קריסה) לא פוטרת מהשתקה: ברירת המחדל אולי השתנתה או הוחזרה
                var mine = new List<string>(); foreach (string id in Defaults()) if (!Muted(id)) mine.Add(id);
                if (mine.Count == 0) return;
                var note = new List<string>(); if (File.Exists(file)) note.AddRange(File.ReadAllLines(file));
                note.RemoveAll(delegate(string id) { return id == "" || mine.Contains(id); }); note.AddRange(mine);
                File.WriteAllLines(file, note.ToArray()); foreach (string id in mine) Set(id, true);
            }
        }
        public void GiveBack(string file)
        {
            lock (Lock)
            {
                if (!File.Exists(file)) return;
                var left = new List<string>(); foreach (string id in File.ReadAllLines(file)) if (id != "" && !Set(id, false)) left.Add(id);
                if (left.Count == 0) File.Delete(file);     // one that is unplugged now waits for the next time
                else File.WriteAllLines(file, left.ToArray());
            }
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume
        {
            [PreserveSig] int U1(); [PreserveSig] int U2(); [PreserveSig] int U3(); [PreserveSig] int U4(); [PreserveSig] int U5(); [PreserveSig] int U6();
            [PreserveSig] int U7(); [PreserveSig] int U8(); [PreserveSig] int U9(); [PreserveSig] int U10(); [PreserveSig] int U11();
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid c);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }
    }

    public sealed class Wave : IDisposable
    {
        readonly FileStream f; int bytes; const int Limit = 8000 * 2 * 60 * 30;
        public Wave(string path)
        {
            f = File.Create(path);
            var w = new BinaryWriter(f);
            w.Write(0x46464952); w.Write(0); w.Write(0x45564157); w.Write(0x20746d66); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(Modem.Rate); w.Write(Modem.Rate * 2); w.Write((short)2); w.Write((short)16); w.Write(0x61746164); w.Write(0); w.Flush();
        }
        public void Add(short[] s, int n)
        {
            if (bytes > Limit) return;
            var b = new byte[n * 2]; Buffer.BlockCopy(s, 0, b, 0, b.Length); f.Write(b, 0, b.Length); bytes += b.Length;
        }
        public void Dispose()
        {
            f.Position = 4; f.Write(BitConverter.GetBytes(36 + bytes), 0, 4); f.Position = 40; f.Write(BitConverter.GetBytes(bytes), 0, 4); f.Dispose();
        }
        // Reads back 16-bit mono files written by this class.
        public static float[] Read(string path)
        {
            byte[] b = File.ReadAllBytes(path); var x = new float[(b.Length - 44) / 2];
            for (int i = 0; i < x.Length; i++) x[i] = BitConverter.ToInt16(b, 44 + 2 * i) / 32768f;
            return x;
        }
    }
}
