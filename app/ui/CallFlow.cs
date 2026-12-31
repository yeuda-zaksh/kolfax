// מה קורה לאורך שיחה: צלצול, מצב, שיחה נוספת, הקלטה, והסיום.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace FaksKol.App
{
    public partial class MainWindow
    {
        double? _recSince;

        // ── הקלטה ──
        void ToggleRecord()
        {
            if (_call != null) _call.Recorded = true;       // מי שעצר בעצמו לא רוצה שתתחיל שוב לבד
            if (_recorder.Active) _recorder.Stop();
            else if (_call != null && _call.Status == "Talking") _recorder.Start(Who(_call.Name, _call.Number), _muted);
            else AddDebug("אפשר להקליט אחרי שהשיחה נענית.");
        }

        static string Who(string name, string number) { return name.Length > 0 ? name : number.Length > 0 ? number : "מספר חסוי"; }

        /// <summary>מתחיל להקליט לבד, למי שהוגדר כך. נקרא שוב כל שנייה: המספר מגיע לפעמים אחרי המענה, והקלטה קודמת עוד נסגרת.</summary>
        void AutoRecord(Call k)
        {
            if (k.Recorded || k.Status != "Talking" || _audioState.Text == "הקול בטלפון" || k.Parked != null || k.Music || k.Parking != null || _recorder.Active || k.Since == null) return;
            if (k.Number.Length == 0 && Clock.Now - k.Since.Value < 2) return;          // אולי המספר עוד יגיע. אם לא, זה מספר חסוי
            string want = _book.Wanted(k.Number, "record");
            if (string.IsNullOrEmpty(want)) want = _settings.RecordAll ? "all" : "no";
            k.Recorded = true;
            if (want != "all" && !(want == "in" && k.Incoming)) return;
            k.AutoRecording = true;
            _recorder.Start(Who(k.Name, k.Number), _muted);
        }

        void RecordEvent(string kind, string what, bool heard)
        {
            if (kind == "started")
            {
                _recSince = Clock.Now;
                AddDebug("✔ ההקלטה התחילה");
                if (_call == null) _recorder.Stop();        // השיחה הסתיימה בינתיים
            }
            else
            {
                _recSince = null;
                if (kind == "failed")
                {
                    AddDebug("✗ ההקלטה לא הצליחה (" + what + ")");
                    _tray.SetTip(_tray.Tip, "ההקלטה לא הצליחה.");
                }
                else
                {
                    AddDebug(heard ? "✔ ההקלטה נשמרה: " + System.IO.Path.GetFileName(what) : "⚠ ההקלטה נשמרה, אבל הצד השני לא נקלט בה");
                    _tray.SetTip(_tray.Tip, heard ? "ההקלטה נשמרה. לפתיחה: לחיצה ימנית כאן ← הקלטות שיחות." : "ההקלטה נשמרה, אבל הצד השני לא נקלט בה.");
                }
            }
            ShowRecord();
            if (_call != null && _popup.Shown) ShowPopup();
        }

        void ShowRecord()
        {
            bool on = _recSince != null;
            _bRecord.Set(on ? Glyph.Stop : Glyph.Record, on ? "עצור " + Length((int)(Clock.Now - _recSince.Value)) : "הקלט שיחה", on ? "RoundOn" : "Round");
        }

        // ── השתקה ──
        void PopupMute()
        {
            if (_call != null && _call.Status == "Incoming")
            {
                _ringMuted = !_ringMuted;     // בזמן צלצול: משתיק את הצלצול, ולחיצה שנייה מחזירה
                if (_ringMuted) _ringer.Stop();
                else RingNow();
                ShowPopup();
            }
            else ToggleMute();
        }

        void ToggleMute()
        {
            if (_phone.Mode != "windows" || string.IsNullOrEmpty(_phone.CallStatus)) return;
            if (_call != null && _call.Parked != null) { Resume(); return; }
            SetMuted(!_muted);
            bool on = _muted;
            Proc.Background(() => _phone.Mute(on));
        }

        void SetMuted(bool on)
        {
            _muted = on;
            _bMute.Set(on ? Glyph.Mute : Glyph.Mic, on ? "בטל השתקה" : "השתק מיקרופון", on ? "RoundOn" : "Round");
            _recorder.Mute(on);
            _fax.Check();               // השתקה או המתנה באמצע מסמך: הצלילים לא עוברים
            if (_call != null) ShowPopup();
        }

        void CommandFailed(string command)
        {
            if ((command == "mute" || command == "unmute") && _call != null && _muted == (command == "mute"))
                SetMuted(command != "mute");          // להראות את המצב האמיתי של המיקרופון
            if (command == "answer")
            {
                _hold.Stop();
                if (_call != null) _call.Music = false;
            }
            if ((command == "park" || command == "resume" || command == "answer") && _call != null) _call.Parking = _call.Returning = null;
            string text;
            if (!PhoneText.Failed.TryGetValue(command, out text)) return;
            AddDebug("✗ " + text);
            if (!IsVisible || WindowState == WindowState.Minimized) _tray.SetTip(_tray.Tip, text);
        }

        // ── צלצול ──
        void StartRing()
        {
            _ringFlash = true;
            _ringMuted = false;
            // לפעמים המספר מגיע רגע אחרי תחילת הצלצול. בלי מספר מחכים לו קצת, כדי להקריא את השם הנכון
            if (_call.Number.Length > 0 || _settings.Announce == "off") RingNow();
            else After(900, () => { if (_ringFlash && !_ringMuted && _ringer.Text != Announcement()) RingNow(); });
            // הבהוב של מצב השיחה
            var color = Theme.Color("AmberContainer");
            var brush = new SolidColorBrush(color);
            _callStateBox.Background = brush;
            brush.BeginAnimation(SolidColorBrush.OpacityProperty, new DoubleAnimation(1, 0.1, TimeSpan.FromMilliseconds(600)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        }

        void RingNow() { _ringer.Start(Announcement(), _book.Wanted(_call.Number, "ring")); }

        string Announcement()
        {
            var k = _call;
            if (k == null) return "";
            if (k.Name.Length > 0) return "שיחה נכנסת מ" + (k.Name[0] >= 'א' && k.Name[0] <= 'ת' ? "" : "-") + k.Name;
            return "שיחה נכנסת ממספר " + (k.Number.Length > 0 ? "לא מוכר" : "חסוי");
        }

        void StopRing()
        {
            if (_ringFlash)
            {
                _ringer.Stop();
                _ringer.Text = "";
            }
            _ringFlash = false;
            _callStateBox.Background = null;
        }

        void SoundCheck(string result)
        {
            if (result == "Heard") CallsWork();
            else if (_call != null && _call.Parked != null) return;                      // בהמתנה לא אמור להישמע קול
            string text = result == "Heard" ? "יש קול במחשב"
                : result == "NotOnSpeaker" ? "⚠ הקול הגיע מהטלפון אבל לא לרמקול. בדוק איזה רמקול נבחר ב-Windows"
                : "⚠ עדיין לא נשמע קול מהטלפון";
            _audioState.Text = text;
            _audioState.Res(TextBlock.ForegroundProperty, result == "Heard" ? "Primary" : "Amber");
            AddDebug(text);
        }

        void SoundLost()
        {
            if (!_phone.Connected || _call == null || _stuck) return;
            _stuck = true;              // מתנתקים מהטלפון רק כשהשיחה תסתיים
            AddDebug("⚠ הקול לא עובר למחשב. אפשר לנתק ולחייג מהטלפון עצמו.");
            Alert("הקול לא עובר למחשב",
                "הקול נתקע. נתק את השיחה, והתוכנה תתנתק מהטלפון. אחר כך אפשר לדבר בטלפון עצמו.\n" +
                "קודם כדאי לבדוק שהטלפון משמיע שיחה באוזניית בלוטוס. אם גם שם אין קול, התקלה בטלפון.\n" +
                "אם באוזנייה יש קול:\n1. לסגור את פקס-קול.\n2. לכבות את הטלפון.\n3. להפעיל מחדש את המחשב (התחל ← הפעלה מחדש).\n4. להדליק את הטלפון, ורק אז לפתוח את פקס-קול.");
        }

        // ══════════════════ מצב השיחה ══════════════════
        /// <summary>האם זו שיחה אחרת, ולא עדכון של אותה שיחה.</summary>
        bool Moved(Call k, string id, string number)
        {
            string a = Contacts.Norm(k.Number), b = Contacts.Norm(number);
            return id != k.Id && a != b && (a.Length > 0 && b.Length > 0 || _other != null || _held != null);
        }

        /// <summary>עברו לשיחה אחרת. הקודמת נשמרת בצד אם היא בהמתנה, ואחרת היא הסתיימה.</summary>
        void SwitchCall(string id, string number, bool muted)
        {
            if (_call.Parked == "music") _hold.Resume();             // בשיחה השנייה מדברים כרגיל
            _call.Parked = null;
            _play.Stop();
            _phone.ClearKeys();
            var held = _held;
            string norm = Contacts.Norm(number);
            var back = held != null && (held.Id == id || Contacts.Norm(held.Number) == norm && norm.Length > 0) ? held : null;       // אחרי חיבור מחדש ה-id חדש
            if (_adding)                // עברו לשיחה אחרת באמצע הקשת מספר
            {
                _adding = false;
                SetQuiet(_kept);
            }
            string kept = _kept;
            _kept = "";
            string text = _dialBox.Text;
            bool dialing = norm.Length > 0 && Contacts.Norm(text) == norm;         // המספר של השיחה החדשה נשאר עד שיענו
            if (_other != null && (_other.State == "held" || _other.State == "joined"))
            {
                _call.Typed = dialing ? kept : text;
                if (_recorder.Active && _call.AutoRecording) _call.Recorded = false;        // תמשיך כשיחזרו לשיחה הזאת
                _recorder.Stop();
                _held = _call;
                _call = back;
            }
            else
            {
                EndCall();
                _held = back != null ? null : held;
                _call = back;
            }
            SetQuiet(dialing ? text : back != null ? back.Typed : "");
            if (back != null) _lineKeys = back.Typed;
            ShowAdding();
            SetMuted(muted);
        }

        void EndCall()
        {
            _fax.Call(null, "", "");
            string dialed = Contacts.Norm(_dialedNumber);
            _dialedNumber = "";
            _dialedAt = 0;
            StopRing();
            _hold.Stop();
            _play.Stop();
            _recorder.Stop();
            _callState.Text = "ממתין לשיחה";
            _callState.Res(TextBlock.ForegroundProperty, "OnSurfaceVariant");
            _caller.Text = "—";
            _audioState.Text = "";
            _muted = false;
            _bMute.Set(Glyph.Mic, "השתק מיקרופון", "Round");
            _popup.HidePopup();
            bool adding = _adding;
            _adding = false;
            _kept = "";
            if (_call == null) return;
            var k = _call;
            MediaPause.Resume();
            if (!k.Incoming && !k.Talked && !k.HungUp && Clock.Now - k.Born < 5)
                AddDebug("⚠ השיחה נסגרה מיד. אם זה חוזר בטלפון עם שני כרטיסי SIM, קבע בו כרטיס ברירת מחדל לשיחות.");
            string text = _dialBox.Text;
            HideNotice();
            _keysOpen = false;
            _call = null;               // קודם מסיימים, ורק אחר כך רושמים
            ArmHangKey();
            bool talked = k.Talked || !k.Incoming;
            if (adding) ShowAdding();   // השיחה נגמרה באמצע הקשת מספר: הוא נשאר, ואפשר לחייג אליו
            else if (Contacts.Norm(text) == Contacts.Norm(k.Number) || Contacts.Norm(text) == dialed || talked && !_settings.KeepKeys) _dialBox.Text = "";
            else if (talked) _stale = text;     // נשאר להופיע, עד ההקשה הבאה. מספר שהוקלד בזמן צלצול נשאר תמיד
            CallDone(k);
        }

        void CallEnded()
        {
            var held = _held;
            _other = null;
            _held = null;
            _answered = null;
            if (held != null) CallDone(held);
            EndCall();
            ShowSecond();
            if (_stuck)
            {
                _stuck = false;
                Disconnect();
            }
        }

        void ShowCall(Dict c)
        {
            string status = Json.Str(c, "status"), number = Json.Str(c, "number"), id = Json.Str(c, "id"), audio = Json.Str(c, "audio");
            if (status == "Ended") { CallEnded(); return; }
            if (_call != null && Moved(_call, id, number)) SwitchCall(id, number, Json.Bool(c, "muted"));
            if (status != "Incoming") StopRing();
            string text = status == "Incoming" ? "שיחה נכנסת" : status == "Dialing" ? "מחייג…" : status == "Talking" ? "שיחה פעילה" : status == "Held" ? "בהמתנה" : status;
            string color = status == "Incoming" || status == "Held" ? "Amber" : status == "Dialing" || status == "Talking" ? "Primary" : "OnSurface";
            if (_call == null)
            {
                bool came = status == "Incoming" || Json.Str(c, "direction") == "Incoming" || _answered == Contacts.Norm(number);     // Windows לא תמיד אומר את הכיוון
                _answered = null;
                if (_settings.PauseMedia) MediaPause.Pause();
                _call = new Call { Born = Clock.Now, Start = DateTime.Now.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture), Incoming = came, Mac = _phone.Mac, Id = id };
                _callsSeen++;
                ArmHangKey();
                if (_tab != "options") ShowTab("dial");
            }
            var k = _call;
            k.Status = status;
            k.Text = text;
            if (number.Length > 0) k.Number = number;
            k.Talked = k.Talked || status == "Talking";
            if (id.Length > 0) k.Id = id;
            k.Name = _book.Find(k.Number, _phone.Mac);
            if (k.Parked != null)
            {
                if (status == "Held") k.WasHeld = true;
                else if (status == "Talking" && k.Parked != "music" && k.WasHeld && k.Returning == null)         // חזרו לשיחה מהטלפון עצמו
                {
                    k.Parked = null;
                    SetMuted(false);
                    Proc.Background(() => _phone.Mute(false));
                }
                if (k.Parked != null)
                {
                    k.Text = TalkText(k);
                    color = "Amber";
                }
            }
            if (status == "Talking")
            {
                if (k.Since == null) SetQuiet(k.Typed);       // ענו: במקום המספר שחויג מופיע מה שמקישים
                if (k.Since == null) k.Since = Clock.Now;
                NextTick(k);
            }
            ShowSecond();
            _callState.Res(TextBlock.ForegroundProperty, color);
            ShowState(k);
            // הקול עבר לטלפון: ההקלטה האוטומטית לא תמשוך אותו בחזרה, ולכן עוצרים אותה
            if (_onPc && audio == "RemoteDevice" && k.AutoRecording && status == "Talking")
            {
                _recorder.Stop();
                k.AutoRecording = k.Recorded = false;
                AddDebug("✔ הקול עבר לטלפון, וההקלטה נשמרה ונעצרה.");
            }
            _onPc = audio == "LocalDevice";
            _bAudio.Set(_onPc ? Glyph.Phone : Glyph.Pc, _onPc ? "קול לטלפון" : "קול למחשב", "Round");
            _audioState.Text = audio == "LocalDevice" ? "הקול במחשב" : audio == "RemoteDevice" ? "הקול בטלפון" : "";
            _audioState.Res(TextBlock.ForegroundProperty, "OnSurfaceVariant");
            if (status == "Incoming" && !_ringFlash) StartRing();
            else if (status == "Incoming" && !_ringMuted && _ringer.Text.Length > 0
                     && (_ringer.Ring != _book.Wanted(k.Number, "ring") || _settings.Announce != "off" && _ringer.Text != Announcement()))
                RingNow();        // השם התברר באמצע הצלצול
            _fax.Call(k.Id.Length > 0 ? k.Id : "?", status, audio);
            ShowPopup();
            if (status == "Talking" && k.Music)
            {
                k.Music = false;
                Parked("music");
            }
            AutoRecord(k);
        }

        /// <summary>שיחה נוספת: מצלצלת (on), בהמתנה (held), מחוברת לוועידה (joined), נעשתה הראשית (taken) או הסתיימה (gone).</summary>
        void SecondCall(Dict m)
        {
            string state = Json.Str(m, "state"), number = Json.Str(m, "number");
            var old = _other;
            if (state == "on" || state == "held" || state == "joined")
            {
                bool same = old != null && old.State == state;
                string before = old == null ? null : old.Number;
                _other = new SecondLine { State = state, Number = number, Refused = same && old.Refused };
                if (state == "joined" && !same) AddDebug("✔ שתי השיחות מחוברות לשיחת ועידה.");
                if (state == "on" && (!same || before != number)) AddDebug("⚠ שיחה ממתינה: " + Named(number));
            }
            else
            {
                _other = null;
                if (state == "taken" && old != null && old.State == "on") _answered = Contacts.Norm(old.Number);
                if (state == "gone" && old != null)
                {
                    if (old.State == "on")
                    {
                        _book.AddCall(_phone.Mac, old.Number, old.Refused ? "REJECTED" : "MISSED", DateTime.Now.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture));
                        RefreshCalls();
                        if (!old.Refused) TellMissed(old.Number, _phone.Mac);
                    }
                    else if (_held != null)
                    {
                        var held = _held;
                        _held = null;
                        CallDone(held);
                    }
                }
            }
            ShowSecond();
            if (_call == null) return;
            ShowState(_call);
            ShowPopup();
        }

        /// <summary>הכפתורים בחלון הראשי, לפי מה שהם יעשו עכשיו.</summary>
        void ShowSecond()
        {
            if (_controls == null) return;
            bool more = CanAdd() && !_adding;
            _bDial.Content = more ? "שיחה נוספת" : "חייג";
            Ui.SetIcon(_bDial, more ? Glyph.Add : Glyph.Call);
            El.Restyle(_bDial, more ? "Tonal" : "Filled");
            if (_other != null && _other.State == "held")
            {
                _bHeld.Content = (_phone.CanSwitch ? "חזור אל " : "בהמתנה: ") + Named(_other.Number);
                _bHeld.Visibility = Visibility.Visible;
            }
            else _bHeld.Visibility = Visibility.Collapsed;
            string state = _other != null ? _other.State : _call != null && _call.Parked != null ? "Held" : _call != null ? _call.Status : "";
            _bAnswer.Content = state == "on" ? "ענה לממתינה" : state == "held" ? (_phone.CanSwitch ? "החלף שיחה" : "כבר הוחלף") : state == "Held" ? "חזור לשיחה" : "ענה";
            Ui.SetIcon(_bAnswer, state == "Held" ? Glyph.Back : Glyph.Call);
            // רק מה שאפשר לעשות עכשיו
            var want = new List<Button>();
            if (_call == null) want.Add(_bDial);
            else if (_adding) { want.Add(_bDial); want.Add(_bClear); want.Add(_bHangup); }
            else
            {
                if (state == "Incoming" || state == "Held" || state == "on") want.Add(_bAnswer);
                if (CanPark() && _other == null) want.Add(_bPark);
                if (more && state == "Talking") want.Add(_bDial);
                want.Add(_bHangup);
            }
            _bHangup.Content = state == "Incoming" || state == "on" ? "דחה" : "נתק";
            _controls.Children.Clear();
            foreach (var b in want) _controls.Children.Add(b);
            ShowErase();
            bool busy = _call != null;
            _whoBox.Visible(busy);
            ShowOffline();
            _audio.Visible(busy);
            ShowExtras();
            double tall = !busy ? 58 : 44;
            foreach (Button key in _pad.Children) key.Height = tall;
        }

        string Named(string number)
        {
            string name = _book.Find(number, _phone.Mac);
            return Who(name, number);
        }

        void TellMissed(string number, string mac)
        {
            _tray.SetTip(_tray.Tip, "שיחה שלא נענתה: " + Who(_book.Find(number, mac), number));
        }

        // ══════════════════ חלונית הצד ══════════════════
        void ShowPopup()
        {
            var k = _call;
            var other = _other;
            if (k == null) return;
            var view = new PopupView
            {
                State = k.Text, Name = k.Name, Number = k.Number.Length > 0 ? El.Ltr(k.Number) : "מספר חסוי", Second = ""
            };
            string plain = k.Number.Length > 0 ? k.Number : "מספר חסוי";
            if (other != null && other.State == "on")
            {
                view.State = "שיחה ממתינה";
                view.Name = Named(other.Number);
                view.Number = "בשיחה עם " + Who(k.Name, plain);
                view.Second = "answer";
            }
            else if (other != null && other.State == "joined")
            {
                view.Name = "שיחת ועידה";
                view.Number = Both();
            }
            else if (other != null)
            {
                view.Name = Who(k.Name, plain);
                view.Number = "בהמתנה: " + Named(other.Number);
                view.Second = _phone.CanSwitch ? "swap" : "";
            }
            else if (k.Status == "Held" || k.Parked != null)
            {
                view.Second = "back";
                if (k.Parked != null)             // שיהיה ברור מה קורה, ומה הכפתור הירוק יעשה
                {
                    view.Name = Who(k.Name, plain);
                    view.Number = k.Parked == "music" ? "שומע מוזיקה, לא אותך" : "לא שומע אותך";
                }
            }
            if (k.Parked != null && other == null) view.State = "בהמתנה  " + Length((int)(Clock.Now - k.Since.Value));
            view.Ringing = k.Status == "Incoming";
            view.CanPark = CanPark();
            view.Muted = view.Ringing ? _ringMuted : _muted;
            view.Recording = _recSince != null ? "● " + Length((int)(Clock.Now - _recSince.Value)) : "";
            view.Typed = k.Status == "Dialing" ? k.Typed : _dialBox.Text;
            view.CanDial = CanAdd() || _adding;
            view.Adding = _adding;
            string text = _dialBox.Text.Trim();
            if (_adding && text.Length > 0)
            {
                var items = FindOffers(text);
                if (items.Count > 0 || Contacts.IsName(text))
                {
                    view.Offers = items.GetRange(0, Math.Min(4, items.Count));
                    view.OfferTotal = items.Count;
                }
            }
            _popup.Tuck(InSight());
            _popup.Show(view);
        }

        void PopupEvent(string tag)
        {
            if (tag.StartsWith("key", StringComparison.Ordinal) && tag.Length == 4)
            {
                if (_adding || _phone.CallStatus == "Talking" || _phone.CallStatus == "Dialing") KeyPress(tag.Substring(3));
                return;
            }
            if (tag.StartsWith("char", StringComparison.Ordinal))         // חיפוש לפי שם, רק בזמן שמכינים שיחה נוספת
            {
                if (_adding) AddKey(tag.Substring(4));
                return;
            }
            if (tag.StartsWith("pick", StringComparison.Ordinal))
            {
                if (_adding) PutNumber(tag.Substring(4));
                return;
            }
            switch (tag)
            {
                case "answer": Answer(); break;
                case "park": Park(); break;
                case "hangup": PopupHangup(); break;
                case "mute": PopupMute(); break;
                case "rec": ToggleRecord(); break;
                case "dial": Dial(); break;
                case "add": StartAdding(); break;
                case "noadd": StopAdding(); break;
                case "back": KeyBack(); break;
                case "paste": PasteNumber(); break;
                case "copy": CopyNumber(); break;
                case "answerkey": AnswerByKey(); break;
            }
        }

        // ── שעון השיחה ──
        /// <summary>מונה את זמן השיחה, גם בחלון הראשי וגם בחלונית.</summary>
        void TalkTick(Call k)
        {
            if (k != _call) return;
            if (k.Status == "Talking" || k.Parked != null)
            {
                k.Text = TalkText(k);
                ShowState(k);
                if (_popup.Shown) ShowPopup();
                ShowRecord();
                AutoRecord(k);
            }
            NextTick(k);
        }

        void NextTick(Call k)
        {
            Cancel(ref _talkJob);
            _talkJob = After(1000, () => TalkTick(k));
        }

        /// <summary>עם מי מדברים, מצב השיחה, ומה שהוקש לפני שענו.</summary>
        void ShowState(Call k)
        {
            bool joined = _other != null && _other.State == "joined";
            string who = joined ? "שיחת ועידה" : Who(k.Name, k.Number);
            _caller.Text = !joined && k.Name.Length == 0 && k.Number.Length > 0 ? El.Ltr(who) : who;
            string face = joined ? "" : k.Name;
            if (_face.Tag as string != face)
            {
                _face.Tag = face;
                _face.Content = El.Avatar(face, 88);
            }
            _caller.FontSize = who.Length < 18 ? 28 : who.Length < 28 ? 22 : 18;
            string keys = k.Typed.Length > 0 && k.Status == "Dialing" ? "   הוקש: " + El.Ltr(k.Typed.Substring(Math.Max(0, k.Typed.Length - 16))) : "";
            _callState.Text = k.Text + "   " + (joined ? Both() : k.Name.Length > 0 ? El.Ltr(k.Number) : "") + keys;
        }

        string Both() { return Named(_call.Number) + " + " + Named(_other.Number); }

        void CallDone(Call k)
        {
            if (string.IsNullOrEmpty(k.Mac)) return;
            string kind = k.Incoming ? (k.Talked ? "RECEIVED" : k.Refused ? "REJECTED" : "MISSED") : "DIALED";
            int seconds = k.Since != null ? (int)(Clock.Now - k.Since.Value) : 0;
            _book.AddCall(k.Mac, k.Number, kind, k.Start, seconds);
            RefreshCalls();
            if (kind == "MISSED")
            {
                TellMissed(k.Number, k.Mac);
                _settings.MissedSeen = DateTime.Now.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);     // על זו כבר הודענו
                _settings.Save();
            }
        }
    }
}
