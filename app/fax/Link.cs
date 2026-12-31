using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace FaksKol
{
    // Reliable file transfer over the modem. Driven only by samples: Push what was
    // heard, Pull what should be played. Not thread safe; the caller locks.
    //
    // Control body:  [type][session][...]           (profile 0)
    // Data body:     [session:4|window:4][packets left in window][first chunk:2][chunks]
    public sealed class Link
    {
        public const int Chunk = 48, Header = 4, MaxBlob = 65000 * Chunk;
        const byte Hello = 1, Ack = 2, Poll = 3, Cancel = 4, Letter = 5, Refuse = 6;   // Refuse: כל המסמך הגיע אבל לא נשמר
        public const int MaxLetter = 32 * 1024;        // מעבר לזה ההקלטה ארוכה מרבע שעה, והכנתה נמשכת דקות
        const int MaxStalls = 10;                      // חלונות רצופים בלי שום התקדמות
        const int Patience = 45000;                    // ms בלי כלום מהשולח (יותר מחלון שלם במהירות האיטית), ואז המסמך ננטש
        const int ProbeSession = 15;
        const int Ms = Modem.Rate / 1000;
        const int Gap = 40 * Ms, AckDelay = 120 * Ms, AckTimeout = 3600 * Ms, MaxSilentTries = 12;

        enum State { Idle, Greeting, Sending, Waiting }

        public event Action<string> Log = delegate { };
        public event Action<string, byte[]> FileReceived = delegate { };     // זורק חריגה: המסמך לא נשמר
        public event Action<string> Unsaved = delegate { };                  // הגיע כולו ולא נפתח או לא נשמר
        public event Action IncomingCancelled = delegate { };                // מסמך שהיה בדרך ננטש
        public event Action<bool, string> SendFinished = delegate { };
        public event Action<double, bool> Progress = delegate { };       // fraction, sending
        public event Action<int, int, int> ProbeHeard = delegate { };    // profile, received, sent

        readonly Receiver rx = new Receiver();
        readonly Queue<float[]> output = new Queue<float[]>();
        int outPos;
        long clock;                                 // samples played so far

        // sender
        State state = State.Idle;
        byte[] blob; uint blobCrc; byte session; bool[] acked; int ackedCount, lowest;
        int window; long deadline; int silentTries, stalls, marked;
        readonly int nonce = (Guid.NewGuid().GetHashCode() & 0xFFFF) | 1;      // מבדיל את ה-Hello שלנו משל הצד השני
        int profile = 3, holdUp, penalty = 2;
        readonly List<int[]> inFlight = new List<int[]>();     // first chunk, count

        // receiver
        byte[] inBlob; bool[] have; int haveCount; uint inCrc; byte inSession; int inLength; int inWindow;
        long ackAt = -1; bool delivered; double heardSnr;
        long inLive = -1;                                   // מתי נשמע לאחרונה השולח של מסמך שעוד לא שלם
        sealed class Delivery { public volatile int Verdict; }      // 0 נשמר עכשיו, 1 נשמר, 2 נכשל
        Delivery delivery;

        readonly int[] probeHeard = new int[Modem.Profiles.Length];
        readonly HashSet<int> probeSeen = new HashSet<int>();
        public const int ProbeCount = 5;
        const int GiftBase = 100, GiftProfile = 2, GiftChunk = 96;
        readonly Dictionary<int, long> probeEnds = new Dictionary<int, long>();
        // A packet that comes back sooner than this never left the phone, so it proves nothing.
        public int LocalEcho = 500 * Ms;
        public event Action<byte[]> GiftReceived = delegate { };
        readonly Dictionary<int, byte[]> gift = new Dictionary<int, byte[]>(); bool giftDone;
        long lastHeard = -1, lastSync = -1;
        public event Action<double> LetterCut = delegate { };            // the recording ended and the document is not whole
        // True while a transfer or test is going on, when nothing else should enter the call.
        public bool Active { get { return Sending || !Quiet || ackAt >= 0 || (lastHeard >= 0 && clock - lastHeard < 6000 * Ms); } }

        // Sounds of a document are coming in now. Starts only with a packet that was read, so that speech never counts;
        // from then on packets that are heard but not read keep it going.
        public bool Arriving { get { return lastHeard >= 0 && clock - Math.Max(lastHeard, lastSync) < (delivered ? 2500 : 5000) * Ms; } }
        public bool Sending { get { return state != State.Idle; } }
        // מסמך בדרך אלינו, או שהגיע ועוד לא אושר לשולח. בזמן הזה שליחה שלנו הייתה מפילה אותו.
        public bool Receiving { get { return inLive >= 0 || ackAt >= 0 || delivered && delivery.Verdict == 0; } }
        public bool Quiet { get { return output.Count == 0; } }
        public int CurrentProfile { get { return profile; } }

        // ---- audio side ----
        public void Pull(float[] dst, int n)
        {
            for (int i = 0; i < n; )
            {
                if (output.Count == 0) { Array.Clear(dst, i, n - i); break; }
                float[] head = output.Peek();
                int m = Math.Min(n - i, head.Length - outPos);
                Array.Copy(head, outPos, dst, i, m);
                i += m; outPos += m;
                if (outPos == head.Length) { output.Dequeue(); outPos = 0; }
            }
            clock += n;
            Tick();
        }

        // What was heard since the first packet, for finding out why a document did not arrive whole.
        const int TapeLead = 3 * Modem.Rate, TapeMost = 300 * Modem.Rate;
        readonly Queue<short[]> tape = new Queue<short[]>(); int tapeLength; bool taping;
        public short[] Tape() { var r = new short[tapeLength]; int at = 0; foreach (var x in tape) { x.CopyTo(r, at); at += x.Length; } return r; }
        public void ClearTape() { tape.Clear(); tapeLength = 0; taping = false; }
        void ToTape(float[] src, int n)
        {
            if (Sending || n == 0) return;
            var x = new short[n]; for (int i = 0; i < n; i++) x[i] = (short)Math.Max(-32768, Math.Min(32767, src[i] * 32767));
            tape.Enqueue(x); tapeLength += n;
            while (tapeLength > (taping ? TapeMost : TapeLead)) tapeLength -= tape.Dequeue().Length;
        }

        public void Push(float[] src, int n) { Hear(src, n, this); }

        // Reading a broken packet can take longer than the sound card waits, so it is done outside
        // the lock, on a thread of its own: neither listening nor playing ever waits for it.
        // Behind: some of what was heard is still in line, so do not act on silence yet.
        public volatile bool Behind;
        bool Hearing { get { return Behind || rx.Busy; } }
        public void Hear(float[] src, int n, object gate)
        {
            lock (gate) ToTape(src, n);
            List<Packet> found = rx.Push(src, n);
            if (found.Count > 0) lock (gate) Heard(found);
        }
        void Heard(List<Packet> found)
        {
            foreach (Packet p in found)
            {
                lastSync = clock; taping = true;
                if (p.Body == null) { unread++; if (inLive >= 0) inLive = clock; Log(string.Format("heard p{0} sync={1:0.00} snr={2:0.0} broken", p.Profile.Id, p.Sync, p.Snr)); continue; }
                Log(string.Format("heard p{0} sync={1:0.00} snr={2:0.0}", p.Profile.Id, p.Sync, p.Snr));
                lastHeard = clock; unread = 0;
                if (p.Profile.Id == 0) { heardSnr = p.Snr; if (!Sending) LineHeard(p.Snr); OnControl(p.Body); } else OnData(p.Profile, p.Body);
            }
        }

        void Play(float[] x) { output.Enqueue(x); output.Enqueue(new float[Gap]); }
        long QueueLength() { long s = -outPos; foreach (var x in output) s += x.Length; return Math.Max(0, s); }
        void SendControl(byte[] b) { var full = new byte[Modem.Profiles[0].BodyBytes]; Array.Copy(b, full, b.Length); Play(Modem.Send(Modem.Profiles[0], full)); }

        // ---- sending ----
        public void SendFile(string name, byte[] data)
        {
            if (Sending) throw new InvalidOperationException("already sending");
            SendPacked(PackBest(name, data));
        }
        public void SendPacked(byte[] packed)
        {
            if (Sending) throw new InvalidOperationException("already sending");
            if (packed.Length > MaxBlob) throw new ArgumentException("file too large");
            blob = packed; blobCrc = Modem.Crc32(blob, blob.Length);
            session = (byte)(blobCrc % 15);
            acked = new bool[(blob.Length + Chunk - 1) / Chunk]; ackedCount = 0; lowest = 0;
            window = 0; silentTries = 0; stalls = 0; marked = 0; profile = 3; holdUp = 0; penalty = 2;
            state = State.Greeting;
            Log(string.Format("send {0} bytes, chunks {1}", blob.Length, acked.Length));
            Greet();
        }

        void Greet()
        {
            var b = new byte[16];
            b[0] = Hello; b[1] = session; Put(b, 2, (uint)blob.Length); Put(b, 6, blobCrc); b[10] = (byte)nonce; b[11] = (byte)(nonce >> 8);
            SendControl(b);
            deadline = clock + QueueLength() + AckTimeout;
        }

        // The call is over: drop everything that waits to be played or answered.
        public void HangUp()                        // a whole document may be sent again in the next call; half of one is kept
        {
            output.Clear(); outPos = 0; ackAt = -1; lastHeard = lastSync = -1; unread = 0; state = State.Idle;
            if (delivered) { inBlob = null; delivered = false; }
            waiting.Clear(); inFlight.Clear(); blob = null; acked = null; inWindow = 0; Letters = false;
            if (inLive >= 0) { inLive = -1; IncomingCancelled(); }
        }
        void Abandon()
        {
            if (inLive < 0) return;
            inLive = -1; ackAt = -1; lastHeard = lastSync = -1; unread = 0; Log("incoming abandoned");
            IncomingCancelled();
        }
        public void Silence() { output.Clear(); outPos = 0; }
        public void Stop()
        {
            output.Clear(); outPos = 0;
            if (Sending) { SendControl(new byte[] { Cancel, session }); state = State.Idle; SendFinished(false, "stopped"); }
        }

        void SendWindow()
        {
            window = (window + 1) & 15;
            Profile p = Modem.Profiles[profile];
            int per = (p.BodyBytes - Header) / Chunk, next = lowest;
            inFlight.Clear();
            while (inFlight.Count < 10)
            {
                while (next < acked.Length && acked[next]) next++;
                if (next >= acked.Length || next + per > lowest + 128 && inFlight.Count > 0) break;
                int count = Math.Min(per, acked.Length - next);
                inFlight.Add(new[] { next, count });
                next += count;
            }
            for (int i = 0; i < inFlight.Count; i++)
            {
                var b = new byte[p.BodyBytes];
                int first = inFlight[i][0];
                b[0] = (byte)(session << 4 | window); b[1] = (byte)(inFlight.Count - 1 - i);
                b[2] = (byte)first; b[3] = (byte)(first >> 8);
                int off = first * Chunk;
                Array.Copy(blob, off, b, Header, Math.Min(per * Chunk, blob.Length - off));
                Play(Modem.Send(p, b));
            }
            Log(string.Format("window {0}: {1} packets, p{2}", window, inFlight.Count, profile));
            state = State.Waiting;
            deadline = clock + QueueLength() + AckTimeout;
        }

        void Tick()
        {
            if (ackAt >= 0 && clock >= ackAt && !Hearing) { ackAt = -1; SendAck(); }
            if (lastSync >= 0 && clock - lastSync > 4000 * Ms && !Hearing)
            {
                lastSync = -1; bool nothing = Unread; unread = 0;
                if (Letters) inLive = -1;           // ההקלטה נגמרה
                if (nothing && !Sending && (inBlob == null || delivered)) { LetterCut(0); return; }
                if (Letters && !Sending && inBlob != null && !delivered) LetterCut(Math.Min(0.99, (double)(haveCount + parity.Count) / have.Length));
            }
            if (inLive >= 0 && clock - inLive > (long)Patience * Ms && !Hearing) Abandon();
            if (state == State.Idle || clock < deadline || Hearing) return;
            if (++silentTries > MaxSilentTries) { GiveUp("no answer"); return; }
            if (state == State.Greeting) { Greet(); return; }
            // Two polls unanswered: the other side may not even hear us at this level of quality.
            if (silentTries == 3) Slower();
            SendControl(new byte[] { Poll, session, (byte)window });
            deadline = clock + QueueLength() + AckTimeout;
        }

        // Measured with the control packets over simulated and real calls.
        static int StartSpeed(double snr) { return snr >= 11.5 ? 5 : snr >= 8.7 ? 4 : snr >= 6.3 ? 3 : snr >= 4.9 ? 2 : 1; }

        void Slower() { if (profile > 1) { profile--; holdUp = penalty; penalty = Math.Min(16, penalty * 2); } }

        void GiveUp(string why)
        {
            output.Clear(); outPos = 0; SendControl(new byte[] { Cancel, session });
            state = State.Idle; SendFinished(false, why);
        }

        void OnAck(byte[] b)
        {
            if (state == State.Idle || b[1] != session) return;
            int first = b[2] | b[3] << 8;
            for (int i = lowest; i < Math.Min(first, acked.Length); i++) Mark(i);
            for (int i = 0; i < 128 && first + i < acked.Length; i++) if ((b[4 + (i >> 3)] >> (i & 7) & 1) != 0) Mark(first + i);
            while (lowest < acked.Length && acked[lowest]) lowest++;
            Progress((double)ackedCount / acked.Length, true);
            if (lowest == acked.Length)
            {
                state = State.Idle; output.Clear(); outPos = 0;
                SendFinished(true, ""); return;
            }
            if (state == State.Greeting) { silentTries = 0; if (b[21] > 0) profile = StartSpeed(b[21] / 10.0); Log(string.Format("line {0:0.0} dB, start p{1}", b[21] / 10.0, profile)); SendWindow(); return; }
            if (state != State.Waiting || b[20] != window || QueueLength() > Gap) return;
            silentTries = 0;
            int lost = 0;
            foreach (var f in inFlight) for (int i = 0; i < f[1]; i++) if (!acked[f[0] + i]) { lost++; break; }
            double share = (double)lost / inFlight.Count;
            Log(string.Format("window {0}: lost {1}/{2}", window, lost, inFlight.Count));
            // אישורים שמגיעים ונתונים שלא: בלי התקדמות אין טעם לשדר לנצח
            if (ackedCount > marked) { marked = ackedCount; stalls = 0; } else if (++stalls >= MaxStalls) { GiveUp("weak"); return; }
            if (share > 0.35) { Slower(); if (b[21] > 0) profile = Math.Min(profile, StartSpeed(b[21] / 10.0)); }      // straight to what the line can carry now
            else if (holdUp > 0) holdUp--;
            else if (share <= 0.1 && profile < Modem.Profiles.Length - 1) profile++;
            SendWindow();
        }
        void Mark(int i) { if (!acked[i]) { acked[i] = true; ackedCount++; } }

        // ---- receiving ----
        void OnControl(byte[] b)
        {
            if (b[0] == Ack) { OnAck(b); return; }
            if (b[0] == Refuse) { if (Sending && b[1] == session) { output.Clear(); outPos = 0; state = State.Idle; SendFinished(false, "unsaved"); } return; }
            if (Sending)                                // our own echo, or both sides sending
            {
                if (state != State.Greeting || b[0] != Hello || !Yields(b)) return;
                output.Clear(); outPos = 0; state = State.Idle; Log("both sides sent at once, giving way");
                SendFinished(false, "collision");
            }
            if (b[0] == Hello || b[0] == Letter)
            {
                int length = (int)Get(b, 2); uint crc = Get(b, 6);
                if (length <= 0 || length > MaxBlob) return;
                // same file again: continue where it stopped. After a failed save: from the start.
                if (inBlob == null || inCrc != crc || inLength != length || delivered && delivery.Verdict == 2)
                {
                    inLength = length; inCrc = crc; inSession = b[1]; delivered = false; haveCount = 0; parity.Clear();
                    have = new bool[(length + Chunk - 1) / Chunk]; inBlob = new byte[have.Length * Chunk];
                    Log(string.Format("incoming {0} bytes", length));
                }
                if (!delivered) inLive = clock;
                if (b[0] == Letter)                             // nobody is there to answer
                {
                    foreach (var early in waiting) if (early[0] >> 4 == inSession) OnLetterPart(early);
                    waiting.Clear(); Letters = true; return;
                }
                Letters = false; inWindow = 0;
                ackAt = clock + AckDelay;
            }
            else if (b[0] == Poll && inBlob != null && b[1] == inSession) { inWindow = b[2]; ackAt = clock + AckDelay; if (!delivered) inLive = clock; }
            else if (b[0] == Cancel && inBlob != null && b[1] == inSession) { ackAt = -1; Log("cancelled by sender"); Abandon(); }
        }
        // שני הצדדים שלחו יחד: אחד מוותר ומקבל קודם. לפי סכום הביקורת, ואחריו האורך והמספר האקראי.
        // Hello בלי מספר אקראי בא מגרסה ישנה, שלא תוותר, ולכן מוותרים אנחנו.
        bool Yields(byte[] b)
        {
            int theirs = b[10] | b[11] << 8;
            if (theirs == nonce) return false;          // ההד של עצמנו
            if (theirs == 0) return true;
            uint crc = Get(b, 6); if (crc != blobCrc) return blobCrc < crc;
            int length = (int)Get(b, 2); if (length != blob.Length) return blob.Length < length;
            return nonce < theirs;
        }

        void OnData(Profile p, byte[] b)
        {
            int s = b[0] >> 4;
            if (s == ProbeSession) { OnProbe(p, b); return; }
            if (Sending) return;
            if (b[1] == LetterMark) { if (inBlob == null || s != inSession) { if (waiting.Count < 400) waiting.Add(b); } else OnLetterPart(b); return; }
            if (inBlob == null || s != inSession) return;
            if (!delivered) inLive = clock;
            int first = b[2] | b[3] << 8, per = (p.BodyBytes - Header) / Chunk;
            for (int i = 0; i < per && first + i < have.Length; i++)
                if (!have[first + i]) { have[first + i] = true; haveCount++; Array.Copy(b, Header + i * Chunk, inBlob, (first + i) * Chunk, Chunk); }
            inWindow = b[0] & 15;
            // Answer when the window should be over, even if its last packets get lost.
            ackAt = clock + AckDelay + (long)b[1] * (p.PacketSamples + 12 * p.Sps + Gap) + (b[1] > 0 ? 400 * Ms : 0);
            Progress((double)haveCount / have.Length, false);
            if (haveCount == have.Length && !delivered) Deliver();
        }

        void Deliver()
        {
            var exact = new byte[inLength];
            Array.Copy(inBlob, exact, inLength);
            if (Modem.Crc32(exact, inLength) != inCrc)
            {
                Log("file checksum failed, starting over");
                Array.Clear(have, 0, have.Length); haveCount = 0; return;
            }
            delivered = true; inLive = -1;
            var d = delivery = new Delivery();
            if (UnpackAside) System.Threading.ThreadPool.QueueUserWorkItem(delegate { Open(exact, d); }); else Open(exact, d);
        }
        public bool Letters { get; private set; }    // the document arriving now is a recording
        public bool UnpackAside;            // unpacking takes about a second; do not hold the sound up meanwhile
        void Open(byte[] exact, Delivery d)
        {
            try { string name; byte[] data; Unpack(exact, out name, out data); FileReceived(name, data); d.Verdict = 1; }
            catch (Exception e) { d.Verdict = 2; Log("not saved: " + e.Message); Unsaved(e.Message); }
        }

        void SendAck()
        {
            if (inBlob == null || Sending) return;
            // האישור האחרון יוצא רק אחרי שהמסמך נשמר; אם לא נשמר, השולח שומע על כך
            if (delivered && delivery.Verdict == 0) { ackAt = clock + 200 * Ms; return; }
            if (delivered && delivery.Verdict == 2) { SendControl(new byte[] { Refuse, inSession }); return; }
            var b = new byte[22];
            int first = 0;
            while (first < have.Length && have[first]) first++;
            b[0] = Ack; b[1] = inSession; b[2] = (byte)first; b[3] = (byte)(first >> 8);
            for (int i = 0; i < 128 && first + i < have.Length; i++) if (have[first + i]) b[4 + (i >> 3)] |= (byte)(1 << (i & 7));
            b[20] = (byte)inWindow;
            b[21] = (byte)Math.Max(1, Math.Min(255, heardSnr * 10));       // how clearly the other side is heard
            SendControl(b);
        }

        // ---- letter: a document left as a recording, with nobody to ask for repeats ----
        // Data packets are followed by parity packets, each byte a random linear
        // combination over GF(256) of all data chunks. Any lost chunks can be solved
        // for once as many parity chunks arrive. Hearing the recording again adds more.
        const byte LetterMark = 0xFF;
        readonly Dictionary<int, byte[]> parity = new Dictionary<int, byte[]>(); readonly List<byte[]> waiting = new List<byte[]>();

        // Nobody answers a letter, so its speed rests on how clear the line was when last heard, with
        // some to spare. 0: not known, or the last letter did not arrive; then the speed that always passes.
        public double LineSnr; public event Action<double> LineHeard = delegate { };
        public int LetterSpeed { get { return LineSnr <= 0 ? 1 : Math.Min(4, StartSpeed(LineSnr - 2)); } }     // never the top speed: it does not survive a choppy link
        int unread;                                 // packets in a row that were noticed and could not be read
        bool Unread { get { return unread >= 4; } }
        public bool Incomplete { get { return Unread || Letters && inBlob != null && !delivered && taping; } }
        // Part of this very document was already heard here, and the rest did not make it.
        public bool Partly(byte[] packed) { return inBlob != null && !delivered && haveCount + parity.Count > 0 && inLength == packed.Length && inCrc == Modem.Crc32(packed, packed.Length); }
        public double QueueLetter(byte[] packed, int speed) { return QueueLetter(BuildLetter(packed, speed)); }
        public double QueueLetter(List<float[]> sounds)
        {
            foreach (var x in sounds) output.Enqueue(x);
            return (double)QueueLength() / Modem.Rate;
        }
        // ההכנה נמשכת שניות, ואינה נוגעת במצב: אפשר (ורצוי) לקרוא לה בלי לנעול
        public static List<float[]> BuildLetter(byte[] packed, int speed)
        {
            if (packed.Length > MaxLetter) throw new ArgumentException("file too large");
            var o = new List<float[]>();
            Action<float[]> play = delegate(float[] x) { o.Add(x); o.Add(new float[Gap]); };
            uint crc = Modem.Crc32(packed, packed.Length); byte s = (byte)(crc % 15);
            var hello = new byte[16]; hello[0] = Letter; hello[1] = s; Put(hello, 2, (uint)packed.Length); Put(hello, 6, crc);
            int k = (packed.Length + Chunk - 1) / Chunk;
            Profile p = Modem.Profiles[speed]; int per = (p.BodyBytes - Header) / Chunk, total = k + Math.Max(8, (k + 4) / 5);
            total = (total + per - 1) / per * per; int often = Math.Max(4, (int)(16.0 * Modem.Rate / p.PacketSamples));       // a hello every 16 s
            var padded = new byte[k * Chunk]; Array.Copy(packed, padded, packed.Length);
            var greeting = new byte[Modem.Profiles[0].BodyBytes]; Array.Copy(hello, greeting, hello.Length);
            float[] said = Modem.Send(Modem.Profiles[0], greeting);
            o.Add(new float[400 * Ms]);
            for (int i = 0, first = 0; first < total; i++, first += per)
            {
                if (i % often == 0) play(said);
                var b = new byte[p.BodyBytes];
                b[0] = (byte)(s << 4); b[1] = LetterMark; b[2] = (byte)first; b[3] = (byte)(first >> 8);
                for (int c = 0; c < per; c++)
                    if (first + c < k) Array.Copy(padded, (first + c) * Chunk, b, Header + c * Chunk, Chunk);
                    else for (int d = 0; d < k; d++) AddTimes(b, Header + c * Chunk, padded, d * Chunk, Factor(first + c, d));
                play(Modem.Send(p, b));
            }
            play(said);
            o.Add(new float[400 * Ms]);
            return o;
        }

        void OnLetterPart(byte[] b)
        {
            if (delivered) return;
            int first = b[2] | b[3] << 8, per = (b.Length - Header) / Chunk;
            for (int i = 0; i < per; i++)
            {
                int n = first + i;
                if (n >= have.Length) { var x = new byte[Chunk]; Array.Copy(b, Header + i * Chunk, x, 0, Chunk); parity[n] = x; }
                else if (!have[n]) { have[n] = true; haveCount++; Array.Copy(b, Header + i * Chunk, inBlob, n * Chunk, Chunk); }
            }
            int missing = have.Length - haveCount;
            Progress(Math.Min(0.99, (double)(haveCount + parity.Count) / have.Length), false);
            if (missing > 0 && (parity.Count < missing || missing > 1500 || !Solve(missing))) return;
            Progress(1, false); Deliver();
        }

        bool Solve(int missing)
        {
            var lost = new List<int>(); for (int i = 0; i < have.Length; i++) if (!have[i]) lost.Add(i);
            var rows = new List<byte[]>();                  // coefficients of the lost chunks, then the value
            foreach (var kv in parity)
            {
                var r = new byte[missing + Chunk]; Array.Copy(kv.Value, 0, r, missing, Chunk);
                for (int d = 0; d < have.Length; d++) if (have[d]) AddTimes(r, missing, inBlob, d * Chunk, Factor(kv.Key, d));
                for (int i = 0; i < missing; i++) r[i] = Factor(kv.Key, lost[i]);
                rows.Add(r);
            }
            for (int c = 0; c < missing; c++)
            {
                int at = c; while (at < rows.Count && rows[at][c] == 0) at++;
                if (at == rows.Count) return false;
                byte[] pivot = rows[at]; rows[at] = rows[c]; rows[c] = pivot;
                int inverse = Exp[255 - LogOf[pivot[c]]];
                for (int j = c; j < pivot.Length; j++) pivot[j] = Times(pivot[j], inverse);
                for (int r = 0; r < rows.Count; r++)
                {
                    int f = rows[r][c]; if (r == c || f == 0) continue;
                    byte[] row = rows[r]; for (int j = c; j < row.Length; j++) row[j] ^= Times(pivot[j], f);
                }
            }
            for (int i = 0; i < missing; i++) { Array.Copy(rows[i], missing, inBlob, lost[i] * Chunk, Chunk); have[lost[i]] = true; haveCount++; }
            Log(string.Format("rebuilt {0} lost chunks", missing));
            return true;
        }

        static byte Factor(int row, int column) { uint h = (uint)row * 0x9E3779B1 ^ (uint)column * 0x85EBCA6B; h ^= h >> 15; h *= 0x2C1B3C6D; h ^= h >> 12; h *= 0x297A2D39; return (byte)(h >> 24); }
        static readonly byte[] Exp = new byte[510]; static readonly int[] LogOf = new int[256];
        static Link() { int x = 1; for (int i = 0; i < 255; i++) { Exp[i] = Exp[i + 255] = (byte)x; LogOf[x] = i; x <<= 1; if (x > 255) x ^= 0x11D; } }
        static byte Times(int a, int b) { return a == 0 || b == 0 ? (byte)0 : Exp[LogOf[a] + LogOf[b]]; }
        static void AddTimes(byte[] to, int at, byte[] from, int start, int f) { if (f != 0) for (int i = 0; i < Chunk; i++) to[at + i] ^= Times(from[start + i], f); }

        // ---- line test ----
        // Plays known packets at every speed. Whoever hears them, the other side or
        // this same program when the line plays a recording back, counts them.
        // An optional small document follows them, sent twice.
        public double SendProbe(byte[] document, int leadMs)
        {
            output.Enqueue(new float[leadMs * Ms]);         // lets the call settle, and shows whether it survives
            probeEnds.Clear();
            for (int n = 0; n < ProbeCount; n++)
                for (int id = 1; id < Modem.Profiles.Length; id++)
                {
                    var b = new byte[Modem.Profiles[id].BodyBytes];
                    new Random(id * 100 + n).NextBytes(b);
                    b[0] = ProbeSession << 4; b[1] = (byte)n;
                    PlayProbe(Modem.Profiles[id], b);
                }
            if (document != null)
                for (int round = 0; round < 2; round++)
                    for (int i = 0; i * GiftChunk < document.Length; i++)
                    {
                        var b = new byte[Modem.Profiles[GiftProfile].BodyBytes];
                        b[0] = ProbeSession << 4; b[1] = (byte)(GiftBase + i); b[2] = (byte)document.Length; b[3] = (byte)(document.Length >> 8);
                        Array.Copy(document, i * GiftChunk, b, Header, Math.Min(GiftChunk, document.Length - i * GiftChunk));
                        PlayProbe(Modem.Profiles[GiftProfile], b);
                    }
            return (double)QueueLength() / Modem.Rate;
        }
        void PlayProbe(Profile p, byte[] b)
        {
            Play(Modem.Send(p, b));
            probeEnds[p.Id << 8 | b[1]] = clock + QueueLength() - Gap;
        }
        public void ResetProbe() { gift.Clear(); giftDone = false; probeEnds.Clear(); probeSeen.Clear(); Array.Clear(probeHeard, 0, probeHeard.Length); }
        void OnProbe(Profile p, byte[] b)
        {
            long end;
            if (probeEnds.TryGetValue(p.Id << 8 | b[1], out end))
            {
                Log(string.Format("test packet p{0} #{1} back after {2:0.00}s", p.Id, b[1], (clock - end) / (double)Modem.Rate));
                // Heard before it was even sent: that is a recording of an earlier test, and it counts.
                if (clock - end > -200 * Ms && clock - end < LocalEcho) return;
            }
            if (b[1] >= GiftBase) { OnGift(b); return; }
            if (b[1] >= ProbeCount || !probeSeen.Add(p.Id * 100 + b[1])) return;
            probeHeard[p.Id]++;
            ProbeHeard(p.Id, probeHeard[p.Id], ProbeCount);
        }

        void OnGift(byte[] b)
        {
            int length = b[2] | b[3] << 8, parts = (length + GiftChunk - 1) / GiftChunk;
            if (giftDone || length == 0 || parts > 100) return;
            gift[b[1] - GiftBase] = b;
            var whole = new byte[length];
            for (int i = 0; i < parts; i++)
            {
                byte[] part; if (!gift.TryGetValue(i, out part)) return;
                Array.Copy(part, Header, whole, i * GiftChunk, Math.Min(GiftChunk, length - i * GiftChunk));
            }
            giftDone = true;
            GiftReceived(whole);
        }

        // ---- packing: [deflated?][name length][name][data] ----
        // Word and other Office files are taken apart and packed by content (3), anything
        // else directly (2); the ordinary way stays when neither is smaller.
        // A packed body (1-3) ends with "KFC1" and the CRC of what it unpacks to. An older copy
        // stops reading where the packed data ends, so it never sees them.
        public const int MaxOpen = Squeeze.MaxOpen;     // גודל המסמך הפרוס, לכל היותר
        public static byte[] PackBest(string name, byte[] data)
        {
            byte[] best = Pack(name, data); int head = 2 + best[1];
            uint check = Modem.Crc32(data, data.Length);
            uint check3 = 0;
            for (int kind = 2; kind <= 3; kind++)
            {
                byte[] z = null;
                try
                {
                    if (kind == 3 && data.Length > 4 && data[0] == 'P' && data[1] == 'K')
                    {
                        z = Squeeze.PackZip(data);
                        if (z != null) { byte[] parts = Squeeze.Unpack(z); if (!Squeeze.SameParts(data, Squeeze.BuildZip(parts))) z = null; else check3 = Modem.Crc32(parts, parts.Length); }
                    }
                    if (kind == 2 && data.Length < 1 << 20) z = Squeeze.Pack(data);
                }
                catch (InvalidDataException) { }        // looked like a zip but is not one
                if (z == null || head + z.Length >= best.Length) continue;
                var r = new byte[head + z.Length]; Array.Copy(best, r, head); r[0] = (byte)kind; Array.Copy(z, 0, r, head, z.Length); best = r;
            }
            if (best[0] == 0) return best;              // לא דחוס: ה-CRC של החבילה מכסה את התוכן עצמו
            var sealedUp = new byte[best.Length + 8]; Array.Copy(best, sealedUp, best.Length);
            Put(sealedUp, best.Length, Seal); Put(sealedUp, best.Length + 4, best[0] == 3 ? check3 : check);
            return sealedUp;
        }
        const uint Seal = 0x3143464B;                   // "KFC1"
        static void Verify(byte[] r, byte[] content)
        {
            if (r.Length >= 10 && Get(r, r.Length - 8) == Seal && Get(r, r.Length - 4) != Modem.Crc32(content, content.Length))
                throw new InvalidDataException("content checksum");
        }
        public static byte[] Pack(string name, byte[] data)
        {
            byte[] nm = Encoding.UTF8.GetBytes(name);
            while (nm.Length > 200) { name = name.Substring(1); nm = Encoding.UTF8.GetBytes(name); }
            var ms = new MemoryStream();
            using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true)) z.Write(data, 0, data.Length);
            bool small = ms.Length < data.Length;
            byte[] body = small ? ms.ToArray() : data;
            var r = new byte[2 + nm.Length + body.Length];
            r[0] = (byte)(small ? 1 : 0); r[1] = (byte)nm.Length;
            Array.Copy(nm, 0, r, 2, nm.Length); Array.Copy(body, 0, r, 2 + nm.Length, body.Length);
            return r;
        }
        public static void Unpack(byte[] r, out string name, out byte[] data)
        {
            int n = r[1];
            name = Encoding.UTF8.GetString(r, 2, n);
            if (r[0] >= 2)
            {
                var z = new byte[r.Length - 2 - n]; Array.Copy(r, 2 + n, z, 0, z.Length);
                data = Squeeze.Unpack(z); Verify(r, data); if (r[0] == 3) data = Squeeze.BuildZip(data); return;
            }
            var src = new MemoryStream(r, 2 + n, r.Length - 2 - n);
            var dst = new MemoryStream();
            if (r[0] == 1)
            {
                using (var z = new DeflateStream(src, CompressionMode.Decompress))
                {
                    var buf = new byte[65536]; int k;
                    while ((k = z.Read(buf, 0, buf.Length)) > 0)
                    {
                        dst.Write(buf, 0, k);
                        if (dst.Length > MaxOpen) throw new InvalidDataException("too large");
                    }
                }
            }
            else src.CopyTo(dst);
            data = dst.ToArray();
            if (r[0] == 1) Verify(r, data);
        }

        static void Put(byte[] b, int o, uint v) { for (int i = 0; i < 4; i++) b[o + i] = (byte)(v >> (8 * i)); }
        static uint Get(byte[] b, int o) { return (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24); }
    }
}
