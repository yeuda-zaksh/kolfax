// מסמכים כצלילים: מפעיל את Fax.exe ומדבר איתו בשורות, כמו עם הקלטת השיחות.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FaksKol.App
{
    /// <summary>onEvent מקבל, מ-thread אחר, את האירועים של Fax.exe כמילון.</summary>
    public class Faxing
    {
        /// <summary>האם נשאר מיקרופון או רמקול מושתק, אחרי כיבוי או קריסה באמצע מסמך. Fax.exe רושם אותם בקבצים האלה.</summary>
        public static bool LeftMuted()
        {
            string d = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "FaksKol");
            return File.Exists(Path.Combine(d, "mic-muted.txt")) || File.Exists(Path.Combine(d, "speakers-muted.txt"));
        }

        /// <summary>מחזיר את מה שנשאר מושתק: Fax.exe עושה את זה כשהוא עולה, ואז נסגר. להסרת התוכנה.</summary>
        public static void Restore()
        {
            if (!LeftMuted()) return;
            string output, error;
            if (Proc.Run(Assets.File_("Fax.exe"), 15, out output, out error, "quit\n") == -1)
                Log.Warn("fax restore: {0}", error);
        }

        /// <summary>איפה נשמרים המסמכים שהתקבלו. את תיקיית המסמכים שואלים את Windows: היא יכולה להיות ב-OneDrive.</summary>
        public static string ReceivedFolder()
        {
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(documents))
                documents = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");
            return Path.Combine(documents, AppInfo.Name, "מסמכים שהתקבלו");
        }

        readonly Action<Dictionary<string, object>> _onEvent;
        readonly object _gate = new object();
        volatile LineProcess _proc;

        public Faxing(Action<Dictionary<string, object>> onEvent) { _onEvent = onEvent; }

        public bool Say(string text, bool start = true)
        {
            lock (_gate)
            {
                if (_proc == null || !_proc.Running)
                {
                    if (!start) return false;
                    try
                    {
                        var proc = new LineProcess(Assets.File_("Fax.exe"));
                        proc.DropErrors();
                        _proc = proc;
                        Proc.Background(() => Read(proc));
                    }
                    catch (Exception e)
                    {
                        Log.Error("fax: {0}", e.Message);
                        _onEvent(Event("missing"));
                        return false;
                    }
                }
                if (!_proc.Send(text))
                {
                    Log.Error("fax write failed");
                    return false;
                }
            }
            Log.Info("fax >> {0}", text.Split(' ')[0]);         // בלי שם המסמך
            return true;
        }

        static Dictionary<string, object> Event(string name)
        {
            return new Dictionary<string, object> { { "event", name } };
        }

        void Read(LineProcess proc)
        {
            foreach (var raw in proc.Lines())
            {
                var m = Json.ParseObject(raw);
                if (m == null)
                {
                    Log.Warn("fax: bad line");
                    continue;
                }
                string kind = Json.Str(m, "event");
                if (kind != "progress")
                {
                    var text = new StringBuilder();
                    foreach (var pair in m)
                        if (pair.Key != "path" && pair.Key != "folder") text.Append(pair.Key).Append('=').Append(pair.Value).Append(' ');
                    Log.Info("fax << {0}", text.ToString().TrimEnd());
                }
                if (kind != "log") _onEvent(m);
            }
            Log.Info("fax exited: {0}", proc.WaitExit());
            if (_proc == proc) _onEvent(Event("exit"));         // אחרי Close זה לא אירוע: אנחנו סגרנו
        }

        public void Close()
        {
            LineProcess proc;
            lock (_gate)
            {
                proc = _proc;
                _proc = null;
            }
            if (proc != null) proc.Quit("quit", 4);
        }
    }
}
