// החלון הראשי: סרגל עליון, לשוניות (או הכול על מסך אחד), הודעות קצרות, ותור האירועים.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace KolFax.App
{
    public partial class MainWindow : Window
    {
        const double SmallWidth = 400, SmallHeight = 700, BigWidth = 1180, BigHeight = 800;

        readonly Settings _settings;
        readonly ContactBook _book;
        readonly Phone _phone;
        readonly Ringer _ringer;
        readonly Recorder _recorder;
        readonly HoldMusic _hold;
        readonly CallPopup _popup;
        Tray _tray;

        string _tab = "dial";
        readonly Dictionary<string, FrameworkElement> _pages = new Dictionary<string, FrameworkElement>();
        readonly Dictionary<string, RadioButton> _nav = new Dictionary<string, RadioButton>();
        Grid _body;
        Border _navBar, _snack;
        TextBlock _snackText, _status;
        System.Windows.Shapes.Ellipse _dot;
        TextBlock _phoneArrow;
        Button _btnOptions, _btnBug;
        Border _techPanel;
        TextBox _debugBox;
        FrameworkElement _optionsContent;
        DispatcherTimer _noticeTimer, _pollTimer;
        readonly List<Action> _boxes = new List<Action>();
        Window _boxWindow;
        bool _closing;

        public MainWindow(Settings settings, bool hidden)
        {
            _settings = settings;
            _book = new ContactBook(Program.ContactsPath);
            _phone = new Phone((name, data) => Post(() => Handle(name, data)), Program.Bridge);
            _phone.KeyGap = KeyGap(_settings.KeySpeed);
            string folder = Path.GetDirectoryName(Program.SettingsPath);
            _ringer = new Ringer(folder, () => _settings.Announce, (ms, a) => After(ms, a), Post);
            _hold = new HoldMusic(folder, e => Post(() => HoldEvent(e)));
            _play = new Playback(folder, e => Post(() => PlayEvent(e)));
            _phone.KeepOnPhone = _settings.KeepOnPhone;
            if (_settings.RecordFolder.Length > 0) Recorder.Folder = _settings.RecordFolder;
            _recorder = new Recorder((kind, what, heard) => Post(() => RecordEvent(kind, what, heard)));
            _popup = new CallPopup(tag => Post(() => PopupEvent(tag)));
            _popup.Key = _settings.AnswerKey;

            Title = AppInfo.Name;
            FlowDirection = FlowDirection.RightToLeft;
            UseLayoutRounding = true;
            SetResourceReference(BackgroundProperty, "Surface");
            SetResourceReference(ForegroundProperty, "OnSurface");
            SetResourceReference(FontFamilyProperty, "Font");
            var icon = Program.WindowIcon;
            if (icon != null) Icon = icon;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            Build();
            SourceInitialized += (s, e) => Theme.TitleBar(this);
            Theme.Changed += ThemeChanged;
            PreviewKeyDown += KeyShortcuts;
            PreviewTextInput += TypedKeys;
            PreviewMouseDown += (s, e) => ClickOutside(e.OriginalSource as DependencyObject);

            new WindowInteropHelper(this).EnsureHandle();
            _tray = new Tray(Program.IconHandle, AppInfo.Name, TrayEvent, TrayMenu);
            StartKeys();
            RefreshContacts();
            RefreshCalls();
            AddDebug("📄 קובץ לוג: " + Log.Path);
            if (_settings.Phones.Count == 0 && !_settings.Big) TurnPage("phone");        // פעם ראשונה: קודם בוחרים טלפון
            if (!hidden) Show();
            Scan();
            After(1000, TellOldWindows);
            After(1000, TellNews);
            After(1000, TellDiburit);
            StartUpdates();
            LookForCable(true);
            TellCallBug();
            After(1200, NextBox);
            SaveLater();
            Microsoft.Win32.SystemEvents.PowerModeChanged += PowerChanged;
            _pollTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (s, e) => Tuck(), Dispatcher);
        }

        /// <summary>המחשב התעורר: קוראים שוב מהטלפון, כדי לדעת מה הוחמץ.</summary>
        void PowerChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Resume) Post(() => After(15000, () => Sync(_phone.Mac)));
        }

        // ── בין ה-threads, וטיימרים ──
        public void Post(Action a)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_closing) return;
                try { a(); }
                catch (Exception e) { Log.Error("event: {0}", e); }         // תקלה באירוע אחד לא עוצרת את התוכנה
            }));
        }

        public DispatcherTimer After(int ms, Action a)
        {
            var t = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms)) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                if (_closing) return;
                try { a(); }
                catch (Exception ex) { Log.Error("timer: {0}", ex); }
            };
            t.Start();
            return t;
        }

        static void Cancel(ref DispatcherTimer t)
        {
            if (t != null) t.Stop();
            t = null;
        }

        static double KeyGap(string name)
        {
            return name == "מהיר" ? 0.3 : name == "איטי" ? 1.0 : 0.6;       // שניות בין הקשה להקשה בזמן שיחה
        }

        // ══════════════════ בניית המסך ══════════════════
        void Build()
        {
            var root = El.Rows(El.Auto, El.Auto, El.Star(), El.Auto, El.Auto);

            // הסרגל העליון: ההגדרות, והטלפון המחובר. לחיצה עליו פותחת את רשימת הטלפונים
            var top = new DockPanel { Margin = new Thickness(12, 8, 12, 4) };
            _btnOptions = El.IconButton(Glyph.Gear, "הגדרות", ToggleOptions);
            _btnOptions.Width = double.NaN;
            _btnOptions.MinWidth = 40;
            _btnOptions.Padding = new Thickness(10, 0, 10, 0);
            top.Children.Add(_btnOptions.Dock(Dock.Left));
            var who = new StackPanel { Orientation = Orientation.Horizontal };
            _dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            _status = El.Text("מנותק", 14, "OnSurface", true);
            _status.MaxWidth = 260;
            _phoneArrow = El.Icon(Glyph.Down, 10).Margin(8, 2, 0, 0);
            who.Children.Add(_dot);
            who.Children.Add(_status);
            who.Children.Add(_phoneArrow);
            var chip = El.Button("Tonal", who, () => { if (!_settings.Big) OpenTab(_tab == "phone" ? "dial" : "phone"); });
            chip.HorizontalAlignment = HorizontalAlignment.Left;
            chip.Padding = new Thickness(14, 0, 14, 0);
            top.Children.Add(chip.Dock(Dock.Left));
            SetStatus("מנותק", "Error");
            root.Children.Add(top.At(0));

            _btnBug = El.Button("Warn", "תקלה ב-Windows שמפריעה לשיחות. לחץ לפרטים", () => ExplainBug(true), Glyph.Warning);
            _btnBug.Margin = new Thickness(12, 2, 12, 6);
            _btnBug.Visibility = Visibility.Collapsed;
            root.Children.Add(_btnBug.At(1));

            _body = new Grid();
            _pages["dial"] = BuildDial();
            _pages["calls"] = BuildCalls();
            _pages["people"] = BuildPeople();
            _pages["phone"] = BuildPhone();
            _fax = new FaxPage(this);
            _pages["fax"] = _fax.View;
            _pages["options"] = new Grid();
            root.Children.Add(_body.At(2));

            // לוח טכני, מוסתר. מפעילים אותו בהגדרות כשצריך לבדוק תקלה
            _debugBox = new TextBox
            {
                IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 12
            }.Res(Control.ForegroundProperty, "OnSurfaceVariant");
            _techPanel = El.Card(El.Docked(_debugBox, El.Text("מה קורה בחיבור:", 12, "OnSurfaceVariant", true).Dock(Dock.Top)), "SurfaceLow", 16, 10);
            _techPanel.Height = 130;
            _techPanel.Margin = new Thickness(12, 4, 12, 4);
            root.Children.Add(_techPanel.At(3));

            var nav = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
            foreach (var t in new[] { new[] { "dial", Glyph.Pad, "חיוג" }, new[] { "fax", Glyph.Document, "מסמכים" }, new[] { "calls", Glyph.History, "אחרונות" }, new[] { "people", Glyph.Person, "אנשי קשר" } })
            {
                string name = t[0];
                var b = new RadioButton { Content = t[2], GroupName = "nav" };
                b.SetResourceReference(StyleProperty, "NavItem");
                Ui.SetIcon(b, t[1]);
                System.Windows.Automation.AutomationProperties.SetName(b, t[2]);
                b.Click += (s, e) => OpenTab(name);
                _nav[name] = b;
                nav.Children.Add(b);
            }
            _navBar = new Border { Child = nav }.Res(Border.BackgroundProperty, "SurfaceContainer");
            root.Children.Add(_navBar.At(4));

            // הודעה קצרה שצפה מעל התוכן ונעלמת לבד
            _snackText = El.Text("", 14, "OnInverse", false, true);
            _snack = new Border
            {
                Child = _snackText, CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(16),
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 460, Visibility = Visibility.Collapsed, Cursor = Cursors.Hand
            }.Res(Border.BackgroundProperty, "Inverse");
            _snack.MouseDown += (s, e) => HideNotice();
            root.Children.Add(_snack.At(2));

            Content = root;
            ShowTech();
            Arrange();
        }

        void SetStatus(string text, string color)
        {
            _status.Text = text;
            _dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, color);
            ShowOffline();
        }

        void ShowTech() { _techPanel.Visible(_settings.ShowTech); }

        // חלון קטן עם לשוניות, או הכול יחד על מסך אחד: אחרונות ומסמכים, חיוג, ומימין הטלפון ואנשי הקשר
        void Arrange()
        {
            bool big = _settings.Big;
            var work = SystemParameters.WorkArea;
            _body.Children.Clear();
            _body.ColumnDefinitions.Clear();
            _body.RowDefinitions.Clear();
            _navBar.Visible(!big);
            _phoneArrow.Visible(!big);
            _fax.Compact(big);
            MinWidth = MinHeight = 0;
            if (big)
            {
                foreach (var col in new[] { new double[] { 3, 384 }, new double[] { 4, 340 }, new double[] { 3, 300 } })
                    _body.ColumnDefinitions.Add(new ColumnDefinition { Width = El.Star(col[0]), MinWidth = Math.Min(col[1], (work.Width - 40) / 3) });
            }
            TurnPage(_tab);
            Topmost = _settings.OnTop && !big;
            double width = big ? Math.Min(BigWidth, work.Width - 16) : SmallWidth;
            double height = Math.Min(big ? BigHeight : SmallHeight, work.Height - 16);
            Width = width;
            Height = height;
            MinWidth = big ? Math.Min(1000, width) : SmallWidth - 30;
            MinHeight = Math.Min(560, height);
            ShowSecond();
        }

        FrameworkElement Framed(string name, Thickness margin)
        {
            var card = new Border { Child = _pages[name], CornerRadius = new CornerRadius(24), Margin = margin }.Res(Border.BackgroundProperty, "SurfaceLow");
            return card;
        }

        static void Detach(FrameworkElement e)
        {
            var b = e.Parent as Border;
            if (b != null) b.Child = null;
            var p = e.Parent as Panel;
            if (p != null) p.Children.Remove(e);
        }

        void TurnPage(string name)
        {
            _tab = name;
            foreach (var n in _nav) n.Value.IsChecked = n.Key == name;
            bool big = _settings.Big, options = name == "options";
            Ui.SetIcon(_btnOptions, options ? Glyph.Close : Glyph.Gear);
            _btnOptions.Content = big ? (options ? "סגור הגדרות" : "הגדרות") : null;
            foreach (var p in _pages.Values) Detach(p);
            _deviceScroll.MaxHeight = big ? 140 : double.PositiveInfinity;
            _body.Children.Clear();
            if (!big)
            {
                _body.Children.Add(_pages[name]);
                Animate(_pages[name]);
                return;
            }
            // ההגדרות נפתחות במקום השיחות האחרונות
            if (options) _body.Children.Add(Framed("options", new Thickness(8, 4, 4, 8)).At(0, 0));
            else
            {
                // כל צד מחלק את הגובה בעצמו: המסמכים והטלפון לפי התוכן שלהם, והרשימות בכל השאר
                var side = El.Rows(El.Star(), El.Auto);
                side.Children.Add(Framed("calls", new Thickness(8, 4, 4, 4)).At(0));
                side.Children.Add(Framed("fax", new Thickness(8, 4, 4, 8)).At(1));
                _body.Children.Add(side.At(0, 0));
            }
            _body.Children.Add(Framed("dial", new Thickness(4, 4, 4, 8)).At(0, 1));
            var right = El.Rows(El.Auto, El.Star());
            right.Children.Add(Framed("phone", new Thickness(4, 4, 8, 4)).At(0));
            right.Children.Add(Framed("people", new Thickness(4, 4, 8, 8)).At(1));
            _body.Children.Add(right.At(0, 2));
        }

        static void Animate(FrameworkElement page)
        {
            // כניסה קצרה מלמטה, כמו במעבר מסכים באנדרואיד
            var move = new TranslateTransform(0, 14);
            page.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase() });
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(160)));
        }

        void OpenTab(string name)
        {
            if (name == "options") { OpenOptions(); return; }
            ShowTab(name);
            if (name == "people") FocusSoon(_searchBox);
            else if (name == "dial") FocusSoon(_dialBox);
        }

        void FocusSoon(IInputElement e) { Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => Keyboard.Focus(e))); }

        void ShowTab(string name)
        {
            string old = _tab;
            if (name == old) { foreach (var n in _nav) n.Value.IsChecked = n.Key == name; return; }
            TurnPage(name);
            HideNotice();                       // ההודעה הייתה על מה שעשו בלשונית הקודמת
            Keyboard.ClearFocus();              // שהקלדה לא תלך לשדה שכבר לא רואים
            Focus();
            if (old == "options") CloseOptions();
        }

        void ToggleOptions()
        {
            if (_tab == "options") CloseOptions();
            else OpenOptions();
        }

        void HideNotice()
        {
            _snack.Visibility = Visibility.Collapsed;
            Cancel(ref _noticeTimer);
        }

        public void AddDebug(string text)
        {
            Log.Info("ui: {0}", text);
            _debugBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\n");
            if (_debugBox.LineCount > 400) _debugBox.Text = _debugBox.Text.Substring(_debugBox.Text.Length / 2);
            _debugBox.ScrollToEnd();
            // שורה אחת קצרה למשתמש, רק כשיש מה לומר לו; פרטים בסוגריים נשארים ללוח הטכני
            if (Regex.IsMatch(text, @"^([✔✗⚠]\s+[א-ת]|רגע|אפשר|מתקין)") && !(_quietSync && text.Contains("התקבלו") || text.StartsWith("✔ מחובר") || text == "✔ רכיב הדיבורית מותקן"))
            {
                _snackText.Text = Regex.Replace(text, @"^[✔✗⚠]\s+| [(][^()]*[)]$", "");
                _snack.Visibility = Visibility.Visible;
                _snack.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
                Cancel(ref _noticeTimer);
                _noticeTimer = After(6000, HideNotice);
            }
        }

        // ══════════════════ חלונות הודעה ══════════════════
        /// <summary>חלון הודעה שמחכה לתורו. כשהחלון הראשי סגור הוא מחכה עד שיפתחו אותו. now: מיד, כי המשתמש לחץ.</summary>
        void Box(string title, string head, string text, string foot = "", string action = null, Action onAction = null, string close = "הבנתי",
                 Action done = null, bool now = false)
        {
            Action make = () =>
            {
                var w = new Sheet(title, 440, this);
                w.Body.Children.Add(El.Text(head, 20, "OnSurface", true, true).Margin(0, 0, 0, 12));
                w.Body.Children.Add(El.Card(Sheet.Lines(text), "SurfaceContainer", 16, 14));
                if (foot.Length > 0) w.Body.Children.Add(El.Text(foot, 12, "OnSurfaceVariant", false, true).Margin(0, 12, 0, 0));
                bool chose = false;
                if (action != null) w.AddAction(action, () => { chose = true; w.Close(); }).IsDefault = true;
                var no = w.AddAction(close, () => w.Close(), action != null ? "Plain" : "Filled");
                no.IsCancel = true;
                w.Closed += (s, e) =>
                {
                    if (done != null) done();
                    if (chose && onAction != null) onAction();
                    After(200, NextBox);
                };
                _boxWindow = w;
                w.Show();
                w.Activate();
            };
            if (now)
            {
                if (_boxWindow != null) _boxWindow.Close();
                make();
                return;
            }
            _boxes.Add(make);
            NextBox();
        }

        void NextBox()
        {
            if (_boxes.Count == 0 || !IsVisible || _boxWindow != null && _boxWindow.IsVisible) return;
            var make = _boxes[0];
            _boxes.RemoveAt(0);
            make();
        }

        /// <summary>הודעה מתוך אירוע. נפתחת אחרי שהאירוע הסתיים, אחרת שיחות נכנסות לא יצלצלו עד שילחצו אישור.</summary>
        void Alert(string title, string text)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Dialogs.Alert(IsVisible ? this : null, title, text)));
        }

        // ══════════════════ הודעות בהפעלה ══════════════════
        bool _oldTold, _diburitTold;
        string _bug = "";

        void TellOldWindows() { TellOldWindows(false); }

        /// <summary>הודעה קופצת פעם אחת בלבד, ושורה בתחתית החלון בכל הפעלה. missing: Windows עצמו אמר שהחלק חסר.</summary>
        void TellOldWindows(bool missing)
        {
            if (_oldTold || !(missing || Setup.OldWindows())) return;
            _oldTold = true;
            Log.Warn("old windows");
            AddDebug("⚠ ב-Windows הזה אי אפשר לדבר דרך המחשב. צריך Windows 11.");
            if (_settings.ToldOldWindows) return;
            _settings.ToldOldWindows = true;
            _settings.Save();
            Alert("צריך Windows 11", Setup.OldWindowsText);
        }

        void TellNews()
        {
            if (_settings.NewsSeen != AppInfo.Version) ShowNews(false);       // פעם אחת אחרי כל עדכון
        }

        void ShowNews(bool now)
        {
            var bytes = Assets.Bytes("whatsnew.txt");
            if (bytes == null) return;
            var text = System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
            Box("מה חדש", "מה חדש בגרסה " + AppInfo.ShortVersion, text, done: () =>
            {
                if (_settings.NewsSeen == AppInfo.Version) return;
                _settings.NewsSeen = AppInfo.Version;
                _settings.Save();
            }, now: now);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr OpenMutex(uint access, bool inherit, string name);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        /// <summary>שתי התוכנות מתחברות לאותו טלפון ומפריעות זו לזו. פעם אחת בכל הפעלה.</summary>
        void TellDiburit()
        {
            if (_diburitTold) return;
            var h = OpenMutex(0x00100000, false, "KosherDialerRunning");      // דיבורית מחזיקה אותו כל עוד היא פתוחה
            if (h == IntPtr.Zero) return;
            CloseHandle(h);
            _diburitTold = true;
            Log.Warn("diburit is running");
            Box("שתי תוכנות פתוחות", "גם התוכנה \"דיבורית\" פועלת עכשיו",
                "שתי התוכנות מתחברות לאותו טלפון ומפריעות זו לזו: שיחה, חיוג או מסמך יכולים לא לעבוד.\n" +
                "- סגור את דיבורית דרך הסמל שלה ליד השעון (לחיצה ימנית ← יציאה).\n" +
                "- כדאי גם לכבות אצלה את \"הפעל עם Windows\".");
        }

        // התקלה של Windows בשיחות בלוטוס: פס כתום בכל הפעלה, וחלון הסבר פעם אחת. אם שיחה עבדה בגרסה הזאת, לא אומרים כלום
        void TellCallBug()
        {
            _bug = Setup.CallBug();
            if (_bug.Length == 0) return;
            Log.Warn("windows {0} has the bluetooth calls bug", _bug);
            if (_settings.CallsWork == _bug) { _bug = ""; return; }
            _btnBug.Visibility = Visibility.Visible;
            if (_settings.ToldCallBug != _bug) ExplainBug(false);
        }

        void ExplainBug(bool now)
        {
            string ver = _bug;
            Box("תקלה במחשב", "יש ב-Windows תקלה שמפריעה לשיחות",
                "בגרסה של Windows שמותקנת כאן יש תקלה מוכרת של מיקרוסופט: הטלפון נראה מחובר, אבל שיחות וחיוג לא עובדים או שאין בהם קול.\n" +
                "- לחץ על הכפתור הירוק, והתקן את כל העדכונים.\n" +
                "- אם העדכון לא מופיע, חפש אותו תחת \"אפשרויות מתקדמות\" ואז \"עדכונים אופציונליים\". מספרו KB5143899, וגם חדש ממנו טוב.\n" +
                "- הפעל מחדש את המחשב.",
                "אם השיחות עובדות אצלך כרגיל, אין צורך לעשות כלום.",
                "פתח את העדכונים", Setup.OpenWindowsUpdate, "סגור", () =>
                {
                    if (_settings.ToldCallBug == ver) return;
                    _settings.ToldCallBug = ver;
                    _settings.Save();
                }, now);
        }

        void CallsWork()
        {
            if (_bug.Length == 0) return;
            _settings.CallsWork = _bug;       // נשמע קול בשיחה, ולכן התקלה לא מפריעה כאן
            _bug = "";
            _settings.Save();
            _btnBug.Visibility = Visibility.Collapsed;
        }

        // ══════════════════ ליד השעון ══════════════════
        List<TrayItem> TrayMenu()
        {
            var list = new List<TrayItem>
            {
                new TrayItem { Id = 1, Text = "פתח וחייג" },
                new TrayItem { Id = 4, Text = "הגדרות" },
                new TrayItem { Id = 5, Text = "הקלטות שיחות" }
            };
            if (!Install.Portable()) list.Add(new TrayItem { Id = 2, Text = "הפעל עם Windows", Checked = Install.Autostart() });
            list.Add(new TrayItem { Id = 0, Text = null });
            list.Add(new TrayItem { Id = 3, Text = "יציאה" });
            return list;
        }

        void TrayEvent(string what, int item)
        {
            if (what == "toggle")
            {
                if (Tray.InView(Handle_)) { CloseOptions(); Hide(); return; }
                what = "show";
            }
            if (what == "show" || what == "menu" && item == 1)
            {
                Reveal();
                if (what == "menu") ShowTab("dial");
                After(300, NextBox);
            }
            else if (what == "menu" && item == 2) Install.Autostart(!Install.Autostart());
            else if (what == "menu" && item == 5)
            {
                Directory.CreateDirectory(Recorder.Folder);
                Proc.Open(Recorder.Folder);
            }
            else if (what == "menu" && item == 4)
            {
                Reveal();
                OpenOptions();
            }
            else if (what == "quit" || what == "menu" && item == 3) Shutdown();
        }

        IntPtr Handle_ { get { return new WindowInteropHelper(this).Handle; } }

        void Reveal()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_closing)              // ה-X סוגר לליד השעון
            {
                e.Cancel = true;
                Hide();
                if (!_settings.ToldTray)           // פעם אחת בלבד, ולא בכל הפעלה
                {
                    _settings.ToldTray = true;
                    _settings.Save();
                    _tray.SetTip(_tray.Tip, "התוכנה ממשיכה לעבוד כאן, ליד השעון. לסגירה מלאה: לחיצה ימנית ← יציאה.");
                }
            }
            base.OnClosing(e);
        }

        public void Shutdown()
        {
            if (_closing) return;
            StopRing();
            _closing = true;
            Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerChanged;
            MediaPause.Resume();
            _pollTimer.Stop();
            _hold.Stop(true);           // קודם מחזירים את המיקרופון
            _play.Stop(true);
            _recorder.Stop(true);
            _fax.Close();
            _tray.Close();
            _popup.Close();
            _phone.Close();
            if (!_erasing) SaveWaiting();
            Application.Current.Shutdown();
        }

        // ── שמירה כשהכונן מנותק ──
        bool _saveTold;

        void SaveWaiting()
        {
            if (_book.Unsaved) _book.Save();
            if (_settings.Unsaved) _settings.Save();
            bool waits = _book.Unsaved || _settings.Unsaved;
            if (waits == _saveTold) return;
            _saveTold = waits;
            AddDebug(waits ? "⚠ אי אפשר לשמור עכשיו, כנראה הכונן מנותק. אפשר להמשיך לדבר, והשיחות יישמרו כשהוא יחזור."
                           : "✔ הכונן חזר, והכול נשמר.");
        }

        void SaveLater()
        {
            After(3000, () => { SaveLater(); SaveWaiting(); });
        }

        void ThemeChanged()
        {
            RefreshCalls();
            if (_call != null && _popup.Shown) ShowPopup();
            _popup.Recolor();
        }

        /// <summary>חלונית הצד מוסתרת כשהחלון הראשי פתוח ורואים אותו.</summary>
        void Tuck()
        {
            if (_call != null) _popup.Tuck(InSight());
        }

        bool InSight() { return IsVisible && WindowState != WindowState.Minimized && Tray.InView(Handle_); }

        // ══════════════════ אירועים מהטלפון ══════════════════
        void Handle(string name, object data)
        {
            var text = data as string;
            var m = data as Dict;
            switch (name)
            {
                case "scan_done": ScanDone((List<Device>)data); break;
                case "need_setup":
                    if (!_setupDone) { _setupDone = true; FirstSetup(); }
                    break;
                case "scan_failed": ScanFailed(text); break;
                case "bridge_failed":
                    if (_autoNow) AutoFailed(text);
                    else ShowFailure(text);
                    break;
                case "soundcheck": SoundCheck(text); break;
                case "link":
                    var link = (string[])data;
                    LinkChanged(link[0], link[1]);
                    break;
                case "switched_once":
                    if (_other != null && _other.State == "held") AddDebug("⚠ כדי לחזור לשיחה שבהמתנה, נתק את השיחה הנוכחית. היא תחזור לבד.");
                    break;
                case "sound_lost": SoundLost(); break;
                case "repairing":
                    if (_call != null) CallEnded();
                    SetStatus("מרענן את החיבור לטלפון…", "Amber");
                    AddDebug("⚠ השיחה לא עברה למחשב. מרענן את החיבור לטלפון");
                    break;
                case "repaired":
                    SetStatus("מחובר: " + text, "Primary");
                    AddDebug("✔ החיבור לטלפון חודש");
                    if (_todo.Count > 0) { _sent = false; ReadLater(1500); }
                    break;
                case "progress": SetStatus(text, "Amber"); break;
                case "attempt":
                    _tryText = text;
                    if (!_autoNow) AddDebug(text + "…");
                    break;
                case "dialed": DialAnswered(); break;
                case "parked": Parked(text); break;
                case "dial_only_failed": ShowFailure(text); break;
                case "connected": Connected(text); break;
                case "disconnected": Disconnected(); break;
                case "call": ShowCall(m); break;
                case "waiting": SecondCall(m); break;
                case "debug":
                    if (!_autoNow) AddDebug(text);
                    break;
                case "error":
                    AddDebug("✗ שגיאה: " + text);
                    Alert("שגיאה", text);
                    break;
                case "failed": CommandFailed(text); break;
                case "phonebook": GotPhonebook((object[])data); break;
                case "calls": GotCalls((object[])data); break;
                case "transfer_failed": TransferFailed(m); break;
            }
        }
    }
}
