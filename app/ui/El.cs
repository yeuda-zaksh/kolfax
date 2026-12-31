// קיצורים לבניית המסכים. הצבעים נקשרים לפי שם, ולכן מתחלפים לבד בין בהיר לכהה.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FaksKol.App
{
    public static class Glyph
    {
        public const string Call = "\uE717", Hangup = "\uE778", Mic = "\uE720", Mute = "\uF781", Record = "\uE7C8", Stop = "\uE71A", Pause = "\uE769",
            Pc = "\uE7F4", Phone = "\uE8EA", Erase = "\uE750", Paste = "\uE77F", Add = "\uE710", More = "\uE712", Gear = "\uE713", Edit = "\uE70F",
            Delete = "\uE74D", Refresh = "\uE72C", Search = "\uE721", Document = "\uE8A5", History = "\uE81C", Person = "\uE77B", Pad = "\uE75F",
            Close = "\uE711", Swap = "\uE8AB", Down = "\uE70D", Play = "\uE768", Back = "\uE7A7", AddFriend = "\uE8FA", Send = "\uE724",
            Folder = "\uE8B7", Recorder = "\uE7F5", Test = "\uE9D9", Check = "\uE73E", Warning = "\uE7BA", Info = "\uE946";
    }

    public static class El
    {
        public static T Res<T>(this T e, DependencyProperty p, string name) where T : FrameworkElement
        {
            e.SetResourceReference(p, name);
            return e;
        }

        public static T At<T>(this T e, int row, int column = 0, int rows = 1, int columns = 1) where T : UIElement
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, column);
            Grid.SetRowSpan(e, rows);
            Grid.SetColumnSpan(e, columns);
            return e;
        }

        public static T Margin<T>(this T e, double left, double top, double right, double bottom) where T : FrameworkElement
        {
            e.Margin = new Thickness(left, top, right, bottom);
            return e;
        }
        public static T Margin<T>(this T e, double x, double y) where T : FrameworkElement { return Margin(e, x, y, x, y); }

        public static T Dock<T>(this T e, Dock d) where T : UIElement { DockPanel.SetDock(e, d); return e; }
        public static T Visible<T>(this T e, bool on) where T : UIElement { e.Visibility = on ? Visibility.Visible : Visibility.Collapsed; return e; }
        public static bool IsShown(this UIElement e) { return e.Visibility == Visibility.Visible; }

        public static TextBlock Text(string text, double size = 14, string color = "OnSurface", bool bold = false, bool wrap = false)
        {
            var t = new TextBlock
            {
                Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            return t.Res(TextBlock.ForegroundProperty, color);
        }

        /// <summary>מספר טלפון: תמיד משמאל לימין, גם בתוך מסך עברי.</summary>
        public static string Ltr(string number) { return string.IsNullOrEmpty(number) ? "" : "\u202a" + number + "\u202c"; }

        public static TextBlock Icon(string glyph, double size = 18, string color = "OnSurfaceVariant")
        {
            var t = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            t.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
            return t.Res(TextBlock.ForegroundProperty, color);
        }

        public static Button Button(string style, object content, Action click, string icon = null)
        {
            var b = new Button { Content = content };
            b.SetResourceReference(FrameworkElement.StyleProperty, style);
            if (icon != null) Ui.SetIcon(b, icon);
            if (click != null) b.Click += (s, e) => click();
            return b;
        }

        public static Button IconButton(string glyph, string tip, Action click)
        {
            var b = Button("IconButton", null, click, glyph);
            b.ToolTip = tip;
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            return b;
        }

        public static void Restyle(Button b, string style) { b.SetResourceReference(FrameworkElement.StyleProperty, style); }

        /// <summary>כפתור עגול גדול עם כיתוב מתחתיו, כמו במסך שיחה באנדרואיד.</summary>
        public static RoundButton Round(string icon, string text, Action click, string style = "Round") { return new RoundButton(icon, text, click, style); }

        public static TextBox Field(string hint, string icon = null)
        {
            var t = new TextBox();
            t.SetResourceReference(FrameworkElement.StyleProperty, "Field");
            Ui.SetHint(t, hint);
            if (icon != null) Ui.SetIcon(t, icon);
            System.Windows.Automation.AutomationProperties.SetName(t, hint);
            return t;
        }

        public static ComboBox Combo(IEnumerable<string> values, string value, Action<string> changed = null)
        {
            var c = new ComboBox();
            c.SetResourceReference(FrameworkElement.StyleProperty, "Combo");
            SetItems(c, values, value);
            if (changed != null) c.SelectionChanged += (s, e) => { var v = c.SelectedItem as string; if (v != null && !(c.Tag is bool)) changed(v); };
            return c;
        }

        /// <summary>מחליף את הרשימה ואת הבחירה בלי להפעיל את מה שקורה כשהמשתמש בוחר.</summary>
        public static void SetItems(ComboBox c, IEnumerable<string> values, string value)
        {
            c.Tag = true;
            c.Items.Clear();
            foreach (var v in values) c.Items.Add(v);
            if (!c.Items.Contains(value)) c.Items.Add(value);
            c.SelectedItem = value;
            c.Tag = null;
        }

        public static CheckBox Switch(string text, bool on, Action<bool> changed, string style = "Switch")
        {
            var c = new CheckBox { Content = Text(text, 14, "OnSurface", false, true), IsChecked = on };
            c.SetResourceReference(FrameworkElement.StyleProperty, style);
            System.Windows.Automation.AutomationProperties.SetName(c, text);
            if (changed != null) c.Click += (s, e) => changed(c.IsChecked == true);
            return c;
        }

        public static Segmented Segments(IList<string> values, string value, Action<string> changed) { return new Segmented(values, value, changed); }

        public static Border Card(UIElement child, string color = "SurfaceContainer", double corner = 20, double pad = 16)
        {
            return new Border { Child = child, CornerRadius = new CornerRadius(corner), Padding = new Thickness(pad) }.Res(Border.BackgroundProperty, color);
        }

        public static StackPanel Column(params UIElement[] children)
        {
            var p = new StackPanel();
            foreach (var c in children) p.Children.Add(c);
            return p;
        }

        /// <summary>שורה של פריטים שמתחלקים שווה בשווה.</summary>
        public static UniformGrid Even(params UIElement[] children)
        {
            var g = new UniformGrid { Rows = 1 };
            foreach (var c in children) g.Children.Add(c);
            return g;
        }

        public static DockPanel Docked(UIElement fill, params UIElement[] docked)
        {
            var p = new DockPanel();
            foreach (var d in docked) p.Children.Add(d);
            if (fill != null) p.Children.Add(fill);
            return p;
        }

        public static Grid Rows(params GridLength[] heights)
        {
            var g = new Grid();
            foreach (var h in heights) g.RowDefinitions.Add(new RowDefinition { Height = h });
            return g;
        }

        public static GridLength Auto { get { return GridLength.Auto; } }
        public static GridLength Star(double n = 1) { return new GridLength(n, GridUnitType.Star); }

        /// <summary>עיגול עם האות הראשונה של השם, בצבע קבוע לכל שם.</summary>
        public static Grid Avatar(string name, double size = 40)
        {
            var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
            var dot = new System.Windows.Shapes.Ellipse { Fill = AvatarBrush(name) };
            g.Children.Add(dot);
            string first = "";
            foreach (char ch in name ?? "")
                if (char.IsLetter(ch)) { first = ch.ToString(); break; }
            var letter = first.Length > 0
                ? new TextBlock { Text = first, FontSize = size * 0.42, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : Icon(Glyph.Person, size * 0.45);
            letter.Foreground = Brushes.White;
            g.Children.Add(letter);
            return g;
        }

        // עיגול אפור אחד לכולם: שקט, והשם הוא מה שמזהה
        public static Brush AvatarBrush(string name) { return Avatars; }
        static readonly Brush Avatars = Frozen(0x8A, 0x8D, 0x91);
        static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        public static MenuItem Item(string text, Action click, bool check = false)
        {
            var m = new MenuItem { Header = text, IsChecked = check };
            m.Click += (s, e) => click();
            return m;
        }

        public static void Popup(ContextMenu m, UIElement under = null)
        {
            if (under != null) { m.PlacementTarget = under; m.Placement = PlacementMode.Bottom; }
            m.IsOpen = true;
        }
    }

    public sealed class RoundButton : StackPanel
    {
        public readonly Button Button;
        readonly TextBlock _label;

        public RoundButton(string icon, string text, Action click, string style)
        {
            HorizontalAlignment = HorizontalAlignment.Center;
            Button = El.Button(style, null, click, icon);
            Button.HorizontalAlignment = HorizontalAlignment.Center;
            _label = El.Text(text, 12, "OnSurfaceVariant");
            _label.HorizontalAlignment = HorizontalAlignment.Center;
            _label.TextAlignment = TextAlignment.Center;
            _label.Margin = new Thickness(0, 6, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(Button, text);
            Children.Add(Button);
            Children.Add(_label);
        }

        public void Set(string icon, string text, string style)
        {
            Ui.SetIcon(Button, icon);
            _label.Text = text;
            El.Restyle(Button, style);
            System.Windows.Automation.AutomationProperties.SetName(Button, text);
        }

        public string Text { get { return _label.Text; } set { _label.Text = value; } }
    }

    public sealed class Segmented : Border
    {
        readonly List<RadioButton> _buttons = new List<RadioButton>();

        public Segmented(IList<string> values, string value, Action<string> changed)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            string group = Guid.NewGuid().ToString();
            foreach (var v in values)
            {
                var r = new RadioButton { Content = v, GroupName = group, IsChecked = v == value };
                r.SetResourceReference(StyleProperty, "Segment");
                string chosen = v;
                r.Click += (s, e) => changed(chosen);
                _buttons.Add(r);
                row.Children.Add(r);
            }
            Child = row;
            CornerRadius = new CornerRadius(19);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(1);
            HorizontalAlignment = HorizontalAlignment.Left;
            SetResourceReference(BorderBrushProperty, "OutlineVariant");
        }

        public void Set(string value)
        {
            foreach (var b in _buttons) b.IsChecked = (string)b.Content == value;
        }
    }
}
