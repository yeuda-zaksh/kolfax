// דף ההגדרות: כל שינוי נשמר מיד. כולל מוזיקת ההמתנה ומקש המענה.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace KolFax.App
{
    public partial class MainWindow
    {
        const string AudioFiles = "קובצי שמע|*.mp3;*.wav;*.m4a;*.wma;*.aac;*.flac;*.ogg|הכול|*.*";

        bool _cable, _cableBusy, _pickingKey;
        ComboBox _ringCombo;
        TextBlock _ringNote, _sayNote, _holdNote, _keyNote;
        CheckBox _holdSwitch;
        StackPanel _holdRow;
        Button _keyButton, _noKey;

        void OpenOptions()
        {
            if (_optionsContent != null) { ShowTab("options"); return; }
            var host = (Grid)_pages["options"];
            var col = new StackPanel { Margin = new Thickness(12, 4, 16, 12) };
            _optionsContent = new ScrollViewer { Content = col, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            host.Children.Add(_optionsContent);

            col.Children.Add(El.Text("הגדרות", 24, "OnSurface", true).Margin(4, 0, 4, 4));
            StackPanel card = null;
            Action<string> section = title =>
            {
                card = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
                col.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 14, 0, 0) }.Res(Border.BackgroundProperty, "OutlineVariant"));
                col.Children.Add(El.Text(title, 13, "Primary", true).Margin(4, 12, 4, 8));
                col.Children.Add(card);
            };
            Action<UIElement> add = e => card.Children.Add(e);
            Func<string, TextBlock> note = text =>
            {
                var t = El.Text(text, 12, "OnSurfaceVariant", false, true).Margin(2, 4, 2, 4);
                card.Children.Add(t);
                return t;
            };
            Action<string, string[], string, Action<string>> choice = (label, values, value, changed) =>
            {
                var row = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
                row.Children.Add(El.Text(label, 13).Margin(2, 0, 2, 6));
                row.Children.Add(El.Segments(values, value, changed));
                card.Children.Add(row);
            };
            Func<string, string, Action, Button> button = (text, icon, click) =>
            {
                var b = El.Button("Outlined", text, click, icon);
                b.Margin = new Thickness(0, 4, 0, 4);
                card.Children.Add(b);
                return b;
            };

            section("מראה");
            choice("צבעים", new[] { "כהה", "בהיר" }, _settings.ThemeName == "light" ? "בהיר" : "כהה", v =>
            {
                _settings.ThemeName = v == "בהיר" ? "light" : "dark";
                _settings.Save();
                Theme.Apply(_settings.ThemeName == "light");
            });
            choice("תצוגה", new[] { "מסך אחד גדול", "חלון קטן" }, _settings.Big ? "מסך אחד גדול" : "חלון קטן", v => ChooseView(v == "מסך אחד גדול"));

            section("הפעלה");
            add(El.Switch("הפעל עם Windows", Install.Autostart(), on => Install.Autostart(on)));
            note("התוכנה תחכה ליד השעון, ותקפיץ חלונית כשמתקשרים.");

            section("מסמכים");
            add(El.Switch("להשתיק את הרמקול כשמסמך מתקבל", _settings.Hush, on => { _settings.Hush = on; _settings.Save(); _fax.Hush(); }));
            note("הצלילים של המסמך לא יישמעו, והתוכנה תקלוט אותם כרגיל. כשהם נגמרים הקול חוזר לבד.");

            section("צלצול");
            _ringCombo = El.Combo(Ringer.Builtin().Select(p => p.Key).Concat(new[] { FromFile }), _settings.RingName, ChooseRing);
            add(_ringCombo);
            add(El.Even(
                El.Button("Tonal", "השמע", () => _ringer.TryRing(), Glyph.Play).Margin(0, 0, 4, 0),
                El.Button("Tonal", "עצור", StopTrying, Glyph.Stop).Margin(4, 0, 0, 0)).Margin(0, 8, 0, 0));
            _ringNote = note("הצליל נשמר בתוך התוכנה, גם אם תמחק את הקובץ מהמחשב.");

            section("הקראת שם המתקשר");
            foreach (var a in new[] { new[] { "off", "רק צלצול, בלי הקראה" }, new[] { "once", "להקריא פעם אחת, ואז צלצול" }, new[] { "always", "להקריא שוב ושוב, במקום צלצול" } })
            {
                string value = a[0];
                var r = new RadioButton { Content = El.Text(a[1], 13), GroupName = "announce", IsChecked = _settings.Announce == value };
                r.SetResourceReference(StyleProperty, "Radio");
                r.Click += (s, e) => { _settings.Announce = value; _settings.Save(); };
                add(r);
            }
            button("נסה הקראה", null, TrySpeech);
            _sayNote = note("");
            _sayNote.Res(TextBlock.ForegroundProperty, "Error");
            _sayNote.Visibility = Visibility.Collapsed;

            section("מענה עם מוזיקה בהמתנה");
            _holdSwitch = El.Switch("להפעיל", _settings.Hold, ChooseHold);
            add(_holdSwitch);
            _holdNote = note("");
            _holdRow = new StackPanel();
            add(_holdRow);
            ShowHold();
            LookForCable(false);

            section("מענה לשיחה במקש");
            var keyRow = new DockPanel();
            _noKey = El.Button("Plain", "בטל", () => SetAnswerKey(null));
            keyRow.Children.Add(_noKey.Dock(Dock.Right));
            _keyButton = El.Button("Tonal", "", PickKey);
            keyRow.Children.Add(_keyButton);
            add(keyRow);
            _keyNote = note("");
            ShowKey("");

            section("הקלטה אוטומטית");
            choice("להקליט כל שיחה", new[] { "תמיד", "לא" }, _settings.RecordAll ? "תמיד" : "לא", v => { _settings.RecordAll = v == "תמיד"; _settings.Save(); });
            note("אפשר לקבוע אחרת לקבוצה או לאיש קשר מסוים.");

            section("הקשות בזמן שיחה");
            choice("קצב השליחה", new[] { "איטי", "רגיל", "מהיר" }, _settings.KeySpeed, v => { _settings.KeySpeed = v; _settings.Save(); _phone.KeyGap = KeyGap(v); });
            choice("אחרי ניתוק", new[] { "להשאיר", "להסיר" }, _settings.KeepKeys ? "להשאיר" : "להסיר", v => { _settings.KeepKeys = v == "להשאיר"; _settings.Save(); });

            section("שיחות");
            add(El.Switch("להשהות מוזיקה וסרטונים במחשב בזמן שיחה", _settings.PauseMedia, on => { _settings.PauseMedia = on; _settings.Save(); }));
            add(El.Switch("שיחה שמחייגים בטלפון עצמו נשארת בטלפון", _settings.KeepOnPhone, on =>
            {
                _settings.KeepOnPhone = _phone.KeepOnPhone = on;
                _settings.Save();
                _phone.TellKeep();
            }));
            add(KeyRow("מקש לניתוק", _settings.HangKey, key => { _settings.HangKey = key; _settings.Save(); ArmHangKey(); }));

            section("חלון");
            add(El.Switch("החלון הקטן תמיד מעל חלונות אחרים", _settings.OnTop, on =>
            {
                _settings.OnTop = on;
                _settings.Save();
                Topmost = on && !_settings.Big;
            }));
            add(KeyRow("מקש להצגה ולהסתרה", _settings.WindowKey, key => { _settings.WindowKey = key; _settings.Save(); ArmWindowKey(); }));

            section("תיקיית ההקלטות");
            note(Recorder.Folder);
            button("בחר תיקייה", Glyph.Folder, ChooseRecordFolder);
            if (_settings.RecordFolder.Length > 0) button("חזור לתיקייה הרגילה", null, () => SetRecordFolder(""));

            section("בדיקת תקלות");
            var doctor = El.Button("Filled", "פתרון תקלות אוטומטי", OpenDoctor, Glyph.Test);
            doctor.Margin = new Thickness(0, 0, 0, 6);
            add(doctor);
            add(El.Switch("להציג פרטים טכניים בתחתית החלון", _settings.ShowTech, on => { _settings.ShowTech = on; _settings.Save(); ShowTech(); }));
            button("שלח דיווח על תקלה", Glyph.Send, OpenReport);
            button("שמור יומן לבדיקה", Glyph.Folder, SaveLog);

            section("נתונים");
            button("מחק את כל הנתונים", Glyph.Delete, EraseAll);

            section("אודות");
            note("הגרסה שלך: " + AppInfo.ShortVersion + (Updater.Current > 0 ? " (בנייה " + Updater.Current + ")" : " (בנייה מקומית)"));
            add(El.Switch("לבדוק לבד אם יש עדכון", _settings.AutoUpdate, on => { _settings.AutoUpdate = on; _settings.Save(); }));
            button("בדוק אם יש עדכון", Glyph.Refresh, () => CheckUpdates(true));
            button("מה חדש בגרסה הזאת", Glyph.Info, () => ShowNews(true));
            var credit = El.Text(Install.Credit, 12, "OnSurfaceVariant", false, true).Margin(2, 8, 2, 0);
            credit.Cursor = Cursors.Hand;
            credit.MouseLeftButtonUp += (s, e) => Proc.Open("https://github.com/" + Updater.Repo);
            add(credit);

            ShowTab("options");
        }

        void CloseOptions()
        {
            if (_optionsContent != null)
            {
                StopTrying();
                _pickingKey = false;
                if (_pickCancel != null) _pickCancel();
                ((Grid)_pages["options"]).Children.Clear();
                _optionsContent = null;
                _holdRow = null;
                _keyButton = null;
            }
            if (_tab == "options") ShowTab("dial");
        }

        void ChooseView(bool big)
        {
            if (_settings.Big == big) return;
            _settings.Big = big;
            _settings.Save();
            CloseFail();
            Arrange();
            var area = SystemParameters.WorkArea;
            Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
            Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
        }

        // ── צלצול ──
        void ChooseRing(string name)
        {
            string path = "";
            var builtin = Ringer.Builtin().FirstOrDefault(p => p.Key == name);
            if (name == FromFile)
            {
                path = OpenFile("בחר צליל", AudioFiles, this);
                name = path.Length > 0 ? Path.GetFileNameWithoutExtension(path) : "";
            }
            else path = builtin.Value ?? "";
            ShowRingName();
            if (path.Length == 0) return;
            StopTrying();
            _ringNote.Text = "שומר את הצליל…";
            var note = _ringNote;
            _ringer.Choose(path, ok => Post(() =>
            {
                if (ok)
                {
                    _settings.RingName = name;
                    _settings.Save();
                }
                if (_ringNote != note || _optionsContent == null) return;
                ShowRingName();
                note.Text = ok ? "נשמר בתוך התוכנה, ויישאר גם אם תמחק את הקובץ מהמחשב." : "לא הצלחתי לקרוא את הקובץ הזה. הצלצול הקודם נשאר.";
                note.Res(TextBlock.ForegroundProperty, ok ? "Primary" : "Error");
                if (ok && !_ringFlash) _ringer.TryRing();
            }));
        }

        void ShowRingName() { El.SetItems(_ringCombo, Ringer.Builtin().Select(p => p.Key).Concat(new[] { FromFile }), _settings.RingName); }

        void TrySpeech()
        {
            if (_ringFlash) return;
            _sayNote.Visibility = Visibility.Collapsed;
            var note = _sayNote;
            _ringer.TrySpeech("שיחה נכנסת מסבא", () => Post(() =>
            {
                note.Text = "ב-Windows הזה אין קול עברי. אפשר להוסיף אותו בהגדרות Windows: זמן ושפה ← דיבור ← הוספת קולות ← עברית. עד אז התוכנה תצלצל כרגיל.";
                note.Visibility = Visibility.Visible;
            }));
        }

        // ── מוזיקת המתנה ──
        void LookForCable(bool first, int more = 4)
        {
            Proc.Background(() =>
            {
                if (first && !_hold.Running) HoldMusic.Restore();
                if (first && !_settings.Hold) return;       // כבוי: לא מפעילים שום דבר נוסף
                bool found = HoldMusic.HasCable();
                Post(() => CableFound(found));
                if (first && !found && more > 0) Post(() => After(30000, () => LookForCable(true, more - 1)));       // כשהמחשב נדלק, הקול של Windows עולה לפעמים אחרינו
            });
        }

        void CableFound(bool found)
        {
            _cable = found;
            if (!_cableBusy) ShowHold();
            if (_call != null)
            {
                ShowSecond();
                ShowPopup();
            }
        }

        /// <summary>מה שרואים בהגדרות, לפי המצב: כבוי, מחכה להתקנה, או פועל.</summary>
        void ShowHold(string text = "", string color = "OnSurfaceVariant")
        {
            if (_holdRow == null) return;
            bool on = _settings.Hold;
            _holdSwitch.IsChecked = on;
            _holdNote.Res(TextBlock.ForegroundProperty, color);
            _holdNote.Text = text.Length > 0 ? text
                : !on ? "בזמן צלצול יופיע גם הכפתור \"בהמתנה\": השיחה נענית, והמתקשר שומע מוזיקה ולא אותך, עד שתלחץ \"חזור לשיחה\". בפעם הראשונה צריך להתקין רכיב קול קטן."
                : _cable ? "מוכן. הכפתור \"בהמתנה\" יופיע בכל צלצול."
                : "רכיב הקול עוד לא פועל, ולכן הכפתור לא מופיע. אם כבר התקנת אותו, הפעל מחדש את המחשב.";
            _holdRow.Children.Clear();
            if (!on) return;
            if (!_cable)
            {
                var get = El.Button("Filled", "התקן את הרכיב", AskCable);
                get.IsEnabled = !_cableBusy;
                get.Margin = new Thickness(0, 6, 0, 0);
                _holdRow.Children.Add(get);
                return;
            }
            var tunes = El.Combo(HoldMusic.Tunes.Concat(new[] { FromFile }), _settings.HoldName, ChooseTune);
            _holdRow.Children.Add(tunes);
            _holdRow.Children.Add(El.Even(
                El.Button("Tonal", "השמע", TryTune, Glyph.Play).Margin(0, 0, 4, 0),
                El.Button("Tonal", "עצור", StopTrying, Glyph.Stop).Margin(4, 0, 0, 0)).Margin(0, 8, 0, 0));
        }

        void ChooseHold(bool on)
        {
            _settings.Hold = on;
            _settings.Save();
            ShowHold();
            if (_call != null)
            {
                ShowSecond();
                ShowPopup();
            }
            if (on && !_cable) AskCable();
        }

        void AskCable()
        {
            Box("מוזיקה בהמתנה", "צריך להתקין רכיב קול, פעם אחת",
                "כדי שהמתקשר ישמע מוזיקה, צריך מיקרופון מדומה בשם VB-CABLE, של חברת VB-Audio.\n" +
                "- לחץ על הכפתור הירוק. הרכיב, בגודל מגה אחד, יורד מהאתר של החברה.\n" +
                "- אשר ל-Windows להתקין אותו.\n" +
                "- בחלון שייפתח לחץ על Install Driver.\n" +
                "- בסוף הפעל מחדש את המחשב.",
                "הרכיב חינם לשימוש, והיוצר מבקש תרומה ממי שמוצא אותו מועיל. כדי להסיר אותו: הגדרות Windows, אפליקציות.",
                "הורד והתקן", GetCable, "לא עכשיו", now: true);
        }

        void GetCable()
        {
            if (_cableBusy) return;
            _cableBusy = true;
            ShowHold("מוריד את הרכיב…");
            Proc.Background(() =>
            {
                string exe;
                try { exe = HoldMusic.Fetch(); }
                catch (Exception e)
                {
                    Log.Warn("cable download: {0}", e.Message);
                    Post(() => CableDone("download"));
                    return;
                }
                Post(() => ShowHold("עכשיו אשר את ההתקנה בחלון של Windows, ולחץ Install Driver."));
                string how;
                try { how = HoldMusic.RunSetup(exe) ? "ok" : "refused"; }
                catch (Exception e)
                {
                    Log.Warn("cable setup: {0}", e.Message);
                    how = "setup";
                }
                bool found = how == "ok" && HoldMusic.HasCable();
                Post(() => CableDone(found ? "works" : how));
            });
        }

        void CableDone(string how)
        {
            _cableBusy = false;
            if (how == "download")
            {
                ShowHold("ההורדה לא הצליחה. אולי אין אינטרנט, או שהאתר חסום.", "Error");
                Box("מוזיקה בהמתנה", "ההורדה לא הצליחה", "אולי אין אינטרנט, או שהאתר של הרכיב חסום.\nאפשר גם להוריד ולהתקין אותו לבד מהאתר, ואז להפעיל מחדש את המחשב.",
                    action: "פתח את האתר", onAction: HoldMusic.OpenSite, close: "סגור", now: true);
            }
            else if (how == "refused") ShowHold("ההתקנה לא אושרה, ולכן לא הותקן כלום. אפשר לנסות שוב.", "Amber");
            else if (how == "setup") ShowHold("Windows לא פתח את ההתקנה. אפשר לנסות שוב.", "Error");
            else
            {
                _cable = how == "works";
                ShowHold();
                Box("מוזיקה בהמתנה", "נשאר להפעיל מחדש את המחשב", "אם לחצת על Install Driver וקיבלת הודעה שההתקנה הצליחה, הפעל מחדש את המחשב.\n" +
                    "אחר כך הכפתור \"בהמתנה\" יופיע בכל צלצול, ובהגדרות תוכל לבחור מנגינה.", now: true);
            }
        }

        void TryTune()
        {
            if (_ringFlash) return;
            string name = _settings.HoldName;
            Proc.Background(() =>
            {
                _hold.Prepare(name);
                Post(() => { if (!_ringFlash) _ringer.Play(_hold.Path); });
            });
        }

        void ChooseTune(string name)
        {
            string path = "";
            if (name == FromFile)
            {
                path = OpenFile("בחר מנגינה להמתנה", AudioFiles, this);
                name = path.Length > 0 ? Path.GetFileNameWithoutExtension(path) : "";
            }
            ShowHold();
            if (name.Length == 0) return;
            StopTrying();
            ShowHold("שומר את המנגינה…");
            _hold.Choose(name, path, ok => Post(() =>
            {
                if (ok)
                {
                    _settings.HoldName = name;
                    _settings.Save();
                }
                ShowHold(ok ? "המנגינה נשמרה בתוך התוכנה. ממנגינה ארוכה נשמרות שלוש דקות, והיא חוזרת על עצמה."
                            : "לא הצלחתי לקרוא את הקובץ הזה. המנגינה הקודמת נשארה.", ok ? "Primary" : "Error");
                if (ok && _optionsContent != null) TryTune();
            }));
        }

        // ── מקש המענה ──
        void ShowKey(string note)
        {
            if (_keyButton == null) return;
            var key = _settings.AnswerKey;
            _pickingKey = false;
            _keyButton.Content = key != null ? "המקש שעונה: " + El.Ltr(Hotkey.Name(key[0], key[1])) : "ללא, לחץ לבחירה";
            El.Restyle(_keyButton, "Tonal");
            _noKey.Visible(key != null);
            _keyNote.Text = note.Length > 0 ? note
                : key != null && Hotkey.Typing(key[0], key[1]) ? "בזמן צלצול גם הקלדה רגילה במקש הזה תענה לשיחה."
                : key != null ? "עונה מכל מקום במחשב, ורק כשהטלפון מצלצל." : "אפשר לבחור כל מקש, למשל F9.";
        }

        void PickKey()
        {
            _pickingKey = true;
            _keyButton.Content = "לחץ עכשיו על המקש…";
            El.Restyle(_keyButton, "Warn");
            _keyNote.Text = "אפשר גם צירוף, למשל Ctrl עם מקש. Esc לביטול.";
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (!_pickingKey && _picking == null)
            {
                base.OnPreviewKeyDown(e);
                return;
            }
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (Hotkey.IsModifier(vk) || key >= Key.LeftShift && key <= Key.RightAlt) return;        // מחכים למקש שיבוא אחרי Ctrl, Alt או Shift
            var held = Keyboard.Modifiers;
            int mods = ((held & ModifierKeys.Control) != 0 ? Hotkey.Ctrl : 0) | ((held & ModifierKeys.Alt) != 0 ? Hotkey.Alt : 0) | ((held & ModifierKeys.Shift) != 0 ? Hotkey.Shift : 0);
            if (_picking != null) _picking(vk != Hotkey.Esc && Hotkey.Valid(mods, vk) ? new[] { mods, vk } : null);
            else if (vk == Hotkey.Esc) ShowKey("");
            else if (!Hotkey.Valid(mods, vk) || !Hotkey.Free(mods, vk)) ShowKey("המקש הזה תפוס על ידי תוכנה אחרת. בחר מקש אחר.");
            else SetAnswerKey(new[] { mods, vk });
        }

        void SetAnswerKey(int[] key)
        {
            _settings.AnswerKey = key;
            _settings.Save();
            _popup.Key = key;
            ShowKey("");
        }

        void SaveLog()
        {
            var d = new Microsoft.Win32.SaveFileDialog { Title = "שמירת היומן", FileName = "log.txt", DefaultExt = ".txt", Filter = "טקסט|*.txt" };
            if (d.ShowDialog(this) != true) return;
            try
            {
                using (var from = new FileStream(Log.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var to = File.Create(d.FileName))
                    from.CopyTo(to);
            }
            catch (IOException e) { AddDebug("⚠ היומן לא נשמר: " + e.Message); }
            catch (UnauthorizedAccessException e) { AddDebug("⚠ היומן לא נשמר: " + e.Message); }
        }
    }
}
