// מוזיקת המתנה: מנגן למיקרופון מדומה (VB-CABLE) במקום המיקרופון האמיתי.
// Voice.exe hold <מנגינה.wav> <קובץ מצב>    בקלט: resume מחזיר את המיקרופון, stop או סגירת הקלט מסיימים
// Voice.exe cable                           קוד יציאה 0 כשהרכיב מותקן, 4 כשלא
// Voice.exe keep <קובץ מצב>                 שומר מה ברירת המחדל, לפני התקנת הרכיב
// Voice.exe restore <קובץ מצב>              מחזיר את מה שנשמר, גם אחרי כיבוי פתאומי באמצע המתנה
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDeviceList { void GetCount(out int n); void Item(int i, out IDevice d); }

[StructLayout(LayoutKind.Sequential)] struct Key { public Guid Id; public int Pid; }
[StructLayout(LayoutKind.Sequential)] struct Value { public short Type; public short A, B, C; public IntPtr Data, Data2; }

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IProps { void GetCount(out int n); void GetAt(int i, out Key k); void GetValue(ref Key k, out Value v); }

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IRender { void GetBuffer(uint frames, out IntPtr data); void ReleaseBuffer(uint frames, uint flags); }

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IVolume
{
    void A1(); void A2(); void A3(); void A4(); void A5(); void A6(); void A7(); void A8(); void A9(); void A10(); void A11();
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool on, IntPtr context);
    void GetMute([MarshalAs(UnmanagedType.Bool)] out bool on);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISessions { void A1(); void A2(); void GetSessionEnumerator(out ISessionList list); }
