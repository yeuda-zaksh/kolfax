// דיווח על תקלה. הדיווח ב-GitHub גלוי לכולם, ולכן מסתירים מהיומן כל מה שמזהה אדם.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FaksKol.App
{
    public static class Report
    {
        public const int Budget = 60000;        // תקלה ב-GitHub מקבלת עד 65,536 תווים
        const int Stamp = 24;      // אורך התאריך והשעה בתחילת שורה ביומן, ואותם לא מסתירים

        /// <summary>כל היומן, אחרי הסתרה.</summary>
        public static List<string> ReadLog(string path, IEnumerable<string> names)
        {
            var all = new List<string>();
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f, Encoding.UTF8))
                {
                    string line;
                    while ((line = r.ReadLine()) != null) all.Add(line);
                }
            }
            catch (IOException e) { return new List<string> { "(the log could not be read: " + e.GetType().Name + ")" }; }
            catch (UnauthorizedAccessException e) { return new List<string> { "(the log could not be read: " + e.GetType().Name + ")" }; }
            var known = names.Where(n => n != null && n.Trim().Length > 1).Distinct().OrderByDescending(n => n.Length).ToList();
            return all.Select(l => Scrub(l, known)).ToList();
        }

        public static string Clean(string text, IEnumerable<string> names)
        {
            var known = names.Where(n => n != null && n.Trim().Length > 1).Distinct().OrderByDescending(n => n.Length).ToList();
            return string.Join("\n", (text ?? "").Replace("\r", "").Split('\n').Select(l => Scrub(l, known)));
        }

        /// <summary>הדיווח: החלקים לפי הסדר, אחריהם כל השגיאות, ובכל המקום שנשאר סוף היומן.</summary>
        public static string Build(IEnumerable<KeyValuePair<string, string>> parts, IList<string> log, int budget = Budget)
        {
            var text = new StringBuilder();
            foreach (var p in parts)
                if (!string.IsNullOrEmpty(p.Value)) text.Append("=== ").Append(p.Key).Append(" ===\n").Append(Cut(p.Value.TrimEnd(), budget / 6)).Append("\n\n");
            var bad = log.Where(l => l.Contains("[ERROR]") || l.Contains("[WARNING]") || l.Contains("Traceback") || l.Contains("Exception")).ToList();
            if (bad.Count > 0) text.Append("=== errors and warnings ===\n").Append(Cut(string.Join("\n", bad), budget / 5)).Append("\n\n");
            return text.Append("=== log ===\n").Append(Cut(string.Join("\n", log), Math.Max(0, budget - text.Length - 20))).ToString();
        }

        // כשארוך מדי נשאר הסוף, משורה שלמה: שם מה שקרה לאחרונה
        static string Cut(string text, int max)
        {
            if (text.Length <= max) return text;
            int from = text.Length - max, next = text.IndexOf('\n', from);
            return "(…)\n" + text.Substring(next >= 0 ? next + 1 : from);
        }

        public static string Scrub(string line, IEnumerable<string> names)
        {
            string head = "";
            if (line.Length >= Stamp && Regex.IsMatch(line, @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d"))
            {
                head = line.Substring(0, Stamp);
                line = line.Substring(Stamp);
            }
            // שמות, מספרים ונתיבים שמגיעים מהרכיבים בתוך JSON
            // "name" של שלב טכני הוא לא שם של אדם, ובלעדיו אי אפשר לאבחן
            string keys = line.Contains("\"event\":\"step\"") || line.StartsWith("adapters = ") ? "number|path|data|file|text" : "name|number|path|data|file|text";
            line = Regex.Replace(line, @"([""'](?:" + keys + @")[""']\s*:\s*)([""'])(?:\\.|(?!\2).)*\2", "$1$2***$2");
            line = Regex.Replace(line, @"(>> (?:send|letter|dtmf|connect1?|park)\b).*", "$1 ***");
            line = Regex.Replace(line, @"(AT\+VTS=|\+CLIP:|\+CCWA:|\+CLCC:).*", "$1 ***");
            foreach (var n in names) line = line.Replace(n, "[שם]");
            line = Regex.Replace(line, @"[A-Za-z]:\\[^""'|<>]*", "[נתיב]");
            line = Regex.Replace(line, @"[\w.+-]+@[\w-]+\.[\w.]+", "[מייל]");
            line = Regex.Replace(line, @"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b|(?<![0-9A-Fa-f])[0-9A-Fa-f]{12}(?![0-9A-Fa-f])", "[כתובת]");
            line = Regex.Replace(line, @"(?<![\w.]|\d{4}-|\d{4}-\d\d-)(?!\d{4}-\d\d-\d\d)\+?\d(?:[\d \-]{3,}\d)(?![\w.])", "[מספר]");
            return head + line;
        }

        // קורא בלבד: החומרה, מנהלי ההתקנים של בלוטוס ושמע, ומה מותקן
        const string HardwareScript = @"
$ErrorActionPreference = 'SilentlyContinue'
$os = Get-CimInstance Win32_OperatingSystem
$pc = Get-CimInstance Win32_ComputerSystem
'windows: ' + $os.Caption + ' ' + $os.Version + ' ' + $os.OSArchitecture + ' language=' + $os.OSLanguage
'computer: ' + $pc.Manufacturer + ' ' + $pc.Model + ' ram=' + [math]::Round($pc.TotalPhysicalMemory / 1GB, 1) + 'GB free=' + [math]::Round($os.FreePhysicalMemory / 1MB, 1) + 'GB'
'cpu: ' + (Get-CimInstance Win32_Processor).Name
Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceClass -in 'BLUETOOTH','MEDIA' } | ForEach-Object { 'driver: ' + $_.DeviceName + ' | ' + $_.DriverVersion + ' | ' + $_.Manufacturer } | Sort-Object -Unique
foreach ($s in Get-CimInstance Win32_SoundDevice) { 'sound: ' + $s.Name + ' | ' + $s.Status }
foreach ($p in Get-AppxPackage FaksKol.*) { 'package: ' + $p.Version + ' ' + $p.Status }
'developer mode: ' + (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock').AllowDevelopmentWithoutDevLicense
foreach ($e in Get-WinEvent -FilterHashtable @{LogName='Application'; Id=1000,1026; StartTime=(Get-Date).AddDays(-7)} | Where-Object { $_.Message -match 'FaksKol|HfpBridge|Voice\.exe|Fax\.exe' } | Select-Object -First 5) { 'crash: ' + $e.TimeCreated.ToString('s') + ' ' + ($e.Message -replace '\s+', ' ').Substring(0, [math]::Min(600, ($e.Message -replace '\s+', ' ').Length)) }
";

        public static string Hardware()
        {
            string output, error;
            int code = Proc.Run("powershell", 40, out output, out error, null, "-NoProfile", "-NonInteractive", "-Command",
                                "[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + HardwareScript);
            return code == -1 ? "not collected: " + error : output;
        }

        /// <summary>כתובת לפתיחת תקלה חדשה. היומן לא נכנס לכתובת (היא קצרה), אלא מודבק מהלוח.</summary>
        public static string IssueUrl(string what, string system)
        {
            what = (what ?? "").Trim();
            if (what.Length > 800) what = what.Substring(0, 800);
            string title = what.Split('\n')[0].Trim();
            if (title.Length > 70) title = title.Substring(0, 70);
            string body = what + "\n\n" + system + "\n\nהדבק כאן את היומן (Ctrl+V):\n";
            return "https://github.com/" + Updater.Repo + "/issues/new?title=" + Uri.EscapeDataString(title) + "&body=" + Uri.EscapeDataString(body);
        }
    }
}
