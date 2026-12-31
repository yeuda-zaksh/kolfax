// פתרון תקלות: בודק את מה שידוע שמפריע, מתקן את מה שאפשר, ועל השאר מסביר בדיוק מה לעשות.
// הקובץ הזה לא נוגע בחלון.
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace FaksKol.App
{
    public static class Doctor
    {
        public class Problem
        {
            public string Key;
            public string Title;
            public string[] Steps;
            public string Fix = "";         // "" רק ידני, "user" מתקנים לבד, "admin" צריך אישור מנהל
            public string Page = "";        // עמוד ההגדרות שעוזר לתקן ידנית
            public string Target = "";
        }

        public class PhoneState
        {
            public bool Connected;
            public string Mode;
            public int Devices;
            public bool InCall;             // בזמן שיחה רק בודקים, לא נוגעים
            public bool SetupWaiting;       // חלון ההכנה פתוח, והוא ירשום את הרכיב בעצמו
            public bool AllowDeveloper;     // המשתמש אישר להפעיל מצב מפתח
        }

        public class RepairResult
        {
            public List<Problem> Fixed;
            public List<Problem> Left;
        }

        // קורא בלבד. מדפיס שורה אחת של JSON. מה שלא הצליח לקרוא נשאר null, ואז לא אומרים עליו כלום.
        const string ProbeScript = @"
$ErrorActionPreference = 'SilentlyContinue'
$r = [ordered]@{ services = @{}; radio = $null; adapters = $null; package = $null; phonelink = $null; privacy = $null; mic = $null }
foreach ($n in 'bthserv','BthAvctpSvc','BTAGService','PhoneSvc','Audiosrv','AudioEndpointBuilder','mpssvc') {
  $s = Get-Service -Name $n
  if ($s) { $r.services[$n] = @{ status = [string]$s.Status; start = [string]$s.StartType } }
}
try {
  $d = @(Get-PnpDevice -Class Bluetooth -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -match '^(USB|PCI|ACPI|UART|SDIO)\\' })
  $r.adapters = @($d | ForEach-Object { @{ name = $_.FriendlyName; id = $_.InstanceId; problem = [int]$_.Problem } })
} catch {}
try {
  Add-Type -AssemblyName System.Runtime.WindowsRuntime
  [void][Windows.Devices.Radios.Radio,Windows.System.Devices,ContentType=WindowsRuntime]
  $as = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
  $t = $as.MakeGenericMethod([System.Collections.Generic.IReadOnlyList[Windows.Devices.Radios.Radio]]).Invoke($null, @([Windows.Devices.Radios.Radio]::GetRadiosAsync()))
  if ($t.Wait(8000)) { $b = @($t.Result | Where-Object { $_.Kind -eq 'Bluetooth' }); if ($b) { $r.radio = [string]$b[0].State } else { $r.radio = 'None' } }
} catch {}
$r.package = [bool](Get-AppxPackage FaksKol.*)
$r.phonelink = [bool](Get-Process PhoneExperienceHost)
$key = 'Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\'
foreach ($p in @(@('privacy','phoneCall'), @('mic','microphone'))) {
  $v = @((Get-ItemProperty ""HKLM:\$key$($p[1])"").Value, (Get-ItemProperty ""HKCU:\$key$($p[1])"").Value, (Get-ItemProperty ""HKCU:\$key$($p[1])\NonPackaged"").Value)
  if ($p[0] -eq 'privacy') { $v = $v[0..1] }
  $r[$p[0]] = if ($v -contains 'Deny') { 'Deny' } else { 'Allow' }
}
$r | ConvertTo-Json -Compress -Depth 5
";

        const string RadioOnScript = @"
Add-Type -AssemblyName System.Runtime.WindowsRuntime
[void][Windows.Devices.Radios.Radio,Windows.System.Devices,ContentType=WindowsRuntime]
$as = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Wait-Op($op, $type) { $t = $as.MakeGenericMethod($type).Invoke($null, @($op)); if (-not $t.Wait(8000)) { exit 2 }; $t.Result }
foreach ($x in (Wait-Op ([Windows.Devices.Radios.Radio]::GetRadiosAsync()) ([System.Collections.Generic.IReadOnlyList[Windows.Devices.Radios.Radio]]))) {
  if ($x.Kind -eq 'Bluetooth') { [void](Wait-Op ($x.SetStateAsync('On')) ([Windows.Devices.Radios.RadioAccessStatus])) }
}
";

        class Service
        {
            public readonly string Name, Label;
            public readonly bool Running;       // אמור לרוץ תמיד; אחרת מספיק שאינו מושבת
            public Service(string name, string label, bool running) { Name = name; Label = label; Running = running; }
        }

        static readonly Service[] Services =
        {
            new Service("bthserv", "שירות התמיכה בבלוטוס", true),
            new Service("Audiosrv", "שמע של Windows", true),
            new Service("AudioEndpointBuilder", "בונה נקודות קצה של שמע של Windows", true),
            new Service("mpssvc", "חומת האש של Windows Defender", true),
            new Service("PhoneSvc", "שירות הטלפון", false),
            new Service("BthAvctpSvc", "שירות AVCTP", false),
            new Service("BTAGService", "שירות שער שמע של Bluetooth", false),
        };

        public static IEnumerable<string> ServiceNames { get { return Services.Select(s => s.Name); } }

        static int PowerShell(string script, out string output)
        {
            string error;
            int code = Proc.Run("powershell", 60, out output, out error, null, "-NoProfile", "-NonInteractive", "-Command",
                                "[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script);
            if (code == -1) Log.Warn("doctor powershell: {0}", error);
            return code;
        }

        [DllImport("winmm.dll")]
        static extern uint waveOutGetNumDevs();

        [DllImport("winmm.dll")]
        static extern uint waveInGetNumDevs();

        /// <summary>מה המצב במחשב, שורה לכל נתון, לדיווח על תקלה.</summary>
        public static string Facts()
        {
            return string.Join("\n", Probe().Select(f => f.Key + " = " + new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(f.Value)));
        }

        // מה המצב במחשב. לא משנה כלום
        static Dictionary<string, object> Probe()
        {
            string output;
            PowerShell(ProbeScript, out output);
            int start = output.IndexOf('{');
            var facts = start < 0 ? null : Json.ParseObject(output.Substring(start));
            if (facts == null)
            {
                Log.Warn("doctor probe: no facts");
                facts = new Dictionary<string, object>();
            }
            facts["old_windows"] = Setup.OldWindows();
            facts["call_bug"] = Setup.CallBug();
            facts["developer"] = Setup.DeveloperMode();
            try
            {
                facts["speakers"] = (int)waveOutGetNumDevs();
                facts["microphones"] = (int)waveInGetNumDevs();
            }
            catch (DllNotFoundException) { }        // Windows בלי רכיבי המדיה
            catch (EntryPointNotFoundException) { }
            return facts;
        }

        public static Problem Make(string key, string title, string[] steps, string fix = "", string page = "", string target = "")
        {
            return new Problem { Key = key, Title = title, Steps = steps, Fix = fix, Page = page, Target = target };
        }

        static Problem ServiceProblem(string name, string label)
        {
            return Make("service:" + name, "השירות \"" + label + "\" לא פועל", new[]
            {
                "לחץ על מקש Windows ועל R יחד.",
                "הקלד services.msc ולחץ Enter.",
                "מצא ברשימה את \"" + label + "\" (השם הפנימי: " + name + "), ולחץ עליו פעמיים.",
                "בשדה \"סוג הפעלה\" בחר \"אוטומטי\", ולחץ \"החל\".",
                "לחץ \"התחל\", ואז \"אישור\".",
                "הפעל מחדש את המחשב.",
                "אם הכפתורים אפורים: תוכנת אנטי-וירוס או מנהל המחשב חוסמים את השינוי. פנה למי שמנהל את המחשב."
            }, "admin", "services.msc", name);
        }

        static object Fact(IDictionary<string, object> m, string key)
        {
            object v;
            return m != null && m.TryGetValue(key, out v) ? v : null;
        }

        // רק ערך שנקרא בפועל; חסר אינו "כבוי"
        static bool IsFalse(IDictionary<string, object> m, string key) { object v = Fact(m, key); return v is bool && !(bool)v; }

        /// <summary>רשימת התקלות, לפי הסדר שבו כדאי לתקן. state: מה שהחלון יודע על הטלפון.</summary>
        public static List<Problem> Examine(IDictionary<string, object> facts, PhoneState state)
        {
            var found = new List<Problem>();

            if (Json.Bool(facts, "old_windows"))
            {
                found.Add(Make("old_windows", "גרסת Windows ישנה מדי", new[]
                {
                    "פקס-קול צריך Windows 11. ב-Windows 10 אין אפשרות לדבר דרך המחשב.",
                    "פתח את \"הגדרות\" ← \"Windows Update\" ובדוק אם מוצע שדרוג ל-Windows 11.",
                    "אם לא מוצע, צריך מחשב אחר."
                }, page: "ms-settings:windowsupdate"));
                return found;
            }
            if (Json.Str(facts, "call_bug").Length > 0)
                found.Add(Make("call_bug", "יש ב-Windows תקלה מוכרת בשיחות בלוטוס", new[]
                {
                    "פתח את \"הגדרות\" ← \"Windows Update\" ולחץ \"בדוק אם יש עדכונים\".",
                    "התקן את כל מה שמוצע.",
                    "אם לא מוצע: \"אפשרויות מתקדמות\" ← \"עדכונים אופציונליים\", וחפש את KB5143899 (או חדש ממנו).",
                    "הפעל מחדש את המחשב."
                }, page: "ms-settings:windowsupdate"));

            var services = Json.Obj(facts, "services");
            foreach (var service in Services)
            {
                var s = Json.Obj(services, service.Name);
                if (s != null && (Json.Str(s, "start") == "Disabled" || service.Running && Json.Str(s, "status") != "Running"))
                    found.Add(ServiceProblem(service.Name, service.Label));
            }

            var adapters = Fact(facts, "adapters") is IEnumerable ? Json.List(facts, "adapters").OfType<IDictionary<string, object>>().ToList() : null;
            string radio = Fact(facts, "radio") as string;
            var broken = (adapters ?? new List<IDictionary<string, object>>())
                .Where(a => Json.Str(a, "problem") != "" && Json.Str(a, "problem") != "0").ToList();
            if (adapters != null && adapters.Count == 0 && (radio == null || radio == "None"))
                found.Add(Make("no_adapter", "לא נמצא בלוטוס במחשב", new[]
                {
                    "אם זה מתאם בלוטוס USB: נתק אותו וחבר לשקע אחר, עדיף ישירות במחשב ולא במפצל.",
                    "אם זה מחשב נייד: בדוק שאין מתג או מקש (עם Fn) שמכבה את האלחוט, ושמצב טיסה כבוי.",
                    "פתח את \"מנהל ההתקנים\" (מקש Windows ← הקלד \"מנהל ההתקנים\"), ולחץ \"פעולה\" ← \"סרוק לאיתור שינויי חומרה\".",
                    "אם עדיין אין שם \"Bluetooth\": התקן את מנהל ההתקן מאתר יצרן המחשב, או קנה מתאם בלוטוס USB."
                }, page: "devmgmt.msc"));
            foreach (var a in broken)
            {
                string code = Json.Str(a, "problem"), name = Json.Str(a, "name");
                bool disabled = code == "22" || code == "CM_PROB_DISABLED";
                found.Add(Make("adapter", "מתאם הבלוטוס " + (disabled ? "מושבת" : "לא פועל כראוי") + ": " + name, new[]
                {
                    "פתח את \"מנהל ההתקנים\" (מקש Windows ← הקלד \"מנהל ההתקנים\").",
                    "פתח את \"Bluetooth\", ולחץ לחיצה ימנית על \"" + name + "\".",
                    disabled ? "בחר \"הפוך התקן לזמין\"." : "בחר \"הסר התקן\" (קוד התקלה: " + code + "), ואז הפעל מחדש את המחשב. Windows יתקין אותו שוב.",
                    "אם זה לא עוזר, התקן את מנהל ההתקן העדכני מאתר יצרן המחשב או המתאם."
                }, disabled ? "admin" : "", "devmgmt.msc", Json.Str(a, "id")));
            }
            if ((radio == "Off" || radio == "Disabled") && broken.Count == 0)
                found.Add(Make("radio", "הבלוטוס במחשב כבוי", new[]
                {
                    "פתח את \"הגדרות\" ← \"Bluetooth והתקנים\".",
                    "הפעל את המתג \"Bluetooth\" למעלה.",
                    "אם המתג אפור או חסר: בדוק שמצב טיסה כבוי."
                }, "user", "ms-settings:bluetooth"));

            if (IsFalse(facts, "developer"))
                found.Add(Make("developer", "\"מצב מפתח\" כבוי", new[]
                {
                    "לחץ \"פתח את ההגדרה\" (או \"הגדרות\" ← \"מערכת\" ← \"למפתחים\").",
                    "הפעל את המתג \"מצב מפתח\" ואשר את האזהרה.",
                    "חזור לכאן ולחץ \"בדוק שוב\".",
                    "שים לב: המתג מאפשר ל-Windows להתקין גם תוכנות לא חתומות."
                }, "admin", "ms-settings:developers"));
            else if (IsFalse(facts, "package"))
                found.Add(Make("package", "רכיב הקול לא רשום ב-Windows", new[]
                {
                    "סגור את פקס-קול דרך הסמל ליד השעון.",
                    "הפעל מחדש את המחשב ופתח שוב את פקס-קול.",
                    "אם זה חוזר: בדוק שהאנטי-וירוס לא מחק או חסם את HfpBridge.exe, והתקן מחדש את פקס-קול."
                }, "user"));

            if (Json.Str(facts, "privacy") == "Deny")
                found.Add(Make("privacy", "הגישה לשיחות טלפון חסומה בהגדרות הפרטיות", new[]
                {
                    "לחץ \"פתח את ההגדרה\" (או \"הגדרות\" ← \"פרטיות ואבטחה\" ← \"שיחות טלפון\").",
                    "הפעל את כל המתגים בעמוד.",
                    "חזור לכאן ולחץ \"בדוק שוב\"."
                }, page: "ms-settings:privacy-phonecalls"));
            if (Json.Str(facts, "mic") == "Deny")
                found.Add(Make("mic", "הגישה למיקרופון חסומה, ולכן לא ישמעו אותך", new[]
                {
                    "לחץ \"פתח את ההגדרה\" (או \"הגדרות\" ← \"פרטיות ואבטחה\" ← \"מיקרופון\").",
                    "הפעל את \"גישה למיקרופון\", את \"אפשר לאפליקציות לגשת למיקרופון\" ואת \"אפשר לאפליקציות שולחן עבודה לגשת\"."
                }, page: "ms-settings:privacy-microphone"));
            foreach (var d in new[] { new[] { "speakers", "רמקול", "רמקולים או אוזניות" }, new[] { "microphones", "מיקרופון", "מיקרופון או אוזניות עם מיקרופון" } })
                if (Fact(facts, d[0]) != null && Json.Int(facts, d[0], -1) == 0)
                    found.Add(Make(d[0], "Windows לא מוצא " + d[1], new[]
                    {
                        "חבר " + d[2] + ".",
                        "פתח את \"הגדרות\" ← \"מערכת\" ← \"צליל\" ובדוק שההתקן מופיע ונבחר.",
                        "אם הוא לא מופיע: \"מנהל ההתקנים\" ← \"בקרי שמע\" ← לחיצה ימנית ← \"הפוך התקן לזמין\", או התקן מנהל התקן מאתר היצרן."
                    }, page: "ms-settings:sound"));

            if (!state.Connected && Json.Bool(facts, "phonelink"))
                found.Add(Make("phonelink", "התוכנה \"קישור לטלפון\" של Windows פועלת, ויכולה לתפוס את הטלפון", new[]
                {
                    "פתח את \"קישור לטלפון\" ← \"הגדרות\" ונתק ממנה את הטלפון.",
                    "\"הגדרות\" ← \"אפליקציות\" ← \"אפליקציות הפעלה\", וכבה את \"קישור לטלפון\"."
                }, "user", "ms-settings:startupapps"));
            return found;
        }

        /// <summary>אחרי כל התיקונים והניסיון להתחבר: למה הטלפון עדיין לא מחובר. null אם הוא מחובר.</summary>
        public static Problem PhoneProblem(PhoneState state)
        {
            if (state.Connected)
            {
                if (state.Mode != "at") return null;
                return Make("dial_only", "מחובר לחיוג בלבד, והקול נשאר בטלפון", new[]
                {
                    "לחץ בלשונית \"טלפון\" על \"נתק\".",
                    "בחר שוב את הטלפון ברשימה.",
                    "אם זה לא עוזר, בצע את הצימוד מחדש לפי ההוראות של \"הטלפון לא מתחבר\"."
                });
            }
            string[] repair =
            {
                "בטלפון: נתק כל אוזניית בלוטוס ודיבורית של רכב.",
                "בטלפון: ברשימת הבלוטוס, מחק את המחשב.",
                "במחשב: \"הגדרות\" ← \"Bluetooth והתקנים\" ← שלוש הנקודות ליד הטלפון ← \"הסר התקן\".",
                "הפעל מחדש את המחשב (התחל ← הפעלה מחדש).",
                "כבה והדלק את הטלפון, והדלק בו את הבלוטוס.",
                "במחשב: \"הגדרות\" ← \"Bluetooth והתקנים\" ← \"הוסף התקן\" ← \"Bluetooth\", ובחר את הטלפון.",
                "בדוק שאותו מספר מופיע בשני המסכים, ואשר בטלפון כל בקשה, גם לאנשי קשר ולשיחות.",
                "פתח את פקס-קול ובחר את הטלפון ברשימה."
            };
            if (state.Devices == 0)
            {
                var steps = new List<string>
                {
                    "בטלפון: הדלק את הבלוטוס, והשאר את מסך הבלוטוס פתוח כדי שהטלפון יהיה גלוי.",
                    "קרב את הטלפון למחשב, עד מטר או שניים.",
                    repair[2]
                };
                steps.AddRange(repair.Skip(5));
                steps.Add("אם הטלפון מצומד ועדיין לא מופיע כאן: כנראה אין בו פרופיל דיבורית (Handsfree), ואז אי אפשר להשתמש בו.");
                return Make("no_phone", "לא נמצא טלפון מצומד למחשב", steps.ToArray(), page: "ms-settings:bluetooth");
            }
            var all = new List<string>
            {
                "ודא שהטלפון דלוק, קרוב, והבלוטוס בו פועל.",
                "בחר את הטלפון ברשימה בלשונית \"טלפון\" והמתן עד דקה.",
                "אם לא התחבר, צמד מחדש, לפי הסדר:"
            };
            all.AddRange(repair);
            all.Add("אם גם אז לא: בדוק שהטלפון משמיע שיחה באוזניית בלוטוס. אם גם שם אין קול, התקלה בטלפון.");
            return Make("no_connect", "הטלפון מצומד, אבל לא מתחבר לשיחות", all.ToArray(), page: "ms-settings:bluetooth");
        }

        // התיקונים שלא צריכים אישור מנהל
        static void UserFixes(IEnumerable<Problem> problems)
        {
            foreach (var p in problems)
            {
                if (p.Fix != "user") continue;
                try
                {
                    string output;
                    if (p.Key == "radio") Log.Info("doctor: radio on, exit={0}", PowerShell(RadioOnScript, out output));
                    else if (p.Key == "package")
                    {
                        Setup.Unpack();
                        Setup.Register();
                    }
                    else if (p.Key == "phonelink") Log.Info("doctor: close phone link, exit={0}", PowerShell("Stop-Process -Name PhoneExperienceHost -Force", out output));
                }
                catch (Win32Exception e) { Log.Warn("doctor {0}: {1}", p.Key, e.Message); }
                catch (IOException e) { Log.Warn("doctor {0}: {1}", p.Key, e.Message); }
                catch (InvalidOperationException e) { Log.Warn("doctor {0}: {1}", p.Key, e.Message); }
            }
        }

        /// <summary>פקודות התיקון שצריכות מנהל, או ריק. רק גרשיים בודדים, כדי שהשורה תעבור בשלמותה.</summary>
        public static string AdminScript(IEnumerable<Problem> problems)
        {
            var lines = new List<string>();
            foreach (var p in problems)
            {
                if (p.Fix != "admin") continue;
                var service = Services.FirstOrDefault(s => s.Name == p.Target);
                if (p.Key.StartsWith("service:", StringComparison.Ordinal) && service != null)
                {
                    string n = service.Name, start = service.Running && n != "bthserv" ? "auto" : "demand";
                    lines.Add("if ((Get-Service '" + n + "').StartType -eq 'Disabled' -or '" + start + "' -eq 'auto') { sc.exe config " + n
                              + " start= " + start + " }; Start-Service '" + n + "'");
                }
                else if (p.Key == "developer")
                    // reg.exe מוסיף ערך בלי לגעת בשאר. מדיניות של ארגון יכולה לחסום, ואז נשארות ההוראות הידניות
                    lines.Add(@"reg.exe add 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' /v AllowDevelopmentWithoutDevLicense /t REG_DWORD /d 1 /f /reg:64");
                else if (p.Key == "adapter" && p.Target.Length > 0)
                    lines.Add("Enable-PnpDevice -InstanceId '" + p.Target.Replace("'", "''") + "' -Confirm:$false");
            }
            return string.Join("; ", lines);
        }

        // מריץ עם חלון האישור של Windows. false כשלא אישרו
        static bool RunAsAdmin(string script)
        {
            var info = new ProcessStartInfo("powershell.exe", Proc.Args("-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", script))
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            try
            {
                using (var p = Process.Start(info))
                    if (p != null) p.WaitForExit(90000);
                return true;
            }
            catch (Win32Exception) { return false; }
        }

        static string Keys(IEnumerable<Problem> problems) { return "[" + string.Join(", ", problems.Select(p => p.Key)) + "]"; }

        /// <summary>בודק, מתקן ובודק שוב. מחזיר (מה תוקן, מה נשאר).
        /// confirm("phonelink"): שואלים את המשתמש לפני שסוגרים תוכנה אחרת.</summary>
        public static RepairResult Repair(PhoneState state, Action<string> say, Func<string, bool> confirm)
        {
            if (say == null) say = text => { };
            if (confirm == null) confirm = key => false;
            say("בודק את המחשב…");
            var before = Examine(Probe(), state);
            Log.Info("doctor: found {0}", Keys(before));
            if (state.InCall || !before.Any(p => p.Fix.Length > 0))
                return new RepairResult { Fixed = new List<Problem>(), Left = before };
            say("מתקן את מה שאפשר…");
            var skip = new HashSet<string> { "package" };
            if (before.Any(p => p.Key == "phonelink") && !confirm("phonelink")) skip.Add("phonelink");
            UserFixes(before.Where(p => !skip.Contains(p.Key)).ToList());
            string script = AdminScript(before.Where(p => p.Key != "developer" || state.AllowDeveloper));
            if (script.Length > 0)
            {
                say("אם Windows מבקש אישור לשינויים, לחץ \"כן\".");
                if (!RunAsAdmin(script)) Log.Info("doctor: admin was refused");
            }
            var late = before.Where(p => p.Key == "package").ToList();         // אחרי שהשירותים ומצב המפתח כבר פועלים
            if (!state.SetupWaiting && before.Any(p => p.Key == "developer") && Setup.DeveloperMode())
                late = new List<Problem> { Make("package", "", new string[0], "user") };
            UserFixes(late);
            say("בודק שוב…");
            var after = Examine(Probe(), state);
            if (state.SetupWaiting) after = after.Where(p => p.Key != "package").ToList();
            var done = before.Where(p => p.Fix.Length > 0 && p.Key != "phonelink" && !after.Any(a => a.Key == p.Key && a.Target == p.Target)).ToList();
            Log.Info("doctor: fixed {0}, left {1}", Keys(done), Keys(after));
            return new RepairResult { Fixed = done, Left = after };
        }

        /// <summary>הכול בטקסט, להעתקה ולשליחה למי שעוזר. notes: מה עוד נעשה במחשב.</summary>
        public static string Report(List<Problem> fixedOnes, List<Problem> problems, IEnumerable<string> notes)
        {
            var lines = new List<string> { "פתרון תקלות של פקס-קול", "" };
            if (notes != null) lines.AddRange(notes);
            lines.AddRange(fixedOnes.Select(p => "✔ תוקן: " + p.Title));
            if (problems.Count == 0) lines.Add("✔ לא נמצאה תקלה.");
            for (int i = 0; i < problems.Count; i++)
            {
                lines.Add("");
                lines.Add((i + 1) + ". " + problems[i].Title);
                lines.AddRange(problems[i].Steps.Select(s => "   - " + s));
            }
            return string.Join("\n", lines);
        }
    }
}
