// Fax - שולח ומקבל מסמכים כצלילים בתוך שיחה פעילה. רץ לצד התוכנה הראשית, כמו HfpBridge.
// פקודות בשורות ב-stdin: listen, deaf, hush <on|off>, send <נתיב>, letter <נתיב>, test, stop, quit. אירועי JSON ב-stdout.
// listen מאזין רק לרמקול של המחשב. ערוץ הקול של הטלפון נפתח רק בזמן שליחה.
// Fax.exe [--folder <תיקייה>] [--rehearsal]    rehearsal: חזרה בלי טלפון, ברמקול ובעוצמה נמוכה
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using KolFax;

[assembly: AssemblyTitle("קול-פקס")]
[assembly: AssemblyProduct("קול-פקס")]
[assembly: AssemblyVersion("1.22.0.0")]

static class Fax
{
    static readonly object OutLock = new object(), State = new object(), Gate = new object();
    static StreamWriter Out;
    static readonly Link link = new Link { UnpackAside = true };
    static Sound sound;
    static bool rehearsal; static volatile bool hush = true; static volatile bool listening; static string folder, speakersId = ""; static int way, misses;
    static DateTime notBefore, nextLook;
    static int busy;                                // 0 פנוי, 1 שליחה, 2 הקלטה, 3 בדיקה
    static volatile bool noPhone, playing, canceled; static double seconds; static DateTime began;

