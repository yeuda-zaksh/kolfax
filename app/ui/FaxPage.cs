// לשונית המסמכים: שליחה וקבלה של קבצים בתוך השיחה.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace FaksKol.App
{
    public partial class MainWindow
    {
        FaxPage _fax;

        sealed class FaxPage
        {
            const string Missing = "רכיב המסמכים חסר או לא נפתח. התקן את התוכנה מחדש.";
            const int Speeds = 5;
            static readonly Dictionary<string, string> Why = new Dictionary<string, string>
            {
                { "stopped", "השליחה נעצרה." },
                { "nocall", "השיחה הסתיימה לפני שהמסמך נשלח כולו." },
                { "nosound", "הקול של השיחה לא נמצא במחשב. לחץ בלשונית החיוג על \"קול למחשב\" ונסה שוב." },
                { "sound", "Windows הפסיק את הקול באמצע. נסה שוב." },
                { "no answer", "הצד השני לא עונה. ודא שגם אצלו פקס-קול פתוחה והקול במחשב. שליחה חוזרת תמשיך מהמקום שנעצרה." },
                { "size", "הקובץ גדול מדי. אפשר לשלוח עד מגה וחצי בערך." },
                { "read", "לא הצלחתי לקרוא את הקובץ. אם הוא פתוח בתוכנה אחרת, סגור אותו ונסה שוב." },
                { "busy", "עוד שליחה בדרך." },
                { "receiving", "מסמך מתקבל עכשיו. חכה שיסתיים, ואז שלח שוב." },
                { "collision", "גם הצד השני שלח באותו רגע. קבל קודם את המסמך שלו, ואז שלח שוב." },
                { "weak", "הקו חלש מדי, והמסמך לא עובר. קרב את הטלפון למחשב ונסה שוב. שליחה חוזרת תמשיך מהמקום שנעצרה." },
                { "unsaved", "המסמך הגיע לצד השני, אבל לא נשמר אצלו. בקש ממנו לבדוק שיש מקום פנוי בדיסק, ושלח שוב." }
            };

            readonly MainWindow _app;
            readonly Faxing _fax;
            public readonly FrameworkElement View;
            string _id;                             // השיחה
            bool _ready;                            // והאם הקול שלה במחשב
            string _kind = "";                      // מה נשלח עכשיו: send / letter / test
            int _total;
            string _last = "", _folder = "", _halted = "";      // _halted: למה השליחה נעצרה באמצע, כשזו לא בחירה של המשתמש
            readonly Dictionary<int, int> _heard = new Dictionary<int, int>();
            bool _incoming, _quiet;                 // _quiet: הרמקול מושתק עכשיו, כי מסמך מתקבל

            TextBlock _state, _text;
            ProgressBar _bar;
            Button _send, _letter, _test, _stop, _lastButton;
            Border _work;
            Grid _acts;
            TextBlock _sendHelp, _letterHelp;

            public FaxPage(MainWindow app)
            {
                _app = app;
                _fax = new Faxing(m => app.Post(() => Event(m)));
                View = Build();
                Compact(false);
                Draw();
                if (Faxing.LeftMuted()) _fax.Say("deaf");       // נשאר מושתק מהפעם הקודמת: Fax.exe מחזיר בעלייה, ולא מחכים לשיחה
            }

            FrameworkElement Build()
            {
                _state = El.Text("", 13, "OnSurfaceVariant", true, true).Margin(8, 2, 8, 0);
                _send = El.Button("Filled", "שלח מסמך", () => Choose("send"), Glyph.Send);
                _letter = El.Button("Tonal", "השמע למקליט", () => Choose("letter"), Glyph.Recorder);
                _sendHelp = El.Text("כשגם בצד השני פתוחה פקס-קול", 12, "OnSurfaceVariant", false, true).Margin(8, 6, 8, 14);
                _letterHelp = El.Text("לקו שמקליט, או כשאין מי שיענה. אחר כך משמיעים את ההקלטה בשיחה, והמסמך מגיע", 12, "OnSurfaceVariant", false, true).Margin(8, 6, 8, 0);
                _sendHelp.TextAlignment = _letterHelp.TextAlignment = TextAlignment.Center;
                _acts = new Grid { Margin = new Thickness(0, 14, 0, 0) };

                _bar = new ProgressBar { Maximum = 1 };
                _bar.SetResourceReference(StyleProperty, "Progress");
                _stop = El.Button("Plain", "עצור", Stop, Glyph.Stop);
                var barRow = new DockPanel();
                barRow.Children.Add(_stop.Dock(Dock.Right));
                barRow.Children.Add(_bar);
                _text = El.Text("", 13, "OnSurface", false, true);
                _work = El.Card(El.Column(barRow, _text), "SurfaceContainer", 20, 14);
                _work.Margin = new Thickness(0, 12, 0, 0);

                var links = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
                _test = El.Button("Plain", "בדיקת קו", Test, Glyph.Test);
                _lastButton = El.Button("Plain", "המסמך האחרון", ShowLast, Glyph.Document);
                links.Children.Add(_test);
                links.Children.Add(_lastButton);
                links.Children.Add(El.Button("Plain", "כל מה שהתקבל", ShowFolder, Glyph.Folder));

                var head = El.Column(El.Text("מסמכים", 24, "OnSurface", true).Margin(8, 0, 8, 0), _state);
                var page = El.Docked(new ScrollViewer { Content = El.Column(_acts, _work), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false },
                    head.Dock(Dock.Top), links.Dock(Dock.Bottom));
                page.Margin = new Thickness(12, 8, 12, 4);
                return page;
            }

            /// <summary>במסך הגדול שני הכפתורים זה לצד זה, ובלי הסברים.</summary>
            public void Compact(bool on)
            {
                _acts.Children.Clear();
                _acts.RowDefinitions.Clear();
                _acts.ColumnDefinitions.Clear();
                _send.MinHeight = _letter.MinHeight = on ? 42 : 56;
                _send.Margin = _letter.Margin = new Thickness(3, 0, 3, 0);
                if (on)
                {
                    for (int i = 0; i < 2; i++) _acts.ColumnDefinitions.Add(new ColumnDefinition());
                    _acts.Children.Add(_send.At(0, 0));
                    _acts.Children.Add(_letter.At(0, 1));
                }
                else
                {
                    for (int i = 0; i < 4; i++) _acts.RowDefinitions.Add(new RowDefinition { Height = El.Auto });
                    _acts.Children.Add(_send.At(0, 0));
                    _acts.Children.Add(_sendHelp.At(1, 0));
                    _acts.Children.Add(_letter.At(2, 0));
                    _acts.Children.Add(_letterHelp.At(3, 0));
                }
                _acts.Margin = new Thickness(0, on ? 8 : 14, 0, 0);
            }

            /// <summary>האם להשתיק את הרמקול בזמן שמסמך מתקבל.</summary>
            public void Hush() { _fax.Say("hush " + (_app._settings.Hush ? "on" : "off"), false); }

            /// <summary>נקרא בכל שינוי בשיחה. id=null: אין שיחה.</summary>
            public void Call(string id, string status, string audio)
            {
                bool ready = id != null && status == "Talking" && audio == "LocalDevice";
                bool moved = _ready && ready && id != _id;
                if (ready != _ready || moved)
                {
                    if (_kind.Length > 0 && id != null && _halted.Length == 0)          // השיחה ממשיכה, אבל המסמך לא יכול לעבור
                    {
                        string why = moved ? "עברת לשיחה אחרת." : Blocked(status);
                        _halted = why.Length > 0 ? why : "הקול של השיחה עבר לטלפון.";
                    }
                    if (_incoming)                          // מה שהתקבל בחלקו לא ימשיך להגיע
                    {
                        _incoming = _quiet = false;
                        Tell("קבלת המסמך נעצרה לפני שהסתיימה.", "Amber");
                    }
                    if (_ready) _fax.Say("deaf", false);
                    if (ready) _fax.Say("listen");
                    _ready = ready;
                }
                _id = id;
                Draw();
            }

            /// <summary>נקרא כשהשתקה או המתנה משתנות. באמצע שליחה הצלילים לא היו עוברים, ולכן עוצרים ואומרים למה.</summary>
            public void Check()
            {
                if (_kind.Length == 0 || _halted.Length > 0) return;
                string why = Blocked("");
                if (why.Length == 0) return;
                _halted = why;
                Stop();
            }

            /// <summary>סיבה שלא לשלוח עכשיו, או ריק.</summary>
            string Blocked(string status)
            {
                var k = _app._call;
                if (status.Length == 0 && k != null) status = k.Status;
                if (k != null && (k.Parked != null || k.Music) || status == "Held") return "השיחה בהמתנה. חזור אליה ונסה שוב.";
                return _app._muted ? "המיקרופון מושתק, ולכן הצלילים לא יעברו. לחץ \"בטל השתקה\" בלשונית החיוג." : "";
            }

            // ── פעולות ──
            void Choose(string kind)
            {
                string why = Blocked("");
                if (why.Length > 0) { Tell(why, "Amber"); Draw(); return; }
                string path = OpenFile("איזה מסמך לשלוח?",
                    "מסמכים ותמונות|*.docx;*.doc;*.pdf;*.xlsx;*.xls;*.pptx;*.txt;*.rtf;*.jpg;*.jpeg;*.png;*.gif;*.bmp|כל הקבצים|*.*", _app);
                if (path.Length > 0) Send(kind, path);
            }

            void Send(string kind, string path)
            {
                string why = !_ready ? "אין עכשיו שיחה שהקול שלה במחשב." : _kind.Length > 0 ? Why["busy"] : _incoming ? Why["receiving"] : Blocked("");
                if (why.Length > 0)                  // השיחה יכלה להשתנות בזמן שבחרו מסמך
                {
                    Tell(why, "Amber");
                    Draw();
                    return;
                }
                _kind = kind;
                _total = 0;
                _halted = "";
                _bar.Value = 0;
                Tell("מכין את המסמך…");
                if (!_fax.Say(kind + " " + path)) _kind = "";
                Draw();
            }

            void Test()
            {
                string why = Blocked("");
                if (why.Length > 0) Tell(why, "Amber");
                else if (_ready && _kind.Length == 0 && !_incoming)
                {
                    _kind = "test";
                    _heard.Clear();
                    _halted = "";
                    _fax.Say("test");
                }
                Draw();
            }

            void Stop() { _fax.Say("stop", false); }

            void ShowLast()
            {
                if (_last.Length > 0 && File.Exists(_last)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + _last + "\"");
            }

            void ShowFolder()
            {
                string folder = _folder.Length > 0 ? _folder : Faxing.ReceivedFolder();
                try
                {
                    Directory.CreateDirectory(folder);
                    Proc.Open(folder);
                }
                catch (IOException e) { Log.Warn("received folder: {0}", e.Message); }
                catch (UnauthorizedAccessException e) { Log.Warn("received folder: {0}", e.Message); }
            }

            public void Close() { _fax.Close(); }

            // ── תצוגה ──
            void Tell(string text, string color = "OnSurface")
            {
                _text.Text = text;
                _text.Res(TextBlock.ForegroundProperty, color);
            }

            void Draw()
            {
                if (_ready)
                {
                    bool busyNow = _kind.Length > 0 || _incoming;
                    _state.Text = _kind.Length > 0 ? "שולח…" : _incoming ? "מקבל מסמך…" : "מוכן לשליחה ולקבלה";
                    _state.Res(TextBlock.ForegroundProperty, busyNow ? "Amber" : "Primary");
                }
                else
                {
                    _state.Text = _id != null ? "הקול של השיחה בטלפון, לא במחשב" : "אין שיחה. חייג קודם, ואז שלח";
                    _state.Res(TextBlock.ForegroundProperty, _id != null ? "Amber" : "OnSurfaceVariant");
                }
                _send.IsEnabled = _letter.IsEnabled = _test.IsEnabled = _ready && _kind.Length == 0 && !_incoming;
                bool busy = _kind.Length > 0 || _incoming;
                _work.Visible(busy || _text.Text.Length > 0);
                _bar.Visible(busy);
                _stop.Visible(_kind.Length > 0);
                _lastButton.IsEnabled = _last.Length > 0;
            }

            static string Span(double seconds)
            {
                int s = Math.Max(1, (int)seconds);
                return s < 90 ? s + " שניות" : (int)Math.Round(s / 60.0) + " דקות";
            }

            static double Num(Dict m, string key)
            {
                double v;
                return double.TryParse(Json.Str(m, key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
            }

            void Event(Dict m)
            {
                string ev = Json.Str(m, "event");
                if (ev == "hello")
                {
                    _folder = Json.Str(m, "folder");
                    Hush();
                }
                else if (ev == "sending")
                {
                    _total = (int)Num(m, "seconds");
                    string kind = Json.Str(m, "kind");
                    Tell(kind == "send" ? "מתקשר לפקס-קול בצד השני… בערך " + Span(_total)
                        : kind == "letter" ? "משמיע את המסמך, " + Span(_total) + ". לא לנתק."
                        : "משמיע צלילי בדיקה, " + Span(_total) + ".");
                }
                else if (ev == "progress")
                {
                    double part = Num(m, "part");
                    bool outgoing = Json.Str(m, "dir") == "out";
                    if (outgoing && _kind.Length == 0 || !outgoing && !_ready) return;      // אירוע מאוחר, אחרי שכבר נגמר
                    _incoming = !outgoing && part < 1;
                    _bar.Value = part;
                    if (outgoing)
                    {
                        string left = part < 1 ? ", נשאר בערך " + Span(_total * (1 - part)) : "";
                        Tell((_kind != "send" ? "משמיע" : "שולח") + ": " + (int)(part * 100) + "%" + left);
                    }
                    else Tell("מקבל: " + (int)(part * 100) + "%" + (_quiet && part < 1 ? ". הצלילים מושתקים, והקול יחזור בסוף." : ""));
                }
                else if (ev == "hush") _quiet = Json.Str(m, "on") == "True";
                else if (ev == "incoming-cancel")
                {
                    if (_incoming) Tell("קבלת המסמך נעצרה לפני שהסתיימה.", "Amber");
                    _incoming = _quiet = false;
                    _bar.Value = 0;
                }
                else if (ev == "unsaved")
                {
                    _incoming = _quiet = false;
                    Tell("המסמך הגיע, אבל לא הצלחתי לשמור אותו. בדוק שיש מקום פנוי בדיסק, ובקש לשלוח שוב.", "Error");
                }
                else if (ev == "cut")
                {
                    _incoming = false;
                    double part = Num(m, "part");
                    Tell(part == 0      // נשמעו צלילים של מסמך, ואף חלק לא נקרא
                        ? "הצלילים הגיעו מקוטעים, ושום חלק מהמסמך לא נקרא. קרב את הטלפון למחשב, והשמע את ההקלטה שוב. אם זה לא עוזר, הקלט מחדש: הפעם זה יהיה איטי ובטוח יותר."
                        : "נקלטו " + (int)(part * 100) + "%, והשאר לא הגיע ברור. השמע את ההקלטה שוב. אם זה לא מספיק, לחץ שוב \"השמע למקליט\" והקלט מחדש: הפעם זה יהיה איטי ובטוח יותר, ומה שכבר נקלט נשמר.", "Amber");
                }
                else if (ev == "sent")
                {
                    string kind = _kind, halted = _halted, why = Json.Str(m, "why");
                    bool ok = Json.Str(m, "ok") == "True";
                    _kind = _halted = "";
                    // "הגיע בשלמותו" מאושר מהצד השני. השמעה ובדיקה שנקטעו לא הצליחו, גם אם הסתיימו
                    if (halted.Length > 0 && (!ok || kind != "send")) Tell("השליחה נעצרה. " + halted, "Amber");
                    else if (ok)
                    {
                        _bar.Value = 1;
                        Tell(kind == "letter" ? "המסמך הושמע כולו. סיים את ההקלטה, ואז השמע אותה בשיחה כדי לקבל אותו."
                            : kind == "test" ? "הצלילים הושמעו. השמע עכשיו את ההקלטה, וכאן יופיע מה נקלט."
                            : "המסמך הגיע בשלמותו, תוך " + Span(Num(m, "seconds")) + ".", "Primary");
                    }
                    else
                    {
                        string text;
                        if (why == "size" && kind == "letter") text = "הקובץ גדול מדי להשמעה למקליט. שלח אותו בשיחה ישירות, או בחר קובץ קטן יותר.";
                        else if (!Why.TryGetValue(why, out text)) text = why;
                        Tell(text, "Error");
                    }
                }
                else if (ev == "received")
                {
                    _last = Json.Str(m, "path");
                    _incoming = false;
                    _bar.Value = 1;
                    string name = Path.GetFileName(_last);
                    Tell("התקבל מסמך: " + name, "Primary");
                    _app._tray.SetTip(_app._tray.Tip, "התקבל מסמך: " + name);
                    if (_last.EndsWith(Patch.Extension, StringComparison.OrdinalIgnoreCase)) _app.OfferPatch(_last);
                    if (Json.Str(m, "risky") == "True")          // קובץ שיכול להריץ פקודות במחשב
                        _app.Alert("זהירות, קובץ הרצה", "הקובץ שהתקבל הוא תוכנה או קובץ פקודות.\nפתח אותו רק אם ביקשת אותו ואתה סומך על השולח.");
                }
                else if (ev == "probe")
                {
                    _heard[(int)Num(m, "speed")] = (int)Num(m, "heard");
                    Tell("נקלטו בבדיקה, מהאיטי למהיר: " + string.Join(" · ", Enumerable.Range(1, Speeds).Select(i => (_heard.ContainsKey(i) ? _heard[i] : 0) + "/" + Json.Str(m, "of"))));
                }
                else if (ev == "error" && Json.Str(m, "cmd") == "save") Tell("המסמך התקבל, אבל השמירה נכשלה: " + Json.Str(m, "message"), "Error");
                else if (ev == "missing" || ev == "exit")
                {
                    bool again = ev == "exit" && _ready;
                    _kind = _halted = "";
                    _incoming = _quiet = false;
                    Tell(ev == "missing" ? Missing : "רכיב המסמכים נסגר באמצע. נסה שוב.", "Error");
                    if (again) _app.After(1500, () => { if (_ready) _fax.Say("listen"); });
                }
                Draw();
            }
        }
    }
}
