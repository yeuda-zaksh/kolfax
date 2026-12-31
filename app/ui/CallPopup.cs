// חלונית השיחה: כרטיס מעוגל שמחליק משמאל למטה, מעל הכול, בלי לגנוב את המקלדת מהתוכנה שעובדים בה.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace FaksKol.App
{
    /// <summary>מה שמוצג בחלונית.</summary>
    public sealed class PopupView
    {
        public string State = "", Name = "", Number = "", Second = "", Recording = "", Typed = "";     // Second: מה הכפתור הירוק עושה באמצע שיחה: answer / swap / back, או ריק
        public bool Ringing, CanPark, Muted, CanDial, Adding;
        public List<Suggestion> Offers;
        public int OfferTotal;
    }

    public sealed class CallPopup
    {
        readonly Action<string> _on;
        readonly Window _window;
        readonly IntPtr _hwnd;
        readonly TranslateTransform _slide = new TranslateTransform(-420, 0);
        readonly StackPanel _root = new StackPanel();
        PopupView _view;
        bool _tucked, _folded, _open, _keypad, _adding, _in;
        int _mark = -1;
        double _chose = -10, _picked = -10;
        IntPtr _before, _layout;
        int[] _armed;
        double _dx, _dy;            // כמה גררו את החלונית מהפינה
        Point? _grab;
        bool _dragging;

        public bool Shown { get; private set; }
        public int[] Key;               // מקש המענה: (תוספות, מקש). פעיל בכל המחשב, אבל רק בזמן צלצול

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(int thread);
        [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int size, IntPtr[] list);
        [DllImport("user32.dll")] static extern IntPtr ActivateKeyboardLayout(IntPtr layout, int flags);

        public CallPopup(Action<string> onEvent)
        {
            _on = onEvent;
            _window = new Window
            {
                Title = "פקס-קול", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
                Topmost = true, ShowActivated = false, ResizeMode = ResizeMode.NoResize, Width = 372, WindowStartupLocation = WindowStartupLocation.Manual
            };
            _window.SetResourceReference(Control.FontFamilyProperty, "Font");
            _root.VerticalAlignment = VerticalAlignment.Bottom;
            _root.FlowDirection = FlowDirection.RightToLeft;
            _root.RenderTransform = _slide;
            var host = new Grid { Margin = new Thickness(12), FlowDirection = FlowDirection.LeftToRight };     // תנועה וצל לא מתהפכים
            host.Children.Add(_root);
            _window.Content = host;
            _root.MouseLeftButtonDown += (s, e) => _grab = _root.PointToScreen(e.GetPosition(_root));
            _root.MouseLeftButtonUp += (s, e) => Release();
            _root.MouseMove += Drag;
            var helper = new WindowInteropHelper(_window);
            _hwnd = helper.EnsureHandle();
            SetWindowLong(_hwnd, -20, GetWindowLong(_hwnd, -20) | 0x08000000 | 0x80);        // לא מקבל פוקוס, ולא בשורת המשימות
            HwndSource.FromHwnd(_hwnd).AddHook(Hook);
        }

        public void Show(PopupView view)
        {
            if (!Shown) _open = _keypad = false;
            bool wasAdding = _adding;
            if (Clock.Now - _chose > 0.7)        // עדכון שיצא לפני הלחיצה לא מבטל אותה
            {
                _adding = view.Adding;
                if (wasAdding && !_adding && _keypad) { _keypad = false; Keyboard_(false); }
            }
            if (_view == null || Offers(view).Count != Offers(_view).Count) _mark = -1;
            _view = view;
            Shown = true;
            Update();
        }

        public void HidePopup()
        {
            if (!Shown) return;
            Shown = _folded = false;
            Update();
        }

        public void Tuck(bool on)
        {
            if (on == _tucked) return;
            _tucked = on;
            Update();
        }

        public void Recolor() { if (Shown) Update(); }

        public void Close()
        {
            Keyboard_(false);
            Arm(false);
            _window.Close();
        }

        static List<Suggestion> Offers(PopupView v) { return v.Offers ?? new List<Suggestion>(); }

        void Update()
        {
            var v = _view;
            bool ringing = Shown && v != null && (v.Ringing || v.Second == "answer");
            Arm(ringing);
            bool up = Shown && !_tucked && (!_folded || ringing);
            if (!up || v.Ringing) Keyboard_(false);
            if (up)
            {
                if (v.Ringing) _open = _keypad = false;
                Draw();
                Place();
                if (!_window.IsVisible) _window.Show();
            }
            if (up == _in) return;
            _in = up;
            var a = new DoubleAnimation(up ? 0 : -420, TimeSpan.FromMilliseconds(300))
            {
                EasingFunction = new QuarticEase { EasingMode = up ? EasingMode.EaseOut : EasingMode.EaseIn }
            };
            if (!up) a.Completed += (s, e) => { if (!_in) _window.Hide(); };
            _slide.BeginAnimation(TranslateTransform.XProperty, a);
        }

        // החלון גבוה וקבוע, והשקוף שבו מעביר לחיצות למה שמתחת. כך הכרטיס לא קופץ כשנפתח לוח המקשים
        void Place()
        {
            var area = SystemParameters.WorkArea;
            _window.Height = Math.Min(760, area.Height);
            _window.Left = area.Left + _dx;
            _window.Top = area.Bottom - _window.Height + _dy;
        }

        void Release()
        {
            _grab = null;
            if (!_dragging) return;
            _dragging = false;
            _root.ReleaseMouseCapture();
        }

        void Drag(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) { Release(); return; }
            if (_grab == null) return;
            var now = _root.PointToScreen(e.GetPosition(_root));
            var source = PresentationSource.FromVisual(_root);
            if (source == null) return;
            var moved = source.CompositionTarget.TransformFromDevice.Transform(new Point(now.X - _grab.Value.X, now.Y - _grab.Value.Y));
            if (!_dragging && Math.Abs(moved.X) + Math.Abs(moved.Y) < 4) return;        // לחיצה רגילה אינה גרירה
            if (!_dragging) { _dragging = true; _root.CaptureMouse(); }
            var area = SystemParameters.WorkArea;
            _dx = Math.Max(0, Math.Min(area.Width - _window.Width, _dx + moved.X));
            _dy = Math.Max(-(area.Height - 260), Math.Min(0, _dy + moved.Y));
            _grab = now;
            Place();
        }

        Border Sheet_(UIElement child)
        {
            var card = new Border { Child = child, CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 14, 16, 14), BorderThickness = new Thickness(1) };
            card.Res(Border.BackgroundProperty, "SurfaceContainer").Res(Border.BorderBrushProperty, "OutlineVariant");
            var shadow = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Direction = 270, Opacity = 0.25 };
            shadow.Freeze();
            card.Effect = shadow;
            return card;
        }

        static FrameworkElement Still(FrameworkElement b)
        {
            b.Focusable = false;
            return b;
        }

        RoundButton Act(string icon, string text, string tag, string style)
        {
            var r = El.Round(icon, text, () => Press(tag), style);
            Still(r.Button);
            r.Margin = new Thickness(6, 0, 6, 0);
            return r;
        }

        void Draw()
        {
            var v = _view;
            _root.Children.Clear();
            if (_open && !v.Ringing) _root.Children.Add(Panel_().Margin(0, 0, 0, 8));

            var head = new DockPanel();
            if (!v.Ringing)
            {
                var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
                var more = El.IconButton(_open ? Glyph.Down : "\uE70E", _open ? "סגור" : "עוד פעולות", () => Press("more"));
                var fold = El.IconButton("\uE921", "הסתר עד סוף השיחה", () => Press("fold"));
                tools.Children.Add(Still(more));
                tools.Children.Add(Still(fold));
                head.Children.Add(tools.Dock(Dock.Left));
            }
            var state = El.Text(v.State.TrimStart('●', ' '), 13, "Amber", true);
            var name = El.Text(v.Name.Length > 0 ? v.Name : v.Number, 24, "OnSurface", true);
            var who = El.Column(state, name);
            if (v.Name.Length > 0) who.Children.Add(El.Text(v.Number, 14, "OnSurfaceVariant"));
            var avatar = El.Avatar(v.Name.Length > 0 ? v.Name : "", 48).Margin(0, 0, 12, 0);
            avatar.VerticalAlignment = VerticalAlignment.Top;
            head.Children.Add(avatar.Dock(Dock.Left));
            head.Children.Add(who);
            if (v.Second == "swap")            // לחיצה על שם השיחה שבהמתנה מחליפה אליה
            {
                who.Cursor = Cursors.Hand;
                who.Background = Brushes.Transparent;
                who.MouseLeftButtonUp += (s, e) => Press("answer");
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
            if (v.Ringing || v.Second.Length > 0)
                row.Children.Add(Act(v.Second == "swap" ? Glyph.Swap : Glyph.Call, v.Second == "swap" ? "החלף" : v.Second == "back" ? "חזור לשיחה" : "ענה", "answer", "RoundGo"));
            if (v.Ringing && v.CanPark) row.Children.Add(Act(Glyph.Pause, "בהמתנה", "park", "Round"));
            row.Children.Add(Act(Glyph.Hangup, v.Ringing || v.Second == "answer" ? "דחה" : "נתק", "hangup", "RoundOn"));
            row.Children.Add(Act(Glyph.Mute, v.Muted ? "מושתק" : "השתק", "mute", v.Muted ? "RoundOn" : "Round"));
            _root.Children.Add(Sheet_(El.Column(head, row)));
        }

        // החלק הנפתח: הקלטה, מקלדת, ושיחה נוספת; ומעליהם המקשים ורשימת ההצעות
        Border Panel_()
        {
            var v = _view;
            var panel = new StackPanel();
            if (_keypad)
            {
                if (_adding && v.Offers != null)
                {
                    var list = v.Offers;
                    for (int i = 0; i < list.Count; i++)
                    {
                        int n = i;
                        var line = new DockPanel();
                        line.Children.Add(El.Text(El.Ltr(list[i].Number), 13, "OnSurfaceVariant").Margin(8, 0, 0, 0).Dock(Dock.Right));
                        line.Children.Add(El.Text(list[i].Name.Length > 0 ? list[i].Name : "שיחה אחרונה", 14));
                        var box = new Border { Child = line, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand };
                        box.Res(Border.BackgroundProperty, _mark == i ? "SecondaryContainer" : "SurfaceHigh");
                        box.MouseLeftButtonUp += (s, e) =>
                        {
                            if (Clock.Now - _picked < 0.5) Press("dial");        // לחיצה כפולה על הצעה מחייגת
                            else Pick(n);
                        };
                        panel.Children.Add(box);
                    }
                    int rest = v.OfferTotal - list.Count;
                    if (rest > 0 || v.OfferTotal == 0)
                        panel.Children.Add(El.Text(rest > 0 ? "ועוד " + rest + ". המשך להקליד כדי לצמצם" : "לא נמצא איש קשר בשם הזה", 12, "OnSurfaceVariant").Margin(8, 0, 8, 4));
                }
                var top = new DockPanel { Height = 40 };
                if (v.Typed.Length > 0)
                {
                    var back = El.IconButton(Glyph.Erase, "מחק תו", () => Press("back"));
                    top.Children.Add(Still(back).Dock(Dock.Left));
                }
                string typed = v.Typed.Length > 16 ? v.Typed.Substring(v.Typed.Length - 16) : v.Typed;
                var shown = typed.Length > 0
                    ? El.Text(typed.Any(char.IsLetter) ? typed : El.Ltr(typed), 22, "OnSurface", true)
                    : El.Text(_adding ? "הקש מספר, או כתוב שם" : "הקש מספרים לשלוחה", 14, "OnSurfaceVariant");
                shown.HorizontalAlignment = HorizontalAlignment.Center;
                top.Children.Add(shown);
                panel.Children.Add(top);
                var keys = new UniformGrid { Columns = 3, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(20, 0, 20, 8) };
                foreach (char c in "123456789*0#")
                {
                    string ch = c.ToString();
                    var b = El.Button("Key", ch, () => Press("key" + ch));
                    b.Height = 46;
                    keys.Children.Add(Still(b));
                }
                panel.Children.Add(keys);
            }
            var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            tools.Children.Add(Act(v.Recording.Length > 0 ? Glyph.Stop : Glyph.Record, v.Recording.Length > 0 ? v.Recording : "הקלטה", "rec", v.Recording.Length > 0 ? "RoundOn" : "Round"));
            if (v.CanDial || _adding) tools.Children.Add(Act(Glyph.Add, _adding ? "חייג" : "שיחה נוספת", "dial", _adding ? "RoundGo" : "Round"));
            tools.Children.Add(Act(Glyph.Pad, "מקלדת", "pad", _keypad && !_adding ? "RoundGo" : "Round"));
            panel.Children.Add(tools);
            return Sheet_(panel);
        }

        void Press(string tag)
        {
            if (!Shown) return;
            if (tag == "fold") { _folded = true; Update(); return; }
            if (tag == "more" || tag == "pad")
            {
                bool was = _adding;
                if (was) Choose(false);
                if (tag == "more") { _open = !_open; _keypad = false; }
                else if (!was) _keypad = !_keypad;           // "מקלדת" באמצע שיחה נוספת: חוזרים להקיש לקו, והמקשים נשארים
            }
            else if (tag == "dial" && !_adding)
            {
                Choose(true);
                _keypad = true;
            }
            else if (tag == "dial") { Go(); return; }
            else
            {
                _on(tag);
                if (_keypad && (tag.StartsWith("key", StringComparison.Ordinal) || tag == "back")) Keyboard_(true);
                return;
            }
            Update();
            Keyboard_(_keypad);
        }

        /// <summary>מקישים מספר לשיחה נוספת, או חוזרים להקיש לשיחה הפעילה.</summary>
        void Choose(bool adding)
        {
            _adding = adding;
            _chose = Clock.Now;
            _view.Typed = "";
            _view.Offers = null;
            _mark = -1;
            if (!adding) Hebrew(false);
            _on(adding ? "add" : "noadd");
        }

        void Pick(int i)
        {
            var list = Offers(_view);
            if (i < 0 || i >= list.Count) return;
            _picked = Clock.Now;
            _mark = -1;
            _on("pick" + list[i].Number);
        }

        /// <summary>אנטר או "חייג": שם עם כמה הצעות ממלא קודם את המספר, ולא מחייג בניחוש.</summary>
        void Go()
        {
            var list = Offers(_view);
            if (_mark >= 0 || list.Count > 1 && _view.Typed.Any(char.IsLetter)) Pick(Math.Max(0, _mark));
            else if (_view.Typed.Length > 0) _on("dial");
        }

        // ── מקלדת ──
        void Arm(bool ringing)
        {
            var want = ringing ? Key : null;
            if (want == _armed) return;
            if (_armed != null) Hotkey.Unregister(_hwnd, 1);
            _armed = want;
            if (want != null && !Hotkey.Register(_hwnd, 1, want[0] | Hotkey.NoRepeat, want[1]))
            {
                _armed = null;
                Log.Warn("the answer key is taken by another program");
            }
        }

        /// <summary>כשלוח המקשים נפתח המקלדת עוברת לחלונית, וכשהוא נסגר היא חוזרת לתוכנה הקודמת.</summary>
        void Keyboard_(bool on)
        {
            var now = GetForegroundWindow();
            if (on && now != _hwnd)
            {
                _before = now;
                SetForegroundWindow(_hwnd);
            }
            if (on && _adding) Hebrew(true);
            else if (!on)
            {
                Hebrew(false);
                if (now == _hwnd && _before != IntPtr.Zero && IsWindow(_before)) SetForegroundWindow(_before);
                _before = IntPtr.Zero;
            }
        }

        /// <summary>השמות בעברית, ואי אפשר לראות בחלונית איזו שפה פעילה. לכן עוברים לעברית, ואחר כך מחזירים. Alt+Shift עובד כרגיל.</summary>
        void Hebrew(bool on)
        {
            if (on && _layout == IntPtr.Zero)
            {
                var now = GetKeyboardLayout(0);
                var have = new IntPtr[20];
                int n = GetKeyboardLayoutList(20, have);
                var he = have.Take(n).FirstOrDefault(h => (h.ToInt64() & 0xFFFF) == 0x40D);
                if (he == IntPtr.Zero || now == IntPtr.Zero || (now.ToInt64() & 0xFFFF) == 0x40D) return;
                _layout = now;
                ActivateKeyboardLayout(he, 0);
            }
            else if (!on && _layout != IntPtr.Zero)
            {
                ActivateKeyboardLayout(_layout, 0);
                _layout = IntPtr.Zero;
            }
        }

        static bool Down(Key a, Key b) { return Keyboard.IsKeyDown(a) || Keyboard.IsKeyDown(b); }

        /// <summary>מקש במקלדת של המחשב, כשהיא אצל החלונית -> שם הפעולה.</summary>
        string Pressed(int vk)
        {
            if (Down(System.Windows.Input.Key.LeftAlt, System.Windows.Input.Key.RightAlt)) return "";
            if (Down(System.Windows.Input.Key.LeftCtrl, System.Windows.Input.Key.RightCtrl)) return vk == 86 ? "paste" : vk == 67 ? "copy" : "";
            if (Down(System.Windows.Input.Key.LeftShift, System.Windows.Input.Key.RightShift)) return vk == 56 ? "key*" : vk == 51 ? "key#" : vk == 45 ? "paste" : "";
            if (vk >= 48 && vk <= 57 || vk >= 96 && vk <= 105) return "key" + (vk - 48) % 48;
            return vk == 106 ? "key*" : vk == 8 && _view.Typed.Length > 0 ? "back" : vk == 13 && _adding && _view.Typed.Length > 0 ? "dial" : "";
        }

        IntPtr Hook(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (msg == 0x21)            // לא להפעיל את החלון בלחיצה
            {
                handled = true;
                return (IntPtr)3;
            }
            if (msg == 0x312)           // מקש המענה
            {
                handled = true;
                _on("answerkey");
            }
            else if (msg == 0x100 && Shown && _keypad)
            {
                handled = true;
                int vk = (int)wp;
                int n = Offers(_view).Count;
                if (vk == Hotkey.Esc) Keyboard_(false);
                else if ((vk == 38 || vk == 40) && _adding && n > 0)
                {
                    _mark = _mark >= 0 ? (_mark + (vk == 40 ? 1 : n - 1)) % n : vk == 40 ? 0 : n - 1;
                    Draw();
                }
                else
                {
                    string tag = Pressed(vk);
                    if (tag == "dial") Go();
                    else if (tag.Length > 0) _on(tag);
                    else handled = false;       // אותיות ממשיכות ל-WM_CHAR
                }
            }
            else if (msg == 0x102 && Shown && _keypad && _adding)        // אותיות: חיפוש לפי שם
            {
                char c = (char)(int)wp;
                if (char.IsLetter(c) || " '\"-".IndexOf(c) >= 0) _on("char" + c);
                handled = true;
            }
            return IntPtr.Zero;
        }
    }
}
