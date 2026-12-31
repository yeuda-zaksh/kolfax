// החייגן ומסך השיחה: המספר, המקשים, ההצעות, והכפתורים ששייכים למצב הנוכחי.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace FaksKol.App
{
    public partial class MainWindow
    {
        const int DialCheck = 6000;           // כמה לחכות לשיחה אחרי ש-Windows אמר שהחיוג הצליח

        // שיחה אחת, והנתונים שלה
        sealed class Call
        {
            public string Start, Mac, Id, Number = "", Typed = "", Name = "", Status = "", Text = "", Parked;
            public bool Incoming, Talked, Refused, Music, WasHeld, Recorded, AutoRecording, HungUp;
            public double? Since, Parking, Returning;
            public double Born;
        }

        sealed class SecondLine { public string State, Number = ""; public bool Refused; }    // "on" מצלצלת / "held" בהמתנה / "joined" בוועידה

        Call _call, _held;
        SecondLine _other;
        string _answered;                     // המספר של שיחה ממתינה שענו לה עכשיו
        bool _stuck, _adding, _muted, _quietDial, _fromPad, _ringFlash, _ringMuted, _onPc;
        string _lineKeys = "", _kept = "", _stale = "", _dialedNumber = "";
        double _dialedAt, _keyAt;
        int _callsSeen, _dialMark;
        DispatcherTimer _talkJob;

        TextBox _dialBox;
        FrameworkElement _offline;
        Button _offlineAction;
        TextBlock _offlineText;
        TextBlock _caller, _callState, _audioState;
        Border _callStateBox;
        FrameworkElement _whoBox;
        Grid _pad;
        UniformGrid _controls, _audio;
        RoundButton _bMute, _bRecord, _bAudio, _bKeys;
        DockPanel _numberLine;
        ContentControl _face;
        bool _keysOpen;          // בזמן שיחה המקשים סגורים, ורואים עם מי מדברים
        Button _bErase, _bPaste, _bHeld, _bAnswer, _bPark, _bDial, _bClear, _bHangup;
        Border _offers;
        StackPanel _offerList;
        List<Suggestion> _offerItems = new List<Suggestion>();
        int _offerAt = -1;

        FrameworkElement BuildDial()
        {
            var page = El.Rows(El.Star(), El.Auto, El.Auto, El.Auto, El.Auto, El.Auto, El.Auto, El.Star(0.3));
            page.Margin = new Thickness(16, 0, 16, 10);

            // בשיחה: עם מי מדברים
            _caller = El.Text("—", 28, "OnSurface", true);
            _caller.TextAlignment = TextAlignment.Center;
            _callState = El.Text("ממתין לחיבור…", 15, "OnSurfaceVariant", false, true);
            _callState.TextAlignment = TextAlignment.Center;
            _callStateBox = new Border { Child = _callState, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Center };
            _audioState = El.Text("", 12, "OnSurfaceVariant", false, true);
            _audioState.TextAlignment = TextAlignment.Center;
            _face = new ContentControl { Focusable = false, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
            _whoBox = El.Column(_face, _caller, _callStateBox.Margin(0, 6, 0, 2), _audioState);
            _whoBox.VerticalAlignment = VerticalAlignment.Bottom;
            page.Children.Add(_whoBox.At(0));

            // בלי טלפון אין מה לחייג: אומרים את זה, ונותנים את הצעד הבא
            _offlineText = El.Text("אין טלפון מחובר", 16, "OnSurface", true);
            var offlineHint = El.Text("ודא שהבלוטוס בטלפון דולק", 13, "OnSurfaceVariant");
            _offlineAction = El.Button("Tonal", "בחר טלפון", () => OpenTab("phone"), Glyph.Phone);
            _offlineAction.VerticalAlignment = VerticalAlignment.Center;
            var banner = new DockPanel { Margin = new Thickness(8, 0, 0, 0) };
            banner.Children.Add(_offlineAction.Dock(Dock.Right));
            banner.Children.Add(El.Column(_offlineText, offlineHint));
            _offline = banner;
            _offline.VerticalAlignment = VerticalAlignment.Center;
            page.Children.Add(_offline.At(0));

            // שדה המספר
            var line = _numberLine = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
            _bErase = El.IconButton(Glyph.Erase, "מחק תו", KeyBack);
            _bPaste = El.IconButton(Glyph.Paste, "הדבק מספר", PasteNumber);
            _dialBox = El.Field("הקש מספר או שם");
            _dialBox.FontSize = 26;
            _dialBox.MinHeight = 56;
            _dialBox.TextAlignment = TextAlignment.Center;
            Ui.SetCorner(_dialBox, new CornerRadius(28));
            line.Children.Add(_bPaste.Dock(Dock.Left));
            line.Children.Add(_bErase.Dock(Dock.Right));
            line.Children.Add(_dialBox);
            page.Children.Add(line.At(1));
            _dialBox.TextChanged += (s, e) => DialTextChanged();
            _dialBox.PreviewKeyDown += DialBoxKeys;
            var numberMenu = new ContextMenu();
            numberMenu.Items.Add(El.Item("העתק", () => CopyNumber()));
            numberMenu.Items.Add(El.Item("הדבק", PasteNumber));
            numberMenu.Items.Add(El.Item("נקה", () => _dialBox.Text = ""));
            _dialBox.ContextMenu = numberMenu;
            _caller.ContextMenu = numberMenu;
            _callState.ContextMenu = numberMenu;

            // המקשים. תמיד משמאל לימין, כמו בכל טלפון
            _pad = new Grid { FlowDirection = FlowDirection.LeftToRight, MaxWidth = 340 };
            for (int c = 0; c < 3; c++) _pad.ColumnDefinitions.Add(new ColumnDefinition());
            for (int r = 0; r < 4; r++) _pad.RowDefinitions.Add(new RowDefinition { Height = El.Auto });
            var keys = "123456789*0#";
            for (int i = 0; i < keys.Length; i++)
            {
                string ch = keys[i].ToString();
                _pad.Children.Add(El.Button("Key", ch, () => KeyPress(ch)).At(i / 3, i % 3));
            }
            page.Children.Add(_pad.At(2));

            // פעולות בזמן שיחה
            _bMute = El.Round(Glyph.Mic, "השתק מיקרופון", ToggleMute);
            _bRecord = El.Round(Glyph.Record, "הקלט שיחה", ToggleRecord);
            _bAudio = El.Round(Glyph.Pc, "קול למחשב", () => _phone.AudioToPc(!_onPc));
            _bKeys = El.Round(Glyph.Pad, "מקלדת", () => { _keysOpen = !_keysOpen; ShowSecond(); });
            _audio = El.Even(_bAudio, _bKeys, _bRecord, _bMute);
            _audio.Margin = new Thickness(0, 10, 0, 4);
            page.Children.Add(El.Column(_audio, BuildExtras()).At(3));

            // כשיש שיחה בהמתנה: מי ממתין, וחזרה אליה
            _bHeld = El.Button("Warn", "", Answer, Glyph.Swap);
            _bHeld.Margin = new Thickness(4, 6, 4, 0);
            page.Children.Add(_bHeld.At(4));

            _bAnswer = El.Button("Filled", "ענה", Answer, Glyph.Call);
            _bPark = El.Button("Tonal", "בהמתנה", Park, Glyph.Pause);
            _bDial = El.Button("Filled", "חייג", DialClick, Glyph.Call);
            _bClear = El.Button("Tonal", "נקה", ClearDial);
            _bHangup = El.Button("Danger", "נתק", Hangup, Glyph.Hangup);
            foreach (var b in new[] { _bAnswer, _bPark, _bDial, _bClear, _bHangup })
            {
                b.MinHeight = 56;
                b.FontSize = 16;
                b.Margin = new Thickness(4, 0, 4, 0);
                b.Padding = new Thickness(8, 0, 8, 0);
                Ui.SetCorner(b, new CornerRadius(28));
            }
            _controls = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, 0, 0) };
            page.Children.Add(_controls.At(5));

            // ההצעות בזמן הקלדה, מתחת לשדה (או מעליו, כשמקישים בעכבר, כדי לא לכסות את המקשים)
            _offerList = new StackPanel();
            _offers = new Border { Child = _offerList, CornerRadius = new CornerRadius(20), Padding = new Thickness(6), Visibility = Visibility.Collapsed, BorderThickness = new Thickness(1) }
                .Res(Border.BackgroundProperty, "SurfaceContainer").Res(Border.BorderBrushProperty, "OutlineVariant");
            var layer = new Canvas();
            layer.Children.Add(_offers);
            page.Children.Add(layer.At(2));
            Panel.SetZIndex(layer, 5);

            ShowErase();
            return page;
        }

        // ══════════════════ פעולות על השיחה ══════════════════
        /// <summary>עונה. כשיש שיחה נוספת: עונה לממתינה, או חוזר לזו שבהמתנה.</summary>
        void Answer()
        {
            if (_other != null && _other.State == "joined") return;
            if (_call != null && _call.Parked != null && _other == null) { Resume(); return; }
            bool second = _other != null || _call != null && _call.Status == "Held";
            Proc.Background(() => { if (second) _phone.Second(); else _phone.Answer(); });
        }

        /// <summary>הכפתור קיים רק אצל מי שהפעיל אותו בהגדרות והתקין את הרכיב.</summary>
        bool CanPark() { return _settings.Hold && _cable && _call != null && _call.Status == "Incoming" && _phone.Mode == "windows"; }

        // עונה, והמתקשר שומע מוזיקה ולא את המחשב, עד שלוחצים "חזור". המיקרופון מוחלף עוד לפני המענה
        void Park()
        {
            if (!CanPark() || _call.Parking != null && Clock.Now - _call.Parking.Value <= 3) return;
            _call.Parking = Clock.Now;
            _hold.Start(_settings.HoldName);
        }

        void HoldEvent(string what)
        {
            var k = _call;
            if (what == "ready")
            {
                if (k != null && k.Status == "Incoming" && !k.Refused && _hold.Running)     // לא לענות אחרי שכבר דחו
                {
                    k.Music = true;           // כשהשיחה תיפתח המתקשר כבר ישמע את המוזיקה
                    Proc.Background(() => _phone.Answer());
                }
                else _hold.Stop();
            }
            else if (what == "back")
            {
                if (k != null && k.Parked == "music") Parked(null);
            }
            else if (what == "failed")
            {
                AddDebug("⚠ המוזיקה לא הופעלה, ולכן השיחה עוברת להמתנה רגילה.");
                if (k != null && k.Status == "Incoming" && !k.Refused) Proc.Background(() => _phone.Park());
            }
            else if (what == "lost" && k != null && (k.Music || k.Parked == "music"))
            {
                k.Music = false;
                Proc.Background(() => _phone.Mute(true));       // המיקרופון עומד לחזור, ולא רוצים שישמעו את החדר
                Parked("lost");
            }
        }

        void Resume()
        {
            var k = _call;
            if (k.Returning != null && Clock.Now - k.Returning.Value <= 3) return;
            k.Returning = Clock.Now;
            string kind = k.Parked;
            if (kind == "music") _hold.Resume();
            else Proc.Background(() => _phone.Resume(kind));
        }

        /// <summary>kind: music שומע מוזיקה, held בהמתנה, muted רק המיקרופון מושתק, open שום דבר לא הצליח, null חזרו לשיחה.</summary>
        void Parked(string kind)
        {
            var k = _call;
            if (k == null) return;
            if (kind == "") kind = null;
            StopRing();
            k.Status = kind == "held" ? "Held" : "Talking";
            k.Talked = true;
            if (k.Since == null) k.Since = Clock.Now;
            k.Returning = null;
            k.Parked = kind == "lost" ? "muted" : kind == "music" || kind == "held" || kind == "muted" ? kind : null;
            k.Text = TalkText(k);
            SetMuted(k.Parked != null);
            AddDebug(kind == "music" ? "✔ ענית. המתקשר שומע מוזיקה ולא אותך. כדי לדבר, לחץ \"חזור לשיחה\"."
                : kind == "held" ? "✔ ענית, והמתקשר בהמתנה. הוא לא שומע אותך. כדי לדבר, לחץ \"חזור לשיחה\"."
                : kind == "muted" ? "⚠ הטלפון לא הסכים להמתנה, ולכן רק המיקרופון שלך מושתק. המתקשר שומע שקט."
                : kind == "lost" ? "⚠ המוזיקה נעצרה. המתקשר לא שומע אותך עד שתלחץ \"חזור לשיחה\"."
                : kind == "open" ? "⚠ ההמתנה וההשתקה לא הצליחו. המתקשר שומע אותך!"
                : "✔ חזרת לשיחה, והוא שומע אותך.");
            ShowSecond();
            _callState.Res(TextBlock.ForegroundProperty, k.Parked != null ? "Amber" : "Primary");
            ShowState(k);
            ShowPopup();
            NextTick(k);
        }

        static string Length(int seconds)
        {
            int h = seconds / 3600, m = seconds / 60 % 60, s = seconds % 60;
            return h > 0 ? string.Format("{0}:{1:00}:{2:00}", h, m, s) : string.Format("{0}:{1:00}", m, s);
        }

        static string TalkText(Call k)
        {
            string time = Length((int)(Clock.Now - k.Since.Value));
            if (k.Parked == null) return "שיחה פעילה  " + time;
            return (k.Parked == "music" ? "שומע מוזיקה, לא אותך" : k.Parked == "held" ? "בהמתנה, לא שומע אותך" : "לא שומע אותך") + "  " + time;
        }

        /// <summary>מקש המענה עונה רק כשבאמת מצלצל, ולחיצה כפולה עונה פעם אחת.</summary>
        void AnswerByKey()
        {
            bool rings = _call != null && (_call.Status == "Incoming" || _other != null && _other.State == "on");
            if (!rings || Clock.Now - _keyAt <= 2) return;
            _keyAt = Clock.Now;
            Answer();
        }

        void PopupHangup()
        {
            if (_other != null && _other.State == "on")        // החלונית מציגה את הממתינה, ולכן "דחה" הוא עליה
            {
                _other.Refused = true;
                Proc.Background(() => _phone.RejectSecond());
            }
            else Hangup();
        }

        void Hangup()
        {
            if (_call != null) _call.HungUp = true;
            if (_call != null && _call.Status == "Incoming") _call.Refused = true;
            else if (_call != null && !_adding && !_settings.KeepKeys) _dialBox.Text = "";      // מיד, ולא רק כש-Windows ידווח על הסיום
            Proc.Background(() => _phone.Hangup());
        }

        /// <summary>האם אפשר עכשיו לחייג לשיחה נוספת.</summary>
        bool CanAdd()
        {
            return _call != null && _other == null && _call.Parked == null && (_call.Status == "Talking" || _call.Status == "Held") && _phone.Mode == "windows";
        }

        // הכפתור "שיחה נוספת": קודם מקישים מספר, והוא לא נשלח לשיחה. לחיצה שנייה מחייגת. מספר שנבחר מרשימה מחויג מיד
        void DialClick()
        {
            if (CanAdd() && !_adding && _lineKeys.StartsWith(_dialBox.Text, StringComparison.Ordinal)) StartAdding();
            else Dial();
        }

        void StartAdding()
        {
            if (!CanAdd() || _adding) return;
            _adding = true;
            _kept = _stale = "";
            if (_lineKeys.StartsWith(_dialBox.Text, StringComparison.Ordinal))        // הקשות לשיחה הפעילה, לא מספר
            {
                _kept = _dialBox.Text;
                SetQuiet("");
            }
            AddDebug("הקש מספר לשיחה נוספת, ולחץ \"חייג\". ההקשות לא נשלחות לשיחה הפעילה.");
            ShowAdding();
        }

        void StopAdding()
        {
            if (_adding)
            {
                _adding = false;
                HideOffers();
                SetQuiet(_kept);
                AddDebug("ההקשות נשלחות שוב לשיחה הפעילה.");
            }
            ShowAdding();
        }

        void ShowAdding()
        {
            _bClear.Content = _adding ? "ביטול" : "נקה";
            ShowSecond();
            if (_call != null) ShowPopup();
        }

        void ClearDial()
        {
            if (_adding) StopAdding();
            else _dialBox.Text = "";
        }

        // ══════════════════ הצעות בזמן הקלדה ══════════════════
        List<Suggestion> FindOffers(string text)
        {
            string mac = ShownMac();
            return Contacts.Matches(text, _book.View(mac), _book.Calls(mac));
        }

        /// <summary>בלי שיחה: שדה ומקשים. בשיחה: תמונה ושם, והמקשים נפתחים לפי הצורך.</summary>
        void ShowKeys()
        {
            if (_pad == null) return;
            bool keys = _call == null || _keysOpen || _adding;
            _pad.Visible(keys);
            _numberLine.Visible(keys || _dialBox.Text.Length > 0);
            _face.Visible(!keys);
            _whoBox.VerticalAlignment = keys ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            _bKeys.Set(Glyph.Pad, keys ? "הסתר מקשים" : "מקלדת", keys ? "RoundGo" : "Round");
        }

        void DialTextChanged()
        {
            ShowKeys();
            ShowErase();
            if (_call != null && _popup.Shown) ShowPopup();
            if (!_quietDial) Suggest();
        }

        void Suggest()
        {
            string text = _dialBox.Text.Trim();
            // באמצע שיחה ספרות הן הקשה לשלוחה, ולכן מציעים רק לפי שם
            if (text.Length == 0 || _call != null && !_adding && !Contacts.IsName(text)) { HideOffers(); return; }
            var items = FindOffers(text);
            if (items.Count == 0 && !Contacts.IsName(text)) { HideOffers(); return; }
            ShowOffers(items, _fromPad ? 2 : 6);
        }

        void ShowOffers(List<Suggestion> items, int rows)
        {
            _offerItems = items.Take(rows).ToList();
            _offerAt = -1;
            _offerList.Children.Clear();
            for (int i = 0; i < _offerItems.Count; i++)
            {
                var item = _offerItems[i];
                var row = new DockPanel();
                row.Children.Add(El.Text(El.Ltr(item.Number), 13, "OnSurfaceVariant").Margin(10, 0, 0, 0).Dock(Dock.Right));
                row.Children.Add(El.Avatar(item.Name, 30).Margin(0, 0, 10, 0).Dock(Dock.Left));
                row.Children.Add(El.Text(item.Name.Length > 0 ? item.Name : "מהשיחות האחרונות", 14));
                var b = new ContentControl { Content = row, Focusable = false };
                var box = new Border { Child = b, CornerRadius = new CornerRadius(14), Padding = new Thickness(8, 6, 8, 6), Background = Brushes.Transparent, Cursor = Cursors.Hand };
                int n = i;
                box.MouseEnter += (s, e) => MarkOffer(n);
                box.MouseLeftButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    PickOffer(_offerItems[n].Number);
                    HideOffers();
                };
                box.MouseLeftButtonDown += (s, e) =>
                {
                    if (e.ClickCount < 2) return;
                    e.Handled = true;
                    PickOffer(_offerItems[n].Number);
                    Dial();
                };
                _offerList.Children.Add(box);
            }
            int rest = items.Count - _offerItems.Count;
            if (rest > 0 || items.Count == 0)
                _offerList.Children.Add(El.Text(rest > 0 ? "ועוד " + rest + ". המשך להקליד כדי לצמצם." : "לא נמצא איש קשר בשם הזה.", 12, "OnSurfaceVariant").Margin(10, 4));
            var layer = (Canvas)_offers.Parent;
            var line = (FrameworkElement)_dialBox.Parent;
            _offers.Width = Math.Max(200, _dialBox.ActualWidth);
            _offers.Visibility = Visibility.Visible;
            _offers.Measure(new Size(_offers.Width, double.PositiveInfinity));
            var at = _dialBox.TranslatePoint(new Point(0, 0), layer);
            Canvas.SetLeft(_offers, at.X);
            Canvas.SetTop(_offers, _fromPad ? at.Y - _offers.DesiredSize.Height - 4 : at.Y + _dialBox.ActualHeight + 4);
        }

        bool OffersOpen { get { return _offers.IsShown(); } }

        void HideOffers()
        {
            _offers.Visibility = Visibility.Collapsed;
            _offerItems = new List<Suggestion>();
            _offerAt = -1;
        }

        void MarkOffer(int i)
        {
            for (int n = 0; n < _offerItems.Count; n++)
            {
                var box = (Border)_offerList.Children[n];
                if (n == i) box.SetResourceReference(Border.BackgroundProperty, "SecondaryContainer");
                else box.Background = Brushes.Transparent;
            }
            _offerAt = i;
        }

        void DialBoxKeys(object sender, KeyEventArgs e)
        {
            if (!OffersOpen) return;
            int n = _offerItems.Count;
            if ((e.Key == Key.Down || e.Key == Key.Up) && n > 0)
            {
                int by = e.Key == Key.Down ? 1 : -1;
                MarkOffer(_offerAt >= 0 ? (_offerAt + by + n) % n : by > 0 ? 0 : n - 1);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                HideOffers();
                e.Handled = true;
            }
        }

        void SetQuiet(string text)
        {
            _quietDial = true;
            try { _dialBox.Text = text; }
            finally { _quietDial = false; }
            _dialBox.CaretIndex = _dialBox.Text.Length;
        }

        void PickOffer(string number) { PutNumber(number); }

        /// <summary>שם בשדה החיוג -> המספר, כשיש רק אחד מתאים. אחרת מבקש לבחור, ומחזיר ריק.</summary>
        string ByName(string text)
        {
            var items = FindOffers(text);
            if (items.Count == 1)
            {
                SetQuiet(items[0].Number);
                return items[0].Number;
            }
            Suggest();
            AddDebug(items.Count > 0 ? "יש כמה אנשי קשר מתאימים. בחר אחד מהרשימה." : "לא נמצא איש קשר בשם הזה.");
            return "";
        }

        void Dial()
        {
            string number = _dialBox.Text.Trim();
            if (Contacts.IsName(number))
            {
                number = ByName(number);
                if (number.Length == 0) return;
            }
            HideOffers();
            bool more = _call != null && _phone.Mode == "windows";
            if (more && !(number.Length > 0 && CanAdd()))
            {
                string why = CanAdd() ? "הקש או בחר מספר, ואז לחץ שוב."
                    : _other != null ? "כבר יש שתי שיחות. נתק אחת מהן כדי לחייג לעוד מספר."
                    : _call.Status == "Dialing" ? "אפשר לחייג לשיחה נוספת אחרי שיענו לשיחה הזאת."
                    : _call.Status == "Incoming" ? "קודם ענה לשיחה הנכנסת או דחה אותה." : "אי אפשר לחייג עכשיו.";
                AddDebug("⚠ " + why);
                return;
            }
            if (number.Length == 0)
            {
                var last = _book.Calls(ShownMac()).FirstOrDefault(c => c.Kind == "DIALED" && c.Number.Length > 0);
                if (last != null)
                {
                    SetQuiet(last.Number);
                    AddDebug("אפשר ללחוץ שוב על \"חייג\" כדי להתקשר למספר האחרון שחייגת.");
                }
                else Dialogs.Alert(this, "אין מספר", "הזן מספר לחיוג.");
                return;
            }
            if (number == _dialedNumber && Clock.Now - _dialedAt < 1) return;       // לחיצה כפולה מחייגת פעם אחת
            if (_phone.Dialing)         // Windows מטפל בחיוגים לפי הסדר, ולחיצות נוספות היו מחייגות שוב ושוב
            {
                AddDebug("רגע, החיוג הקודם עוד לא הסתיים.");
                return;
            }
            _dialedNumber = number;
            _dialedAt = Clock.Now;
            _dialMark = _callsSeen;
            if (more)
            {
                _phone.ClearKeys();
                _adding = false;
                _stale = number;
                ShowAdding();
                AddDebug("רגע, מעביר את השיחה להמתנה ומחייג…");
            }
            Proc.Background(() => _phone.Dial(number, more));
        }

        /// <summary>Windows אמר שהחיוג הצליח. לפעמים הוא אומר את זה גם כשלא נפתחה שום שיחה.</summary>
        void DialAnswered()
        {
            int mark = _dialMark;
            After(DialCheck, () =>
            {
                if (_call != null || _callsSeen != mark || mark != _dialMark || !_phone.Connected) return;
                Log.Warn("dial: no call appeared");
                AddDebug(_bug.Length > 0 ? "⚠ החיוג לא יצא, בגלל תקלה ב-Windows. לחץ על הפס הכתום למעלה." : "⚠ החיוג לא יצא: Windows אישר אותו, אבל לא נפתחה שיחה. נסה שוב.");
            });
        }

        // ══════════════════ מקלדת המחשב ══════════════════
        static string KeyChar(string text)
        {
            return text.Length == 1 && "0123456789*#".IndexOf(text[0]) >= 0 ? text : null;
        }

        void TypedKeys(object sender, TextCompositionEventArgs e)
        {
            string ch = KeyChar(e.Text);
            var box = e.OriginalSource as TextBox;
            if (ch == null || box == _searchBox) return;
            // באמצע שיחה, ספרות מהמקלדת של המחשב נשלחות כהקשה, למשל לבחירת שלוחה
            string status = _phone.CallStatus;
            if ((status == "Talking" || status == "Dialing") && !(_adding && box == _dialBox))
            {
                KeyPress(ch);
                e.Handled = true;
                return;
            }
            if (_stale.Length > 0 && _stale == _dialBox.Text) _dialBox.Text = "";          // התו עצמו נכנס לשדה מיד אחר כך
            if (box == null && _tab == "dial" || box == null && _settings.Big)
            {
                AddKey(ch);
                e.Handled = true;
            }
        }

        void KeyShortcuts(object sender, KeyEventArgs e)
        {
            var box = e.OriginalSource as TextBox;
            // Esc חוזר אחורה: מנקה חיפוש, סוגר הגדרות או את רשימת הטלפונים
            if (e.Key == Key.Escape && !OffersOpen)
            {
                if (box == _searchBox && _searchBox.Text.Length > 0) _searchBox.Text = "";
                else if (_tab == "options") CloseOptions();
                else if (_tab == "phone" && !_settings.Big) OpenTab("dial");
                else return;
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) != 0)      // Ctrl+F: חיפוש איש קשר
            {
                if (!_settings.Big) OpenTab("people");
                FocusSoon(_searchBox);
                e.Handled = true;
                return;
            }
            if ((e.Key == Key.Enter) && box != _searchBox)
            {
                // אנטר מחייג מכל מקום בחלון, חוץ מתיבת החיפוש ומאמצע שיחה
                if (e.OriginalSource is Button || !string.IsNullOrEmpty(_phone.CallStatus) && !_adding) return;
                if (OffersOpen && _offerAt >= 0)      // בחרו בחצים: אנטר ראשון בוחר, והבא מחייג
                {
                    string number = _offerItems[_offerAt].Number;
                    HideOffers();
                    PickOffer(number);
                }
                else if (_dialBox.Text.Trim().Length > 0) Dial();
                e.Handled = true;
                return;
            }
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || (Keyboard.Modifiers & ModifierKeys.Alt) != 0) return;
            // Ctrl+C / Ctrl+V מכל מקום בחלון, גם כשהמקלדת בעברית
            if (box == null && e.Key == Key.V) { PasteNumber(); e.Handled = true; }
            else if (box == null && e.Key == Key.C) { CopyNumber(); e.Handled = true; }
            else if (box == _dialBox && e.Key == Key.V) { PasteNumber(); e.Handled = true; }
        }

        /// <summary>מוסיף לשדה המספר. מה שנשאר בו מקודם מתחלף.</summary>
        void AddKey(string ch)
        {
            string text = _dialBox.Text, stale = _stale;
            _stale = "";
            _fromPad = true;
            try
            {
                _dialBox.Text = stale.Length > 0 && text == stale ? ch : text + ch;
                _dialBox.CaretIndex = _dialBox.Text.Length;
            }
            finally { _fromPad = false; }
        }

        void KeyPress(string ch)
        {
            string status = _phone.CallStatus;
            if (_call != null && _adding) AddKey(ch);
            else if (_call != null && (status == "Talking" || status == "Dialing"))       // גם לפני שענו: יישלח כשיענו
            {
                _phone.Dtmf(ch);
                if (_call.Status == "Dialing")       // השדה עוד מציג את המספר שמחייגים אליו
                {
                    _call.Typed += ch;
                    ShowState(_call);
                    ShowPopup();
                }
                else
                {
                    AddKey(ch);
                    _lineKeys = _dialBox.Text;
                }
            }
            else AddKey(ch);
        }

        void KeyBack()
        {
            if (_dialBox.Text.Length > 0) _dialBox.Text = _dialBox.Text.Substring(0, _dialBox.Text.Length - 1);
            _dialBox.CaretIndex = _dialBox.Text.Length;
        }

        // ══════════════════ העתקה והדבקה ══════════════════
        /// <summary>מספר שלם מחליף את מה שבשדה. כמה ספרות נכנסות במקום הסמן.</summary>
        void PasteNumber()
        {
            string number = "";
            try { if (Clipboard.ContainsText()) number = PhoneText.FindNumber(Clipboard.GetText()); }
            catch (System.Runtime.InteropServices.COMException) { }       // תוכנה אחרת מחזיקה את הלוח
            // בזמן שיחה, מה שמדביקים הוא קוד או שלוחה, והוא נשלח כהקשות
            string status = _phone.CallStatus;
            if (_call != null && !_adding && (status == "Talking" || status == "Dialing"))
            {
                string code = "";
                try { code = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : ""; }
                catch (System.Runtime.InteropServices.COMException) { }
                code = code.Length <= 100 && Regex.IsMatch(code, @"^[\d*#pPwW,;\s\-]+$") ? PhoneText.CleanNumber(code) : number;
                if (code.Length == 0) { AddDebug("אין ספרות במה שהעתקת."); return; }
                foreach (char c in code.Replace("+", "")) KeyPress(c.ToString());
                AddDebug("✔ הספרות נשלחות לשיחה.");
                return;
            }
            if (number.Length == 0) AddDebug("אין מספר טלפון במה שהעתקת.");
            else if (number.Count(char.IsDigit) < 7 && _dialBox.Text.Length > 0 && _dialBox.Text != _stale)
            {
                int at = _dialBox.SelectionStart;
                _dialBox.SelectedText = number;
                _dialBox.CaretIndex = at + number.Length;
            }
            else
            {
                PutNumber(number);
                _dialBox.CaretIndex = _dialBox.Text.Length;
            }
        }

        /// <summary>מה שסומן בשדה, או כל המספר. כשהשדה ריק: המספר של השיחה.</summary>
        void CopyNumber()
        {
            string number = _dialBox.SelectionLength > 0 ? _dialBox.SelectedText : _dialBox.Text.Trim();
            if (number.Length == 0 && _call != null) number = _call.Number;
            if (number.Length == 0) { AddDebug("אין מספר להעתיק."); return; }
            try
            {
                Clipboard.SetText(number);
                AddDebug("✔ המספר הועתק.");
            }
            catch (System.Runtime.InteropServices.COMException) { AddDebug("⚠ ההעתקה לא הצליחה. נסה שוב."); }
        }

        void PutNumber(string number)
        {
            SetQuiet(number);
            _stale = _call != null ? number : "";         // הקשה לשלוחה לא נדבקת למספר שנבחר
        }

        /// <summary>לחיצה מחוץ להצעות סוגרת אותן.</summary>
        void ClickOutside(DependencyObject source)
        {
            if (!OffersOpen) return;
            for (var e = source; e != null; e = e is Visual ? VisualTreeHelper.GetParent(e) : LogicalTreeHelper.GetParent(e))
                if (e == _offers || e == _dialBox || e == _pad) return;
            HideOffers();
        }

        void ShowOffline()
        {
            if (_offline == null) return;
            _offline.Visible(_call == null && !_phone.Connected);
            _offlineAction.Visible(!_settings.Big);        // במסך הגדול רשימת הטלפונים כבר לפניך
            var page = _offline.Parent as Grid;            // בחלון נמוך השורה לא מתכווצת מתחת לגובה ההודעה
            if (page != null) page.RowDefinitions[0].MinHeight = _offline.Visibility == Visibility.Visible ? 52 : 0;
        }

        /// <summary>מוחקים רק כשיש מה, ומדביקים רק כשהשדה ריק.</summary>
        void ShowErase()
        {
            bool full = _dialBox.Text.Length > 0;
            _bErase.Visibility = full ? Visibility.Visible : Visibility.Hidden;
            _bPaste.Visibility = full ? Visibility.Hidden : Visibility.Visible;
            Ui.SetHint(_dialBox, _call != null ? "" : "הקש מספר או שם");
            ShowKeys();
        }
    }
}
