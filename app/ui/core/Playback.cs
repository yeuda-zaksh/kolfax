// השמעת קובץ לצד השני בזמן שיחה, דרך אותו מיקרופון מדומה של מוזיקת ההמתנה.
using System;
using System.Globalization;
using System.IO;

namespace FaksKol.App
{
    /// <summary>onEvent מקבל, מכל thread: "pos", "back" (הקובץ נגמר או נעצר), "deaf" (השיחה לא עברה לרכיב), "failed".</summary>
    public class Playback
    {
        readonly Action<string> _onEvent;
        readonly string _folder;
        volatile LineProcess _proc;
        volatile bool _asked;
        public volatile int At, Total;
        public volatile bool Paused, Ended;

        public Playback(string folder, Action<string> onEvent)
        {
            _folder = folder;
            _onEvent = onEvent;
        }

        public bool Active { get { return _proc != null; } }

        static string StateFile { get { return Path.Combine(Assets.LocalData, "microphone.txt"); } }

        public void Start(string source)
        {
            if (Active) return;
            _asked = Paused = Ended = false;
            At = Total = 0;
            Proc.Background(() => Run(source));
        }

        void Run(string source)
        {
            LineProcess proc;
            try
            {
                string wav = Path.Combine(_folder, "play.wav");
                if (Ringer.RunVoice(120, "prepare", Path.GetFullPath(source), wav) != 0) { _onEvent("failed"); return; }
                if (_asked) return;
                proc = new LineProcess(Assets.File_("Voice.exe"), "play", wav, StateFile);
                _proc = proc;
            }
            catch (Exception e)
            {
                Log.Error("play: {0}", e.Message);
                _onEvent("failed");
                return;
            }
            bool told = false;
            foreach (var raw in proc.Lines())
            {
                var parts = raw.Trim().Split(' ');
                int at, total;
                if (parts[0] == "pos" && parts.Length == 3 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out at)
                    && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out total))
                {
                    At = at;
                    Total = total;
                    _onEvent("pos");
                }
                else if (parts[0] == "back") { Ended = true; _onEvent("back"); }
                else if (parts[0] == "deaf") { told = true; _onEvent("deaf"); }
            }
            string error = proc.ReadErrors();
            int code = proc.WaitExit();
            Log.Info("play: exit={0} {1}", code, error.Length > 500 ? error.Substring(0, 500) : error);
            HoldMusic.Restore();                // אם נסגר בכוח, הוא לא הספיק להחזיר את המיקרופון בעצמו
            if (_proc == proc) _proc = null;
            if (!_asked && !told) _onEvent("failed");
        }

        public void Send(string word)
        {
            var proc = _proc;
            if (proc == null) return;
            if (word == "pause") Paused = true;
            if (word == "go") Paused = false;
            proc.Send(word);
        }

        public void Stop(bool wait = false)
        {
            _asked = true;
            var proc = _proc;
            _proc = null;
            if (proc == null) return;
            proc.Send("stop");
            if (!wait) return;
            if (!proc.WaitExit(3000)) proc.Kill();
            HoldMusic.Restore();
        }
    }
}
