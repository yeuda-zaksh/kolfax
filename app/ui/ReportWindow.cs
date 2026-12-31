// "שלח דיווח": כותבים מה קרה, רואים בדיוק מה יישלח, ופותחים תקלה ב-GitHub.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace FaksKol.App
{
    public partial class MainWindow
    {
        Sheet _report;

        IEnumerable<string> PrivateNames()
        {
            foreach (var mac in new[] { ShownMac() }.Concat(_settings.Phones).Distinct())
            {
                foreach (var c in _book.View(mac)) yield return c.Name;
                foreach (var c in _book.Calls(mac)) yield return c.Name;
                yield return _book.PhoneName(mac);
            }
            foreach (var d in _devices) yield return d.Name;
            yield return Environment.UserName;
            yield return Environment.MachineName;
        }

        void OpenReport()
        {
            if (_report != null) { _report.Activate(); return; }
            string system = "פקס-קול " + AppInfo.ShortVersion + ", בנייה " + Updater.Current;
            var w = _report = new Sheet("שליחת דיווח", 460, this);
            w.Topmost = false;          // שלא יסתיר את הדפדפן

            var what = El.Field("מה קרה? מה עשית לפני זה?");
            what.AcceptsReturn = true;
            what.TextWrapping = TextWrapping.Wrap;
            what.MinHeight = 90;
            what.VerticalContentAlignment = VerticalAlignment.Top;

            var log = El.Field("המידע שיצורף");
            log.AcceptsReturn = true;
            log.FlowDirection = FlowDirection.LeftToRight;
            log.FontSize = 11;
            log.Height = 160;
            log.VerticalContentAlignment = VerticalAlignment.Top;
            log.VerticalScrollBarVisibility = log.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            log.Text = "אוסף מידע על המחשב…";
            log.IsReadOnly = true;

            w.Body.Children.Add(El.Text("שליחת דיווח", 20, "OnSurface", true));
            w.Body.Children.Add(El.Text("הדיווח יפורסם ב-GitHub וכולם יוכלו לקרוא אותו. צריך חשבון GitHub.", 13, "OnSurfaceVariant", false, true).Margin(0, 6, 0, 12));
            w.Body.Children.Add(what);
            w.Body.Children.Add(El.Text("זה המידע שיצורף: המחשב, בלוטוס, קול, הגדרות ויומן. מספרים ושמות מוסתרים, ואפשר למחוק ממנו עוד.", 13, "OnSurfaceVariant", false, true).Margin(0, 12, 0, 6));
            w.Body.Children.Add(log);
            var note = El.Text("", 13, "Error", false, true).Margin(0, 8, 0, 0);
            w.Body.Children.Add(note);

            var full = new List<string>();
            var send = w.AddAction("המשך ל-GitHub", () =>
            {
                if (what.Text.Trim().Length == 0) { note.Text = "כתוב קודם בכמה מילים מה קרה."; what.Focus(); return; }
                // גם מה שהמשתמש כתב עובר הסתרה: מספר שנכתב שם לא צריך להתפרסם
                var names = PrivateNames().Where(n => n != null && n.Length > 1).ToList();
                string told = Report.Scrub(what.Text, names);
                try { Clipboard.SetText("```\n" + log.Text + "\n```"); }
                catch (ExternalException) { note.Text = "הלוח תפוס כרגע. נסה שוב."; return; }
                string file = SaveFullReport(full);
                Proc.Open(Report.IssueUrl(told, system));
                w.Close();
                Box("שליחת דיווח", "נשאר שלב אחד", "בדף שנפתח בדפדפן: לחץ בתוך התיבה, הדבק את המידע (Ctrl+V), ואז לחץ \"Create\"." + (file.Length > 0 ? "\nאם יש צורך ביומן המלא, גרור לאותה תיבה את הקובץ " + file + " שבשולחן העבודה." : ""), now: true);
            });
            send.IsEnabled = false;
            w.AddAction("ביטול", w.Close, "Plain").IsCancel = true;
            w.Closed += (s, e) => _report = null;
            w.Show();
            what.Focus();

            // האיסוף לוקח כמה שניות, ולכן ברקע. מה שנדרש מהחלון נקרא כאן, לפני שיוצאים ממנו
            var known = PrivateNames().ToList();
            string settings = _settings.Summary(), state = "phone connected = " + _phone.Connected + "\nmode = " + _phone.Mode
                + "\ncall = " + _phone.CallStatus + "\npaired phones = " + _devices.Count + "\nbig view = " + _settings.Big
                + "\nscreen = " + SystemParameters.PrimaryScreenWidth + "x" + SystemParameters.PrimaryScreenHeight
                + "\nprogram = " + (Install.Portable() ? "portable" : "installed") + "\nuptime = " + Diag.UptimeMinutes() + " minutes";
            string home = System.IO.Path.GetDirectoryName(Program.SettingsPath);
            Proc.Background(() =>
            {
                string hardware = Report.Hardware(), facts = Doctor.Facts();
                Diag.Report();          // נכתב ליומן, ומשם לדיווח
                string crash = ReadShared(System.IO.Path.Combine(home, "crash.txt"));
                var parts = new[]
                {
                    Part("program", system + "\n" + state), Part("computer", Report.Clean(hardware, known)), Part("checks", Report.Clean(facts, known)),
                    Part("settings", Report.Clean(settings, known)), Part("crash.txt", Report.Clean(crash, known))
                };
                var lines = Report.ReadLog(Log.Path, known);
                string report = Report.Build(parts, lines);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_report != w) return;
                    full.Clear();
                    full.AddRange(parts.Where(p => p.Value.Length > 0).Select(p => "=== " + p.Key + " ===\n" + p.Value));
                    full.Add("=== log ===");
                    full.AddRange(lines);
                    log.Text = report;
                    log.IsReadOnly = false;
                    send.IsEnabled = true;
                }));
            });
        }

        static KeyValuePair<string, string> Part(string name, string text) { return new KeyValuePair<string, string>(name, text); }

        static string ReadShared(string path)
        {
            try { return System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : ""; }
            catch (System.IO.IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        // היומן המלא, אחרי אותה הסתרה, למי שירצה לצרף אותו כקובץ. מחזיר את שם הקובץ, או ריק אם לא נשמר
        static string SaveFullReport(List<string> lines)
        {
            const string name = "fakskol-report.txt";
            try
            {
                System.IO.File.WriteAllLines(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name), lines);
                return name;
            }
            catch (System.IO.IOException e) { Log.Warn("report file: {0}", e.Message); }
            catch (UnauthorizedAccessException e) { Log.Warn("report file: {0}", e.Message); }
            return "";
        }
    }
}
