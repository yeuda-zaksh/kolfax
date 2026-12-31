// התוכנה היא קובץ אחד שפועל מכל מקום. כאן: איפה שומרים, עלייה עם Windows, והסרה של עותק שהותקן בגרסה קודמת.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace FaksKol.App
{
    public static class Install
    {
        public const string Name = "פקס-קול";
        const string OldName = "FaksKol";
        const string Maker = "YAHBDK";
        const string Listed = "פקס-קול";        // היצרן שמופיע ב"אפליקציות מותקנות". הקרדיט לדיבורית נמצא בהגדרות, ב-NOTICE וב-README
        public const string Credit = "\u202bמבוסס על דיבורית, תוכנה בקוד פתוח של \u202a@" + Maker + "\u202c\u202c";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FaksKol";
        const int Desktop = 0x10, Programs = 2;
        static readonly string[] UserFiles = { "contacts.json", "settings.json" };

        // מה שהתוכנה שומרת. מוחקים רק את אלה, ורק אם המשתמש ביקש
        static readonly string[] OwnFiles = { "contacts.json", "contacts.json.bad", "settings.json", "ringtone.wav", "ringtone.new.wav", "ringtone.new", "crash.txt",
            "log.txt", "log.txt.1", "log.txt.2", "mic-muted.txt", "speakers-muted.txt", "line.txt", "fax-heard.wav" };

        static string CurrentExe() { return Assembly.GetExecutingAssembly().Location; }

        public static string DataDir() { return Assets.LocalData; }

        public static string InstalledExe()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\FaksKol\FaksKol.exe");
        }

        /// <summary>false רק לעותק שגרסה קודמת התקינה. הוא ממשיך לשמור במקום שבו שמר.</summary>
        public static bool Portable() { return !string.Equals(Path.GetFullPath(CurrentExe()), Path.GetFullPath(InstalledExe()), StringComparison.OrdinalIgnoreCase); }

        /// <summary>איפה שומרים הכול: ליד הקובץ, ואם אי אפשר לכתוב שם - במחשב.</summary>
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
                    BringData(d);
                    return d;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return DataDir();
        }

        // מי שהתקין את התוכנה בשם הקודם (קול-פקס): אנשי הקשר וההגדרות באים איתו, פעם אחת
        static void BringData(string to)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!File.Exists(Path.Combine(local, @"Programs\KolFax\KolFax.exe")) || UserFiles.Any(f => File.Exists(Path.Combine(to, f)))) return;
            foreach (var f in UserFiles)
            {
                string from = Path.Combine(local, "KolFax", f);
                if (File.Exists(from)) File.Copy(from, Path.Combine(to, f));
            }
        }

        /// <summary>on=null: בדיקה בלבד.</summary>
        public static bool Autostart(bool? on = null)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on == true) k.SetValue("FaksKol", "\"" + CurrentExe() + "\" --tray", RegistryValueKind.String);
                else if (on == false) k.DeleteValue("FaksKol", false);
                return !string.IsNullOrEmpty(k.GetValue("FaksKol") as string);
            }
        }

        /// <summary>הקובץ הועבר למקום אחר: מעדכנים את ההפעלה עם Windows למקום החדש.</summary>
        public static void FollowAutostart()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            {
                var command = k == null ? null : k.GetValue("FaksKol") as string;
                if (string.IsNullOrEmpty(command) || File.Exists(command.Split(new[] { '"' }, StringSplitOptions.RemoveEmptyEntries)[0])) return;
            }
            Autostart(true);
        }

        static string Folder(int csidl)
        {
            string test = Environment.GetEnvironmentVariable("KD_SHORTCUTS");      // לבדיקות: לא לגעת בשולחן העבודה
            if (!string.IsNullOrEmpty(test)) return test;
            return Environment.GetFolderPath(csidl == Desktop ? Environment.SpecialFolder.DesktopDirectory : Environment.SpecialFolder.Programs);
        }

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
    }
}
