// שכבת הטלפון: דיבורית מלאה דרך Windows (HfpBridge), וגיבוי של חיוג בלבד ב-AT.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace FaksKol.App
{
    public sealed class Device : IEquatable<Device>
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool Equals(Device other) { return other != null && Id == other.Id && Name == other.Name; }
        public override bool Equals(object obj) { return Equals(obj as Device); }
        public override int GetHashCode() { return (Id ?? "").GetHashCode() * 31 + (Name ?? "").GetHashCode(); }
    }

    public static class PhoneText
    {
        public static readonly Dictionary<string, string> Reasons = new Dictionary<string, string>
        {
            { "WindowsBug", "בגרסת Windows הזו יש תקלה ידועה בשיחות בלוטוס. "
                            + "התקן את עדכון KB5143899 או חדש ממנו דרך Windows Update (גם תחת 'עדכונים אופציונליים'), "
                            + "הפעל מחדש את המחשב ונסה שוב." },
            { "DeniedBySystem", "Windows סירב לתת לתוכנה הרשאת דיבורית. ודא שההכנה החד-פעמית "
                                + "הושלמה, ושהטלפון לא מחובר דרך 'קישור לטלפון'." },
            { "DeniedByUser", "הגישה לשיחות נחסמה בהגדרות הפרטיות של Windows." },
            { "PrivacyPhoneCalls", "ההרשאה \"שיחות טלפון\" חסומה ב-Windows. לחץ על \"פתח הרשאות\", "
                                   + "הפעל שם את כל המתגים, ואז לחץ \"נסה שוב\"." },
            { "NotRegistered", "Windows לא רשם את התוכנה כדיבורית. בדוק שהמתגים ב\"פתח הרשאות\" "
                               + "פעילים ושכל עדכוני Windows מותקנים. אם כן, מחק את הטלפון מרשימת הבלוטוס, צמד מחדש ונסה שוב." },
            { "Timeout", "Windows לא ענה בזמן. כבה והדלק את הבלוטוס בטלפון ונסה שוב." },
            { "NoLine", "הטלפון לא פתח קו שיחה. ודא שהבלוטוס בו פועל ושהוא לא מחובר לדיבורית אחרת." },
            { "NoCalls", "הטלפון מצומד למחשב, אבל לא התחבר לשיחות. נסה לפי הסדר:\n"
                         + "1. נתק מהטלפון אוזנייה או דיבורית רכב, אם יש.\n"
                         + "2. מחק את הצימוד, גם במחשב וגם בטלפון.\n"
                         + "3. הפעל מחדש את המחשב.\n"
                         + "4. צמד שוב, ואשר בטלפון כל בקשה שמופיעה." },
            { "NoDevice", "הטלפון לא נמצא. סרוק שוב." },
            { "NoBridge", "רכיב הדיבורית HfpBridge.exe חסר או לא נפתח." },
            { "Closed", "רכיב הדיבורית נסגר באמצע. נסה שוב." },
        };

        // פקודות שהמשתמש ביקש ולא הצליחו
        public static readonly Dictionary<string, string> Failed = new Dictionary<string, string>
        {
            { "dial", "החיוג לא הצליח. נסה שוב." },
            { "dialmore", "החיוג לשיחה הנוספת לא הצליח. השיחה הראשונה נשארה." },
            { "answer", "המענה מהמחשב לא הצליח. אפשר לענות בטלפון עצמו." },
            { "reject", "דחיית השיחה לא הצליחה. נסה שוב." },
            { "park", "המענה בהמתנה לא הצליח. אפשר לענות כרגיל." },
            { "resume", "החזרה לשיחה לא הצליחה. נסה שוב, או חזור בטלפון עצמו." },
            { "end", "ניתוק השיחה לא הצליח. נסה שוב." },
            { "mute", "ההשתקה לא הצליחה, והמיקרופון עדיין פתוח!" },
            { "unmute", "המיקרופון עדיין מושתק. נסה שוב." },
            { "second", "המעבר לשיחה השנייה לא הצליח. אפשר לעשות זאת בטלפון עצמו." },
            { "rejectsecond", "דחיית השיחה לא הצליחה. נסה שוב." },
            { "dtmf", "ההקשה לא עברה לשיחה. נסה שוב." },
            { "topc", "הקול לא עבר למחשב. נסה שוב." },
            { "tophone", "הקול לא עבר לטלפון. נסה שוב." },
        };

        /// <summary>כתובת הטלפון מתוך מזהה ההתקן: ...&amp;AABBCCDDEEFF_C00000000#...</summary>
        public static string MacFromId(string id)
        {
            var m = Regex.Match(id ?? "", "([0-9A-Fa-f]{12})_C[0-9A-Fa-f]+");
            if (!m.Success) return "";
            string hex = m.Groups[1].Value.ToUpperInvariant();
            return string.Join(":", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
        }

        public static string CleanNumber(string n) { return Contacts.Clean(n); }

        /// <summary>מספר הטלפון מתוך טקסט שהועתק, גם עם מקפים, רווחים או מילים מסביב. ריק כשאין.</summary>
        public static string FindNumber(string text)
        {
            text = text ?? "";
            if (text.Length > 5000) text = text.Substring(0, 5000);
            text = Regex.Replace(text, @"[\u200e\u200f\u202a-\u202e\u2066-\u2069]", "").Replace('\u00a0', ' ');
            text = Regex.Replace(text, @"(\+\d{1,3}[ -]*)\(0\)", "$1");
            var found = new List<string>();
            foreach (Match run in Regex.Matches(text, @"[+*#]?\d[\d*# .()\-\u2010-\u2015\u05be]*(?:[pPwW,;]+(?!0\d{8})[\d*#]+)*"))
            {
                string num = CleanNumber(run.Value);
                if (num.Split(',')[0].Length > 15)      // כמה מספרים ברצף, עם רווח ביניהם
                {
                    num = "";
                    foreach (var part in run.Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                    {
                        num += CleanNumber(part);
                        if (num.Length >= 9) break;
                    }
                }
                found.Add(num);
            }
            string good = found.FirstOrDefault(n => n.Length >= 7);
            if (good != null) return good;
            string longest = "";
            foreach (var n in found) if (n.Length > longest.Length) longest = n;
            return longest;
        }
    }

    // מדבר עם HfpBridge.exe. הקול עצמו עובר דרך Windows.
    sealed class WindowsHandsFree
    {
        sealed class Bridge
        {
            public LineProcess Process;
            public volatile bool GivenUp;
        }

        readonly string _name;
        readonly Action<Map> _onEvent;
        readonly Func<string[]> _command;
        public volatile bool Quiet;         // חיפוש ברקע
        readonly HashSet<string> _seen = new HashSet<string>();
        Bridge _bridge;
        readonly object _lock = new object();

        public WindowsHandsFree(Action<Map> onEvent, Func<string[]> command, string name)
        {
            _onEvent = onEvent;
            _command = command;
            _name = name;
        }

        // בחיפוש ברקע אותן שורות חוזרות כל כמה שניות, אז כל אחת נרשמת פעם אחת בלבד
        void Note(string text, bool repeats)
        {
            lock (_seen)
            {
                if (!Quiet) _seen.Clear();
                else if (repeats && !_seen.Add(text)) return;
            }
            Log.Info("{0} {1}", _name, text);
        }

        static bool Alive(Bridge b)
        {
            try { return b != null && b.Process.Running; }
            catch (InvalidOperationException) { return false; }
        }

        public bool Send(string line)
        {
            bool failed = false, ok = false;
            lock (_lock)
            {
                if (!Alive(_bridge))
                {
                    try
                    {
                        var command = _command();
                        var process = new LineProcess(command[0], command.Skip(1).ToArray());
                        process.DropErrors();
                        var bridge = _bridge = new Bridge { Process = process };
                        new Thread(() => Read(bridge)) { IsBackground = true }.Start();
                    }
                    catch (Exception e)
                    {
                        Log.Error("bridge start failed: {0}", e.Message);
                        failed = true;
                    }
                }
                if (!failed)
                {
                    ok = _bridge.Process.Send(line);
                    if (!ok) Log.Error("bridge write failed: {0}", _name);
                }
            }
            if (failed)                 // מחוץ למנעול, כדי שלא ייווצר קיפאון
            {
                _onEvent(new Map { { "event", "start_failed" } });
                return false;
            }
            if (!ok) return false;
            string cmd = line.Split(' ')[0];
            Note(">> " + cmd, cmd == "connect1" || cmd == "list");
            return true;
        }

        void Read(Bridge bridge)
        {
            try
            {
                foreach (var raw in bridge.Process.Lines())
                {
                    var msg = Json.ParseObject(raw);
                    if (msg == null)
                    {
                        Log.Warn("bridge: bad line {0}", raw);
                        continue;
                    }
                    string ev = Json.Str(msg, "event");
                    string shown = raw.Trim();
                    if (msg.ContainsKey("data"))
                    {
                        var short_ = new Map(msg);
                        short_["data"] = Json.Str(msg, "data").Length;
                        shown = Json.Write(short_);
                    }
                    Note("<< " + shown, ev == "hello" || ev == "step" || ev == "attempt" || ev == "connect_failed"
                                        || ev == "device" || ev == "list_done" || ev == "error");
                    try { _onEvent(msg); }
                    catch (Exception e) { Log.Error("bridge event {0}: {1}", ev, e); }
                }
                Note("exited: " + bridge.Process.WaitExit(), true);
            }
            catch (System.IO.IOException e) { Log.Warn("bridge read: {0}", e.Message); }
            catch (InvalidOperationException e) { Log.Warn("bridge read: {0}", e.Message); }
            Bridge now;
            lock (_lock) now = _bridge;
            // closed: סגרנו בכוונה, או שכבר פועל תהליך חדש במקומו
            _onEvent(new Map
            {
                { "event", "bridge_exit" },
                { "closed", bridge != now || bridge.GivenUp },
                { "replaced", now != null && now != bridge }
            });
        }

        public bool Running
        {
            get { lock (_lock) return Alive(_bridge); }
        }

        public void Close()
        {
            Bridge b;
            lock (_lock)
            {
                b = _bridge;
                _bridge = null;
            }
            if (!Alive(b)) return;
            try { b.Process.Quit("quit", 5); }
            catch (InvalidOperationException) { b.Process.Kill(); }
            catch (System.IO.IOException) { b.Process.Kill(); }
        }

        /// <summary>סוגר בכוח תהליך שנתקע.</summary>
        public void Kill()
        {
            Bridge b;
            lock (_lock) b = _bridge;
            if (!Alive(b)) return;
            b.GivenUp = true;
            b.Process.Kill();
            try { b.Process.WaitExit(3000); }
            catch (InvalidOperationException) { }
        }
    }

    // כתובת בלוטוס לשקע RFCOMM (SOCKADDR_BTH)
    sealed class BluetoothEndPoint : EndPoint
    {
        const int Size = 30;
        readonly ulong _address;
        readonly int _channel;

        public BluetoothEndPoint(ulong address, int channel)
        {
            _address = address;
            _channel = channel;
        }

        public override AddressFamily AddressFamily { get { return (AddressFamily)32; } }

        public override SocketAddress Serialize()
        {
            var a = new SocketAddress(AddressFamily, Size);
            for (int i = 2; i < Size; i++) a[i] = 0;
            for (int i = 0; i < 8; i++) a[2 + i] = (byte)(_address >> (8 * i));
            for (int i = 0; i < 4; i++) a[26 + i] = (byte)(_channel >> (8 * i));
            return a;
        }

        public override EndPoint Create(SocketAddress socketAddress) { return this; }
    }

    // גיבוי: חיוג/מענה/ניתוק בפקודות AT. אין בו קול במחשב, ואי אפשר שיהיה.
    sealed class AtDialer
    {
        readonly Action<Map> _onEvent;
        readonly object _lock = new object();
        Socket _sock;
        readonly ManualResetEvent _ok = new ManualResetEvent(false);
        Dictionary<int, string> _ind = new Dictionary<int, string>();
        readonly Dictionary<string, int> _values = new Dictionary<string, int>();
        public volatile string Number = "";
        volatile ManualResetEvent _cancel = new ManualResetEvent(false);

        public AtDialer(Action<Map> onEvent) { _onEvent = onEvent; }

        // שקע בלוטוס עלול להיתקע, לכן ההתחברות נעשית ב-thread נפרד ומחכים לו עם זמן מוגבל
        static Socket Open(ulong address, int channel, int ms)
        {
            var s = new Socket((AddressFamily)32, SocketType.Stream, (ProtocolType)3);
            Exception error = null;
            var t = new Thread(() =>
            {
                try { s.Connect(new BluetoothEndPoint(address, channel)); }
                catch (Exception e) { error = e; }
            }) { IsBackground = true };
            t.Start();
            if (!t.Join(ms))
            {
                Proc.Background(s.Close);
                throw new SocketException((int)SocketError.TimedOut);
            }
            if (error != null)
            {
                s.Close();
                var socket = error as SocketException;
                if (socket != null) throw new SocketException(socket.ErrorCode);
                throw new System.IO.IOException(error.Message);
            }
            return s;
        }

        public bool Connect(string addr, Action<int> progress, int seconds = 40)
        {
            Close();
            double end = Clock.Now + seconds;
            int down = 0;
            var cancel = _cancel = new ManualResetEvent(false);
            ulong address = Convert.ToUInt64(addr.Replace(":", ""), 16);
            // קודם הערוצים הנפוצים; ערוץ נחשב תקין רק אם הוא עונה כשער שמע של HFP
            for (int ch = 1; ch < 31; ch++)
            {
                if (cancel.WaitOne(0) || Clock.Now > end) break;
                progress(ch);
                Log.Info("dial-only: channel {0}", ch);
                Socket s = null;
                try
                {
                    int ms = ch == 1 ? 8000 : 4000;
                    s = Open(address, ch, ms);
                    s.SendTimeout = s.ReceiveTimeout = ms;
                    s.Send(Encoding.ASCII.GetBytes("AT+BRSF=16\r"));
                    var buf = new byte[1024];
                    int n = s.Receive(buf);
                    if (Encoding.ASCII.GetString(buf, 0, n).IndexOf("+BRSF", StringComparison.Ordinal) < 0)
                        throw new System.IO.IOException("not an HFP channel");
                }
                catch (Exception e)
                {
                    if (!(e is SocketException || e is System.IO.IOException || e is ObjectDisposedException)) throw;
                    Log.Info("channel {0}: {1}", ch, e.Message);
                    if (s != null) s.Close();
                    var socket = e as SocketException;
                    if (socket != null && socket.ErrorCode == 10064 && ++down == 2) break;     // הטלפון לא עונה בכלל
                    continue;
                }
                if (cancel.WaitOne(0))
                {
                    s.Close();
                    break;
                }
                s.ReceiveTimeout = 0;
                lock (_lock) _sock = s;
                var reading = s;
                new Thread(() => Read(reading)) { IsBackground = true }.Start();
                foreach (var cmd in new[] { "AT+CIND=?", "AT+CIND?", "AT+CMER=3,0,0,1", "AT+CLIP=1" }) Send(cmd);
                return true;
            }
            return false;
        }

        public bool Send(string cmd)
        {
            Socket s;
            lock (_lock) s = _sock;
            if (s == null) return false;
            _ok.Reset();
            try { s.Send(Encoding.ASCII.GetBytes(cmd + "\r")); }
            catch (SocketException e) { Log.Warn("AT send failed: {0}", e.Message); return false; }
            catch (ObjectDisposedException e) { Log.Warn("AT send failed: {0}", e.Message); return false; }
            _ok.WaitOne(3000);
            return true;
        }

        void Read(Socket s)
        {
            string buf = "";
            var data = new byte[1024];
            var chars = new char[2048];
            var decoder = Encoding.UTF8.GetDecoder();
            while (true)
            {
                int n;
                try { n = s.Receive(data); }
                catch (SocketException) { break; }
                catch (ObjectDisposedException) { break; }
                if (n == 0) break;
                buf += new string(chars, 0, decoder.GetChars(data, 0, n, chars, 0));
                var lines = Regex.Split(buf, @"[\r\n]+");
                buf = lines[lines.Length - 1];
                for (int i = 0; i < lines.Length - 1; i++)
                    if (lines[i].Trim().Length > 0)
                    {
                        try { Parse(lines[i].Trim()); }
                        catch (Exception e) { Log.Error("AT line: {0}", e); }
                    }
            }
            bool mine;
            lock (_lock)
            {
                mine = _sock == s;
                if (mine) _sock = null;
            }
            if (mine) _onEvent(new Map { { "event", "disconnected" } });
        }

        void Call(string status)
        {
            _onEvent(new Map { { "event", "call" }, { "status", status }, { "number", Number }, { "audio", "RemoteDevice" } });
        }

        int Value(string name)
        {
            int v;
            return _values.TryGetValue(name, out v) ? v : 0;
        }

        void Parse(string line)
        {
            Match m;
            if (line == "OK" || line == "ERROR" || line.StartsWith("+CME ERROR", StringComparison.Ordinal)) _ok.Set();
            else if (line.StartsWith("+CIND:", StringComparison.Ordinal) && line.Contains("("))
            {
                var names = Regex.Matches(line, "\"([^\"]+)\"\\s*,\\s*\\(");
                var ind = new Dictionary<int, string>();
                for (int i = 0; i < names.Count; i++) ind[i + 1] = names[i].Groups[1].Value.ToLowerInvariant();
                _ind = ind;
            }
            else if (line.StartsWith("+CIND:", StringComparison.Ordinal))
            {
                var values = Regex.Matches(line.Substring(6), @"\d+");
                for (int i = 0; i < values.Count; i++)
                {
                    string name;
                    int v;
                    if (_ind.TryGetValue(i + 1, out name) && int.TryParse(values[i].Value, out v)) _values[name] = v;
                }
            }
            else if (line == "RING") Call("Incoming");
            else if ((m = Regex.Match(line, "^\\+CLIP:\\s*\"([^\"]*)\"")).Success)
            {
                Number = m.Groups[1].Value;
                Call("Incoming");
            }
            else if ((m = Regex.Match(line, @"^\+CIEV:\s*(\d+)\s*,\s*(\d+)")).Success)
            {
                int index, val;
                if (int.TryParse(m.Groups[1].Value, out index) && int.TryParse(m.Groups[2].Value, out val))
                {
                    string name;
                    if (_ind.TryGetValue(index, out name))
                    {
                        _values[name] = val;
                        if (name == "call") Call(val != 0 ? "Talking" : "Ended");
                        else if (name == "callsetup")
                        {
                            if (val == 2 || val == 3) Call("Dialing");
                            else if (val == 0 && Value("call") == 0) Call("Ended");
                        }
                    }
                }
            }
            if (line.StartsWith("+CIEV", StringComparison.Ordinal) && Value("call") == 0 && Value("callsetup") == 0) Number = "";
        }

        public void Close()
        {
            _cancel.Set();
            Socket s;
            lock (_lock)
            {
                s = _sock;
                _sock = null;
            }
            if (s != null) s.Close();
        }
    }

    // מה שהממשק משתמש בו. emit נקרא מכל thread ורק מוסיף לתור.
    public class Phone
    {
        const int DialWait = 20;                // שניות
        const double PauseLength = 2;           // כמה נמשכת כל השהיה במספר
        const double Never = -1e9;

        sealed class Flip
        {
            public Map A, B;
            public double At;
        }

        readonly Action<string, object> _emit;
        readonly object _gate = new object();
        readonly WindowsHandsFree _win, _side;
        readonly AtDialer _at;
        List<Device> _found = new List<Device>();
        volatile Device _target;
        volatile string _sideCmd = "";          // קריאה שמחכים לתשובה עליה
        volatile string _pending = "";          // "list" / "connect" כשמחכים לתשובה
        volatile string _repair = "";           // "closing" / "connecting" בזמן רענון הקו
        double _repaired = Never, _began = Never, _ended = Never, _switchAt = Never;
        bool _routed, _hung;
        double _keyAt = Never, _dialing = Never;    // _dialing: חיוג שנשלח ו-Windows עוד לא ענה עליו
        readonly List<string> _keys = new List<string>();
        bool _keysOn;
        string _after = "";                     // מה שאחרי ההשהיה במספר שחויג, עד שעונים
        bool _afterArmed;
        volatile bool _silent;                  // הטלפון מחליף בין שיחות בלי להודיע ל-Windows

        // ── מי נמצא בכל שיחה ──
        // Windows מזהה כל שיחה במספר משלו (id). יש טלפון שמחליף בין השיחות ולא מודיע, ואז Windows ממשיך לחשוב
        // שהקודמת פעילה. לכן אחרי החלפה כזאת מחליפים כאן בין השמות של שתי השיחות, והתצוגה נשארת נכונה גם אחרי ניתוק.
        Dictionary<string, KeyValuePair<object, string>> _names;     // id של Windows -> (id, מספר) האמיתיים
        HashSet<string> _ids;                   // כל ה-id שנראו
        Map _active, _held;                     // מה ש-Windows דיווח לאחרונה
        Flip _flip;                             // (פעילה, מוחזקת, מתי) בהחלפה האחרונה
        string _dialedNumber = "";              // המספר שחויג עכשיו, עד שהשיחה מופיעה
        double _dialedAt = Never;
        HashSet<string> _spent;                 // שתי השיחות ש-Windows כבר לא שולח עבורן בקשת החלפה

        volatile bool _connected;
        volatile string _callStatus = "";
        volatile string _mode;

        public bool Connected { get { return _connected; } }
        public string CallStatus { get { return _callStatus; } }
        /// <summary>"windows", "at" או null.</summary>
        public string Mode { get { return _mode; } }
        /// <summary>שיחה שחויגה מהטלפון עצמו לא עוברת למחשב.</summary>
        public bool KeepOnPhone;
        public void TellKeep() { if (_win.Running) Win(KeepOnPhone ? "keep on" : "keep off"); }
        public double KeyGap = .6;              // שניות לפחות בין הקשה להקשה

        public Phone(Action<string, object> emit, Func<string[]> bridgeCommand)
        {
            _emit = emit;
            _win = new WindowsHandsFree(On, bridgeCommand, "bridge");
            // קריאה מהטלפון בתהליך נפרד, כדי שתקלה בה לא תפגע בשיחות
            _side = new WindowsHandsFree(OnSide, bridgeCommand, "side");
            _at = new AtDialer(On);
            ForgetCalls();
        }

        void Emit(string name, object data = null) { _emit(name, data); }

        void TransferFailedEvent(string cmd, string code)
        {
            Emit("transfer_failed", new Map { { "cmd", cmd }, { "code", code }, { "message", code } });
        }

        void OnSide(Map m)
        {
            lock (_gate)
            {
                string ev = Json.Str(m, "event");
                if (ev == "bridge_exit")
                {
                    if (Json.Bool(m, "closed")) return;
                    string cmd = _sideCmd;
                    _sideCmd = "";
                    if (cmd.Length > 0) TransferFailedEvent(cmd, "exit");
                }
                else if (ev != "start_failed" && ev != "hello" && ev != "error")    // start_failed: Transfer מטפל
                {
                    if (ev == "phonebook" || ev == "calls" || ev == "transfer_failed" && Json.Str(m, "code") != "busy")
                        _sideCmd = "";
                    On(m);
                }
            }
        }

        void CloseSide()
        {
            _sideCmd = "";
            if (_side.Running) Proc.Background(_side.Close);
        }

        void ForgetCalls()
        {
            _names = new Dictionary<string, KeyValuePair<object, string>>();
            _ids = new HashSet<string>();
            _active = _held = null;
            _flip = null;
            _dialedNumber = "";
            _dialedAt = Never;
            _spent = null;
        }

        Map Named(Map m)
        {
            string slot = Json.Str(m, "id");
            if (slot.Length == 0) return new Map(m);
            object original = m["id"];
            if (_ids.Add(slot))
            {
                // Windows נותן לפעמים לשיחה חדשה את המספר של שיחה קודמת. אנחנו יודעים לאן חייגנו
                if (_dialedNumber.Length > 0 && Clock.Now - _dialedAt < 30 && Json.Str(m, "status") != "Incoming"
                    && Json.Str(m, "direction") != "Incoming" && Json.Str(m, "state") != "on")
                {
                    string number = _dialedNumber;
                    _dialedNumber = "";
                    _dialedAt = Never;
                    if (Contacts.Norm(Json.Str(m, "number")) != Contacts.Norm(number))
                    {
                        Log.Info("the call came with another number, using the one that was dialed");
                        _names[slot] = new KeyValuePair<object, string>(original, number);
                    }
                }
            }
            KeyValuePair<object, string> real;
            if (!_names.TryGetValue(slot, out real)) real = new KeyValuePair<object, string>(original, Json.Str(m, "number"));
            var copy = new Map(m);
            copy["id"] = real.Key;
            copy["number"] = real.Value;
            return copy;
        }

        void SwapNames(Map a, Map b)
        {
            Map x = Named(a), y = Named(b);
            _names[Json.Str(a, "id")] = new KeyValuePair<object, string>(y["id"], Json.Str(y, "number"));
            _names[Json.Str(b, "id")] = new KeyValuePair<object, string>(x["id"], Json.Str(x, "number"));
        }

        // הטלפון אישר מעבר לשיחה שבהמתנה
        void Switched(string seen)
        {
            _silent = seen == "same";
            Map a = _active, b = _held;
            if (_silent && a != null && b != null)
            {
                SwapNames(a, b);
                _flip = new Flip { A = a, B = b, At = Clock.Now };
                _spent = new HashSet<string> { Json.Str(a, "id"), Json.Str(b, "id") };
                Log.Info("switched without a report from the phone");
                Emit("waiting", Named(b));
                Emit("call", Named(a));
                Emit("switched_once");
            }
        }

        // מעדכן מה Windows רואה, ומחזיר את האירוע עם השמות האמיתיים
        Map Track(Map m)
        {
            string id = Json.Str(m, "id");
            if (Json.Str(m, "event") == "call")
            {
                if (Json.Str(m, "status") == "Ended")
                {
                    string number = _dialedNumber;
                    double at = _dialedAt;
                    ForgetCalls();
                    _dialedNumber = number;         // חייגו לפני שהקודמת נעלמה
                    _dialedAt = at;
                    return new Map(m);
                }
                _active = id.Length > 0 ? m : null;
            }
            else
            {
                string state = Json.Str(m, "state");
                if (state == "held" && _flip != null && id == Json.Str(_flip.A, "id") && Clock.Now - _flip.At < 6)
                {
                    SwapNames(_flip.A, _flip.B);        // הדיווח הגיע באיחור: Windows כבר החליף בעצמו
                    _flip = null;
                    _silent = false;
                    _spent = null;
                }
                _held = state == "held" && id.Length > 0 ? m : null;
            }
            return Named(m);
        }

        // ── רענון הקו ──

        // Windows איבד את השיחה או לא רואה אותה: מנקים את הרישום ומתחברים מחדש, פעם בדקה לכל היותר
        void LineStuck(string why)
        {
            double now = Clock.Now;
            if (_mode != "windows" || _repair.Length > 0 || now - _repaired < 60) return;
            _repair = "closing";
            _repaired = now;
            Log.Warn("repair: {0}", why);
            Emit("repairing");
            var target = _target;
            Proc.Background(() => DoRepair(target));
        }

        void DoRepair(Device target)
        {
            lock (_gate) CloseSide();
            _win.Send("disconnect");
            _win.Close();
            lock (_gate) ForgetCalls();
            if (_repair.Length > 0 && ReferenceEquals(_target, target))
            {
                _win.Quiet = false;
                if (KeepOnPhone) _win.Send("keep on");
                bool sent = _win.Send("connect " + target.Id);
                lock (_gate) if (_repair.Length > 0) _repair = "connecting";
                double end = Clock.Now + 90;
                while (sent && _repair.Length > 0 && Clock.Now < end) Thread.Sleep(50);
            }
            lock (_gate) if (_repair.Length > 0) RepairFailed();
        }

        void RepairFailed()
        {
            _repair = "";
            if (_connected)
            {
                _connected = false;
                _mode = null;
                _callStatus = "";
                Emit("disconnected");
            }
        }

        void WatchCall(Map m)
        {
            double now = Clock.Now;
            string status = Json.Str(m, "status");
            if (status == "Ended")
            {
                bool lost = !_routed && !_hung && now - _began < 6;
                _ended = now;
                if (_callStatus.Length > 0 && _callStatus != "Incoming" && lost) LineStuck("call lost before the sound moved");
                return;
            }
            if (_callStatus.Length == 0)
            {
                _began = now;
                _routed = _hung = false;
            }
            if (Json.Str(m, "audio") == "LocalDevice") _routed = true;
        }

        string TargetName { get { var t = _target; return t == null ? "" : t.Name; } }

        void On(Map m)
        {
            lock (_gate) Handle(m);
        }

        void Handle(Map m)
        {
            string ev = Json.Str(m, "event"), command = Json.Str(m, "cmd");
            if (ev == "call" || ev == "disconnected" || ev == "bridge_exit" || command == "dial" || command == "dialmore")
                _dialing = Never;
            if (_repair.Length > 0)
            {
                if (ev == "disconnected" || ev == "bridge_exit" && (_repair == "closing" || Json.Bool(m, "replaced"))) return;
                if (ev == "connect_failed" || ev == "bridge_exit" || ev == "start_failed" || ev == "error" && command == "connect")
                {
                    RepairFailed();
                    if (ev != "start_failed") return;
                }
                else if (ev == "connected")
                {
                    _repair = "";
                    Emit("repaired", TargetName);
                    return;
                }
                else if (ev == "attempt" || ev == "hello") return;
            }
            if (ev == "call") WatchCall(m);
            else if (ev == "bridge_exit" && Json.Bool(m, "replaced")) return;
            else if (ev == "soundstuck")
            {
                if (_repair.Length > 0) return;
                // לא מתנתקים כאן: לפי היומנים, ניתוק באמצע שיחה הוא מה שתוקע את הקול גם בשיחות הבאות
                Emit("sound_lost");
                Proc.Background(() => Diag.Report());
                return;
            }
            else if (ev == "error" && Json.Str(m, "message") == "no active call" && Clock.Now - _ended > 3)
                LineStuck("the phone has a call that Windows does not see");

            if (ev == "bridge_exit" && !Json.Bool(m, "closed"))
            {
                string pending = _pending;
                _pending = "";
                if (pending.Length > 0)         // הרכיב נפל באמצע. בלי תשובה, החיפוש ברקע היה נעצר
                    Emit(pending == "list" ? "scan_failed" : "bridge_failed", PhoneText.Reasons["Closed"]);
            }
            else if (ev == "list_done" || ev == "connected" || ev == "connect_failed"
                     || ev == "error" && (command == "list" || command == "connect" || command == "connect1"))
                _pending = "";

            if (ev == "hello")
            {
                if (Json.Str(m, "package").IndexOf("_" + AppInfo.Version + "_", StringComparison.Ordinal) < 0) Emit("need_setup");
                else if (!_win.Quiet) Emit("debug", "✔ רכיב הדיבורית מותקן");
            }
            else if (ev == "start_failed") Emit("need_setup");      // רישום שבור: התקנה מחדש
            else if (ev == "device") _found.Add(new Device { Id = Json.Str(m, "id"), Name = Json.Str(m, "name") });
            else if (ev == "list_done") Emit("scan_done", new List<Device>(_found));
            else if (ev == "connected")
            {
                _connected = true;
                _mode = "windows";
                _win.Quiet = false;
                Emit("connected", TargetName);
            }
            else if (ev == "connect_failed")
            {
                string reason = Json.Str(m, "reason"), text;
                Emit("bridge_failed", PhoneText.Reasons.TryGetValue(reason, out text) ? text : "החיבור נכשל (" + reason + ")");
            }
            else if (ev == "disconnected" || ev == "bridge_exit")
            {
                if (_connected && (ev == "disconnected" || _mode == "windows"))
                {
                    _connected = false;
                    _mode = null;
                    _callStatus = "";
                    ForgetCalls();
                    CloseSide();
                    Emit("disconnected");
                }
            }
            else if (ev == "call")
            {
                string status = Json.Str(m, "status");
                _callStatus = status == "Ended" ? "" : status;
                Emit("call", Track(m));
                SendAfter(status);
            }
            else if (ev == "waiting") Emit("waiting", Track(m));
            else if (ev == "attempt") Emit("attempt", "ניסיון " + Json.Str(m, "n") + " מתוך " + Json.Str(m, "of"));
            else if (ev == "phonebook" || ev == "calls")
            {
                try { Emit(ev, new object[] { Json.Str(m, "mac"), Convert.FromBase64String(Json.Str(m, "data")) }); }
                catch (FormatException e) { Log.Warn("bad data from bridge: {0}", e.Message); }
            }
            else if (ev == "transfer_failed") Emit(ev, m);
            else if (ev == "soundcheck") Emit("soundcheck", Json.Str(m, "result"));
            else if (ev == "link") Emit("link", new[] { Json.Str(m, "state"), TargetName });
            else if (ev == "step") Emit("debug", Json.Str(m, "name") + ": " + Json.Str(m, "value"));
            else if (ev == "result")
            {
                string status = Json.Str(m, "status");
                bool good = status == "Succeeded";
                // על בקשת חיוג Windows עונה "הצליח" גם כשלא נפתחה שום שיחה
                Emit("debug", good && command == "dial" ? "dial: Windows קיבל את הבקשה" : (good ? "✔" : "⚠") + " " + command + ": " + status);
                if (!good && PhoneText.Failed.ContainsKey(command)) Emit("failed", command);
                if ((command == "dial" || command == "dialmore") && !good)
                {
                    _dialedNumber = "";
                    _dialedAt = Never;
                }
                if (command == "dial" && good) Emit("dialed");
                if (command == "park" && good) Emit("parked", Json.Str(m, "kind"));
                if (command == "resume" && good)
                {
                    if (_callStatus.Length > 0) _callStatus = "Talking";
                    Emit("parked");
                }
                if (command == "second")
                {
                    _switchAt = Never;
                    if (good && Json.Str(m, "kind") == "Held") Switched(Json.Str(m, "seen"));
                }
            }
            else if (ev == "error")
            {
                string message = Json.Str(m, "message");
                Emit("debug", "✗ " + command + ": " + message + " " + Json.Str(m, "code"));
                if (command == "second") _switchAt = Never;
                if (command == "list" || command == "connect" || command == "connect1")
                    Emit(command == "list" ? "scan_failed" : "bridge_failed", message);
                else if (PhoneText.Failed.ContainsKey(command) && message != "no active call" && message != "no second call")
                    Emit("failed", command);
            }
        }

        void SendAfter(string status)
        {
            if (_after.Length == 0) return;
            if (status == "Dialing") _afterArmed = true;
            else if (status == "Ended") _after = "";
            else if (status == "Talking" && _afterArmed)
            {
                foreach (char c in _after) Dtmf(c.ToString());
                _after = "";
            }
        }

        void Win(string line)
        {
            if (!_win.Send(line)) Emit("error", PhoneText.Reasons["NoBridge"]);
        }

        /// <summary>fresh: רכיב חדש, כמו בפתיחת התוכנה מחדש.</summary>
        public void Scan(bool quiet = false, bool fresh = false)
        {
            if (fresh) _win.Close();
            _win.Quiet = quiet;
            lock (_gate)
            {
                _pending = "list";
                _found = new List<Device>();
            }
            if (!_win.Send("list")) Emit("scan_failed", PhoneText.Reasons["NoBridge"]);
        }

        public bool Scanning { get { return _pending == "list"; } }

        /// <summary>כתובת הטלפון המחובר, או מחרוזת ריקה.</summary>
        public string Mac
        {
            get
            {
                var t = _target;
                return _connected && t != null ? PhoneText.MacFromId(t.Id) : "";
            }
        }

        public void Connect(Device target, bool quiet = false)
        {
            _target = target;
            _at.Close();                // שני חיבורי דיבורית במקביל מפריעים זה לזה
            _win.Quiet = quiet;
            _pending = "connect";
            if (KeepOnPhone) _win.Send("keep on");
            if (!_win.Send((quiet ? "connect1 " : "connect ") + target.Id))
            {
                _pending = "";
                Emit("bridge_failed", PhoneText.Reasons["NoBridge"]);
            }
        }

        /// <summary>משחרר את הטלפון הנוכחי בלי לבטל את הרישום, כדי לעבור לטלפון אחר.</summary>
        public void Release() { Win("release"); }

        public void ConnectDialOnly()
        {
            var target = _target;
            string addr = target == null ? "" : PhoneText.MacFromId(target.Id);
            bool done = false;
            // שקע בלוטוס ב-Windows עלול להיתקע בלי להחזיר תשובה, לכן מחכים לו מבחוץ
            if (addr.Length > 0)
            {
                var t = new Thread(() =>
                {
                    try { done = _at.Connect(addr, ch => Emit("progress", "מנסה חיוג בלבד, ערוץ " + ch + " מתוך 30…")); }
                    catch (Exception e) { Log.Error("dial-only: {0}", e); }
                }) { IsBackground = true };
                t.Start();
                if (!t.Join(45000)) done = false;
            }
            if (done)
            {
                lock (_gate)
                {
                    _connected = true;
                    _mode = "at";
                    Emit("connected", target.Name + " (חיוג בלבד, הקול בטלפון)");
                }
            }
            else
            {
                _at.Close();
                Emit("dial_only_failed", "גם החיבור לחיוג בלבד נכשל. ודא שהטלפון דלוק וקרוב.");
            }
        }

        /// <summary>עוצר ניסיון חיבור שנתקע.</summary>
        public void Abort()
        {
            _at.Close();
            _pending = "";
            _win.Kill();
        }

        public void Disconnect()
        {
            if (_mode == "at")
            {
                _at.Close();
                On(new Map { { "event", "disconnected" } });
            }
            else if (_repair.Length > 0)
            {
                Abort();
                lock (_gate) RepairFailed();
            }
            else if (_connected) Win("disconnect");
            else Abort();
        }

        void Do(string win, string at)
        {
            if (!_connected) Emit("error", "אין טלפון מחובר.");
            else if (_mode == "windows") Win(win);
            else if (at != null) _at.Send(at);
        }

        /// <summary>more: שיחה נוספת. הנוכחית עוברת להמתנה.</summary>
        public void Dial(string number, bool more = false)
        {
            string n = PhoneText.CleanNumber(number), after = "";
            int pause = n.IndexOf(',');
            if (pause >= 0)
            {
                after = n.Substring(pause);
                n = n.Substring(0, pause);
            }
            if (n.Length == 0)
            {
                Emit("error", "מספר לא תקין.");
                return;
            }
            lock (_gate)
            {
                _after = after;
                _afterArmed = !more;            // בשיחה נוספת מחכים קודם לראות "מחייג", ולא את השיחה הקודמת
                _dialing = _connected ? Clock.Now : Never;
                _at.Number = n;
                _dialedNumber = n;
                _dialedAt = Clock.Now;
            }
            Do((more ? "dialmore " : "dial ") + n, "ATD" + n + ";");
        }

        public void Answer() { Do("answer", "ATA"); }

        /// <summary>כשיש ב-Windows תקלה, החיוג יכול להיתקע כמה שניות. לחיצות נוספות היו מצטברות לתור של חיוגים.</summary>
        public bool Dialing
        {
            get { lock (_gate) return _mode == "windows" && Clock.Now - _dialing < DialWait; }
        }

        /// <summary>עונה ומשאיר את המתקשר בהמתנה.</summary>
        public void Park()
        {
            _hung = true;           // אם הוא ינתק באמצע ההמתנה, זו לא תקלה בקו
            Do("park", null);
        }

        public void Resume(string kind) { Do("resume " + kind, null); }

        public void Hangup()
        {
            _hung = true;
            string slot;
            lock (_gate) slot = Json.Str(_active, "id");
            Do("end", "AT+CHUP");
            if (slot.Length > 0)
                Proc.Background(() =>
                {
                    Thread.Sleep(6000);
                    StillThere(slot);
                });
        }

        // לאבחון ביומן: ניתקו, ו-Windows עדיין מדווח על אותה שיחה
        void StillThere(string slot)
        {
            lock (_gate)
                if (_active != null && Json.Str(_active, "id") == slot)
                    Log.Warn("the call is still reported 6 seconds after hanging up: {0}", Json.Str(_active, "status"));
        }

        /// <summary>Windows שולח לטלפון כזה בקשת החלפה אחת בלבד. לחזור אפשר בניתוק: הטלפון חוזר לבד לשיחה שנשארה.</summary>
        public bool CanSwitch
        {
            get
            {
                lock (_gate)
                    return !(_active != null && _held != null && _spent != null
                             && _spent.SetEquals(new[] { Json.Str(_active, "id"), Json.Str(_held, "id") }));
            }
        }

        /// <summary>עונה לשיחה הממתינה או חוזר לשיחה שבהמתנה; הנוכחית עוברת להמתנה.</summary>
        public void Second()
        {
            lock (_gate)
            {
                if (Clock.Now - _switchAt < 12) return;         // עוד מחליף: לחיצה נוספת הייתה מחליפה בחזרה
                if (!CanSwitch)
                {
                    Emit("switched_once");
                    return;
                }
                _switchAt = Clock.Now;
            }
            Do(_silent ? "second quick" : "second", null);
        }

        public void RejectSecond() { Do("rejectsecond", null); }

        // ── הקשות בזמן שיחה ──

        /// <summary>Windows מאשר כל הקשה מיד, אבל טלפון שמקבל הקשה לפני שסיים את הקודמת מדלג עליה.
        /// לכן הן נשלחות לפי הסדר ובמרווח קבוע, ומה שהוקש לפני שענו מחכה למענה.</summary>
        public void Dtmf(string key)
        {
            lock (_keys)
            {
                _keys.Add(key);
                Log.Info("key pressed, waiting: {0}", _keys.Count);     // בלי הספרה עצמה, היא יכולה להיות סיסמה
                if (_keysOn) return;
                _keysOn = true;
            }
            new Thread(SendKeys) { IsBackground = true }.Start();
        }

        void SendKeys()
        {
            bool done = false;
            try
            {
                while (true)
                {
                    double wait;
                    string key = "";
                    lock (_keys)
                    {
                        if (!_connected || _callStatus.Length == 0) _keys.Clear();
                        if (_keys.Count == 0)
                        {
                            _keysOn = false;
                            done = true;
                            return;
                        }
                        wait = _keyAt + KeyGap - Clock.Now;
                        if (_callStatus == "Talking" && wait <= 0)
                        {
                            key = _keys[0];
                            _keys.RemoveAt(0);
                            _keyAt = Clock.Now;
                            if (key == ",")             // השהיה: לא נשלח כלום, והבאה מחכה שתי שניות
                            {
                                _keyAt = Clock.Now + PauseLength - KeyGap;
                                key = "";
                            }
                        }
                    }
                    if (key.Length > 0) Do("dtmf " + key, "AT+VTS=" + key);
                    else Thread.Sleep((int)(Math.Min(Math.Max(wait, .02), .05) * 1000));
                }
            }
            catch (Exception e) { Log.Error("keys: {0}", e); }
            finally
            {
                if (!done) lock (_keys) _keysOn = false;
            }
        }

        public int KeysWaiting { get { lock (_keys) return _keys.Count; } }

        public void ClearKeys() { _after = ""; lock (_keys) _keys.Clear(); }

        public void Mute(bool on) { Do(on ? "mute" : "unmute", null); }

        public void AudioToPc(bool on) { Do(on ? "topc" : "tophone", null); }

        public void Transfer(string cmd, params string[] args)
        {
            lock (_gate) if (_sideCmd.Length == 0) _sideCmd = cmd;
            if (!_side.Send(cmd + " " + string.Join("\t", args)))
            {
                _sideCmd = "";
                TransferFailedEvent(cmd, "start");
            }
        }

        /// <summary>סוגר רק את הרכיב הראשי: Windows מסרב לעדכן רכיב שעדיין פועל.</summary>
        public void CloseBridge() { _win.Close(); }

        public void Close()
        {
            _repair = "";
            _at.Close();
            _side.Close();
            _win.Close();
        }
    }
}
