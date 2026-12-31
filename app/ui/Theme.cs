// ערכת הצבעים של Material 3, אפקט הגל, ומאפיינים שהתבניות משתמשות בהם.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FaksKol.App
{
    public static class Theme
    {
        public static bool Light;
        public static event Action Changed;

        //                                       בהיר       כהה
        static readonly string[,] Palette = {
            { "Surface",               "#FFFFFF", "#121212" },
            { "SurfaceLow",            "#FAFAFA", "#171717" },
            { "SurfaceContainer",      "#F4F4F4", "#1E1E1E" },
            { "SurfaceHigh",           "#ECECEC", "#292929" },
            { "OnSurface",             "#1A1A1A", "#E8E8E8" },
            { "OnSurfaceVariant",      "#5F6368", "#A0A3A7" },
            { "Primary",               "#0B6E4F", "#5CC49B" },
            { "OnPrimary",             "#FFFFFF", "#06251A" },
            { "PrimaryContainer",      "#E3F1EB", "#1F3A30" },
            { "OnPrimaryContainer",    "#0A3D2C", "#CDEADD" },
            { "SecondaryContainer",    "#E8E8E8", "#303030" },
            { "OnSecondaryContainer",  "#1A1A1A", "#E8E8E8" },
            { "Outline",               "#8A8D91", "#777A7E" },
            { "OutlineVariant",        "#E2E2E2", "#303030" },
            { "Error",                 "#C5362B", "#F2877E" },
            { "OnError",               "#FFFFFF", "#3A0906" },
            { "ErrorContainer",        "#FBE9E7", "#48201C" },
            { "OnErrorContainer",      "#5C120C", "#F9D5D1" },
            { "Amber",                 "#8A5A00", "#E0B462" },
            { "AmberContainer",        "#FAF0DC", "#3D2F12" },
            { "OnAmberContainer",      "#3D2800", "#F3E1BC" },
            { "Inverse",               "#2B2B2B", "#E8E8E8" },
            { "OnInverse",             "#F4F4F4", "#1E1E1E" },
        };

        public static Color Color(string name)
        {
            for (int i = 0; i < Palette.GetLength(0); i++)
                if (Palette[i, 0] == name) return (Color)ColorConverter.ConvertFromString(Palette[i, Light ? 1 : 2]);
            throw new ArgumentException(name);
        }

        public static Brush Brush(string name) { return (Brush)Application.Current.Resources[name]; }

        public static void Apply(bool light)
        {
            Light = light;
            var res = Application.Current.Resources;
            for (int i = 0; i < Palette.GetLength(0); i++)
            {
                var b = new SolidColorBrush(Color(Palette[i, 0]));
                b.Freeze();
                res[Palette[i, 0]] = b;
            }
            foreach (Window w in Application.Current.Windows) TitleBar(w);
            if (Changed != null) Changed();
        }

        public static void Load()
        {
            using (var s = typeof(Theme).Assembly.GetManifestResourceStream("Theme.xaml"))
                Application.Current.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
            EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.MouseWheelEvent, new MouseWheelEventHandler(Wheel));
        }

        const double Notch = 40;       // כמה גוללת נקישה אחת של הגלגלת

        // WPF קופץ קפיצה שלמה על כל אירוע, גם על תזוזה זעירה במשטח מגע, והרשימה "בורחת". גוללים ביחס לתנועה
        static void Wheel(object sender, MouseWheelEventArgs e)
        {
            var view = (ScrollViewer)sender;
            if (e.Handled || view.ScrollableHeight <= 0) return;
            view.ScrollToVerticalOffset(view.VerticalOffset - e.Delta * Notch / Mouse.MouseWheelDeltaForOneLine);
            e.Handled = true;
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>שורת הכותרת של Windows באותו צבע כמו החלון.</summary>
        public static void TitleBar(Window w)
        {
            if (w.WindowStyle == WindowStyle.None) return;
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = Light ? 0 : 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            var c = Color("Surface");
            int caption = c.R | c.G << 8 | c.B << 16;
            DwmSetWindowAttribute(hwnd, 35, ref caption, 4);      // Windows 11 בלבד; בגרסה ישנה מתעלמים
        }
    }

    public static class Ui
    {
        public static readonly DependencyProperty CornerProperty = DependencyProperty.RegisterAttached(
            "Corner", typeof(CornerRadius), typeof(Ui), new PropertyMetadata(new CornerRadius(20)));
        public static void SetCorner(DependencyObject o, CornerRadius v) { o.SetValue(CornerProperty, v); }
        public static CornerRadius GetCorner(DependencyObject o) { return (CornerRadius)o.GetValue(CornerProperty); }

        // אייקון של Windows שעומד ליד הכיתוב
        public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
            "Icon", typeof(string), typeof(Ui), new PropertyMetadata(null));
        public static void SetIcon(DependencyObject o, string v) { o.SetValue(IconProperty, v); }
        public static string GetIcon(DependencyObject o) { return (string)o.GetValue(IconProperty); }

        public static readonly DependencyProperty HintProperty = DependencyProperty.RegisterAttached(
            "Hint", typeof(string), typeof(Ui), new PropertyMetadata(null));
        public static void SetHint(DependencyObject o, string v) { o.SetValue(HintProperty, v); }
        public static string GetHint(DependencyObject o) { return (string)o.GetValue(HintProperty); }
    }

    /// <summary>הגל שמתפשט מנקודת הלחיצה. מצויר בתוך התבנית של הכפתור, ונחתך לפי הפינות שלו.</summary>
    public sealed class Ripple : FrameworkElement
    {
        public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
            "Color", typeof(Brush), typeof(Ripple), new FrameworkPropertyMetadata(Brushes.White));
        public static readonly DependencyProperty CornerProperty = DependencyProperty.Register(
            "Corner", typeof(CornerRadius), typeof(Ripple), new FrameworkPropertyMetadata(new CornerRadius()));
        static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
            "Progress", typeof(double), typeof(Ripple), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush Color { get { return (Brush)GetValue(ColorProperty); } set { SetValue(ColorProperty, value); } }
        public CornerRadius Corner { get { return (CornerRadius)GetValue(CornerProperty); } set { SetValue(CornerProperty, value); } }

        Point _at;
        UIElement _source;

        public Ripple()
        {
            IsHitTestVisible = false;
            Loaded += (s, e) =>
            {
                Unhook();
                _source = TemplatedParent as UIElement;
                if (_source != null) _source.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(Down), true);
            };
            Unloaded += (s, e) => Unhook();
        }

        void Unhook()
        {
            if (_source != null) _source.RemoveHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(Down));
            _source = null;
        }

        void Down(object sender, MouseButtonEventArgs e)
        {
            _at = e.GetPosition(this);
            var a = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            BeginAnimation(ProgressProperty, a);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double p = (double)GetValue(ProgressProperty);
            if (p >= 1) return;
            double w = ActualWidth, h = ActualHeight;
            double r = Math.Min(Corner.TopLeft, Math.Min(w, h) / 2);
            double far = Math.Sqrt(Math.Pow(Math.Max(_at.X, w - _at.X), 2) + Math.Pow(Math.Max(_at.Y, h - _at.Y), 2));
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), r, r));
            dc.PushOpacity(0.18 * (1 - p * p));
            double size = far * (0.25 + 0.75 * p);
            dc.DrawEllipse(Color, null, _at, size, size);
            dc.Pop();
            dc.Pop();
        }
    }
}
