// תשתית משותפת: יומן, JSON, תהליכי עזר ונתיבים.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace FaksKol.App
{
    public static class AppInfo
    {
        public const string Name = "פקס-קול";
        public const string Version = "0.0.1.0";     // חייב להתאים ל-AppxManifest.xml
        public static string ShortVersion { get { return Version.EndsWith(".0") ? Version.Substring(0, Version.Length - 2) : Version; } }
    }

    public static class Log
    {
        static readonly object Gate = new object();
        static readonly Queue<string> Waiting = new Queue<string>();      // הכונן מנותק: השורות מחכות בזיכרון
        public static string Path;

        public static void Info(string format, params object[] args) { Write("INFO", format, args); }
        public static void Warn(string format, params object[] args) { Write("WARNING", format, args); }
        public static void Error(string format, params object[] args) { Write("ERROR", format, args); }

        static void Write(string level, string format, object[] args)
        {
            string text = args == null || args.Length == 0 ? format : string.Format(format, args);
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss,fff") + " [" + level + "] " + text + "\r\n";
            lock (Gate)
            {
                if (Path == null) return;
                try
                {
                    var info = new FileInfo(Path);
                    if (info.Exists && info.Length > 2000000)
                    {
                        if (File.Exists(Path + ".2")) File.Delete(Path + ".2");
                        if (File.Exists(Path + ".1")) File.Move(Path + ".1", Path + ".2");
                        File.Move(Path, Path + ".1");
                    }
                    while (Waiting.Count > 0) { File.AppendAllText(Path, Waiting.Peek(), new UTF8Encoding(false)); Waiting.Dequeue(); }
                    File.AppendAllText(Path, line, new UTF8Encoding(false));
                }
                catch (IOException) { Keep(line); }
                catch (UnauthorizedAccessException) { Keep(line); }
            }
        }

        static void Keep(string line)
        {
            Waiting.Enqueue(line);
            while (Waiting.Count > 5000) Waiting.Dequeue();
        }

        public static void Close() { lock (Gate) Path = null; }
    }

    // הודעה מרכיב עזר, או אובייקט מקובץ JSON
    public static class Json
    {
        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 }; }

        /// <summary>אובייקטים חוזרים כ-Dictionary&lt;string, object&gt;, מערכים כ-object[] (או ArrayList).</summary>
        public static object Parse(string text) { return Serializer().DeserializeObject(text); }
        public static string Write(object value) { return Serializer().Serialize(value); }

        public static Dictionary<string, object> ParseObject(string text)
        {
            try { return Parse(text) as Dictionary<string, object>; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        public static string Str(IDictionary<string, object> m, string key, string other = "")
        {
            object v;
            if (m == null || !m.TryGetValue(key, out v) || v == null) return other;
            return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }

        public static bool Bool(IDictionary<string, object> m, string key, bool other = false)
        {
            object v;
            if (m == null || !m.TryGetValue(key, out v) || v == null) return other;
            if (v is bool) return (bool)v;
            return string.Equals(Convert.ToString(v), "True", StringComparison.OrdinalIgnoreCase);
        }

        public static int Int(IDictionary<string, object> m, string key, int other = 0)
        {
            object v;
            int n;
            if (m == null || !m.TryGetValue(key, out v) || v == null) return other;
            return int.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), out n) ? n : other;
        }

        public static Dictionary<string, object> Obj(IDictionary<string, object> m, string key)
        {
            object v;
            return m != null && m.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        public static IEnumerable<object> List(IDictionary<string, object> m, string key)
        {
            object v;
            var list = m != null && m.TryGetValue(key, out v) ? v as IEnumerable : null;
            if (list == null || list is string) yield break;
            foreach (var item in list) yield return item;
        }

        /// <summary>כתיבה בטוחה: כיבוי באמצע לא מוחק את הקובץ הקודם. זורק IOException.</summary>
        public static void Save(string path, object value)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, Write(value), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }

    public static class Clock
    {
        static readonly Stopwatch Watch = Stopwatch.StartNew();
        /// <summary>שניות, לא מושפע משינוי השעון.</summary>
        public static double Now { get { return Watch.Elapsed.TotalSeconds; } }
    }

    public static class Proc
    {
        /// <summary>שורת פקודה עם מירכאות לפי הכללים של Windows.</summary>
        public static string Args(params string[] args)
        {
            var sb = new StringBuilder();
            foreach (var a in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"', '\n' }) < 0) { sb.Append(a); continue; }
                sb.Append('"');
                int slashes = 0;
                foreach (char c in a)
                {
                    if (c == '\\') { slashes++; continue; }
                    if (c == '"') sb.Append('\\', slashes * 2 + 1);
                    else sb.Append('\\', slashes);
                    slashes = 0;
                    sb.Append(c);
                }
                sb.Append('\\', slashes * 2).Append('"');
            }
            return sb.ToString();
        }

        public static ProcessStartInfo Hidden(string file, params string[] args)
        {
            return new ProcessStartInfo(file, Args(args)) { UseShellExecute = false, CreateNoWindow = true };
        }

        /// <summary>מריץ ומחכה. מחזיר את קוד היציאה; -1 כשלא נפתח או לא נגמר בזמן.</summary>
        public static int Run(string file, int seconds, out string output, out string error, string input = null, params string[] args)
        {
            output = error = "";
            var info = Hidden(file, args);
            info.RedirectStandardOutput = info.RedirectStandardError = true;
            info.RedirectStandardInput = input != null;
            info.StandardOutputEncoding = info.StandardErrorEncoding = Encoding.UTF8;
            try
            {
                using (var p = Process.Start(info))
                {
                    var text = new StringBuilder();
                    var bad = new StringBuilder();
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (text) text.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (bad) bad.AppendLine(e.Data); };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (input != null) { p.StandardInput.Write(input); p.StandardInput.Close(); }
                    if (!p.WaitForExit(seconds * 1000))
                    {
                        p.Kill();
                        error = "timeout";
                        return -1;
                    }
                    p.WaitForExit();
                    lock (text) output = text.ToString().Trim();
                    lock (bad) error = bad.ToString().Trim();
                    return p.ExitCode;
                }
            }
            catch (System.ComponentModel.Win32Exception e) { error = e.Message; return -1; }
            catch (IOException e) { error = e.Message; return -1; }
        }

        public static void Background(Action work)
        {
            new Thread(() =>
            {
                try { work(); }
                catch (Exception e) { Log.Error("background: {0}", e); }
            }) { IsBackground = true }.Start();
        }

        public static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception e) { Log.Warn("open {0}: {1}", target, e.Message); }
        }
    }

    // תהליך עזר שמדבר בשורות: כותבים לו פקודות, והוא עונה ב-UTF-8
    public sealed class LineProcess
    {
        readonly Process _p;
        readonly StreamWriter _input;

        public LineProcess(string file, params string[] args)
        {
            var info = Proc.Hidden(file, args);
            info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
            info.StandardOutputEncoding = info.StandardErrorEncoding = Encoding.UTF8;
            _p = Process.Start(info);
            _input = new StreamWriter(_p.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        }

        /// <summary>חוסם: שורה אחרי שורה עד שהתהליך סוגר את הפלט. להפעיל מ-thread ברקע.</summary>
        public IEnumerable<string> Lines()
        {
            string line;
            while ((line = _p.StandardOutput.ReadLine()) != null) yield return line;
        }

        public string ReadErrors() { return _p.StandardError.ReadToEnd().Trim(); }

        /// <summary>stderr שלא קוראים ממלא את הצינור ותוקע את התהליך.</summary>
        public void DropErrors() { _p.ErrorDataReceived += (s, e) => { }; _p.BeginErrorReadLine(); }

        public bool Send(string line)
        {
            try
            {
                lock (_input) _input.WriteLine(line);
                return true;
            }
            catch (IOException) { return false; }
            catch (ObjectDisposedException) { return false; }
        }

        public bool Running { get { return !_p.HasExited; } }
        public int WaitExit() { _p.WaitForExit(); return _p.ExitCode; }
        public bool WaitExit(int ms) { return _p.WaitForExit(ms); }

        public void Kill()
        {
            try { if (!_p.HasExited) _p.Kill(); }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
        }

        /// <summary>מבקש להיסגר, ואחרי seconds סוגר בכוח.</summary>
        public void Quit(string command, int seconds)
        {
            if (!Running) return;
            Send(command);
            try { _input.Close(); }
            catch (IOException) { }
            if (!_p.WaitForExit(seconds * 1000)) Kill();
        }
    }

    // קובצי העזר (HfpBridge.exe, Voice.exe, Fax.exe ועוד) נמצאים בתוך קובץ התוכנה, ונפרסים לתיקייה קבועה
    public static class Assets
    {
        static readonly object Gate = new object();

        public static string LocalData
        {
            get
            {
                string d = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FaksKol");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string Folder { get { return System.IO.Path.Combine(LocalData, "bridge-" + AppInfo.Version); } }

        public static bool Has(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceInfo(name) != null; }

        public static byte[] Bytes(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) return null;
                var m = new MemoryStream();
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        /// <summary>הנתיב של קובץ עזר, אחרי שנפרס.</summary>
        public static string File_(string name)
        {
            string path = System.IO.Path.Combine(Folder, name);
            lock (Gate)
            {
                var data = Bytes(name);
                if (data == null) return path;
                try
                {
                    Directory.CreateDirectory(Folder);
                    if (!File.Exists(path) || !Same(File.ReadAllBytes(path), data)) File.WriteAllBytes(path, data);
                }
                catch (IOException e) { Log.Warn("unpack {0}: {1}", name, e.Message); }         // למשל עותק שני של התוכנה פתוח
                catch (UnauthorizedAccessException e) { Log.Warn("unpack {0}: {1}", name, e.Message); }
            }
            return path;
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