    static string Esc(string s)
    {
        var b = new StringBuilder();
        foreach (char c in s ?? "")
            if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32) b.AppendFormat("\\u{0:x4}", (int)c); else b.Append(c);
        return b.ToString();
    }
    static void Emit(string ev, params object[] kv)
    {
        var b = new StringBuilder("{\"event\":\"" + ev + "\"");
        for (int i = 0; i + 1 < kv.Length; i += 2) b.Append(",\"" + kv[i] + "\":\"" + Esc(Convert.ToString(kv[i + 1], CultureInfo.InvariantCulture)) + "\"");
        lock (OutLock) try { Out.WriteLine(b.Append("}").ToString()); Out.Flush(); } catch (IOException) { }
    }
    static void Note(string s) { Emit("log", "text", s); }

    static int Main(string[] args)
    {
        Out = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        rehearsal = Array.IndexOf(args, "--rehearsal") >= 0; int at = Array.IndexOf(args, "--folder");
        folder = at >= 0 ? args[at + 1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "קול-פקס", "מסמכים שהתקבלו");
        if (rehearsal) { link.LocalEcho = -100000; hush = Array.IndexOf(args, "--hush") >= 0; }
        link.Log += Note;
        link.Progress += delegate(double f, bool sending) { Emit("progress", "part", f.ToString("0.000", CultureInfo.InvariantCulture), "dir", sending ? "out" : "in", "letter", link.Letters); };
        link.SendFinished += delegate(bool ok, string why) { Finish(ok, why); };
        link.FileReceived += Save;
        link.ProbeHeard += delegate(int p, int n, int of) { Emit("probe", "speed", p, "heard", n, "of", of); };
        link.LineHeard += KeepLine; ReadLine(); if (!rehearsal) Microphone.GiveBack(Mine("mic-muted.txt")); Speakers.GiveBack(Mine("speakers-muted.txt"));
        link.LetterCut += delegate(double f) { KeepLine(0); KeepTape(); Emit("cut", "part", f.ToString("0.000", CultureInfo.InvariantCulture)); };
        Emit("hello", "folder", folder);
        new Thread(Watch) { IsBackground = true }.Start();

        string text;
        while ((text = input.ReadLine()) != null && text != "quit")
        {
            int sp = text.IndexOf(' '); string cmd = sp < 0 ? text : text.Substring(0, sp), arg = sp < 0 ? "" : text.Substring(sp + 1);
            try { Run(cmd, arg); } catch (Exception e) { Emit("error", "cmd", cmd, "message", e.Message); }
        }
        Deaf(); Thread.Sleep(300);          // הקובץ האחרון נכתב ברקע
        return 0;
    }

    static void Run(string cmd, string arg)
    {
        switch (cmd)
        {
            case "listen": lock (State) { listening = true; notBefore = nextLook = DateTime.MinValue; } break;
            case "deaf": Deaf(); break;
            case "hush": hush = arg != "off"; break;
            case "send": Begin(1, arg); break;
            case "letter": Begin(2, arg); break;
            case "test": Begin(3, null); break;
            case "stop": canceled = true; lock (Gate) link.Stop(); Finish(false, "stopped"); break;
        }
    }

    // השיחה נגמרה. שום צליל לא נשאר בתור, כדי שלא יישמע בשיחה הבאה. מסמך שהתקבל בחלקו נשמר להמשך.
    static void Deaf()
    {
        Finish(false, "nocall");
        lock (State) { listening = false; Close(); lock (Gate) { if (link.Incomplete) { KeepLine(0); KeepTape(); } link.HangUp(); link.ClearTape(); } }
    }

    static void Begin(int kind, string path)
    {
        lock (State) if (!listening) { Emit("sent", "ok", false, "why", "nocall"); return; }
        if (Interlocked.CompareExchange(ref busy, kind, 0) != 0) { Emit("sent", "ok", false, "why", "busy"); return; }
        noPhone = playing = canceled = false;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                byte[] packed = null; long size = 0;
                if (kind != 3)
                {
                    size = new FileInfo(path).Length; if (size > 20 << 20) throw new ArgumentException("size");
                    packed = Link.PackBest(Path.GetFileName(path), ReadOpen(path));
                    if (packed.Length > Link.MaxBlob / 2) throw new ArgumentException("size");
                }
                lock (Gate)
                {
                    if (canceled || busy != kind) return;       // נעצר בזמן ההכנה
                    if (kind == 1) { link.SendPacked(packed); seconds = packed.Length * 8 / 1100.0; }
                    else if (kind == 2) { int speed = link.Partly(packed) ? 1 : link.LetterSpeed; Note("letter at p" + speed); seconds = link.QueueLetter(packed, speed); }
                    else { link.ResetProbe(); seconds = link.SendProbe(null, 3000); }
                    began = DateTime.Now; playing = true;
                }
                Emit("sending", "kind", kind == 1 ? "send" : kind == 2 ? "letter" : "test", "size", size, "packed", packed == null ? 0 : packed.Length, "seconds", (int)Math.Ceiling(seconds));
            }
            catch (ArgumentException) { Finish(false, "size"); }
            catch (Exception e) { Note("prepare: " + e.Message); Finish(false, "read"); }
        });
    }

    // גם מסמך שפתוח עכשיו ב-Word
    static byte[] ReadOpen(string path)
    {
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var m = new MemoryStream()) { f.CopyTo(m); return m.ToArray(); }
    }

    // נקרא גם מתוך האירועים של link, ולכן בלי לנעול כלום
    static void Finish(bool ok, string why)
    {
        int kind = Interlocked.Exchange(ref busy, 0); if (kind == 0) return;
        bool was = playing; playing = false;
        Emit("sent", "ok", ok, "why", why, "kind", kind == 1 ? "send" : kind == 2 ? "letter" : "test", "seconds", was ? (int)(DateTime.Now - began).TotalSeconds : 0);
    }

    // בזמן שמסמך מגיע הרמקול מושתק: הצלילים מיועדים לתוכנה, והיא שומעת אותם גם כך.
    // אם יש מחשב שבו ההשתקה חוסמת גם אותה, מחזירים מיד ולא משתיקים שוב.
    static bool hushed, hushFails; static float hushPeak; static DateTime hushedAt;
    static void Hush()
    {
        bool want; lock (Gate) want = hush && !hushFails && sound != null && link.Arriving;
        if (hushed && sound != null)
        {
            hushPeak = Math.Max(hushPeak, sound.PeakIn);
            if (want && hushPeak < 1e-5 && DateTime.Now - hushedAt > TimeSpan.FromSeconds(1.2)) { hushFails = true; want = false; Note("speakers off: nothing is heard, giving them back"); }
        }
        if (want == hushed) return;
        try
        {
            string file = Mine("speakers-muted.txt");
            if (want) { hushPeak = 0; hushedAt = DateTime.Now; Speakers.Take(file); } else Speakers.GiveBack(file);
            hushed = want; Note("speakers " + (want ? "off" : "on")); Emit("hush", "on", want);
        }
        catch (Exception e) { hushFails = true; Note("speakers: " + e.Message); }
    }

    static void Close() { if (sound != null) { Note(string.Format("closed, in={0} gaps={2} out={1}", sound.FramesIn, sound.FramesOut, sound.Gaps)); sound.Dispose(); sound = null; } Hush(); }
    static void Abort(string why)
    {
        Finish(false, why); lock (Gate) link.HangUp();
    }

    static SoundDevice Phone()
    {
        var p = Sound.PhoneInCall(); if (p == null) noPhone = true; return p;
    }

    // בלי מקלדת ועכבר המחשב נרדם באמצע מסמך, והבלוטוס מתנתק. כל עוד הקול של השיחה במחשב, נשארים ערים.
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    static void Watch()
    {
        bool awake = false;                         // הבקשה שייכת ל-thread הזה, ולכן רק הוא מבקש ומבטל
        while (true)
        {
            Thread.Sleep(200);
            if (awake != listening) { awake = listening; if (SetThreadExecutionState(awake ? 0x80000003 : 0x80000000) == 0) Note("stay awake: refused"); }
            try { lock (State) { Look(); Hush(); } } catch (Exception e) { Note("watch: " + e.Message); lock (State) notBefore = DateTime.Now.AddSeconds(2); }
        }
    }
    static void Look()
    {
        if (!listening) return;
        if (sound != null && sound.Failure != null)
        {
            bool sending = sound.Failure.StartsWith("play"); Note("sound failed: " + sound.Failure);
            if (sending) { way = (way + 1) % Sound.WayCount; Abort("sound"); }
            Close(); notBefore = DateTime.Now.AddSeconds(1);
        }
        if (noPhone) { noPhone = false; Abort("nosound"); }
        int kind = busy;
        if (playing && kind >= 2)
        {
            bool quiet; lock (Gate) quiet = link.Quiet;
            double t = (DateTime.Now - began).TotalSeconds;
            if (quiet) Finish(true, ""); else Emit("progress", "part", Math.Min(.99, t / seconds).ToString("0.000", CultureInfo.InvariantCulture), "dir", "out", "letter", true);
        }
        if (DateTime.Now < notBefore || DateTime.Now < nextLook) return;
        nextLook = DateTime.Now.AddMilliseconds(700);

        SoundDevice speakers = Sound.DefaultSpeakers();
        if (sound != null && (speakers == null || speakers.Id != speakersId)) { Note("speakers changed"); Close(); }
        if (sound == null && speakers != null)
        {
            speakersId = speakers.Id; Note("listening to " + speakers.Name);
            sound = new Sound(delegate { return rehearsal ? speakers : Phone(); }, speakers, link, Gate, rehearsal ? 0.02f : 1f) { Way = way, Log = Note, MicFile = Mine("mic-muted.txt") };
            sound.Start(); Emit("listening");
        }
        // בזמן שליחה: האם הטלפון לקח בחזרה את הקול
        SoundDevice phone = sound == null ? null : sound.Output;
        misses = phone != null && phone.IsPhone && !Sound.InUse(phone) ? misses + 1 : 0;
        if (misses >= 2) { misses = 0; Note("call sound gone while sending"); Abort("nosound"); Close(); }
    }

    // הקליטה נקטעה: שומרים את הצלילים שנשמעו, קובץ אחד בכל פעם, כדי שאפשר יהיה לבדוק למה. נמחק כשמסמך מגיע שלם.
    static string TapePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), rehearsal ? "Temp" : "KolFax", "fax-heard.wav"); } }
    static void KeepTape()
    {
        short[] s = link.Tape();
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { lock (TapeLock) using (var w = new Wave(TapePath)) w.Add(s, s.Length); Note("kept what was heard, " + s.Length / Modem.Rate + "s"); }
            catch (Exception e) { Note("tape: " + e.Message); }
        });
    }
    static string Mine(string name) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), rehearsal ? "Temp" : "KolFax", name); }

    // כמה נקי היה הקו כשנשמע לאחרונה. לפי זה נבחרת המהירות של "השמע למקליט", שבו אין מי שיענה. תקף ל-6 שעות.
    static void KeepLine(double snr)
    {
        link.LineSnr = snr;
        try { File.WriteAllText(Mine("line.txt"), snr.ToString("0.0", CultureInfo.InvariantCulture)); } catch (Exception e) { Note("line: " + e.Message); }
    }
    static void ReadLine()
    {
        try
        {
            string f = Mine("line.txt"); double v;
            if (!rehearsal && File.Exists(f) && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < TimeSpan.FromHours(6) && double.TryParse(File.ReadAllText(f), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) link.LineSnr = v;
        }
        catch (Exception e) { Note("line: " + e.Message); }
    }
    static readonly object TapeLock = new object();

    static void Save(string name, byte[] data)
    {
        lock (Gate) link.ClearTape();
        try { lock (TapeLock) File.Delete(TapePath); } catch (Exception) { }
        try
        {
            name = Path.GetFileName(name.Replace('/', '\\').Replace(':', '_'));
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim(' ', '.'); if (name == "") name = "מסמך";
            Directory.CreateDirectory(folder); string path = Path.Combine(folder, name);
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, Path.GetFileNameWithoutExtension(name) + " (" + i + ")" + Path.GetExtension(name));
            File.WriteAllBytes(path, data); Emit("received", "path", path, "size", data.Length);
        }
        catch (Exception e) { Emit("error", "cmd", "save", "message", e.Message); }
    }
}
