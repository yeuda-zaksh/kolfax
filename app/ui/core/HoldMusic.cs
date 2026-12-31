// מוזיקת המתנה: המתקשר שומע מנגינה במקום את המיקרופון.
//
// Windows שולח לשיחה רק את מה שנכנס מהמיקרופון. לכן צריך מיקרופון מדומה, VB-CABLE של VB-Audio.
// הרישיון שלו לא מרשה לצרף אותו להתקנה של תוכנה אחרת, ולכן הוא יורד מהאתר שלו רק כשהמשתמש מבקש.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace FaksKol.App
{
    /// <summary>onEvent מקבל, מ-thread אחר: "ready" / "back" / "failed" לפני שהתחיל / "lost" נפל באמצע.</summary>
    public class HoldMusic
    {
        const string Site = "https://vb-audio.com/Cable/";
        const string Pack = "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip";
        const int Size = 1324680;
        const string Sha = "bc44e8974191a5a2427d6c979e2dab08dbb09925f3f435dfa2f0ba3e45b6eb90";
        const int Rate = 16000;
        const int C = 0, D = 2, E = 4, F = 5, G = 7, A = 9, B = 11;

        public static readonly string[] Tunes = { "מנגינה רגועה", "מנגינה שמחה", "פעמונים" };

        // לכל מנגינה: שניות לצליל, ואקורדים. כל אקורד מנוגן צליל אחרי צליל
        static readonly double[] Steps = { .34, .2, .5 };

        static int[][] Chords(int tune)
        {
            var list = new List<int[]>();
            if (tune == 0)
            {
                for (int i = 0; i < 2; i++)
                {
                    list.Add(new[] { C, E, G, C + 12 });
                    list.Add(new[] { A - 12, C, E, A });
                    list.Add(new[] { F - 12, C, F, A });
                    list.Add(new[] { G - 12, D, G, B });
                }
                list.Add(new[] { E, G, C + 12, E + 12 });
                list.Add(new[] { A - 12, E, A, C + 12 });
                list.Add(new[] { F - 12, A, C + 12, F + 12 });
                list.Add(new[] { G - 12, B, D + 12, G });
            }
            else if (tune == 1)
            {
                for (int i = 0; i < 2; i++)
                {
                    list.Add(new[] { G - 12, D, G, B, D + 12, B });
                    list.Add(new[] { E, G, B, E + 12, B, G });
                    list.Add(new[] { C, G, C + 12, E + 12, C + 12, G });
                    list.Add(new[] { D, A, D + 12, F + 13, D + 12, A });
                }
            }
            else
            {
                for (int i = 0; i < 2; i++)
                {
                    list.Add(new[] { G + 12, E + 12, C + 12 });
                    list.Add(new[] { A, D + 12, F + 12 });
                    list.Add(new[] { E + 12, C + 12, A });
                    list.Add(new[] { D + 12, B, G });
                }
            }
            return list.ToArray();
        }

        // כותב את אחת המנגינות המוכנות לקובץ
        static void Compose(string name, string path)
        {
            int tune = Math.Max(0, Array.IndexOf(Tunes, name));
            double step = Steps[tune];
            var notes = new List<int>();
            foreach (var chord in Chords(tune)) notes.AddRange(chord);
            int total = (int)(notes.Count * step * Rate);
            var samples = new double[total];
            for (int i = 0; i < notes.Count; i++)
            {
                double freq = 2 * Math.PI * 261.63 * Math.Pow(2, notes[i] / 12.0) / Rate;
                int start = (int)(i * step * Rate);
                for (int j = 0; j < (int)(1.4 * Rate); j++)
                {
                    double t = (double)j / Rate;
                    samples[(start + j) % total] += Math.Min(1, t * 200) * Math.Exp(-3 * t)
                        * (Math.Sin(freq * j) + .3 * Math.Sin(2 * freq * j) * Math.Exp(-3 * t));
                }
            }
            double top = 0;
            foreach (var v in samples) top = Math.Max(top, Math.Abs(v));
            var data = new byte[total * 2];
            for (int i = 0; i < total; i++)
            {
                short s = (short)(samples[i] / top * 14000);
                data[i * 2] = (byte)s;
                data[i * 2 + 1] = (byte)(s >> 8);
            }
            WavFile.Write(path, 1, Rate, 16, data);
        }

        static int Voice(params string[] args) { return Ringer.RunVoice(20, args); }

        static string StateFile { get { return System.IO.Path.Combine(Assets.LocalData, "microphone.txt"); } }

        /// <summary>מחזיר את המיקרופון, אם נשאר מוחלף: המחשב כבה באמצע המתנה, או שהתקנת הרכיב החליפה אותו.</summary>
        public static void Restore()
        {
            if (File.Exists(StateFile)) Log.Info("restoring the microphone: {0}", Voice("restore", StateFile));
        }

        /// <summary>האם הרכיב מותקן ופועל.</summary>
        public static bool HasCable() { return Voice("cable") == 0; }

        /// <summary>מוריד את הרכיב מהאתר שלו, ובודק שזה בדיוק הקובץ המוכר. מחזיר את תוכנת ההתקנה.</summary>
        public static string Fetch()
        {
            string folder = System.IO.Path.Combine(Assets.LocalData, "cable");
            Directory.CreateDirectory(folder);
            string pack = System.IO.Path.Combine(folder, "pack.zip");
            if (!Known(pack))
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var request = (HttpWebRequest)WebRequest.Create(Pack);
                request.UserAgent = "Diburit";
                request.Timeout = request.ReadWriteTimeout = 30000;
                using (var response = request.GetResponse())
                using (var input = response.GetResponseStream())
                using (var output = File.Create(pack))
                {
                    var buffer = new byte[65536];
                    int left = Size + 1, n;         // לא יותר ממה שמצפים לו
                    while (left > 0 && (n = input.Read(buffer, 0, Math.Min(buffer.Length, left))) > 0)
                    {
                        output.Write(buffer, 0, n);
                        left -= n;
                    }
                }
                if (!Known(pack))
                {
                    File.Delete(pack);
                    throw new InvalidDataException("not the known file");
                }
            }
            using (var zip = ZipFile.OpenRead(pack))
            {
                string root = System.IO.Path.GetFullPath(folder) + "\\";
                foreach (var entry in zip.Entries)
                {
                    string to = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, entry.FullName));
                    if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    if (entry.Name.Length == 0) { Directory.CreateDirectory(to); continue; }
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to));
                    entry.ExtractToFile(to, true);
                }
            }
            return System.IO.Path.Combine(folder, "VBCABLE_Setup_x64.exe");
        }

        static bool Known(string pack)
        {
            try
            {
                var info = new FileInfo(pack);
                if (!info.Exists || info.Length != Size) return false;
                using (var sha = SHA256.Create())
                using (var f = info.OpenRead())
                    return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant() == Sha;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>פותח את חלון ההתקנה של הרכיב, אחרי אישור מנהל, ומחכה שייסגר. false: לא אישרו.</summary>
        public static bool RunSetup(string exe)
        {
            if (!File.Exists(StateFile)) Voice("keep", StateFile);          // ההתקנה מחליפה לפעמים את הרמקול ואת המיקרופון
            var info = new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = System.IO.Path.GetDirectoryName(exe)
            };
            try
            {
                using (var p = Process.Start(info))
                    if (p != null) p.WaitForExit();
            }
            catch (Win32Exception e)
            {
                if (e.NativeErrorCode == 1223) return false;
                throw;
            }
            return true;
        }

        public static void OpenSite() { Proc.Open(Site); }

        sealed class Session
        {
            public LineProcess Process;
            public volatile bool Asked;         // ביקשנו ממנו להיסגר, אז זו לא נפילה
        }

        readonly Action<string> _onEvent;
        volatile Session _session;

        public readonly string Path;

        public HoldMusic(string folder, Action<string> onEvent)
        {
            Path = System.IO.Path.Combine(folder, "holdmusic.wav");
            _onEvent = onEvent;
        }

        public bool Running { get { return _session != null; } }

        public void Start(string name)
        {
            if (Running) return;
            Proc.Background(() => Run(name));
        }

        public void Prepare(string name)
        {
            if (!File.Exists(Path)) Compose(name, Path);
        }

        void Run(string name)
        {
            var session = new Session();
            try
            {
                Prepare(name);
                session.Process = new LineProcess(Assets.File_("Voice.exe"), "hold", Path, StateFile);
                _session = session;
            }
            catch (Exception e)
            {
                Log.Error("hold music: {0}", e.Message);
                _onEvent("failed");
                return;
            }
            var proc = session.Process;
            bool ready = false;
            foreach (var raw in proc.Lines())
            {
                string line = raw.Trim();
                Log.Info("hold music: {0}", line);
                ready = ready || line == "ready";
                if (line == "ready" || line == "back") _onEvent(line);
            }
            string error = proc.ReadErrors();
            int code = proc.WaitExit();
            Log.Info("hold music: exit={0} {1}", code, error.Length > 800 ? error.Substring(0, 800) : error);
            if (!session.Asked)
            {
                _onEvent(ready ? "lost" : "failed");
                if (ready) Thread.Sleep(1000);      // קודם השיחה מושתקת, ורק אז המיקרופון חוזר: שלא ישמעו פתאום את החדר
            }
            Restore();                              // אם נסגר בכוח, הוא לא הספיק להחזיר בעצמו
            if (_session == session) _session = null;
        }

        public void Resume()
        {
            var session = _session;
            if (session != null) session.Process.Send("resume");
        }

        public void Stop(bool wait = false)
        {
            var session = _session;
            if (session == null) return;
            session.Asked = true;
            session.Process.Send("stop");
            _session = null;
            if (!wait) return;
            if (!session.Process.WaitExit(3000))
            {
                Log.Warn("hold music did not stop");
                session.Process.Kill();
                session.Process.WaitExit(3000);
            }
            Restore();
        }

        /// <summary>source: קובץ מהמחשב, או ריק למנגינה מוכנה. done(הצליח?) נקרא מ-thread אחר.</summary>
        public void Choose(string name, string source, Action<bool> done)
        {
            string fresh = Path + ".new.wav";
            Proc.Background(() =>
            {
                bool ok = false;
                try
                {
                    if (!string.IsNullOrEmpty(source))
                        ok = Ringer.RunVoice(60, "convert", System.IO.Path.GetFullPath(source), fresh, "hold") == 0;
                    else
                    {
                        Compose(name, fresh);
                        ok = true;
                    }
                    if (ok)
                    {
                        var w = WavFile.Read(fresh, false);
                        ok = w.Rate == Rate && w.Channels == 1 && w.Frames > Rate;
                    }
                    if (ok) WavFile.Replace(fresh, Path);
                }
                catch (Exception e)
                {
                    Log.Warn("hold music: {0}", e.Message);
                    ok = false;
                }
                try { if (!ok && File.Exists(fresh)) File.Delete(fresh); }
                catch (Exception e) { Log.Warn("hold music: {0}", e.Message); }
                done(ok);
            });
        }
    }
}
