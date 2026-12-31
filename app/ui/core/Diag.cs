// אבחון ליומן כשהקול לא עובר למחשב. רק קורא מידע, ולא משנה כלום.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace FaksKol.App
{
    public static class Diag
    {
        const string Events = "*[System[Provider[@Name='BTHUSB' or @Name='BTHPORT' or @Name='BthEnum' or @Name='BthMini' or @Name='BthHFEnum' or @Name='BthHFAud' or @Name='Microsoft-Windows-Kernel-Boot'] and TimeCreated[timediff(@SystemTime) <= 86400000]]]";

        [DllImport("kernel32.dll")]
        static extern ulong GetTickCount64();

        [DllImport("kernel32.dll")]
        static extern uint GetOEMCP();

        /// <summary>דקות מאז שהמחשב הופעל.</summary>
        public static long UptimeMinutes() { return (long)(GetTickCount64() / 60000); }

        // הכלים של Windows כותבים בקידוד OEM, ולא ב-UTF-8
        static string Run(string file, params string[] args)
        {
            var info = Proc.Hidden(file, args);
            info.RedirectStandardOutput = info.RedirectStandardError = true;
            try
            {
                info.StandardOutputEncoding = info.StandardErrorEncoding = Encoding.GetEncoding((int)GetOEMCP());
                using (var p = Process.Start(info))
                {
                    var text = new StringBuilder();
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (text) text.Append(e.Data).Append('\n'); };
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(20000))
                    {
                        p.Kill();
                        return "failed: timeout";
                    }
                    p.WaitForExit();
                    lock (text) return text.ToString();
                }
            }
            catch (Win32Exception e) { return "failed: " + e.Message; }
            catch (IOException e) { return "failed: " + e.Message; }
            catch (ArgumentException e) { return "failed: " + e.Message; }
            catch (NotSupportedException e) { return "failed: " + e.Message; }
            catch (InvalidOperationException e) { return "failed: " + e.Message; }
        }

        static string Get(string ev, string pattern)
        {
            var m = Regex.Match(ev, pattern);
            return m.Success ? m.Groups[1].Value : "";
        }

        public static void Report()
        {
            Log.Info("diag: pc up {0} minutes", UptimeMinutes());
            foreach (var line in Run("tasklist", "/fo", "csv", "/nh").Split('\n'))     // תוכנות אחרות שיכולות להחזיק את הטלפון
            {
                string name = line.Split(new[] { "\",\"" }, StringSplitOptions.None)[0].Trim().Trim('"');
                if (Regex.IsMatch(name, "phone|dialer|bluetooth|bthudtask|kosher|[א-ת]", RegexOptions.IgnoreCase))
                    Log.Info("diag process: {0}", name);
            }
            foreach (var kind in new[] { "Bluetooth", "MEDIA", "AudioEndpoint" })
            {
                string text = Run("pnputil", "/enum-devices", "/connected", "/class", kind);
                foreach (var block in Regex.Split(text, "\r?\n\r?\n").Skip(1))
                {
                    var rows = block.Split('\n').Where(x => x.Contains(":")).Select(x => x.Substring(x.IndexOf(':') + 1).Trim()).ToArray();
                    if (rows.Length > 5)                                           // שם, מצב ומספר תקלה, בלי תלות בשפת Windows
                        Log.Info("diag {0}: {1} | {2}", kind, rows[1], string.Join(" | ", rows.Skip(5)));
                }
            }
            foreach (var source in new[] { "System", "Microsoft-Windows-Bluetooth-Bthmini/Operational", "Microsoft-Windows-Bluetooth-Policy/Operational" })
            {
                string text = Run("wevtutil", "qe", source, "/q:" + (source == "System" ? Events : "*"), "/c:15", "/rd:true", "/f:xml");
                foreach (Match match in Regex.Matches(text, "<Event .*?</Event>", RegexOptions.Singleline))
                {
                    string ev = match.Value;
                    string data = string.Join(" ", Regex.Matches(ev, "<Data[^>]*>([^<]*)</Data>").Cast<Match>().Select(m => m.Groups[1].Value));
                    Log.Info("diag event: {0} {1} id={2} level={3} {4}", Get(ev, "SystemTime=['\"]([^'\"]+)"), Get(ev, "Provider Name=['\"]([^'\"]+)"),
                             Get(ev, @"<EventID[^>]*>(\d+)"), Get(ev, @"<Level>(\d+)"), data.Length > 200 ? data.Substring(0, 200) : data);
                }
            }
            Log.Info("diag: done");
        }
    }
}
