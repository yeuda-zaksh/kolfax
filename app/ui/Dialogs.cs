// חלונות הודעה ושאלה בסגנון Material, במקום החלונות הישנים של Windows.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FaksKol.App
{
    public class Sheet : Window
    {
        public readonly StackPanel Body = new StackPanel();
        public readonly StackPanel Actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };

        public Sheet(string title, double width, Window owner = null)
        {
            Title = title;
            Width = width;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            FlowDirection = FlowDirection.RightToLeft;
            UseLayoutRounding = true;
            SetResourceReference(BackgroundProperty, "Surface");
            SetResourceReference(FontFamilyProperty, "Font");
            SetResourceReference(ForegroundProperty, "OnSurface");
            var icon = Program.WindowIcon;
            if (icon != null) Icon = icon;
            if (owner != null && owner.IsVisible) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            MaxHeight = SystemParameters.WorkArea.Height - 40;
            Actions.Margin = new Thickness(0, 20, 0, 0);
            var panel = El.Docked(new ScrollViewer { Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }, Actions.Dock(Dock.Bottom));
            panel.Margin = new Thickness(24, 20, 24, 20);
            Content = panel;
            SourceInitialized += (s, e) => Theme.TitleBar(this);
        }

        public Button AddAction(string text, Action click, string style = "Filled")
        {
            var b = El.Button(style, text, click);
            b.MinWidth = 96;
            b.Margin = new Thickness(0, 0, 8, 0);
            Actions.Children.Add(b);
            return b;
        }

        /// <summary>טקסט עם שורות; שורה שמתחילה במקף מוצגת כסעיף.</summary>
        public static StackPanel Lines(string text, double size = 14)
        {
            var area = new StackPanel();
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                var point = Regex.Match(line, @"^[-•*]\s*");
                var t = El.Text(point.Success ? line.Substring(point.Length) : line, size, "OnSurface", false, true);
                t.LineHeight = size * 1.45;
                if (!point.Success) { t.Margin = new Thickness(0, 3, 0, 3); area.Children.Add(t); continue; }
                var dot = El.Text("●", 7, "Primary");
                dot.VerticalAlignment = VerticalAlignment.Top;
                dot.Margin = new Thickness(0, size * 0.55, 10, 0);
                var row = El.Docked(t, dot.Dock(Dock.Left));
                row.Margin = new Thickness(0, 3, 0, 3);
                area.Children.Add(row);
            }
            return area;
        }
    }

    public static class Dialogs
    {
        /// <summary>חוסם. true כשאישרו.</summary>
        public static bool Ask(Window owner, string title, string text, string yes = "כן", string no = "לא")
        {
            var w = Make(owner, title, text);
            w.AddAction(yes, () => w.DialogResult = true);
            w.AddAction(no, () => w.DialogResult = false, "Plain").IsCancel = true;
            return w.ShowDialog() == true;
        }

        public static void Alert(Window owner, string title, string text)
        {
            var w = Make(owner, title, text);
            var ok = w.AddAction("אישור", () => w.Close());
            ok.IsDefault = ok.IsCancel = true;
            w.ShowDialog();
        }

        static Sheet Make(Window owner, string title, string text)
        {
            var w = new Sheet(title, 440, owner);
            w.Body.Children.Add(El.Text(title, 20, "OnSurface", true, true).Margin(0, 0, 0, 10));
            w.Body.Children.Add(Sheet.Lines(text));
            return w;
        }
    }
}
