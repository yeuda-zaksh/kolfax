// נקודת הכניסה: התקנה, הסרה, מופע יחיד, והפעלת החלון.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: System.Reflection.AssemblyTitle("קול-פקס")]
[assembly: System.Reflection.AssemblyProduct("קול-פקס")]
[assembly: System.Reflection.AssemblyDescription("קול-פקס")]
[assembly: System.Reflection.AssemblyVersion("1.23.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.23.0.0")]

namespace KolFax.App
{
    public static class Program
    {
        public static string SettingsPath, ContactsPath;
        public static Func<string[]> Bridge = Setup.Command;       // כלי הבדיקה מחליף אותו בטלפון מדומה
        public static Func<string> Register = Setup.Register;
        public static ImageSource WindowIcon;
        public static bool UpdateFailed;
        public static IntPtr IconHandle;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr LoadImageW(IntPtr instance, string name, int type, int cx, int cy, int flags);
        [DllImport("user32.dll")]
        static extern int GetSystemMetrics(int index);

        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log.Error("crash: {0}", e.ExceptionObject); Log.Close(); };
            bool uninstall = Has(args, "--uninstall"), tray = Has(args, "--tray");
            int update = Array.IndexOf(args, "--update");
            if (update >= 0 && update + 1 < args.Length)      // אנחנו הקובץ החדש: מחליפים את הישן ומפעילים אותו
            {
                string target = args[update + 1];
                bool ok = Updater.Replace(System.Reflection.Assembly.GetExecutingAssembly().Location, target, tray);
                Updater.Launch(target, tray, ok);
                return 0;
            }
            UpdateFailed = Has(args, "--update-failed");
            bool setup = !uninstall && Install.Needed();
            if (!uninstall && !setup && !Tray.FirstInstance())
            {
                if (!tray) Tray.TellRunning(Tray.WmShow, 10);
                return 0;
            }

