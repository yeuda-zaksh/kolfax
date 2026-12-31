// עדכון מתוך התוכנה: בודק אם פורסמה גרסה חדשה ב-GitHub, מוריד אותה, ומחליף את קובץ התוכנה.
// רק קובץ התוכנה מוחלף. אנשי הקשר, ההגדרות והצלצול בקבצים נפרדים ולא נוגעים בהם.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace FaksKol.App
{
    public sealed class Release
    {
        public Version Version;
        public string Url, Sha256;
        public long Size;
    }

    public static class Updater
    {
        // המאגר חייב להיות ציבורי: התוכנה פונה בלי חשבון ובלי סיסמה
        public const string Repo = "yeuda-zaksh/kolfax";
        const string Latest = "https://api.github.com/repos/" + Repo + "/releases/latest";
        const string Files = "https://github.com/" + Repo + "/releases/download/";      // מורידים רק מכאן
        const long Limit = 50000000;

        /// <summary>מספר הבנייה של הקובץ הזה. 0 בבנייה מקומית, ואז אין בדיקה אוטומטית.</summary>
        public static int Current
        {
            get
            {
                var data = Assets.Bytes("build.txt");
                int n;
                return data != null && int.TryParse(Encoding.ASCII.GetString(data).Trim(), out n) ? n : 0;
            }
        }

        /// <summary>הגרסה של הקובץ הזה, להשוואה מול התגית שפורסמה (vX.Y.Z).</summary>
        public static Version Mine { get { return new Version(AppInfo.Version); } }

        static HttpWebRequest Request(string url)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;       // TLS 1.2
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "FaksKol";
            r.Timeout = r.ReadWriteTimeout = 20000;
            return r;
        }

        /// <summary>הגרסה האחרונה שפורסמה. זורק שגיאה כשאי אפשר לבדוק.</summary>
        public static Release Check()
        {
            using (var response = Request(Latest).GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                return Parse(reader.ReadToEnd());
        }

        public static Release Parse(string json)
        {
            var data = Json.ParseObject(json);
            string tag = data == null ? "" : Json.Str(data, "tag_name"), name = "FaksKol.exe";
            Version version;
            if (!tag.StartsWith("v", StringComparison.Ordinal) || !Version.TryParse(tag.Substring(1) + ".0", out version))
                throw new InvalidDataException("unknown release");
            foreach (var o in Json.List(data, "assets"))
            {
                var a = o as Dictionary<string, object>;
                if (a == null || Json.Str(a, "name") != name) continue;
                string url = Json.Str(a, "browser_download_url"), digest = Json.Str(a, "digest");
                long size = Json.Int(a, "size");
                if (!url.StartsWith(Files, StringComparison.Ordinal) || !digest.StartsWith("sha256:", StringComparison.Ordinal)
                    || digest.Length != 71 || size <= 0 || size > Limit) break;
                return new Release { Version = version, Url = url, Sha256 = digest.Substring(7).ToLowerInvariant(), Size = size };
            }
            throw new InvalidDataException("the release has no usable " + name);
        }

        static string Folder() { return Path.Combine(Assets.LocalData, "update"); }

        /// <summary>מוחק את הקובץ שהורד לעדכון הקודם.</summary>
        public static void Clean()
        {
            try { if (Directory.Exists(Folder())) Directory.Delete(Folder(), true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>מוריד ובודק שזה בדיוק הקובץ שפורסם. מחזיר את הנתיב שלו.</summary>
        public static string Download(Release release, Action<int> progress, Func<bool> cancelled)
        {
            Clean();
            Directory.CreateDirectory(Folder());
            string path = Path.Combine(Folder(), "FaksKol-new.exe");
            long done = 0;
            using (var response = Request(release.Url).GetResponse())
            using (var from = response.GetResponseStream())
            using (var to = File.Create(path))
            {
                var buffer = new byte[65536];
                int n, shown = -1;
                while ((n = from.Read(buffer, 0, buffer.Length)) > 0 && done <= release.Size && !cancelled())
                {
                    to.Write(buffer, 0, n);
                    done += n;
                    int percent = (int)Math.Min(100, done * 100 / release.Size);
                    if (percent != shown) progress(shown = percent);
                }
            }
            if (done != release.Size || Hash(path) != release.Sha256)
            {
                Clean();
                throw new InvalidDataException("the file is not whole");
            }
            return path;
        }

        public static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>מפעיל את הקובץ החדש, והוא יחליף את הנוכחי אחרי שייסגר.</summary>
        public static void Start(string downloaded, string target, bool hidden)
        {
            var info = new ProcessStartInfo(downloaded, "--update \"" + target + "\"" + (hidden ? " --tray" : "")) { UseShellExecute = false };
            using (Process.Start(info)) { }
        }

        /// <summary>רץ מתוך הקובץ החדש: מחכה שהתוכנה תיסגר, מחליף את הקובץ שלה ומפעיל אותה. אם לא הצליח, מפעיל את הישנה.</summary>
        public static bool Replace(string source, string target, bool hidden, int tries = 60)
        {
            bool ok = false;
            for (int i = 0; i < tries && !ok; i++)
            {
                try
                {
                    File.Copy(source, target + ".new", true);
                    File.Replace(target + ".new", target, null);        // בבת אחת: כיבוי באמצע לא משאיר חצי קובץ
                    ok = true;
                }
                catch (IOException) { Thread.Sleep(500); }              // התוכנה עוד לא נסגרה
                catch (UnauthorizedAccessException) { Thread.Sleep(500); }
            }
            if (!ok) Install.Remove(target + ".new");
            else if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(Install.InstalledExe()), StringComparison.OrdinalIgnoreCase))
                Install.ListInWindows(new FileInfo(target).Length);
            return ok;
        }

        public static void Launch(string target, bool hidden, bool ok)
        {
            try { using (Process.Start(new ProcessStartInfo(target, (hidden ? "--tray " : "") + (ok ? "--updated" : "--update-failed")) { UseShellExecute = false })) { } }
            catch (Win32Exception e) { Log.Error("update launch: {0}", e.Message); }
        }
    }
}
