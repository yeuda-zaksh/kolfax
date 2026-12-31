// התקנה עצמית של רכיב הדיבורית: פורס אותו לתיקייה קבועה בכונן C ורושם אותו ב-Windows.
using System;
using System.IO;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FaksKol.App
{
    public static class Setup
    {
        static readonly string[] Files = { "HfpBridge.exe", "AppxManifest.xml", "logo.png" };

        const int CallsBuild = 20348;      // לפי התיעוד של מיקרוסופט, מכאן יש ב-Windows את החלק שמחייג, עונה ומעביר את הקול

        public const string OldWindowsText = "ב-Windows שבמחשב הזה חסר החלק שמחייג, עונה ומעביר את הקול, "
            + "ולכן אי אפשר לדבר בו דרך המחשב. כדי להשתמש בפקס-קול צריך Windows 11.";
        public const string Missing = "Windows.ApplicationModel.Calls";       // מופיע בשגיאה של Windows כשהחלק הזה חסר (דיווח של משתמש, 2026-12-25)

        public static void Unpack()
        {
            foreach (var f in Files) Assets.File_(f);
        }

        /// <summary>הדרך להפעיל את הרכיב כך ש-Windows יכיר בו כתוכנה מותקנת: דרך הכינוי שנוצר ברישום.</summary>
        public static string[] Command()
        {
            Unpack();
            string exe = Path.Combine(Assets.Folder, "HfpBridge.exe");
            const string name = "FaksKolBridge.exe";
            string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\" + name);
            if (File.Exists(alias)) return new[] { alias };
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                if (d.Length == 0) continue;
                try
                {
                    string p = Path.Combine(d, name);
                    if (File.Exists(p)) return new[] { p };
                }
                catch (ArgumentException) { }       // תו לא חוקי ב-PATH
            }
            return new[] { exe };
        }

        // תמיד מהתצוגה של 64 ביט. null כשאי אפשר לקרוא
        static object MachineValue(string key, string name)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = root.OpenSubKey(key))
                    return k == null ? null : k.GetValue(name);
            }
            catch (SecurityException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        const string Current = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

        // Environment.OSVersion משקר לתוכנה בלי manifest, לכן קוראים מהרישום. 0 כשלא ידוע
        static int Build()
        {
            int n;
            return int.TryParse(Convert.ToString(MachineValue(Current, "CurrentBuildNumber")), out n) ? n : 0;
        }

        public static bool DeveloperMode()
        {
            object v = MachineValue(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock", "AllowDevelopmentWithoutDevLicense");
            return v is int && (int)v == 1;
        }

        public static void OpenDeveloperSettings() { Proc.Open("ms-settings:developers"); }
        public static void OpenPhonePrivacy() { Proc.Open("ms-settings:privacy-phonecalls"); }
        public static void OpenWindowsUpdate() { Proc.Open("ms-settings:windowsupdate"); }

        public static bool OldWindows()
        {
            int build = Build();
            return build > 0 && build < CallsBuild;
        }

        /// <summary>מספר הגרסה של Windows, אם זו גרסה שמיקרוסופט קלקלה בה את שיחות הבלוטוס (KB5135566, תוקן ב-KB5143899). אחרת ריק.
        /// אותו טווח נמצא גם ב-HfpBridge.cs.</summary>
        public static string CallBug()
        {
            object v = MachineValue(Current, "UBR");
            if (!(v is int)) return "";
            int ubr = (int)v, build = Build();
            return (build == 26100 || build == 26200 || build == 26300) && ubr >= 10248 && ubr < 10253 ? build + "." + ubr : "";
        }

        /// <summary>הודעת השגיאה של Windows, במילים פשוטות. הנוסח המלא נשאר ביומן.</summary>
        public static string Explain(string err)
        {
            if (err.ToLowerInvariant().Contains("80073d0a"))
                return "שירות חומת האש של Windows כבוי במחשב הזה, ובלעדיו Windows לא רושם את הרכיב.\n\n"
                    + "מה עושים:\n"
                    + "1. פותחים בתפריט התחל את \"שירותים\" (services.msc).\n"
                    + "2. לחיצה כפולה על \"חומת האש של Windows Defender\".\n"
                    + "3. בסוג ההפעלה בוחרים \"אוטומטי\" ולוחצים אישור.\n"
                    + "4. מפעילים מחדש את המחשב ופותחים שוב את פקס-קול.\n\n"
                    + "אם אי אפשר לשנות את זה, כנראה תוכנה אחרת או הגדרה במחשב כיבתה את השירות.";
            var code = Regex.Match(err, "0x[0-9A-Fa-f]{8}");
            return "הפעל מחדש את המחשב ופתח שוב את פקס-קול.\nהפרטים המלאים נשמרו ביומן."
                + (code.Success ? "\n\nקוד השגיאה: " + code.Value : "");
        }

        static int PowerShell(string script, out string output, out string error)
        {
            return Proc.Run("powershell", 90, out output, out error, null, "-NoProfile", "-NonInteractive", "-Command", script);
        }

        /// <summary>מסיר מ-Windows את רכיב הדיבורית, בהסרת התוכנה.</summary>
        public static void Unregister()
        {
            string output, error;
            if (PowerShell("Get-AppxPackage FaksKol.* | Remove-AppxPackage; Get-AppxPackage KolFax.* | Remove-AppxPackage", out output, out error) == -1)
                Log.Warn("unregister: {0}", error);
        }

        /// <summary>מחזיר "" בהצלחה, אחרת את הודעת השגיאה של Windows.</summary>
        public static string Register()
        {
            // מסירים קודם כל רישום ישן או שבור, ואז רושמים נקי
            const string script = "[Console]::OutputEncoding=[Text.Encoding]::UTF8;"
                + "foreach($p in @(Get-AppxPackage FaksKol.*)+@(Get-AppxPackage KolFax.*)){"
                + "try{$p|Remove-AppxPackage -ErrorAction Stop; Write-Output ('removed '+$p.PackageFullName)}"
                + "catch{Write-Output ('remove failed: '+$_.Exception.Message)}};"
                + "try{Add-AppxPackage -Register (Join-Path $env:KD_DIR 'AppxManifest.xml') "
                + "-ForceTargetApplicationShutdown -ErrorAction Stop}"
                + "catch{Write-Output $_.Exception.Message; exit 1}";
            Environment.SetEnvironmentVariable("KD_DIR", Assets.Folder);      // דרך משתנה, כדי שתווים בנתיב לא ישברו את הפקודה
            string output, error;
            int code = PowerShell(script, out output, out error);
            Log.Info("register: exit={0} {1} {2}", code, output, error);
            if (code == 0) return "";
            return output.Length > 0 ? output : error.Length > 0 ? error : "שגיאה לא ידועה";
        }
    }
}