            // ציור בלי כרטיס המסך: פי כמה פחות זיכרון, ולממשק כזה אין הבדל בעין
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) =>
            {
                Log.Error("ui: {0}", e.Exception);
                e.Handled = true;           // תקלה בלחיצה אחת לא סוגרת את התוכנה באמצע שיחה
            };

            string home = Install.Home();
            Directory.CreateDirectory(home);
            SettingsPath = Path.Combine(home, "settings.json");
            ContactsPath = Path.Combine(home, "contacts.json");
            var settings = new Settings(SettingsPath);
            Theme.Load();
            Theme.Apply(settings.ThemeName == "light");
            LoadIcons();

            if (uninstall || setup)
            {
                var wizard = uninstall ? Uninstaller() : Installer(Has(args, "--install"));
                wizard.Closed += (s, e) => app.Shutdown();
                app.Run(wizard);
                return 0;
            }

            Log.Info("start {0} build {1} pc up {2} minutes", AppInfo.Version, Updater.Current, Diag.UptimeMinutes());
            Updater.Clean();
            var main = new MainWindow(settings, tray);
            app.SessionEnding += (s, e) => main.Shutdown();
            app.Run();
            Log.Info("closed normally");
            Tray.ReleaseInstance();
            Log.Close();
            return 0;
        }

        static bool Has(string[] args, string what) { return Array.IndexOf(args, what) >= 0; }

        static void LoadIcons()
        {
            try
            {
                string path = Assets.File_("app.ico");
                using (var s = File.OpenRead(path)) WindowIcon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                IconHandle = LoadImageW(IntPtr.Zero, path, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0x10);
            }
            catch (Exception e) { Log.Warn("icon: {0}", e.Message); }
        }

        // ══════════════════ התקנה והסרה ══════════════════
        sealed class Wizard : Window
        {
            public readonly TextBlock Info = El.Text("", 14, "OnSurface", false, true);
            public readonly StackPanel Ticks = new StackPanel();
            readonly ProgressBar _bar = new ProgressBar { IsIndeterminate = true, Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
            readonly StackPanel _row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 24, 0, 0) };
            bool _working;

            public Wizard(string title)
            {
                Title = title;
                Width = 460;
                SizeToContent = SizeToContent.Height;
                ResizeMode = ResizeMode.CanMinimize;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                FlowDirection = FlowDirection.RightToLeft;
                UseLayoutRounding = true;
                SetResourceReference(BackgroundProperty, "Surface");
                SetResourceReference(ForegroundProperty, "OnSurface");
                SetResourceReference(FontFamilyProperty, "Font");
                if (WindowIcon != null) Icon = WindowIcon;
                SourceInitialized += (s, e) => Theme.TitleBar(this);
                _bar.SetResourceReference(StyleProperty, "Progress");
                Info.Margin = new Thickness(0, 12, 0, 8);
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                if (WindowIcon != null) head.Children.Add(new Image { Source = WindowIcon, Width = 40, Height = 40, Margin = new Thickness(0, 0, 12, 0) });
                head.Children.Add(El.Text(AppInfo.Name, 24, "OnSurface", true));
                var body = El.Column(head, Info, Ticks, _bar, _row);
                body.Margin = new Thickness(28, 24, 28, 24);
                Content = body;
            }

            public CheckBox Tick(string text, bool on)
            {
                var c = El.Switch(text, on, null, "Check");
                c.Margin = new Thickness(0, 4, 0, 4);
                Ticks.Children.Add(c);
                return c;
            }

            public void Button_(string text, Action click, bool main = false)
            {
                var b = El.Button(main ? "Filled" : "Plain", text, click);
                b.MinWidth = 110;
                b.Margin = new Thickness(0, 0, 8, 0);
                b.IsDefault = main;
                _row.Children.Add(b);
            }

            /// <summary>מריץ ברקע עם פס התקדמות, ואז done(שגיאה, או ריק).</summary>
            public void Work(Func<string> job, Action<string> done)
            {
                Ticks.Visibility = _row.Visibility = Visibility.Collapsed;
                _bar.Visibility = Visibility.Visible;
                _working = true;
                Proc.Background(() =>
                {
                    string error;
                    try { error = job() ?? ""; }
                    catch (Exception e)
                    {
                        Log.Error("wizard: {0}", e);
                        error = e.Message;
                    }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _working = false;
                        _bar.Visibility = Visibility.Collapsed;
                        _row.Children.Clear();
                        _row.Visibility = Visibility.Visible;
                        done(error);
                    }));
                });
            }

            protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
            {
                e.Cancel = _working;        // לא סוגרים באמצע העתקה
                base.OnClosing(e);
            }
        }

        static Wizard Installer(bool auto)
        {
            bool update = File.Exists(Install.InstalledExe());
            var w = new Wizard((update ? "עדכון " : "התקנת ") + AppInfo.Name);
            w.Info.Text = update ? "התוכנה תעודכן לגרסה החדשה. אנשי הקשר וההגדרות נשארים." : "עונים ומחייגים מהמחשב, עם הקול ברמקול ובמיקרופון שלו.";
            if (Setup.OldWindows()) w.Info.Text += "\n\n" + Setup.OldWindowsText;
            // בעדכון מתחילים ממה שהמשתמש כבר בחר
            var desktop = w.Tick("קיצור דרך בשולחן העבודה", !update || File.Exists(Install.DesktopLink()));
            var start = w.Tick("הפעלה אוטומטית עם Windows", !update || Install.Autostart());
            Action go = null;
            go = () =>
            {
                bool a = desktop.IsChecked == true, b = start.IsChecked == true;
                w.Info.Text = "מתקין…";
                w.Work(() => Install.Run(a, b), error =>
                {
                    if (error.Length > 0)
                    {
                        Log.Error("install: {0}", error);
                        w.Info.Text = "ההתקנה לא הצליחה. " + error;
                        w.Button_("נסה שוב", go, true);
                        w.Button_("סגור", w.Close);
                        return;
                    }
                    Log.Info("installed to {0}", Install.InstalledExe());
                    w.Info.Text = "ההתקנה הסתיימה. התוכנה תשב ליד השעון ותקפיץ חלונית כשמתקשרים.";
                    w.Button_("הפעל עכשיו", () =>
                    {
                        System.Diagnostics.Process.Start(Install.InstalledExe());
                        w.Close();
                    }, true);
                    w.Button_("סגור", w.Close);
                });
            };
            // הכפתורים נבנים מחדש אחרי העבודה
            w.Button_(update ? "עדכן" : "התקן", () => go(), true);
            w.Button_("ביטול", w.Close);
            if (auto) w.ContentRendered += (s, e) => go();
            return w;
        }

        static Wizard Uninstaller()
        {
            var w = new Wizard("הסרת " + AppInfo.Name);
            w.Info.Text = "להסיר את התוכנה מהמחשב? הקלטות של שיחות יישארו.";
            var data = w.Tick("למחוק גם את אנשי הקשר, השיחות וההגדרות", false);
            w.Button_("הסר", () =>
            {
                bool all = data.IsChecked == true;
                w.Info.Text = "מסיר…";
                w.Work(() => { Install.Uninstall(all); return ""; }, error =>
                {
                    w.Info.Text = error.Length > 0 ? "ההסרה לא הושלמה. " + error : "התוכנה הוסרה מהמחשב.";
                    w.Button_("סגור", w.Close, true);
                    if (error.Length == 0) w.Closed += (s, e) => Install.DeleteSelf();
                });
            }, true);
            w.Button_("ביטול", w.Close);
            return w;
        }
    }
}