[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISessionList { void GetCount(out int n); void GetSession(int i, out ISession s); }
[ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISession { void GetState(out int state); }

// הדרך היחידה להחליף ברירת מחדל של קול ב-Windows. קיימת מ-Windows 7, אבל לא מתועדת
[ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfig { }
[ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPolicyConfig
{
    void A1(); void A2(); void A3(); void A4(); void A5(); void A6(); void A7(); void A8(); void A9(); void A10();
    void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
}

static class Hold
{
    const string Cable = "VB-Audio Virtual Cable";
    const int Rate = Recorder.Rate;
    static readonly IDevices all = (IDevices)new DeviceEnumerator();

    static string Read(IDevice d, string id, int pid)
    {
        IntPtr p; d.OpenPropertyStore(0, out p);
        var props = (IProps)Marshal.GetObjectForIUnknown(p); Marshal.Release(p);
        var k = new Key { Id = new Guid(id), Pid = pid }; Value v;
        props.GetValue(ref k, out v);
        return v.Type == 31 ? Marshal.PtrToStringUni(v.Data) ?? "" : "";
    }

    static string Id(IDevice d) { string id; d.GetId(out id); return id; }

    // flow: 0 הצד שמנגנים אליו, 1 הצד שנראה כמו מיקרופון
    static List<IDevice> List(int flow)
    {
        IntPtr p; int n; var found = new List<IDevice>();
        all.EnumAudioEndpoints(flow, 1, out p);
        var list = (IDeviceList)Marshal.GetObjectForIUnknown(p); Marshal.Release(p);
        list.GetCount(out n);
        for (int i = 0; i < n; i++) { IDevice d; list.Item(i, out d); found.Add(d); }
        return found;
    }

    static IDevice Find(int flow)
    {
        var mine = List(flow).Where(d => Read(d, "026e516e-b814-414b-83cd-856d6fef4822", 2).StartsWith(Cable)).ToList();
        // יש גם כניסה של 16 ערוצים; הרגילה עדיפה
        return mine.FirstOrDefault(d => Read(d, "a45c254e-df1c-4efd-8020-67d146a850e0", 2).StartsWith(flow == 0 ? "CABLE Input" : "CABLE Output")) ?? mine.FirstOrDefault();
    }

    static string Default(int flow, int role)
    {
        try { IDevice d; all.GetDefaultAudioEndpoint(flow, role, out d); return Id(d); } catch (Exception) { return ""; }
    }

    static void SetDefault(string id, int role) { ((IPolicyConfig)new PolicyConfig()).SetDefaultEndpoint(id, role); }

    static T Open<T>(IDevice d)
    {
        object o; Guid g = typeof(T).GUID;
        d.Activate(ref g, 23, IntPtr.Zero, out o);
        return (T)o;
    }

    static IDevice Device(string id) { IDevice d; all.GetDevice(id, out d); return d; }

    public static int HasCable() { return Find(0) != null && Find(1) != null ? 0 : 4; }

    class Sound : ISound
    {
        public string Default(int flow, int role) { return Hold.Default(flow, role); }
        public void SetDefault(string id, int role) { Hold.SetDefault(id, role); }
        public bool Muted(string id) { bool on; Open<IVolume>(Device(id)).GetMute(out on); return on; }
        public void Mute(string id, bool on) { Open<IVolume>(Device(id)).SetMute(on, IntPtr.Zero); }
        public bool Here(string id) { return List(0).Concat(List(1)).Any(d => Id(d) == id); }
        public string Other(int flow, string not) { return List(flow).Select(Id).FirstOrDefault(id => id != not) ?? ""; }
    }

    static MicGuard Guard(string file, IDevice into, IDevice mouth)
    {
        return new MicGuard(new Sound(), file, into == null ? "" : Id(into), mouth == null ? "" : Id(mouth));
    }

    static bool Return(MicGuard g)
    {
        bool ok = g.GiveBack();
        foreach (string p in g.Problems) Console.Error.WriteLine(p);
        return ok;
    }

    public static int Keep(string file) { Guard(file, Find(0), Find(1)).Keep(); return 0; }
    public static int Restore(string file) { return Return(Guard(file, Find(0), Find(1))) ? 0 : 4; }

    // מוציא את הדגימות מקובץ WAV של 16000, ערוץ אחד, 16 סיביות
    static short[] Load(string path)
    {
        var b = File.ReadAllBytes(path);
        for (int i = 12; i + 8 <= b.Length; )
        {
            int size = Math.Min(BitConverter.ToInt32(b, i + 4), b.Length - i - 8);
            if (size < 0) break;
            string name = System.Text.Encoding.ASCII.GetString(b, i, 4);
            if (name == "fmt " && (BitConverter.ToInt32(b, i + 12) != Rate || b[i + 10] != 1 || b[i + 22] != 16)) break;
            if (name == "data" && size > Rate) { var s = new short[size / 2]; Buffer.BlockCopy(b, i + 8, s, 0, s.Length * 2); return s; }
            i += 8 + size + (size & 1);
        }
        throw new Exception("bad tune");
    }

    static int Listeners(IDevice d)
    {
        try
        {
            ISessionList l; int n, state, open = 0;
            Open<ISessions>(d).GetSessionEnumerator(out l);
            l.GetCount(out n);
            for (int i = 0; i < n; i++) { ISession s; l.GetSession(i, out s); s.GetState(out state); if (state == 1) open++; }
            return open;
        }
        catch (Exception) { return -1; }
    }

    static void Say(string s) { Console.Out.WriteLine(s); Console.Out.Flush(); }

    // משמיע קובץ פעם אחת לצד השני. בקלט: pause, go, back, ahead, stop. בסוף הקובץ המיקרופון חוזר לבד,
    // והתהליך ממשיך להעביר אותו עד stop, למקרה ש-Windows נשאר להקשיב לרכיב עד סוף השיחה
    public static int Play(string tune, string file)
    {
        IDevice into = Find(0), mouth = Find(1);
        if (into == null || mouth == null) return 4;
        var sound = Load(tune);
        var guard = Guard(file, into, mouth);
        Return(guard);
        string real = guard.Real();

        var client = Open<IClient>(into);
        var f = new WaveFormat { Tag = 1, Channels = 1, Rate = Rate, Bytes = Rate * 2, Align = 2, Bits = 16 };
        client.Initialize(0, 0x88000000u, 1000000, 0, ref f, IntPtr.Zero);
        object o; Guid g = typeof(IRender).GUID; client.GetService(ref g, out o);
        var render = (IRender)o;

        var words = new Queue<string>();
        bool closed = false;
        new Thread(() =>
        {
            string line;
            while ((line = Console.In.ReadLine()) != null && line != "stop") lock (words) words.Enqueue(line);
            closed = true;
        }) { IsBackground = true }.Start();

        bool back = false, paused = false;
        try
        {
            guard.Take();
            client.Start();
            Say("ready");
            Recorder.Source mic = null;
            long at = 0, turns = 0;
            while (!closed)
            {
                lock (words)
                    while (words.Count > 0)
                    {
                        string w = words.Dequeue();
                        if (w == "pause") paused = true;
                        else if (w == "go") paused = false;
                        else if (w == "back") at = Math.Max(0, at - Rate * 10);
                        else if (w == "ahead") at = Math.Min(sound.Length, at + Rate * 10);
                    }
                if (!back && at >= sound.Length)
                {
                    back = true;
                    Return(guard);
                    if (real != "") try { mic = new Recorder.Source(Device(real), false); } catch (Exception ex) { Console.Error.WriteLine("mic: " + ex.Message); }
                    Say("back");
                }
                if (mic != null) { mic.Pull(); mic.Trim(Rate / 12); }
                uint queued; client.GetCurrentPadding(out queued);
                int room = Rate / 20 - (int)queued;
                if (room > 0)
                {
                    var buf = new short[room];
                    for (int i = 0; i < room; i++)
                        buf[i] = back ? (mic == null ? (short)0 : (short)mic.Next()) : paused || at >= sound.Length ? (short)0 : sound[at++];
                    IntPtr p; render.GetBuffer((uint)room, out p);
                    Marshal.Copy(buf, 0, p, room);
                    render.ReleaseBuffer((uint)room, 0);
                }
                turns++;
                if (turns == 150 && !back && Listeners(mouth) == 0) { Say("deaf"); break; }       // השיחה לא עברה לרכיב, ואין טעם להמשיך
                if (!back && turns % 25 == 0) Say("pos " + at / Rate + " " + sound.Length / Rate);
                Thread.Sleep(10);
            }
            if (mic != null) mic.Stop();
            client.Stop();
        }
        finally { Return(guard); }
        return 0;
    }

    public static int Run(string tune, string file)
    {
        IDevice into = Find(0), mouth = Find(1);
        if (into == null || mouth == null) return 4;
        var music = Load(tune);
        var guard = Guard(file, into, mouth);
        Return(guard);                      // שאריות מהפעם הקודמת
        string real = guard.Real();

        var client = Open<IClient>(into);
        var f = new WaveFormat { Tag = 1, Channels = 1, Rate = Rate, Bytes = Rate * 2, Align = 2, Bits = 16 };
        client.Initialize(0, 0x88000000u, 1000000, 0, ref f, IntPtr.Zero);
        object o; Guid g = typeof(IRender).GUID; client.GetService(ref g, out o);
        var render = (IRender)o;

        string word = "";
        new Thread(() =>
        {
            string line;
            while ((line = Console.In.ReadLine()) != null && line != "stop") word = line;
            word = "stop";
        }) { IsBackground = true }.Start();

        bool back = false;
        try
        {
            guard.Take();
            client.Start();
            Say("ready");
            Recorder.Source mic = null;
            long at = 0, turns = 0;
            while (word != "stop")
            {
                if (word == "resume" && !back)
                {
                    back = true;
                    Return(guard);
                    // אם Windows ממשיך להקשיב לרכיב עד סוף השיחה, המיקרופון עובר דרכו
                    if (real != "") try { mic = new Recorder.Source(Device(real), false); } catch (Exception ex) { Console.Error.WriteLine("mic: " + ex.Message); }
                    Say("back");
                }
                if (mic != null) { mic.Pull(); mic.Trim(Rate / 12); }
                uint queued; client.GetCurrentPadding(out queued);
                int room = Rate / 20 - (int)queued;
                if (room > 0)
                {
                    var buf = new short[room];
                    for (int i = 0; i < room; i++) buf[i] = back ? (mic == null ? (short)0 : (short)mic.Next()) : music[at++ % music.Length];
                    IntPtr p; render.GetBuffer((uint)room, out p);
                    Marshal.Copy(buf, 0, p, room);
                    render.ReleaseBuffer((uint)room, 0);
                }
                if (++turns % 200 == 0 && turns <= 1000) Say("listeners " + Listeners(mouth) + (back ? " after" : ""));     // ליומן: האם השיחה מקשיבה לרכיב
                Thread.Sleep(10);
            }
            if (mic != null) mic.Stop();
            client.Stop();
        }
        finally { Return(guard); }
        return 0;
    }
}
