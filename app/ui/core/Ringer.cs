// הצלצול של שיחה נכנסת: צליל לבחירה שנשמר בתוכנה, והקראת שם המתקשר.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace FaksKol.App
{
    // קובצי WAV פשוטים (PCM): קריאה, כתיבה והחלפה
    internal sealed class WavFile
    {
        public int Channels, Rate, Bits, Frames;
        public byte[] Data;

        /// <summary>זורק InvalidDataException כשזה לא קובץ WAV שאפשר לנגן.</summary>
        public static WavFile Read(string path, bool withData)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                Stream s = r.BaseStream;
                if (s.Length < 12 || Tag(r) != "RIFF") throw new InvalidDataException("not a wav file");
                r.ReadUInt32();
                if (Tag(r) != "WAVE") throw new InvalidDataException("not a wav file");
                var wav = new WavFile();
                int block = 0;
                while (s.Position + 8 <= s.Length)
                {
                    string id = Tag(r);
                    long size = r.ReadUInt32();
                    long next = s.Position + size + (size & 1);
                    if (id == "fmt ")
                    {
                        if (size < 16) throw new InvalidDataException("bad format chunk");
                        int format = r.ReadUInt16();
                        if (format != 1 && format != 0xFFFE) throw new InvalidDataException("not PCM");
                        wav.Channels = r.ReadUInt16();
                        wav.Rate = r.ReadInt32();
                        r.ReadInt32();
                        r.ReadUInt16();
                        wav.Bits = r.ReadUInt16();
                        block = wav.Channels * ((wav.Bits + 7) / 8);
                        if (block <= 0 || wav.Rate <= 0) throw new InvalidDataException("bad format chunk");
                    }
                    else if (id == "data")
                    {
                        if (block == 0) throw new InvalidDataException("data before format");
                        long length = Math.Min(size, s.Length - s.Position);
                        wav.Frames = (int)(length / block);
                        if (withData) wav.Data = r.ReadBytes(wav.Frames * block);
                        return wav;
                    }
                    if (next > s.Length) break;
                    s.Position = next;
                }
                throw new InvalidDataException("no data chunk");
            }
        }

        static string Tag(BinaryReader r) { return Encoding.ASCII.GetString(r.ReadBytes(4)); }

        public static void Write(string path, int channels, int rate, int bits, byte[] data)
        {
            int block = channels * ((bits + 7) / 8);
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + data.Length);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16);
                w.Write((short)1);
                w.Write((short)channels);
                w.Write(rate);
                w.Write(rate * block);
                w.Write((short)block);
                w.Write((short)bits);
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write(data.Length);
                w.Write(data);
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileExW(string from, string to, int flags);

        /// <summary>מחליף את הקובץ בבת אחת, גם כשהיעד כבר קיים. זורק IOException.</summary>
        public static void Replace(string from, string to)
        {
            if (!MoveFileExW(from, to, 1))
                throw new IOException("replace failed: " + Marshal.GetLastWin32Error());
        }
    }

    /// <summary>כל הקריאות מה-thread הראשי. post(f) מריץ את f ב-thread הראשי.</summary>
    public class Ringer
    {
        static readonly string Media = Path.Combine(Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows", "Media");
        static readonly string Default = Path.Combine(Media, "Ring01.wav");
        const double Pause = 1.0;           // שניות של שקט אחרי כל הקראה
        const int Patience = 2500;          // מילישניות לחכות להקראה לפני שמצלצלים רגיל

        const int SndAsync = 0x1, SndNoDefault = 0x2, SndLoop = 0x8, SndFilename = 0x20000;

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern bool PlaySoundW(string sound, IntPtr module, int flags);

        readonly string _folder;
        readonly Func<string> _announceMode;
        readonly Action<int, Action> _after;
        readonly Action<Action> _post;
        readonly string _copy;              // העותק שלנו: לא תלוי בקובץ המקורי
        readonly string _rings;             // צלילים מהמחשב, לקבוצות ולאנשי קשר
        int _turn;

        public string Text = "";
        public string Ring = "";

        public Ringer(string folder, Func<string> announceMode, Action<int, Action> after, Action<Action> post)
        {
            _folder = folder;
            _announceMode = announceMode;
            _after = after;
            _post = post;
            _copy = Path.Combine(folder, "ringtone.wav");
            _rings = Path.Combine(folder, "rings");
        }

        /// <summary>מריץ את Voice.exe ומחכה. מחזיר את קוד היציאה.</summary>
        internal static int RunVoice(int seconds, params string[] args)
        {
            string output, error;
            int code = Proc.Run(Assets.File_("Voice.exe"), seconds, out output, out error, null, args);
            if (code != 0) Log.Warn("voice {0}: exit={1} {2}", args[0], code, error.Length > 500 ? error.Substring(0, 500) : error);
            return code;
        }

        /// <summary>הצלצולים של Windows: שם לתצוגה -> קובץ.</summary>
        public static List<KeyValuePair<string, string>> Builtin()
        {
            var list = new List<KeyValuePair<string, string>>();
            string[][] kinds = { new[] { "Ring", "צלצול" }, new[] { "Alarm", "שעון מעורר" } };
            foreach (var kind in kinds)
            {
                string[] files;
                try { files = Directory.GetFiles(Media, kind[0] + "??.wav"); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                Array.Sort(files, StringComparer.Ordinal);
                var pattern = new Regex("^" + kind[0] + @"([0-9][0-9])\.wav$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                foreach (var file in files)
                {
                    var m = pattern.Match(Path.GetFileName(file));
                    if (m.Success) list.Add(new KeyValuePair<string, string>(kind[1] + " " + int.Parse(m.Groups[1].Value), file));
                }
            }
            return list;
        }

        // ── ניגון ──
        /// <summary>ring: שם של צלצול מיוחד למתקשר הזה, או ריק.</summary>
        public void Start(string text, string ring = "")
        {
            _turn++;
            Ring = ring;
            Text = text;
            int turn = _turn;
            string mode = _announceMode() ?? "off";
            if (mode == "off" || string.IsNullOrEmpty(text)) { PlayRing(); return; }
            bool late = false, done = false;

            Action<string> spoken = path =>
            {
                if (turn != _turn || (late && (mode == "once" || path == null))) return;
                if (path == null)
                {
                    _turn++;
                    PlayRing();
                    return;
                }
                done = true;
                if (mode == "always") PlayFile(path, SndLoop);
                else
                {
                    PlayFile(path, 0);
                    _after(Length(path), () => { if (turn == _turn) PlayRing(); });
                }
            };

            _after(Patience, () =>
            {
                if (turn == _turn && !done)
                {
                    late = true;
                    PlayRing();
                }
            });
            Speech(text, spoken);
        }

        public void Stop()
        {
            _turn++;
            PlaySoundW(null, IntPtr.Zero, 0);
        }

        public void TryRing(string ring = "")
        {
            _turn++;
            PlayFile(FileFor(ring), 0);
        }

        public void Play(string path)
        {
            _turn++;
            PlayFile(path, 0);
        }

        public void TrySpeech(string text, Action failed)
        {
            _turn++;
            int turn = _turn;
            Speech(text, path =>
            {
                if (turn != _turn) return;
                if (path != null) PlayFile(path, 0);
                else failed();
            });
        }

        /// <summary>כל הצלצולים שאפשר לבחור לקבוצה או לאיש קשר.</summary>
        public List<string> Names()
        {
            var names = new List<string>();
            foreach (var pair in Builtin()) names.Add(pair.Key);
            var own = new List<string>();
            try
            {
                if (Directory.Exists(_rings))
                    foreach (var file in Directory.GetFiles(_rings, "*.wav"))
                        if (file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) own.Add(Path.GetFileNameWithoutExtension(file));
            }
            catch (IOException e) { Log.Warn("rings: {0}", e.Message); }
            catch (UnauthorizedAccessException e) { Log.Warn("rings: {0}", e.Message); }
            own.Sort(StringComparer.Ordinal);
            names.AddRange(own);
            return names;
        }

        /// <summary>מוסיף צליל מהמחשב. done(השם שלו, או ריק כשלא הצליח)</summary>
        public void Add(string source, Action<string> done)
        {
            string name = Regex.Replace(Path.GetFileNameWithoutExtension(source), @"[<>:""/\\|?*\x00-\x1f]", "").Trim('.', ' ');
            if (name.Length > 60) name = name.Substring(0, 60);
            if (name.Length == 0) name = "צליל";
            string first = name;
            var taken = new HashSet<string>(Names(), StringComparer.OrdinalIgnoreCase);
            for (int i = 2; taken.Contains(name); i++) name = first + " (" + i + ")";
            try { Directory.CreateDirectory(_rings); }
            catch (Exception e)
            {
                Log.Warn("ringtone: {0}", e.Message);
                done("");
                return;
            }
            string chosen = name;
            Choose(source, ok => done(ok ? chosen : ""), Path.Combine(_rings, chosen + ".wav"));
        }

        string FileFor(string ring)
        {
            if (!string.IsNullOrEmpty(ring))
            {
                string special = null;
                foreach (var pair in Builtin()) if (pair.Key == ring) special = pair.Value;
                if (special == null && ring.IndexOfAny(Path.GetInvalidFileNameChars()) < 0) special = Path.Combine(_rings, ring + ".wav");
                if (special != null && File.Exists(special)) return special;
            }
            return File.Exists(_copy) ? _copy : Default;
        }

        void PlayRing() { PlayFile(FileFor(Ring), SndLoop); }

        static void PlayFile(string path, int flags)
        {
            if (!PlaySoundW(path, IntPtr.Zero, SndFilename | SndAsync | SndNoDefault | flags))
                Log.Warn("play {0}: failed", path);
        }

        static int Length(string path)
        {
            try
            {
                var w = WavFile.Read(path, false);
                return (int)Math.Round((double)w.Frames / w.Rate * 1000);
            }
            catch (Exception e)
            {
                Log.Warn("play {0}: {1}", path, e.Message);
                return 0;
            }
        }

        // ── הקראה ──
        // done מקבל את קובץ ההקראה, או null כשלא הצליח
        void Speech(string text, Action<string> done)
        {
            var name = new StringBuilder();
            using (var sha = SHA1.Create())
                foreach (byte b in sha.ComputeHash(Encoding.UTF8.GetBytes(text))) name.Append(b.ToString("x2"));
            string path = Path.Combine(Path.Combine(_folder, "speech"), name.ToString(0, 20) + ".wav");
            if (File.Exists(path)) { done(path); return; }

            Proc.Background(() =>
            {
                bool ok = false;
                string tmp = path + "." + Thread.CurrentThread.ManagedThreadId;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    if (RunVoice(60, "say", tmp, text) == 0)
                    {
                        var w = WavFile.Read(tmp, true);
                        int silence = (int)(w.Rate * Pause) * w.Channels * ((w.Bits + 7) / 8);
                        var data = new byte[w.Data.Length + silence];
                        Buffer.BlockCopy(w.Data, 0, data, 0, w.Data.Length);
                        WavFile.Write(tmp, w.Channels, w.Rate, w.Bits, data);
                        WavFile.Replace(tmp, path);
                        ok = true;
                    }
                }
                catch (Exception e) { Log.Warn("speech: {0}", e.Message); }
                _post(() => done(ok ? path : null));
            });
        }

        // ── בחירת צלצול ──
        /// <summary>מעתיק את הצליל לתוך התוכנה. done(הצליח?)</summary>
        public void Choose(string source, Action<bool> done, string to = null)
        {
            string target = to ?? _copy;
            string fresh = target.Substring(0, target.Length - 4) + ".new";

            Proc.Background(() =>
            {
                bool ok = false;
                try
                {
                    if (string.Equals(Path.GetDirectoryName(source), Media, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(source, fresh, true);
                        ok = true;
                    }
                    else ok = RunVoice(60, "convert", Path.GetFullPath(source), fresh) == 0;
                    if (ok) ok = WavFile.Read(fresh, false).Frames > 0;
                }
                catch (Exception e)
                {
                    Log.Warn("ringtone: {0}", e.Message);
                    ok = false;
                }

                _post(() =>
                {
                    bool good = ok;
                    try
                    {
                        if (ok) WavFile.Replace(fresh, target);
                        else if (File.Exists(fresh)) File.Delete(fresh);
                    }
                    catch (Exception e)
                    {
                        Log.Warn("ringtone: {0}", e.Message);
                        good = false;
                    }
                    done(good);
                });
            });
        }
    }
}
