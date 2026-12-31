// חלון פתרון התקלות.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace FaksKol.App
{
    public partial class MainWindow
    {
        const int ConnectWait = 45;          // שניות לחכות לטלפון אחרי התיקונים

        Sheet _doctor;
        StackPanel _doctorBody;
        TextBlock _doctorState;
        Button _doctorAgain, _doctorCopy;
        bool _doctorRunning;
        List<Doctor.Problem> _doctorFixed = new List<Doctor.Problem>(), _doctorProblems = new List<Doctor.Problem>();
        List<string> _doctorNotes = new List<string>();

        void OpenDoctor()
        {
            if (_doctor == null)
            {
                var w = new Sheet("פתרון תקלות", 520, this);
                w.SizeToContent = SizeToContent.Manual;
                w.Height = Math.Min(640, SystemParameters.WorkArea.Height - 40);
                _doctorState = El.Text("", 17, "OnSurface", true, true).Margin(0, 0, 0, 10);
                _doctorBody = new StackPanel();
                w.Body.Children.Add(_doctorState);
                w.Body.Children.Add(_doctorBody);
                _doctorAgain = w.AddAction("בדוק שוב", CheckAgain);
                _doctorCopy = w.AddAction("העתק את הדוח", CopyReport, "Tonal");
                w.Closed += (s, e) => _doctor = null;
                _doctor = w;
                w.Show();
                if (_doctorRunning)          // הבדיקה הקודמת עוד רצה ברקע
                {
                    _doctorAgain.IsEnabled = _doctorCopy.IsEnabled = false;
                    DoctorSay("בודק את המחשב…");
                }
            }
            _doctor.Activate();
            CheckAgain();
        }

        void DoctorSay(string text) { if (_doctor != null) _doctorState.Text = text; }

        Doctor.PhoneState Facts()
        {
            return new Doctor.PhoneState { Connected = _phone.Connected, Mode = _phone.Mode, Devices = _devices.Count, InCall = _call != null };
        }

        void CheckAgain()
        {
            if (_doctorRunning) return;
            if (_busy.Length > 0)
            {
                DoctorSay("רגע, פעולה אחרת עוד לא הסתיימה. לחץ \"בדוק שוב\" בעוד כמה שניות.");
                return;
            }
            _doctorRunning = true;
            _doctorAgain.IsEnabled = _doctorCopy.IsEnabled = false;
            _doctorBody.Children.Clear();
            DoctorSay("בודק את המחשב…");
            var state = Facts();
            state.SetupWaiting = _setupWindow != null;
            state.AllowDeveloper = !state.InCall && !Setup.DeveloperMode() && Dialogs.Ask(_doctor, "מצב מפתח",
                "\"מצב מפתח\" כבוי, ובלעדיו לא יהיה קול במחשב.\nלהפעיל אותו עכשיו? Windows יבקש אישור מנהל.\n" +
                "שים לב: המתג מאפשר ל-Windows להתקין גם תוכנות לא חתומות, והוא נשאר פועל עד שמכבים אותו בהגדרות.");
            var notes = _doctorNotes = new List<string>();
            Proc.Background(() =>
            {
                Doctor.RepairResult result;
                try
                {
                    result = Doctor.Repair(state, t => Post(() => DoctorSay(t)), key =>
                    {
                        // נקרא מה-thread של הבדיקה: השאלה נשאלת ב-thread של החלון, וכאן מחכים לתשובה
                        bool yes = false;
                        var done = new ManualResetEvent(false);
                        Post(() =>
                        {
                            try
                            {
                                yes = Dialogs.Ask(_doctor ?? (Window)this, "קישור לטלפון",
                                    "התוכנה \"קישור לטלפון\" של Windows פועלת, ויכולה לתפוס את הטלפון.\nלסגור אותה עכשיו?");
                            }
                            finally { done.Set(); }
                        });
                        done.WaitOne(TimeSpan.FromMinutes(5));
                        notes.Add(yes ? "\"קישור לטלפון\" נסגרה, באישור המשתמש." : "\"קישור לטלפון\" לא נסגרה: המשתמש לא אישר.");
                        return yes;
                    });
                }
                catch (Exception e)          // תקלה בבדיקה לא תשאיר את החלון תקוע
                {
                    Log.Error("doctor: {0}", e);
                    result = new Doctor.RepairResult
                    {
                        Fixed = new List<Doctor.Problem>(),
                        Left = new List<Doctor.Problem>
                        {
                            Doctor.Make("failed", "הבדיקה עצמה נכשלה", new[] { "הפעל מחדש את המחשב ונסה שוב.", "אם זה חוזר: \"הגדרות\" ← \"שמור יומן לבדיקה\", ושלח את היומן למי שעוזר." })
                        }
                    };
                }
                Post(() => Reconnect(result));
            });
        }

        // ── הטלפון: אחרי שהמחשב תקין, רכיב חדש, חיפוש וחיבור ──
        void Reconnect(Doctor.RepairResult result)
        {
            if (_busy == "setup")          // רכיב הקול נרשם עכשיו
            {
                After(1000, () => Reconnect(result));
                return;
            }
            bool manual = result.Left.Any(p => p.Key == "old_windows" || p.Key == "developer" || p.Key == "no_adapter" || p.Key == "radio" || p.Key == "privacy");
            if (_phone.Connected || _call != null || _busy.Length > 0 || manual)
            {
                DoctorDone(result, !manual);
                return;
            }
            DoctorSay("מחפש את הטלפון ומתחבר, עד דקה…");
            _auto = true;
            _quietScan = true;
            Proc.Background(() => _phone.Scan(true, true));
            WaitForPhone(result, ConnectWait);
        }

        void WaitForPhone(Doctor.RepairResult result, int left)
        {
            if (_phone.Connected || left <= 0) DoctorDone(result, true);
            else After(1000, () => WaitForPhone(result, left - 1));
        }

        void DoctorDone(Doctor.RepairResult result, bool checkPhone)
        {
            _doctorRunning = false;
            var problems = result.Left;
            if (checkPhone)
            {
                if (_phone.Connected) problems = problems.Where(p => p.Key != "phonelink").ToList();       // הטלפון מחובר: תוכנות אחרות לא הפריעו
                var phone = Doctor.PhoneProblem(Facts());
                if (phone != null) problems = problems.Concat(new[] { phone }).ToList();
            }
            _doctorFixed = result.Fixed;
            _doctorProblems = problems;
            if (_doctor != null) ShowDoctor();
        }

        // ── התוצאה ──
        void ShowDoctor()
        {
            _doctorAgain.IsEnabled = _doctorCopy.IsEnabled = true;
            int n = _doctorProblems.Count;
            string left = n == 0 ? "לא נמצאה תקלה. הכול מוכן." : n > 1 ? "נשאר לטפל ב-" + n + " דברים, לפי הסדר:" : "נשאר לטפל בדבר אחד:";
            DoctorSay((_call != null ? "יש שיחה, ולכן רק בדקתי ולא שיניתי. " : "") + left);
            _doctorBody.Children.Clear();
            foreach (var note in _doctorNotes) _doctorBody.Children.Add(El.Text(note, 13, "OnSurfaceVariant", false, true).Margin(2, 2));
            foreach (var p in _doctorFixed) _doctorBody.Children.Add(El.Text("תוקן: " + p.Title, 13, "Primary", false, true).Margin(2, 2));
            for (int i = 0; i < n; i++)
            {
                var p = _doctorProblems[i];
                var card = El.Column(El.Text((i + 1) + ". " + p.Title, 15, "Amber", true, true));
                for (int s = 0; s < p.Steps.Length; s++) card.Children.Add(El.Text((s + 1) + ") " + p.Steps[s], 13, "OnSurface", false, true).Margin(0, 4));
                if (p.Page.Length > 0)
                {
                    string page = p.Page;
                    var b = El.Button("Tonal", "פתח את ההגדרה", () =>
                    {
                        if (_doctor != null) _doctor.Topmost = false;          // שלא יסתיר את ההגדרות
                        Proc.Open(page);
                    });
                    b.HorizontalAlignment = HorizontalAlignment.Left;
                    b.Margin = new Thickness(0, 8, 0, 0);
                    card.Children.Add(b);
                }
                _doctorBody.Children.Add(El.Card(card, "SurfaceContainer", 20, 14).Margin(0, 8, 0, 0));
            }
        }

        void CopyReport()
        {
            try
            {
                Clipboard.SetText(Doctor.Report(_doctorFixed, _doctorProblems, _doctorNotes));
                DoctorSay("הדוח הועתק.");
            }
            catch (System.Runtime.InteropServices.COMException) { DoctorSay("ההעתקה לא הצליחה. נסה שוב."); }
        }
    }
}
