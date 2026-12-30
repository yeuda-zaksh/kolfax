// הקלטת שיחה: מפעיל את Voice.exe record ושומר קובץ WAV בתיקיית המוזיקה.
using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace KolFax.App
{
    /// <summary>onEvent מקבל, מכל thread: ("started", נתיב) / ("saved", נתיב, נשמע הצד השני?) / ("failed", סיבה).</summary>
    public class Recorder
    {
        public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music", "הקלטות שיחות");

        readonly Action<string, string, bool> _onEvent;
        volatile LineProcess _proc;

        public Recorder(Action<string, string, bool> onEvent) { _onEvent = onEvent; }

        public bool Active { get { return _proc != null; } }

        public void Start(string who, bool muted = false)
        {
            if (Active) return;
            string name = Regex.Replace(who ?? "", @"[<>:""/\\|?*\x00-\x1f]", "").Trim('.', ' ');
            if (name.Length > 60) name = name.Substring(0, 60);
            if (name.Length == 0) name = "שיחה";
            string path;
            LineProcess proc;
            try
            {
                path = Path.Combine(Folder, name + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + ".wav");
                Directory.CreateDirectory(Folder);
                proc = new LineProcess(Assets.File_("Voice.exe"), "record", path);
            }
            catch (Exception e)
            {
                Log.Error("record: {0}", e.Message);
                _onEvent("failed", e.Message, false);
                return;
            }
            _proc = proc;
            if (muted) Mute(true);
            Proc.Background(() => Watch(proc, path));
        }

        void Watch(LineProcess proc, string path)
        {
            string done = "";
            foreach (var line in proc.Lines())
            {
                if (line.StartsWith("started", StringComparison.Ordinal)) _onEvent("started", path, false);
                else if (line.StartsWith("done", StringComparison.Ordinal)) done = line.Trim();
            }
            string error = proc.ReadErrors();
            int code = proc.WaitExit();
            Log.Info("record: exit={0} {1} {2}", code, done, error.Length > 500 ? error.Substring(0, 500) : error);
            if (_proc == proc) _proc = null;
            var file = new FileInfo(path);
            if (done.Length > 0 || file.Exists && file.Length > 44)
            {
                var m = Regex.Match(done, @"far=([\d.]+)");
                double far;
                bool heard = m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out far) && far > .002;
                _onEvent("saved", path, heard);
            }
            else _onEvent("failed", error.Length > 0 ? error : "exit " + code, false);
        }

        public void Mute(bool on)
        {
            var proc = _proc;
            if (proc != null) proc.Send(on ? "mute" : "unmute");
        }

        public void Stop(bool wait = false)
        {
            var proc = _proc;
            if (proc == null) return;
            proc.Send("stop");
            if (wait && !proc.WaitExit(3000)) proc.Kill();
        }
    }
}
