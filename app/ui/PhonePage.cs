// הטלפון: רשימת הטלפונים, חיבור לבד כשטלפון מוכר מתקרב, וקריאת אנשי הקשר והשיחות ממנו.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace FaksKol.App
{
    public partial class MainWindow
    {
        const int AutoWait = 5000;            // בין חיפוש לחיפוש של טלפון מוכר
        const int RescanWait = 10000;         // וכשהטלפון המוכר לא נמצא ברשימה בכלל, למשל כשהבלוטוס עוד לא עלה
        const int FreshEvery = 6;             // כל כמה ניסיונות להתחיל מחדש לגמרי, כמו בפתיחת התוכנה
        const int ScanLimit = 30000;          // חיפוש ברקע ש-Windows לא ענה לו
        const int AutoLimit = 150000;         // ניסיון ברקע ש-Windows לא ענה לו
        const int LostWait = 12000;           // כמה לחכות שהטלפון יחזור לבד לפני שמתחברים אליו מחדש

        List<Device> _devices = new List<Device>();
        readonly List<KeyValuePair<Device, TextBlock>> _deviceRows = new List<KeyValuePair<Device, TextBlock>>();
        Button _bDisconnect;
        StackPanel _deviceList;
        ScrollViewer _deviceScroll;
        Button _btnScan;
        string _busy = "";                    // "connect" / "dial" / "setup" בזמן פעולה
        Device _next, _target;                // _next: טלפון שעוברים אליו אחרי שהנוכחי ישתחרר
        bool _auto = true, _autoNow, _quietScan, _quietSync = true, _setupDone, _installed;
        DispatcherTimer _autoJob, _lostJob, _syncJob;
        int _autoIndex, _autoFails, _scans, _attempt;
        string _tryText = "";
        readonly HashSet<string> _noCalls = new HashSet<string>();      // טלפונים שנמצאים כאן, אבל לא מתחברים לשיחות
        List<string> _todo = new List<string>();                        // מה נשאר לקרוא מהטלפון, לפי הסדר
        bool _sent;                                                     // הראשון בתור כבר נשלח ומחכים לתשובה
        string _shown;
        Window _setupWindow, _failWindow;

        FrameworkElement BuildPhone()
        {
            var page = new DockPanel { Margin = new Thickness(12, 4, 12, 12) };
            var head = new DockPanel();
            _btnScan = El.Button("Tonal", "חפש", Scan, Glyph.Refresh);
            _btnScan.MinHeight = 36;
            head.Children.Add(_btnScan.Dock(Dock.Right));
            head.Children.Add(El.Text("הטלפון שלי", 24, "OnSurface", true).Margin(8, 0, 0, 0));
            page.Children.Add(head.Dock(Dock.Top));
            page.Children.Add(El.Text("לחץ על הטלפון שלך כדי להתחבר", 13, "OnSurfaceVariant").Margin(8, 2, 0, 8).Dock(Dock.Top));
            _bDisconnect = El.Button("Outlined", "נתק את הטלפון", Disconnect);
            _bDisconnect.Visible(false);              // אין את מי לנתק עד שמתחברים
            var bottom = El.Even(
                El.Button("Tonal", "הגדרות קול", OpenSound).Margin(0, 0, 4, 0),
                _bDisconnect.Res(Control.ForegroundProperty, "Error").Margin(4, 0, 0, 0));
            page.Children.Add(bottom.Dock(Dock.Bottom).Margin(0, 8, 0, 0));
            _deviceList = new StackPanel();
            _deviceScroll = new ScrollViewer { Content = _deviceList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            page.Children.Add(_deviceScroll);
            FillDevices("מחפש טלפונים מצומדים…");
            return page;
        }

        // לשונית "תקשורת" בחלון הקול הישן, שם בוחרים ברירת מחדל לתקשורת
        void OpenSound()
        {
            try { System.Diagnostics.Process.Start("control.exe", "mmsys.cpl,,0"); }
            catch (System.ComponentModel.Win32Exception e) { Log.Warn("sound panel: {0}", e.Message); }
        }

        // ── הכנה חד-פעמית ──
        void FirstSetup()
        {
            if (Setup.DeveloperMode())
            {
                InstallBridge();
                return;
            }
            var w = new Sheet("הכנה חד-פעמית", 460, this);
            w.Body.Children.Add(El.Text("נשאר אישור אחד, בפעם הראשונה בלבד", 20, "OnSurface", true, true).Margin(0, 0, 0, 10));
            w.Body.Children.Add(Sheet.Lines("כדי שישמעו את השיחה במחשב, Windows דורש להפעיל \"מצב מפתח\".\n" +
                "לחץ על הכפתור, ובחלון שייפתח הפעל את המתג \"מצב מפתח\".\n" +
                "את כל השאר התוכנה תעשה לבד.\n" +
                "שים לב: המתג מאפשר ל-Windows להתקין גם תוכנות לא חתומות."));
            w.AddAction("פתח את ההגדרה", () => { w.Topmost = false; Setup.OpenDeveloperSettings(); });
            w.Closed += (s, e) =>
            {
                _setupWindow = null;
                if (!Setup.DeveloperMode() && !_closing)
                    AddDebug("⚠ ההכנה לא הושלמה, ולכן לא יהיה קול במחשב. כדי להשלים, סגור את התוכנה ופתח אותה שוב.");
            };
            _setupWindow = w;
            w.Show();
            WaitForSwitch();
        }

        void WaitForSwitch()
        {
            After(1000, () =>
            {
                if (_setupWindow == null) return;
                if (!Setup.DeveloperMode()) { WaitForSwitch(); return; }
                _setupWindow.Close();
                InstallBridge();
            });
        }

        void InstallBridge()
        {
            AddDebug("מתקין את רכיב הדיבורית, זה לוקח כמה שניות…");
            _btnScan.IsEnabled = false;
            _btnScan.Content = "מתקין…";
            _busy = "setup";
            Proc.Background(() =>
            {
                _phone.CloseBridge();         // Windows מסרב לעדכן רכיב שעדיין פועל
                string error = Program.Register();
                Post(() => SetupFinished(error));
            });
        }

        void SetupFinished(string error)
        {
            _installed = true;
            _busy = "";
            _btnScan.IsEnabled = true;
            _btnScan.Content = "חפש";
            if (error.Length > 0)
            {
                Log.Error("the helper was not registered: {0}", error);
                AddDebug("✗ רכיב הקול לא נרשם ב-Windows");
                Alert("רכיב הקול לא נרשם", "פקס-קול נפתחה, אבל Windows לא רשם את הרכיב שמעביר את הקול למחשב.\n" + Setup.Explain(error));
                return;
            }
            AddDebug("✔ ההכנה הושלמה");
            Scan();
        }

        void Scan()
        {
            _quietScan = false;
            _btnScan.IsEnabled = false;
            _btnScan.Content = "מחפש";
            _devices = new List<Device>();
            FillDevices("מחפש מכשירים…");
            Proc.Background(() => _phone.Scan());
        }

        // ── רשימת הטלפונים: לחיצה על טלפון מחברת אותו ──
        void FillDevices(string empty)
        {
            _deviceList.Children.Clear();
            _deviceRows.Clear();
            if (_devices.Count == 0) _deviceList.Children.Add(El.Text(empty, 13, "OnSurfaceVariant", false, true).Margin(8, 8));
            foreach (var target in _devices)
            {
                var state = El.Text("", 12, "Primary", true);
                var name = El.Text(Alias(PhoneText.MacFromId(target.Id), target.Name), 15, "OnSurface", true);
                var row = new DockPanel();
                var pic = El.Icon(Glyph.Phone, 20, "OnSecondaryContainer");
                var circle = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Child = pic, Margin = new Thickness(0, 0, 12, 0) };
                circle.Res(Border.BackgroundProperty, "SecondaryContainer");
                row.Children.Add(circle.Dock(Dock.Left));
                row.Children.Add(state.Dock(Dock.Right));
                row.Children.Add(name);
                var device = target;
                var button = El.Button("Plain", row, () => PickDevice(device));
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.MinHeight = 56;
                button.Padding = new Thickness(8, 4, 8, 4);
                Ui.SetCorner(button, new CornerRadius(16));
                button.SetResourceReference(Control.ForegroundProperty, "OnSurface");
                System.Windows.Automation.AutomationProperties.SetName(button, target.Name);
                var menu = new ContextMenu { FlowDirection = FlowDirection.RightToLeft };
                menu.Items.Add(El.Item("תן שם לטלפון", () => NamePhone(PhoneText.MacFromId(device.Id), device.Name)));
                button.ContextMenu = menu;
                button.ToolTip = "לחיצה ימנית: תן שם לטלפון";
                // שהשם והמצב יתפרסו לכל רוחב השורה
                row.SetBinding(WidthProperty, new System.Windows.Data.Binding("ActualWidth") { Source = _deviceList, Converter = Minus.By(24) });
                _deviceList.Children.Add(button);
                _deviceRows.Add(new KeyValuePair<Device, TextBlock>(target, state));
            }
            MarkDevices();
        }

        /// <summary>מסמן ברשימה מי מחובר ומי בדרך.</summary>
        void MarkDevices()
        {
            foreach (var row in _deviceRows)
            {
                string mac = PhoneText.MacFromId(row.Key.Id), text = "", color = "OnSurfaceVariant";
                if (row.Key.Equals(_next) || (_busy == "connect" || _busy == "dial") && row.Key.Equals(_target)) { text = "מתחבר…"; color = "Amber"; }
                else if (mac.Length > 0 && mac == _phone.Mac) { text = "מחובר"; color = "Primary"; }
                row.Value.Text = text;
                row.Value.Res(TextBlock.ForegroundProperty, color);
            }
        }

        void PickDevice(Device target)
        {
            if (_busy == "setup" || _busy == "dial") AddDebug("רגע, הפעולה הקודמת עוד לא הסתיימה.");
            else if (_phone.Connected)
            {
                if (_phone.Mac == PhoneText.MacFromId(target.Id) && _phone.Mode == "windows") return;
                if (!string.IsNullOrEmpty(_phone.CallStatus))
                {
                    AddDebug("אפשר לעבור לטלפון אחר אחרי שהשיחה תסתיים.");
                    return;
                }
                var waiting = _next;
                _next = target;
                StopReading();
                ShowPhone(false);              // מה שכבר שמור מהטלפון החדש מופיע מיד
                if (waiting == null)           // קודם משחררים את הנוכחי, והחיבור החדש מתחיל כשהוא התנתק
                {
                    AddDebug("משחרר את הטלפון הנוכחי…");
                    bool at = _phone.Mode == "at";
                    Proc.Background(() => { if (at) _phone.Disconnect(); else _phone.Release(); });
                }
                MarkDevices();
            }
            else if (_busy != "connect" || !target.Equals(_target))
            {
                if (_busy.Length > 0) _phone.Abort();         // באמצע חיבור לטלפון אחר
                Connect(target);
            }
        }

        // ── חיבור לבד כשטלפון מוכר מתקרב ──
        void AutoLater(int ms = AutoWait)
        {
            Cancel(ref _autoJob);
            _autoJob = After(ms, AutoNext);
        }

        void AutoNext()
        {
            _autoJob = null;
            if (!_auto || _phone.Connected || _busy.Length > 0) return;
            var order = _settings.Phones;
            var found = _devices.FindAll(d => order.Contains(PhoneText.MacFromId(d.Id)));
            found.Sort((a, b) => order.IndexOf(PhoneText.MacFromId(a.Id)).CompareTo(order.IndexOf(PhoneText.MacFromId(b.Id))));
            if (found.Count == 0)
            {
                if (order.Count > 0)
                {
                    SetStatus("ממתין לבלוטוס…", "Amber");
                    RescanLater();
                }
                return;
            }
            var target = found[_autoIndex % found.Count];
            _autoIndex++;
            _autoNow = true;
            _target = target;
            int attempt = ++_attempt;
            SetStatus(_noCalls.Contains(target.Id) ? "הטלפון לא מתחבר לשיחות" : "ממתין שהטלפון יתקרב…", "Amber");
            Proc.Background(() => _phone.Connect(target, true));
            After(AutoLimit, () =>
            {
                if (!_autoNow || attempt != _attempt) return;
                Log.Warn("quiet connect: no answer");
                _phone.Abort();
                AutoFailed("");
            });
        }

        // ממשיכים לנסות כל עוד הטלפון לא כאן, ומדי פעם מתחילים מחדש כמו בפתיחת התוכנה:
        // אחרי שהבלוטוס כבה ונדלק, מה ש-Windows נתן קודם לא תמיד תקף
        void AutoFailed(string text)
        {
            _autoNow = false;
            _autoFails++;
            if (text == PhoneText.Reasons["NoCalls"] && _target != null && !_noCalls.Contains(_target.Id))    // פעם אחת, לא בכל ניסיון
            {
                _noCalls.Add(_target.Id);
                SetStatus("הטלפון לא מתחבר לשיחות", "Amber");
                AddDebug("⚠ הטלפון כאן, אבל לא מתחבר לשיחות. בחר אותו ברשימת הטלפונים כדי לראות מה לעשות.");
            }
            if (text == PhoneText.Reasons["NoDevice"] || _autoFails % FreshEvery == 0) RescanLater(AutoWait, true);
            else AutoLater();
        }

        void RescanLater(int ms = RescanWait, bool fresh = false)
        {
            Cancel(ref _autoJob);
            _autoJob = After(ms, () => Rescan(fresh));
        }

        void Rescan(bool fresh)
        {
            _autoJob = null;
            if (!_auto || _phone.Connected || _busy.Length > 0) return;
            _quietScan = true;
            int number = ++_scans;
            Proc.Background(() => _phone.Scan(true, fresh));
            // בלי זה, חיפוש אחד שלא נענה היה עוצר את ההתחברות מחדש לתמיד
            After(ScanLimit, () =>
            {
                if (number != _scans || !_quietScan || !_phone.Scanning || _busy.Length > 0) return;
                Log.Warn("quiet scan: no answer");
                _phone.Abort();
                RescanLater(AutoWait, true);
            });
        }

        void ScanDone(List<Device> devices)
        {
            bool same = _deviceRows.Count > 0 && _devices.Count == devices.Count;
            for (int i = 0; same && i < devices.Count; i++) same = devices[i].Equals(_devices[i]);
            _devices = devices;
            AutoLater(300);
            if (!same) FillDevices("לא נמצא טלפון עם דיבורית.\nצמד אותו בהגדרות הבלוטוס של Windows.");
            if (_installed || !_setupDone)
            {
                _btnScan.IsEnabled = true;
                _btnScan.Content = "חפש";
            }
        }

        void ScanFailed(string why)
        {
            if (_setupDone && !_installed) return;
            _btnScan.IsEnabled = true;
            _btnScan.Content = "חפש";
            if ((why ?? "").Contains(Setup.Missing))
            {
                Log.Error("scan: {0}", why);
                TellOldWindows(true);
            }
            else if (!_quietScan) AddDebug("✗ הסריקה נכשלה: " + why);
            if (_settings.Phones.Count > 0) RescanLater();
        }

        // ── חיבור ──
        void Connect(Device target)
        {
            CloseFail();
            if (_autoNow)
            {
                _autoNow = false;
                _phone.Abort();         // המשתמש בחר בעצמו; לא לחכות לניסיון שברקע
            }
            _target = target;
            int attempt = ++_attempt;
            _tryText = "";
            _busy = "connect";
            MarkDevices();
            ShowPhone(false);
            AddDebug("מתחבר אל " + target.Name + "…");
            Tick(attempt, 0);
            Proc.Background(() => _phone.Connect(target));
        }

        /// <summary>מונה שניות, כדי שיהיה ברור שהתוכנה עובדת, ועוצר ניסיון שנתקע.</summary>
        void Tick(int attempt, int seconds)
        {
            if (attempt != _attempt) return;
            if (seconds >= 300)
            {
                _phone.Abort();
                ShowFailure(PhoneText.Reasons["Timeout"]);
                return;
            }
            SetStatus("מתחבר… " + seconds + " שניות  " + _tryText, "Amber");
            After(1000, () => Tick(attempt, seconds + 1));
        }

        void EndAttempt()
        {
            _attempt++;
            _busy = "";
            MarkDevices();
        }

        void CloseFail()
        {
            if (_failWindow != null) _failWindow.Close();
            _failWindow = null;
        }

        // חלון רגיל ולא הודעה חוסמת, כדי שהתוכנה תמשיך להגיב
        void ShowFailure(string text)
        {
            EndAttempt();
            CloseFail();
            SetStatus("לא מחובר", "Error");
            if (_auto) AutoLater(20000);
            AddDebug("✗ " + text);
            var w = new Sheet("החיבור לא הצליח", 470, this);
            w.Body.Children.Add(El.Text("החיבור לא הצליח", 20, "OnSurface", true).Margin(0, 0, 0, 10));
            w.Body.Children.Add(Sheet.Lines(text ?? ""));
            var column = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
            Action<string, string, Action> add = (label, style, click) => column.Children.Add(El.Button(style, label, click).Margin(0, 3));
            add("נסה שוב", "Filled", () => Connect(_target));
            add("פתרון תקלות אוטומטי", "Tonal", () => { CloseFail(); OpenDoctor(); });
            add("פתח הרשאות", "Tonal", () => { w.Topmost = false; Setup.OpenPhonePrivacy(); });
            add("התחבר לחיוג בלבד (הקול בטלפון)", "Outlined", DialOnly);
            w.Body.Children.Add(column);
            w.Closed += (s, e) => { if (_failWindow == w) _failWindow = null; };
            _failWindow = w;
            w.Show();
        }

        void DialOnly()
        {
            CloseFail();
            _busy = "dial";
            MarkDevices();
            AddDebug("מנסה להתחבר לחיוג בלבד, עד 45 שניות…");
            Proc.Background(() => _phone.ConnectDialOnly());
        }

        void Disconnect()
        {
            _next = null;
            _auto = _autoNow = false;      // עד שיתחבר שוב בעצמו או שהתוכנה תיפתח מחדש
            if (!_phone.Connected)
            {
                EndAttempt();
                SetStatus("מנותק", "Error");
            }
            Proc.Background(() => _phone.Disconnect());
        }

        void Connected(string name)
        {
            bool chosen = _busy.Length > 0 && _tab == "phone";
            name = Alias(_phone.Mac, name);
            EndAttempt();
            CloseFail();
            AddDebug("✔ מחובר: " + name);
            SetStatus("מחובר: " + name, "Primary");
            _tray.SetTip(AppInfo.Name + ": " + name);
            OnConnected();
            if (chosen) OpenTab("dial");          // בחרת טלפון והוא התחבר: ממשיכים לחייג
        }

        void OnConnected()
        {
            string mac = _phone.Mac;
            _auto = true;
            _autoNow = false;
            _autoIndex = _autoFails = 0;
            _noCalls.Clear();
            if (mac.Length > 0)
            {
                _settings.Phones.Remove(mac);
                _settings.Phones.Insert(0, mac);
                _settings.Save();
            }
            ShowPhone(true);
            TellDiburit();
            if (_phone.Mode != "windows") return;
            StopReading();
            _syncJob = After(2500, () => Sync(mac));
        }

        void Disconnected()
        {
            if (_call != null) CallEnded();          // החיבור נפל באמצע שיחה: לעצור גם את ההקלטה ולשמור את השיחה
            Cancel(ref _lostJob);
            SetStatus("מנותק", "Error");
            StopReading();
            _tray.SetTip(AppInfo.Name);
            MarkDevices();
            var target = _next;
            _next = null;
            if (target != null) Connect(target);
            else if (_auto) AutoLater();
        }

        void LinkChanged(string state, string name)
        {
            bool lost = state == "lost";
            SetStatus(lost ? "החיבור נותק, מתחבר שוב…" : "מחובר: " + name, lost ? "Amber" : "Primary");
            Cancel(ref _lostJob);
            if (lost && _call != null) CallEnded();       // בלי קשר לטלפון אין מה להציג
            if (lost)
                _lostJob = After(LostWait, () =>
                {
                    _lostJob = null;
                    if (_auto && _phone.Connected) Proc.Background(() => _phone.Release());       // חיבור חדש מההתחלה, לטלפון הזה או לאחר שכבר כאן
                });
            AddDebug(lost ? "⚠ הטלפון התנתק, מנסה שוב" : "✔ הטלפון חזר");
            if (!lost && _todo.Count == 0)
            {
                string mac = _phone.Mac;
                _syncJob = After(2500, () => Sync(mac));
            }
        }

        // ── קריאה מהטלפון ──
        /// <summary>מושך אנשי קשר ושיחות. בשקט: טלפון שלא מאפשר לא מקפיץ הודעה.</summary>
        void Sync(string mac)
        {
            if (mac.Length == 0 || mac != _phone.Mac) return;
            _quietSync = true;
            ReadPhone(new List<string> { "phonebook", "calls" });
        }

        void ReadPhone(List<string> todo)
        {
            _todo = todo;
            _sent = false;
            ReadNext(_phone.Mac);
        }

        void ReadLater(int ms)
        {
            Cancel(ref _syncJob);
            string mac = _phone.Mac;
            _syncJob = After(ms, () => ReadNext(mac));
        }

        void ReadNext(string mac)
        {
            _syncJob = null;
            if (_call != null && _todo.Count > 0) ReadLater(3000);          // לא מעמיסים על הבלוטוס באמצע שיחה
            else if (_todo.Count > 0 && mac.Length > 0 && mac == _phone.Mac)
            {
                _sent = true;
                _phone.Transfer(_todo[0], mac);
            }
        }

        void ReadDone(string command)
        {
            if (!_sent || _todo.Count == 0 || _todo[0] != command) return;
            _todo.RemoveAt(0);
            _sent = false;
            ReadLater(150);
        }

        void StopReading()
        {
            _todo = new List<string>();
            _sent = false;
            Cancel(ref _syncJob);
        }

        /// <summary>הטלפון שרואים את הנתונים שלו: המחובר, ואם אין - האחרון שהיה מחובר.</summary>
        string ShownMac()
        {
            var going = _next ?? (_busy == "connect" ? _target : null);
            string mac = going != null ? PhoneText.MacFromId(going.Id) : "";
            if (mac.Length == 0) mac = _phone.Mac;
            if (mac.Length == 0 && _settings.Phones.Count > 0) mac = _settings.Phones[0];
            return mac;
        }

        /// <summary>מחליף את אנשי הקשר והשיחות שעל המסך לאלה של הטלפון הנוכחי.</summary>
        void ShowPhone(bool force)
        {
            string mac = ShownMac();
            if (!force && mac == _shown) return;
            _shown = mac;
            RefreshContacts();
            RefreshCalls();
        }

        string PhoneName(string mac)
        {
            var d = _devices.Find(x => PhoneText.MacFromId(x.Id) == mac);
            return Alias(mac, d != null && d.Name.Length > 0 ? d.Name : _book.PhoneName(mac));
        }

        void GotPhonebook(object[] data)
        {
            string mac = (string)data[0];
            int n = _book.ImportPhone(mac, (byte[])data[1], PhoneName(mac));
            AddDebug(n > 0 ? "✔ התקבלו " + n + " אנשי קשר מהטלפון" : "⚠ הטלפון ענה, אבל בלי אנשי קשר");
            RefreshContacts();
            RefreshCalls();
            if (mac == _phone.Mac) ReadDone("phonebook");
        }

        void GotCalls(object[] data)
        {
            string mac = (string)data[0];
            var raw = (byte[])data[1];
            // המבנה בלבד, בלי מספרים ושמות, כדי להבין טלפון שכותב אחרת
            Log.Info("calls outline: {0}", Contacts.Outline(raw));
            int n = _book.ImportCalls(mac, raw);
            AddDebug("✔ התקבלו " + n + " שיחות אחרונות");
            RefreshCalls();
            TellMissedSince(mac);
            if (mac == _phone.Mac) ReadDone("calls");
        }

        static string Stamp(DateTime at) { return at.ToString("yyyyMMdd'T'HHmmss", System.Globalization.CultureInfo.InvariantCulture); }

        void TellMissedSince(string mac)
        {
            string seen = _settings.MissedSeen;
            var missed = _book.Calls(mac).Where(c => c.Kind == "MISSED" && c.Time.Length > 0 && string.CompareOrdinal(c.Time, seen) > 0).ToList();
            _settings.MissedSeen = Stamp(DateTime.Now.AddMinutes(-2));      // הטלפון רושם את הזמן כמה שניות אחרת
            _settings.Save();
            if (seen.Length == 0 || missed.Count == 0) return;           // בפעם הראשונה לא מודיעים על היסטוריה
            string last = missed[0].Number.Length > 0 ? _book.Find(missed[0].Number, mac) : "";
            if (last.Length == 0) last = missed[0].Number.Length > 0 ? El.Ltr(missed[0].Number) : "מספר חסוי";
            string text = missed.Count == 1 ? "שיחה שלא נענתה: " + last : missed.Count + " שיחות שלא נענו. האחרונה: " + last;
            AddDebug("⚠ " + text);
            _tray.SetTip(_tray.Tip, text);
        }

        void TransferFailed(Dict m)
        {
            string command = Json.Str(m, "cmd"), code = Json.Str(m, "code"), message = Json.Str(m, "message");
            if (!_sent || _todo.Count == 0 || _todo[0] != command) return;       // תשובה מאוחרת מהטלפון הקודם
            if (code == "busy")                     // עוד מסיים לקרוא משהו אחר; ננסה שוב לבד
            {
                _sent = false;
                ReadLater(1500);
                return;
            }
            ReadDone(command);                        // וממשיכים לבא בתור, אולי הוא כן מותר
            string text = command == "phonebook" ? "הטלפון לא נתן לקרוא את אנשי הקשר. אפשר לייצא אותם בטלפון לקובץ vcf ולבחור \"ייבא מקובץ\"."
                : command == "calls" ? "הטלפון לא נתן לקרוא את השיחות האחרונות." : message;
            AddDebug("⚠ " + text + " (" + (code.Length > 0 ? code : message) + ")");
            if (!_quietSync) Alert("לא הצליח", text);
        }

        /// <summary>משיכה שהמשתמש ביקש; כאן כן מודיעים על כישלון.</summary>
        void Fetch(string command)
        {
            if (_phone.Mode != "windows" || _phone.Mac.Length == 0)
            {
                Dialogs.Alert(this, "אין טלפון מחובר", "חבר קודם את הטלפון.");
                return;
            }
            _quietSync = false;
            AddDebug("קורא מהטלפון… אם מופיעה בו בקשת אישור, אשר אותה.");
            var todo = command == "phonebook" ? new List<string> { "phonebook", "calls" } : new List<string> { command };
            foreach (var c in _todo)
                if (!todo.Contains(c)) todo.Add(c);
            ReadPhone(todo);
        }
    }

    // רוחב של שורה = רוחב הרשימה פחות השוליים
    public sealed class Minus : System.Windows.Data.IValueConverter
    {
        double _by;
        public static Minus By(double n) { return new Minus { _by = n }; }
        public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) { return Math.Max(0, (double)value - _by); }
        public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) { throw new NotSupportedException(); }
    }
}
