// השיחות האחרונות, אנשי הקשר, וטופס איש הקשר והקבוצות.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace FaksKol.App
{
    /// <summary>שורה ברשימה. השמות נקשרים מתוך התבנית.</summary>
    public sealed class PersonRow
    {
        public string Name { get; set; }
        public string Number { get; set; }
        public string Letter { get; set; }
        public string Mark { get; set; }
        public Brush Tint { get; set; }
        public Contact Contact;
        public List<Contact> All;

        public PersonRow(Contact c, string mark = "")
        {
            Contact = c;
            All = new List<Contact> { c };
            Name = c.Name;
            Number = El.Ltr(c.Number);
            Letter = c.Name.FirstOrDefault(char.IsLetter).ToString().TrimEnd('\0');
            Tint = El.AvatarBrush(c.Name);
            Mark = mark;
        }
    }

    public partial class MainWindow
    {
        const string Everyone = "כולם", FromFile = "קובץ מהמחשב…";
        const int CallsShown = 60;

        static readonly string[][] Record =
        {
            new[] { "לפי ההגדרות", "" }, new[] { "להקליט כל שיחה", "all" }, new[] { "להקליט רק כשאני עונה", "in" }, new[] { "לא להקליט", "no" }
        };

        const string PersonXaml =
            "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:k='clr-namespace:FaksKol.App;assembly=FaksKol'>" +
            "<DockPanel Height='52'>" +
            "<Grid DockPanel.Dock='Left' Width='40' Height='40' Margin='0,0,12,0'>" +
            "<Ellipse Fill='{Binding Tint}'/>" +
            "<TextBlock Text='{Binding Letter}' Foreground='White' FontSize='17' FontWeight='SemiBold' HorizontalAlignment='Center' VerticalAlignment='Center'/>" +
            "</Grid>" +
            "<TextBlock DockPanel.Dock='Right' Text='{Binding Mark}' FontFamily='Segoe MDL2 Assets' FontSize='16' Margin='8,0,4,0' VerticalAlignment='Center' Foreground='{DynamicResource Primary}'/>" +
            "<Button DockPanel.Dock='Right' Style='{DynamicResource IconButton}' k:Ui.Icon='&#xE717;' ToolTip='חייג' AutomationProperties.Name='חייג' Focusable='False'/>" +
            "<StackPanel VerticalAlignment='Center'>" +
            "<TextBlock Text='{Binding Name}' FontSize='15' TextTrimming='CharacterEllipsis' Foreground='{DynamicResource OnSurface}'/>" +
            "<TextBlock Text='{Binding Number}' FontSize='12' Foreground='{DynamicResource OnSurfaceVariant}'/>" +
            "</StackPanel></DockPanel></DataTemplate>";

        static DataTemplate _personTemplate;

        static ListBox PeopleList()
        {
            if (_personTemplate == null) _personTemplate = (DataTemplate)XamlReader.Parse(PersonXaml);
            var list = new ListBox { ItemTemplate = _personTemplate };
            list.SetResourceReference(StyleProperty, "List");
            VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);     // גלילה חלקה, לא בקפיצות של שורות שלמות
            return list;
        }

        // ══════════════════ שיחות אחרונות ══════════════════
        sealed class CallRow
        {
            public CallEntry Call;
            public string Name, Key;
        }

        StackPanel _callList;
        ScrollViewer _callScroll;
        List<List<CallRow>> _callGroups = new List<List<CallRow>>();
        string _openCall, _callsOwner;
        int _callsMax = CallsShown;
        string _callFilter = "";          // ריק: כל השיחות
        static readonly string[][] CallFilters = { new[] { "", "הכל" }, new[] { "RECEIVED", "נכנסות" }, new[] { "DIALED", "יוצאות" }, new[] { "MISSED", "לא נענו" }, new[] { "REJECTED", "נדחו" } };

        FrameworkElement BuildCalls()
        {
            _callList = new StackPanel();
            _callScroll = new ScrollViewer { Content = _callList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            var filters = El.Segments(CallFilters.Select(f => f[1]).ToList(), CallFilters[0][1], chosen =>
            {
                _callFilter = CallFilters.First(f => f[1] == chosen)[0];
                _openCall = null;
                _callsMax = CallsShown;
                _callScroll.ScrollToTop();
                RefreshCalls();
            });
            // בעמודה צרה השורה מתכווצת ולא נחתכת
            var bar = new Viewbox { Child = filters, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 8, 8) };
            var title = new DockPanel { Margin = new Thickness(8, 0, 8, 8) };
            Button more = null;
            more = El.IconButton(Glyph.More, "עוד פעולות", () =>
            {
                var m = new ContextMenu { FlowDirection = FlowDirection.RightToLeft };
                m.Items.Add(El.Item("עדכן מהטלפון", () => Fetch("calls")));
                m.Items.Add(El.Item("מחק את כל השיחות", ClearCalls));
                El.Popup(m, more);
            });
            title.Children.Add(more.Dock(Dock.Right));
            title.Children.Add(El.Text("אחרונות", 24, "OnSurface", true));
            var page = El.Docked(_callScroll, title.Dock(Dock.Top), bar.Dock(Dock.Top));
            page.Margin = new Thickness(12, 8, 12, 8);
            return page;
        }

        void RefreshCalls()
        {
            string mac = ShownMac();
            var names = new Dictionary<string, string>();
            var groups = new Dictionary<string, List<CallRow>>();
            var order = new List<List<CallRow>>();
            foreach (var c in _book.Calls(mac))
            {
                if (_callFilter.Length > 0 && c.Kind != _callFilter) continue;
                string name;
                if (!names.TryGetValue(c.Number, out name)) names[c.Number] = name = _book.Find(c.Number, mac);
                string norm = Contacts.Norm(c.Number);
                var row = new CallRow
                {
                    Call = c,
                    Name = name.Length > 0 ? name : !string.IsNullOrEmpty(c.Name) ? c.Name : c.Number.Length > 0 ? c.Number : "מספר חסוי",
                    Key = name.Length > 0 ? name : norm.Length > 0 ? norm : c.Name ?? ""
                };
                List<CallRow> g;
                if (!groups.TryGetValue(row.Key, out g))
                {
                    groups[row.Key] = g = new List<CallRow>();
                    order.Add(g);
                }
                g.Add(row);
            }
            if (mac != _callsOwner)
            {
                _openCall = null;
                _callsMax = CallsShown;
                _callScroll.ScrollToTop();
            }
            _callsOwner = mac;
            _callGroups = order;
            DrawCalls();
        }

        void DrawCalls()
        {
            _callList.Children.Clear();
            if (_callGroups.Count == 0)
                _callList.Children.Add(El.Text(_callFilter.Length > 0 ? "אין שיחות מהסוג הזה." : "עוד אין שיחות.", 13, "OnSurfaceVariant").Margin(8, 8));
            foreach (var group in _callGroups.Take(_callsMax)) _callList.Children.Add(CallCard(group));
            if (_callGroups.Count > _callsMax)
                _callList.Children.Add(El.Button("Plain", "הצג עוד", () => { _callsMax += CallsShown; DrawCalls(); }));
        }

        static string ArrowColor(string kind) { return kind == "MISSED" ? "Error" : kind == "DIALED" ? "Primary" : "OnSurfaceVariant"; }

        // חץ נכנס, יוצא, או שיחה שלא נענתה
        static FrameworkElement Arrow(string kind, double size)
        {
            string data = kind == "REJECTED" ? "M6,6 L18,18 M18,6 L6,18" : kind == "RECEIVED" ? "M19,5 L6,18 M6,8.5 L6,18 L15.5,18" : kind == "DIALED" ? "M5,19 L18,6 M8.5,6 L18,6 L18,15.5" : "M21,7 L13,16 L4,7 M4,14.5 L4,7 L11.5,7";
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data), StrokeThickness = 2.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            };
            path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, ArrowColor(kind));
            var canvas = new Canvas { Width = 24, Height = 24, FlowDirection = FlowDirection.LeftToRight };
            canvas.Children.Add(path);
            return new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center };
        }

        static string When(string t)
        {
            DateTime d;
            if (t == null || t.Length < 13 || !DateTime.TryParseExact(t.Substring(0, 13), "yyyyMMdd'T'HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return "";
            var today = DateTime.Today;
            string day = d.Date == today ? "היום" : d.Date == today.AddDays(-1) ? "אתמול"
                : d.Year == today.Year ? d.Day + "/" + d.Month : d.Day + "/" + d.Month + "/" + d.Year;
            return day + " " + d.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        static string Details(CallEntry c)
        {
            string what = c.Kind == "MISSED" ? "לא נענתה" : c.Kind == "REJECTED" ? "נדחתה" : c.Secs > 0 ? "משך " + Length(c.Secs)
                : c.Kind == "RECEIVED" ? "נכנסת" : c.Kind == "DIALED" ? "יוצאת" : "שיחה";
            string when = When(c.Time);
            return when.Length > 0 ? when + " · " + what : what;
        }

        FrameworkElement CallCard(List<CallRow> calls)
        {
            var first = calls[0];
            bool open = first.Key == _openCall;
            var head = new DockPanel { Background = Brushes.Transparent, Height = 56, Cursor = Cursors.Hand };
            head.Children.Add(El.Avatar(first.Name, 40).Margin(0, 0, 12, 0).Dock(Dock.Left));
            if (first.Call.Number.Length > 0)
            {
                var callNow = El.IconButton(Glyph.Call, "חייג", () => { PutNumber(first.Call.Number); Dial(); });
                callNow.Focusable = false;
                head.Children.Add(callNow.Dock(Dock.Right));
            }
            head.Children.Add(Arrow(first.Call.Kind, 18).Margin(8, 0, 4, 0).Dock(Dock.Right));
            var name = El.Text(first.Name + (calls.Count > 1 ? "  (" + calls.Count + ")" : ""), 15, first.Call.Kind == "MISSED" ? "Error" : "OnSurface");
            var column = El.Column(name, El.Text(Details(first.Call), 12, "OnSurfaceVariant"));
            column.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(column);
            var body = El.Column(head);
            var card = new Border { Child = body, CornerRadius = new CornerRadius(16), Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 1, 0, 1), Background = Brushes.Transparent };
            if (open)
            {
                card.SetResourceReference(Border.BackgroundProperty, "SurfaceHigh");
                body.Children.Add(CallDetails(calls));
            }
            else
            {
                card.MouseEnter += (s, e) => card.SetResourceReference(Border.BackgroundProperty, "SurfaceContainer");
                card.MouseLeave += (s, e) => card.Background = Brushes.Transparent;
            }
            string key = first.Key, number = first.Call.Number;
            head.MouseLeftButtonDown += (s, e) =>
            {
                for (var x = e.OriginalSource as DependencyObject; x != null && x != head; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
                    if (x is Button) return;
                e.Handled = true;
                if (e.ClickCount >= 3) return;          // לחיצה שלישית לא תחייג שוב
                if (_openCall != key)                   // לחיצה ראשונה פותחת, ושמה את המספר בשדה
                {
                    _openCall = key;
                    if (number.Length > 0) PutNumber(number);
                    DrawCalls();
                }
                else if (number.Length == 0) return;
                else if (_call != null && e.ClickCount < 2) PutNumber(number);      // באמצע שיחה רק לחיצה כפולה, כדי שלא יחייגו בטעות
                else
                {
                    PutNumber(number);
                    Dial();
                }
            };
            return card;
        }

        FrameworkElement CallDetails(List<CallRow> calls)
        {
            var area = new StackPanel { Margin = new Thickness(44, 0, 4, 10) };
            var sum = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var k in new[] { new[] { "DIALED", "יצאו" }, new[] { "RECEIVED", "נכנסו" }, new[] { "MISSED", "לא נענו" }, new[] { "REJECTED", "נדחו" } })
            {
                int n = calls.Count(c => c.Call.Kind == k[0]);
                if (n > 0) sum.Children.Add(El.Text(k[1] + " " + n, 12, ArrowColor(k[0]), true).Margin(0, 0, 14, 4));
            }
            area.Children.Add(sum);
            bool numbers = calls.Select(c => c.Call.Number).Distinct().Count() > 1;
            var list = new StackPanel();
            foreach (var c in calls.Take(100))
            {
                var row = new DockPanel { Height = 26 };
                row.Children.Add(Arrow(c.Call.Kind, 13).Margin(0, 0, 8, 0).Dock(Dock.Left));
                row.Children.Add(El.Text(Details(c.Call) + (numbers ? " · " + El.Ltr(c.Call.Number) : ""), 12));
                var one = c.Call;
                var menu = new ContextMenu { FlowDirection = FlowDirection.RightToLeft };
                menu.Items.Add(El.Item("מחק את השיחה הזאת", () => HideCalls(new[] { one })));
                row.ContextMenu = menu;
                row.Background = Brushes.Transparent;
                list.Children.Add(row);
            }
            area.Children.Add(new ScrollViewer { Content = list, MaxHeight = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            var actions = new WrapPanel();
            Action<string, Action> act = (text, click) =>
            {
                var b = El.Button("Plain", text, click);
                b.Focusable = false;
                actions.Children.Add(b);
            };
            string number = calls[0].Call.Number;
            if (number.Length > 0 && _book.Find(number, ShownMac()).Length == 0)
                act("הוסף לאנשי קשר", () => ContactForm("הוספת איש קשר", calls[0].Call.Name, number, (n, num) => _book.Add(ShownMac(), n, num)));
            var recorded = calls.Select(c => Recorder.Of(c.Call.Time, c.Call.Secs)).Where(f => f.Length > 0).ToList();
            if (recorded.Count > 0)
                act(recorded.Count > 1 ? "השמע את ההקלטה האחרונה" : "השמע הקלטה", () => Proc.Open(recorded[0]));
            act("מחק", () => HideCalls(calls.Select(c => c.Call).ToList()));
            area.Children.Add(actions);
            return area;
        }

        void HideCalls(IList<CallEntry> calls)
        {
            _book.HideCalls(ShownMac(), calls);
            RefreshCalls();
        }

        void ClearCalls()
        {
            if (!Dialogs.Ask(this, "מחיקת השיחות", "למחוק את כל השיחות מהרשימה במחשב?\nבטלפון עצמו הן יישארו.", "מחק", "ביטול")) return;
            _book.ClearCalls(ShownMac());
            _openCall = null;
            RefreshCalls();
        }

        // ══════════════════ אנשי קשר ══════════════════
        TextBox _searchBox;
        ListBox _peopleList;
        ComboBox _groupCombo;
        TextBlock _noPeople;
        Sheet _groupsWindow;

        FrameworkElement BuildPeople()
        {
            var head = new DockPanel();
            Button more = null;
            more = El.IconButton(Glyph.More, "עוד פעולות", () => PeopleMenu(more, false));
            head.Children.Add(more.Dock(Dock.Right));
            head.Children.Add(El.IconButton(Glyph.Add, "הוסף איש קשר", AddContact).Dock(Dock.Right));
            head.Children.Add(El.Text("אנשי קשר", 24, "OnSurface", true).Margin(8, 0, 0, 0));
            var search = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
            _groupCombo = El.Combo(new[] { Everyone }, Everyone, v => RefreshContacts());
            _groupCombo.Width = 110;
            _groupCombo.Margin = new Thickness(8, 0, 0, 0);
            search.Children.Add(_groupCombo.Dock(Dock.Right));
            _searchBox = El.Field("חיפוש", Glyph.Search);
            Ui.SetCorner(_searchBox, new CornerRadius(24));
            _searchBox.TextChanged += (s, e) => RefreshContacts();
            search.Children.Add(_searchBox);
            _peopleList = PeopleList();
            _noPeople = El.Text("", 13, "OnSurfaceVariant", false, true).Margin(8, 8);
            var fill = new Grid();
            fill.Children.Add(_peopleList);
            _noPeople.VerticalAlignment = VerticalAlignment.Top;
            _noPeople.IsHitTestVisible = false;
            fill.Children.Add(_noPeople);
            var page = El.Docked(fill, head.Dock(Dock.Top), search.Dock(Dock.Top));
            page.Margin = new Thickness(12, 4, 12, 4);
            _peopleList.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                WithNumber(PersonAt(e.OriginalSource), DialContact);
            }));
            _peopleList.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (!OnButton(e.OriginalSource)) WithNumber(PersonAt(e.OriginalSource), c => PutNumber(c.Number));
            };
            _peopleList.MouseDoubleClick += (s, e) =>        // לחיצה כפולה מחייגת, גם באמצע שיחה
            {
                var row = PersonAt(e.OriginalSource);
                if (row == null || row.All.Count > 1 || e.ChangedButton != MouseButton.Left) return;
                PutNumber(row.Contact.Number);
                Dial();
            };
            _peopleList.PreviewMouseRightButtonUp += (s, e) =>
            {
                var item = Item(e.OriginalSource);
                if (item != null) item.IsSelected = true;
                e.Handled = true;
                PeopleMenu(null, item != null);
            };
            _peopleList.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Delete) DeleteContact();
                else if (e.Key == Key.Enter && Selected() != null)
                {
                    WithNumber(SelectedRow(), DialContact);
                    e.Handled = true;
                }
            };
            return page;
        }

        static ListBoxItem Item(object source)
        {
            var e = source as DependencyObject;
            while (e != null && !(e is ListBoxItem)) e = e is Visual ? VisualTreeHelper.GetParent(e) : LogicalTreeHelper.GetParent(e);
            return e as ListBoxItem;
        }

        static Contact RowAt(object source)
        {
            var item = Item(source);
            var row = item == null ? null : item.DataContext as PersonRow;
            return row == null ? null : row.Contact;
        }

        PersonRow SelectedRow() { return _peopleList.SelectedItem as PersonRow; }

        Contact Selected()
        {
            var row = SelectedRow();
            return row == null ? null : row.Contact;
        }

        static bool Matches(Contact c, string q, string digits)
        {
            string name = c.Name.ToLowerInvariant();
            return q.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).All(w => name.Contains(w))      // המילים בכל סדר
                || digits.Length > 0 && PhoneText.CleanNumber(c.Number).Contains(digits);
        }

        /// <summary>לשם עם כמה מספרים שואלים לאיזה מהם התכוונו.</summary>
        void WithNumber(PersonRow row, Action<Contact> what)
        {
            if (row == null) return;
            if (row.All.Count == 1) { what(row.Contact); return; }
            var m = new ContextMenu { FlowDirection = FlowDirection.RightToLeft };
            foreach (var c in row.All)
            {
                var chosen = c;
                m.Items.Add(El.Item(El.Ltr(c.Number), () => what(chosen)));
            }
            El.Popup(m);
        }

        static PersonRow PersonAt(object source)
        {
            var item = Item(source);
            return item == null ? null : item.DataContext as PersonRow;
        }

        static bool OnButton(object source)
        {
            for (var e = source as DependencyObject; e != null && !(e is ListBoxItem); e = e is Visual ? VisualTreeHelper.GetParent(e) : LogicalTreeHelper.GetParent(e))
                if (e is Button) return true;
            return false;
        }

        void DialContact(Contact c)
        {
            PutNumber(c.Number);
            ShowTab("dial");
            Dial();
        }

        void RefreshContacts()
        {
            if (_peopleList == null) return;
            string q = _searchBox.Text.Trim().ToLowerInvariant(), digits = PhoneText.CleanNumber(q);
            var groups = _book.Groups().Select(g => g.Name).ToList();
            string group = _groupCombo.SelectedItem as string ?? Everyone;
            if (!groups.Contains(group)) group = Everyone;
            El.SetItems(_groupCombo, new[] { Everyone }.Concat(groups), group);
            _groupCombo.Visible(groups.Count > 0);
            var rows = new List<PersonRow>();
            var named = new Dictionary<string, PersonRow>();
            foreach (var c in _book.View(ShownMac()))
                if ((group == Everyone || _book.GetPerson(c.Number).Group == group) && Matches(c, q, digits))
                {
                    PersonRow row;
                    if (!named.TryGetValue(c.Name, out row)) rows.Add(named[c.Name] = new PersonRow(c));
                    else if (row.All.All(x => x.Number != c.Number))
                    {
                        row.All.Add(c);
                        row.Number = string.Join("  ·  ", row.All.Select(x => El.Ltr(x.Number)));
                    }
                }
            _peopleList.ItemsSource = rows;
            _noPeople.Text = rows.Count > 0 ? "" : q.Length > 0 ? "לא נמצא." : "עוד אין אנשי קשר. אפשר להוסיף בכפתור +, או לעדכן מהטלפון.";
        }

        /// <summary>הפעולות שלא צריך כל יום. לחיצה ימנית על שם פותחת אותן ליד העכבר.</summary>
        void PeopleMenu(UIElement under, bool one)
        {
            var m = new ContextMenu { FlowDirection = FlowDirection.RightToLeft };
            if (one && Selected() != null)
            {
                m.Items.Add(El.Item("חייג", () => WithNumber(SelectedRow(), DialContact)));
                m.Items.Add(El.Item("ערוך", EditContact));
                m.Items.Add(El.Item("מחק", DeleteContact));
                m.Items.Add(new Separator());
            }
            m.Items.Add(El.Item("הוסף איש קשר", AddContact));
            m.Items.Add(El.Item("קבוצות", OpenGroups));
            m.Items.Add(El.Item("עדכן מהטלפון", () => Fetch("phonebook")));
            m.Items.Add(El.Item("ייבא מקובץ", ImportFile));
            m.Items.Add(El.Item("גבה לקובץ", ExportFile));
            El.Popup(m, under);
        }

        static string OpenFile(string title, string filter, Window owner)
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
            return d.ShowDialog(owner) == true ? d.FileName : "";
        }

        void ImportFile()
        {
            string path = OpenFile("קובץ אנשי קשר", "אנשי קשר|*.vcf", this);
            if (path.Length == 0) return;
            string mac = ShownMac();
            int n;
            try { n = _book.ImportPhone(mac.Length > 0 ? mac : "file", File.ReadAllBytes(path)); }
            catch (IOException) { n = 0; }
            catch (UnauthorizedAccessException) { n = 0; }
            if (mac.Length == 0) _book.MoveFileImportToGeneral();       // אין עדיין טלפון מוכר: מופיעים בכל הטלפונים
            AddDebug(n > 0 ? "✔ נקראו " + n + " אנשי קשר מהקובץ" : "✗ לא נמצאו אנשי קשר בקובץ");
            RefreshContacts();
        }

        void ExportFile()
        {
            var d = new Microsoft.Win32.SaveFileDialog { Title = "גיבוי אנשי הקשר", FileName = "אנשי קשר " + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), DefaultExt = ".vcf", Filter = "אנשי קשר|*.vcf" };
            if (d.ShowDialog(this) != true) return;
            try
            {
                File.WriteAllText(d.FileName, _book.Export(ShownMac()), new System.Text.UTF8Encoding(false));
                AddDebug("✔ אנשי הקשר נשמרו בקובץ");
            }
            catch (IOException e) { AddDebug("⚠ הגיבוי לא נשמר: " + e.Message); }
            catch (UnauthorizedAccessException e) { AddDebug("⚠ הגיבוי לא נשמר: " + e.Message); }
        }

        void AddContact()
        {
            string mac = ShownMac(), text = _dialBox.Text.Trim();
            bool name = Contacts.IsName(text);
            ContactForm("הוספת איש קשר", name ? text : "", name ? "" : text, (n, num) => _book.Add(mac, n, num));
        }

        void EditContact()
        {
            string mac = ShownMac();
            WithNumber(SelectedRow(), c => ContactForm("עריכת איש קשר", c.Name, c.Number, (n, num) => _book.Change(mac, c, n, num)));
        }

        void DeleteContact()
        {
            WithNumber(SelectedRow(), c =>
            {
                if (!Dialogs.Ask(this, "מחיקת איש קשר", "למחוק את " + c.Name + " (" + El.Ltr(c.Number) + ") מהרשימה במחשב?\nבטלפון עצמו הוא יישאר.", "מחק", "ביטול")) return;
                _book.Change(ShownMac(), c);
                RefreshContacts();
            });
        }

        static StackPanel Labeled(string label, UIElement control)
        {
            return El.Column(El.Text(label, 12, "OnSurfaceVariant").Margin(4, 10, 4, 4), control);
        }

        static string RecordText(string value, string first)
        {
            if (string.IsNullOrEmpty(value)) return first;
            var found = Record.FirstOrDefault(r => r[1] == value);
            return found != null ? found[0] : first;
        }

        static string RecordValue(string text) { var found = Record.FirstOrDefault(r => r[0] == text); return found != null ? found[1] : ""; }

        static ComboBox RecordCombo(string value, string first, Action<string> changed)
        {
            return El.Combo(new[] { first }.Concat(Record.Skip(1).Select(r => r[0])), RecordText(value, first), changed == null ? (Action<string>)null : t => changed(RecordValue(t)));
        }

        /// <summary>בחירת צלצול לקבוצה או לאיש קשר, וכפתור לשמוע אותו. value הוא שם הצלצול, או ריק לרגיל.</summary>
        sealed class RingChoice : DockPanel
        {
            public string Value = "";
            readonly MainWindow _app;
            readonly ComboBox _combo;
            readonly string _default;
            readonly Action<string> _changed;

            public RingChoice(MainWindow app, string def, string value, Action<string> changed)
            {
                _app = app;
                _default = def;
                _changed = changed;
                var play = El.IconButton(Glyph.Play, "השמע", () => { if (!app._ringFlash) app._ringer.TryRing(Value); });
                Children.Add(play.Dock(Dock.Right));
                _combo = El.Combo(new[] { def }, def, Pick);
                Children.Add(_combo);
                Show(value);
            }

            void Show(string ring)
            {
                var names = _app._ringer.Names();
                Value = names.Contains(ring) ? ring : "";
                El.SetItems(_combo, new[] { _default }.Concat(names).Concat(new[] { FromFile }), Value.Length > 0 ? Value : _default);
            }

            void Pick(string name)
            {
                if (name != FromFile)
                {
                    Show(name == _default ? "" : name);
                    if (_changed != null) _changed(Value);
                    return;
                }
                string path = OpenFile("בחר צליל", AudioFiles, Window.GetWindow(this));
                Show(Value);
                if (path.Length == 0) return;
                El.SetItems(_combo, new[] { "שומר את הצליל…" }, "שומר את הצליל…");
                _app._ringer.Add(path, added => _app.Post(() =>
                {
                    Show(string.IsNullOrEmpty(added) ? Value : added);
                    if (!string.IsNullOrEmpty(added)) { if (_changed != null) _changed(added); }
                    else _app.AddDebug("⚠ הקובץ הזה לא נקרא");
                }));
            }
        }

        void ContactForm(string title, string name, string number, Action<string, string> done)
        {
            var w = new Sheet(title, 380, this);
            var nameBox = El.Field("שם");
            var numberBox = El.Field("מספר טלפון");
            nameBox.Text = name;
            numberBox.Text = number;
            var me = _book.GetPerson(number);
            var groups = _book.Groups().Select(g => g.Name).ToList();
            var group = El.Combo(new[] { "בלי קבוצה" }.Concat(groups), groups.Contains(me.Group ?? "") ? me.Group : "בלי קבוצה");
            var ring = new RingChoice(this, "הרגיל, או של הקבוצה", me.Ring ?? "", null);
            var record = RecordCombo(me.Record, "לפי הקבוצה או ההגדרות", null);
            w.Body.Children.Add(El.Text(title, 20, "OnSurface", true));
            foreach (var row in new[] { Labeled("שם", nameBox), Labeled("מספר טלפון", numberBox), Labeled("קבוצה", group), Labeled("צלצול", ring), Labeled("הקלטה אוטומטית", record) })
                w.Body.Children.Add(row);
            w.AddAction("שמור", () =>
            {
                string n = nameBox.Text.Trim(), num = PhoneText.CleanNumber(numberBox.Text);
                if (num.Length == 0) { numberBox.Focus(); return; }
                if (n.Length == 0) n = num;
                string g = (string)group.SelectedItem, ringName = ring.Value, rec = RecordValue((string)record.SelectedItem);
                w.Close();
                done(n, num);
                _book.SetPerson(ShownMac(), n, num, groups.Contains(g) ? g : "", ringName, rec);
                RefreshContacts();
                RefreshCalls();
            }).IsDefault = true;
            w.AddAction("ביטול", () => w.Close(), "Plain").IsCancel = true;
            w.Closed += (s, e) => StopTrying();
            w.ContentRendered += (s, e) => nameBox.Focus();
            w.Show();
        }

        void StopTrying()
        {
            if (!_ringFlash) _ringer.Stop();        // לא לעצור צלצול של שיחה אמיתית
        }

        // ── קבוצות: מי בכל קבוצה, איזה צלצול, ואם להקליט לבד. כל שינוי נשמר מיד ──
        void OpenGroups()
        {
            if (_groupsWindow != null) { _groupsWindow.Activate(); return; }
            var w = _groupsWindow = new Sheet("קבוצות", 420, this);
            w.SizeToContent = SizeToContent.Manual;
            w.Height = Math.Min(660, SystemParameters.WorkArea.Height - 40);
            w.ResizeMode = ResizeMode.CanResize;
            var newName = El.Field("קבוצה חדשה, למשל משפחה");
            var holder = new Grid();
            Action<string> show = null;
            Action add = () =>
            {
                string name = string.Join(" ", newName.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
                if (name.Length > 30) name = name.Substring(0, 30);
                if (name.Length == 0 || name == Everyone) return;
                _book.SetGroup(name);
                newName.Text = "";
                show(name);
                RefreshContacts();
            };
            var top = new DockPanel();
            top.Children.Add(El.Button("Tonal", "הוסף", add, Glyph.Add).Margin(8, 0, 0, 0).Dock(Dock.Right));
            top.Children.Add(newName);
            newName.KeyDown += (s, e) => { if (e.Key == Key.Enter) { add(); e.Handled = true; } };

            show = chosen =>
            {
                StopTrying();
                holder.Children.Clear();
                var groups = _book.Groups();
                if (groups.Count == 0)
                {
                    holder.Children.Add(El.Text("כתוב שם, למשל משפחה או חברים, ולחץ הוסף.", 13, "OnSurfaceVariant", false, true).Margin(4, 16));
                    return;
                }
                var g = groups.FirstOrDefault(x => x.Name == chosen) ?? groups[0];
                string name = g.Name;
                var pick = new DockPanel();
                var drop = El.IconButton(Glyph.Delete, "מחק קבוצה", () =>
                {
                    if (!Dialogs.Ask(w, "מחיקת קבוצה", "למחוק את הקבוצה " + name + "?\nאנשי הקשר עצמם יישארו.", "מחק", "ביטול")) return;
                    _book.DropGroup(name);
                    show(null);
                    RefreshContacts();
                });
                pick.Children.Add(drop.Dock(Dock.Right));
                pick.Children.Add(El.Combo(groups.Select(x => x.Name), name, v => show(v)));
                var search = El.Field("חיפוש", Glyph.Search);
                var count = El.Text("", 14, "Primary", true).Margin(4, 12, 4, 6);
                var list = PeopleList();
                Action fill = () =>
                {
                    string q = search.Text.Trim().ToLowerInvariant(), digits = PhoneText.CleanNumber(q);
                    var people = _book.View(ShownMac()).Select(c => new { c, on = _book.GetPerson(c.Number).Group == name }).ToList();
                    list.ItemsSource = people.OrderBy(p => !p.on).Where(p => Matches(p.c, q, digits))      // מי שבקבוצה למעלה
                        .Select(p => new PersonRow(p.c, p.on ? "\uE73E" : "")).ToList();
                    count.Text = "מי בקבוצה: " + people.Count(p => p.on) + ". לחיצה מוסיפה או מורידה";
                };
                Action<PersonRow> flip = row =>
                {
                    bool on = _book.GetPerson(row.Contact.Number).Group != name;
                    _book.SetPerson(ShownMac(), row.Contact.Name, row.Contact.Number, on ? name : "");
                    row.Mark = on ? "\uE73E" : "";
                    list.Items.Refresh();           // בלי לסדר מחדש, שהשורה לא תקפוץ
                    count.Text = "מי בקבוצה: " + _book.View(ShownMac()).Count(c => _book.GetPerson(c.Number).Group == name) + ". לחיצה מוסיפה או מורידה";
                    RefreshContacts();
                };
                list.PreviewMouseLeftButtonUp += (s, e) =>
                {
                    var item = Item(e.OriginalSource);
                    if (item != null) flip((PersonRow)item.DataContext);
                };
                list.KeyDown += (s, e) => { if (e.Key == Key.Space && list.SelectedItem != null) flip((PersonRow)list.SelectedItem); };
                search.TextChanged += (s, e) => fill();
                var head = El.Column(
                    Labeled("הקבוצה", pick),
                    Labeled("צלצול", new RingChoice(this, "הצלצול הרגיל", g.Ring ?? "", ring => _book.SetGroup(name, ring))),
                    Labeled("הקלטה אוטומטית", RecordCombo(g.Record, "לפי ההגדרות", v => _book.SetGroup(name, null, v))));
                if (_settings.Announce == "always")
                    head.Children.Add(El.Text("בהגדרות נבחר להקריא את השם במקום צלצול, ולכן הצלצול לא יישמע.", 12, "Amber", false, true).Margin(4, 6));
                head.Children.Add(count);
                head.Children.Add(search.Margin(0, 0, 0, 6));
                holder.Children.Add(El.Docked(list, head.Dock(Dock.Top)));
                fill();
            };

            var all = El.Docked(holder, El.Text("קבוצות", 20, "OnSurface", true).Margin(0, 0, 0, 10).Dock(Dock.Top), top.Dock(Dock.Top));
            all.Margin = new Thickness(20, 16, 20, 16);
            w.Content = all;
            w.Closed += (s, e) => { _groupsWindow = null; StopTrying(); };
            w.ContentRendered += (s, e) => newName.Focus();
            show(null);
            w.Show();
        }
    }
}
