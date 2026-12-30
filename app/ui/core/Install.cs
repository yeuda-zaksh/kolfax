// התקנה חד-פעמית: העתקה למחשב, קיצורי דרך, ועלייה עם Windows. בלי הרשאות מנהל.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace KolFax.App
{
    public static class Install
    {
        public const string Name = "קול-פקס";
        const string OldName = "KolFax";
        const string Maker = "YAHBDK";
        const string Listed = "קול-פקס";        // היצרן שמופיע ב"אפליקציות מותקנות". הקרדיט לדיבורית נמצא בהגדרות, ב-NOTICE וב-README
        public const string Credit = "\u202bמבוסס על דיבורית, תוכנה בקוד פתוח של \u202a@" + Maker + "\u202c\u202c";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\KolFax";
        const int Desktop = 0x10, Programs = 2;

        // מה שהתוכנה שומרת. מוחקים רק את אלה, ורק אם המשתמש ביקש
        static readonly string[] OwnFiles = { "contacts.json", "contacts.json.bad", "settings.json", "ringtone.wav", "ringtone.new.wav", "ringtone.new", "crash.txt",
            "log.txt", "log.txt.1", "log.txt.2", "mic-muted.txt", "speakers-muted.txt", "line.txt", "fax-heard.wav" };

        static string CurrentExe() { return Assembly.GetExecutingAssembly().Location; }

        public static string DataDir() { return Assets.LocalData; }

        public static string InstalledExe()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\KolFax\KolFax.exe");
        }

        /// <summary>הגרסה הניידת נבנית עם קובץ סימון בפנים.</summary>
        public static bool Portable() { return Assets.Has("portable.txt"); }

        /// <summary>איפה שומרים הכול: בגרסה ניידת ליד הקובץ, ואם אי אפשר לכתוב שם - במחשב.</summary>
        public static string Home()
        {
            if (Portable())
            {
                string d = Path.GetDirectoryName(CurrentExe());
                try
                {
                    string probe = Path.Combine(d, "~בדיקה.tmp");
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    return d;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return DataDir();
        }

        /// <summary>האם זה קובץ ההתקנה, ולא התוכנה שכבר מותקנת או הגרסה הניידת.</summary>
        public static bool Needed()
        {
            return Assets.Has("HfpBridge.exe") && !Portable()
                && !string.Equals(Path.GetFullPath(CurrentExe()), Path.GetFullPath(InstalledExe()), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>on=null: בדיקה בלבד.</summary>
        public static bool Autostart(bool? on = null)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on == true) k.SetValue("KolFax", "\"" + InstalledExe() + "\" --tray", RegistryValueKind.String);
                else if (on == false) k.DeleteValue("KolFax", false);
                return !string.IsNullOrEmpty(k.GetValue("KolFax") as string);
            }
        }

        // IShellLinkW ישירות, כי הדרך הרגילה נכשלת בשמות בעברית. הסדר של הפונקציות חייב להתאים לממשק של Windows
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, uint flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        static void Shortcut(string lnk, string target)
        {
            object o = new ShellLink();
            try
            {
                var link = (IShellLinkW)o;
                link.SetPath(target);
                link.SetWorkingDirectory(Path.GetDirectoryName(target));
                ((IPersistFile)o).Save(lnk, true);
            }
            finally { Marshal.FinalReleaseComObject(o); }
        }

        static string Folder(int csidl)
        {
            string test = Environment.GetEnvironmentVariable("KD_SHORTCUTS");      // לבדיקות: לא לגעת בשולחן העבודה
            if (!string.IsNullOrEmpty(test)) return test;
            return Environment.GetFolderPath(csidl == Desktop ? Environment.SpecialFolder.DesktopDirectory : Environment.SpecialFolder.Programs);
        }

        public static string DesktopLink() { return Path.Combine(Folder(Desktop), Name + ".lnk"); }

        /// <summary>הרישום שמציג את התוכנה בהגדרות Windows, תחת "אפליקציות מותקנות".</summary>
        public static void ListInWindows(long size)
        {
            string exe = InstalledExe();
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", Name);
                k.SetValue("Publisher", Listed);
                k.SetValue("DisplayVersion", AppInfo.Version);
                k.SetValue("DisplayIcon", exe);
                k.SetValue("InstallLocation", Path.GetDirectoryName(exe));
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
                k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            }
        }

        public static void Remove(string path)
        {
            try { File.Delete(path); }
            catch (DirectoryNotFoundException) { }
            catch (IOException e) { Log.Warn("remove {0}: {1}", path, e.Message); }
            catch (UnauthorizedAccessException e) { Log.Warn("remove {0}: {1}", path, e.Message); }
        }

        // מוחק תיקייה רק אם לא נשאר בה כלום
        static void RemoveIfEmpty(string path)
        {
            try { Directory.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // מוחק כל מה שאפשר, וקובץ תפוס לא עוצר את השאר
        static void RemoveTree(string path)
        {
            try
            {
                foreach (var d in Directory.GetDirectories(path)) RemoveTree(d);
                foreach (var f in Directory.GetFiles(path)) Remove(f);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            RemoveIfEmpty(path);
        }

        /// <summary>התוסף לדפדפן הוסר מהתוכנה. מוחקים את מה שגרסה קודמת העתיקה למחשב, ורק את זה.</summary>
        public static void RemoveExtension(string home)
        {
            string d = Path.Combine(home, "תוסף לדפדפן");
            foreach (var f in new[] { "background.js", "icon.png", "manifest.json", "page.js" }) Remove(Path.Combine(d, f));
            RemoveIfEmpty(d);
        }

        /// <summary>מסיר את התוכנה. אנשי הקשר וההגדרות נשארים, אלא אם ביקשו למחוק גם אותם.</summary>
        public static void Uninstall(bool withData)
        {
            Tray.TellRunning(Tray.WmQuitApp);
            Thread.Sleep(1500);
            Autostart(false);
            foreach (var csidl in new[] { Desktop, Programs })
                foreach (var name in new[] { Name, OldName })
                    Remove(Path.Combine(Folder(csidl), name + ".lnk"));
            Setup.Unregister();
            string data = DataDir();
            foreach (var d in Directory.GetDirectories(data, "bridge-*")) RemoveTree(d);
            RemoveTree(Path.Combine(data, "update"));
            RemoveExtension(data);
            Faxing.Restore();                           // מיקרופון או רמקול שנשארו מושתקים, לפני שמוחקים את הרישום שלהם
            if (withData)
            {
                Log.Close();                            // שלא ייכתב יומן חדש אחרי המחיקה
                foreach (var f in OwnFiles) Remove(Path.Combine(data, f));
                foreach (var d in new[] { "speech", "rings" }) RemoveTree(Path.Combine(data, d));
                RemoveIfEmpty(data);
            }
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        }

        /// <summary>קובץ שפועל לא יכול למחוק את עצמו, אז פקודה קצרה מחכה שהוא ייסגר.</summary>
        public static void DeleteSelf()
        {
            string exe = InstalledExe();
            var info = new ProcessStartInfo("cmd", "/d /c \"for /l %i in (1,1,30) do if exist \"%KD_EXE%\" (del /q \"%KD_EXE%\" & ping -n 2 127.0.0.1 >nul)"
                + " & rmdir \"%KD_DIR%\"\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };
            info.EnvironmentVariables["KD_EXE"] = exe;
            info.EnvironmentVariables["KD_DIR"] = Path.GetDirectoryName(exe);
            using (Process.Start(info)) { }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileExW(string from, string to, int flags);

        /// <summary>מחזיר "" בהצלחה, אחרת הודעת שגיאה.</summary>
        public static string Run(bool desktop, bool start)
        {
            try
            {
                string src = CurrentExe(), dst = InstalledExe();
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                Tray.TellRunning(Tray.WmQuitApp);          // סוגר גרסה קודמת לפני שמחליפים
                for (int i = 0; ; i++)
                {
                    int error;
                    try
                    {
                        File.Copy(src, dst + ".new", true);
                        if (MoveFileExW(dst + ".new", dst, 1)) break;
                        error = Marshal.GetLastWin32Error();
                        if (error != 5 && error != 32) return new Win32Exception(error).Message;     // רק "תפוס" שווה ניסיון נוסף
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException e)
                    {
                        if ((Marshal.GetHRForException(e) & 0xFFFF) != 32) throw;
                    }
                    if (i == 39) return "התוכנה הקודמת עדיין פתוחה. סגור אותה ליד השעון (לחיצה ימנית ← יציאה) ונסה שוב.";
                    Thread.Sleep(500);
                }
                string old = Path.Combine(Path.GetDirectoryName(src), "contacts.json");
                string now = Path.Combine(DataDir(), "contacts.json");
                if (File.Exists(old) && !File.Exists(now)) File.Copy(old, now);
                Autostart(start);
                foreach (var csidl in new[] { Desktop, Programs })
                {
                    Remove(Path.Combine(Folder(csidl), OldName + ".lnk"));
                    if (csidl == Desktop && !desktop) continue;
                    try { Shortcut(Path.Combine(Folder(csidl), Name + ".lnk"), dst); }
                    catch (COMException e) { Log.Warn("shortcut: {0}", e.Message); }
                    catch (IOException e) { Log.Warn("shortcut: {0}", e.Message); }
                    catch (UnauthorizedAccessException e) { Log.Warn("shortcut: {0}", e.Message); }
                }
                ListInWindows(new FileInfo(dst).Length);
                RemoveExtension(DataDir());
                return "";
            }
            catch (IOException e) { return e.Message; }
            catch (UnauthorizedAccessException e) { return e.Message; }
            catch (SecurityException e) { return e.Message; }
        }
    }
}
