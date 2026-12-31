// אנשי קשר ושיחות אחרונות, לכל טלפון בנפרד לפי כתובת הבלוטוס הקבועה שלו (לא לפי השם).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace FaksKol.App
{
    public class Contact
    {
        public string Name { get; set; }
        public string Number { get; set; }
        public string Source { get; set; }      // "general" / "added" / "phone"
        public string Id { get; set; }          // מקום ברשימה, או מפתח הטלפון
    }

    public class CallEntry
    {
        public string Number { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }        // MISSED / REJECTED / RECEIVED / DIALED / ""
        public string Time { get; set; }
        public int Secs { get; set; }
    }

    public class Person
    {
        public string Group { get; set; }
        public string Ring { get; set; }
        public string Record { get; set; }
    }

    public class Group
    {
        public string Name { get; set; }
        public string Ring { get; set; }
        public string Record { get; set; }
    }

    public class Suggestion
    {
        public string Name { get; set; }
        public string Number { get; set; }
    }

    public class VCard
    {
        public string Name { get; set; }
        public List<string> Numbers { get; set; }
        public string Kind { get; set; }
        public string Time { get; set; }
    }

    public static class Contacts
    {
        // שורה שמתחילה שדה חדש בכרטיס, ולא המשך של השורה הקודמת
        static readonly Regex Field = new Regex(@"^(BEGIN|END|VERSION|N|FN|TEL|URL|EMAIL|ADR|ORG|TITLE|NOTE|BDAY|PHOTO|REV|UID|X-[A-Z-]+)[;:]");
        static readonly Regex CallLine = new Regex(@"X-IRMC-CALL-DATETIME[;:=A-Z]*?(MISSED|RECEIVED|DIALED)[^:\n]*:?([\dTZ:-]*)");
        static readonly string[] Kinds = { "MISSED", "RECEIVED", "DIALED" };

        /// <summary>צורה אחידה להשוואה: +972-50-123 = 050123. מה שאחרי השהיה (שלוחה, קוד) לא משתתף.</summary>
        public static string Norm(string number)
        {
            string n = Clean(number);
            int pause = n.IndexOf(',');
            if (pause >= 0) n = n.Substring(0, pause);
            n = n.Replace("+", "");
            return Regex.Replace(n, @"^(00)?972(?=\d{8,9}$)", "0");
        }

        /// <summary>רק מה שמחייגים: ספרות, + * #, ופסיק לכל השהיה (P, W, פסיק או נקודה-פסיק בין ספרות).</summary>
        public static string Clean(string number)
        {
            string n = Regex.Replace(number ?? "", @"\p{L}*[\p{L}-[pPwW]]\p{L}*", "");
            n = Regex.Replace(n, @"[^\d+*#pPwW,;]", "");
            return Regex.Replace(n, @"[pPwW;]", ",").Trim(',');
        }

        // כולל מה שאחרי ההשהיה: שתי שלוחות באותו מרכזיה הן שני מספרים
        static string Full(string number)
        {
            string n = Clean(number);
            int pause = n.IndexOf(',');
            return pause < 0 ? Norm(n) : Norm(n) + n.Substring(pause);
        }

        internal static string RowKey(string number) { return Full(number); }

        // יש טלפון שמערבב בשם שאריות של שדות אחרים: 'TEL CELL:0501234567', או 'URL CHARSET=UTF' ואחריו השם.
        internal static string FixName(string name, List<string> numbers)
        {
            var m = Regex.Match(name, @"^TEL[ ;](?:CELL|HOME|WORK|VOICE|PREF)[^:]*:\s*([\d+*#-]*)$");
            if (m.Success)
            {
                if (m.Groups[1].Value.Length > 0 && numbers.Count == 0)
                    numbers.Add(Regex.Replace(m.Groups[1].Value, @"[^\d+*#]", ""));
                return "";
            }
            return Regex.IsMatch(name, "^URL(?![a-z])") ? Regex.Replace(name, "^URL[ -~]*", "").Trim() : name;
        }

        /// <summary>המבנה של כמה כרטיסים ליומן, בלי שמות ומספרים, כדי להבין טלפון שכותב אחרת.</summary>
        public static string Outline(byte[] raw, int cards = 2)
        {
            string text = Encoding.UTF8.GetString(raw).Replace("\r", "\\r");
            var parts = Regex.Matches(text, "BEGIN:VCARD.*?END:VCARD", RegexOptions.Singleline).Cast<Match>().Select(m => m.Value).ToList();
            var odd = parts.Where(p => !Regex.IsMatch(p, "^X-IRMC-CALL-DATETIME", RegexOptions.Multiline)).ToList();
            Func<string, string> hide = line =>
            {
                if (line.StartsWith("X-IRMC", StringComparison.Ordinal)) return line;
                line = Regex.Replace(line, "=[0-9A-F]{2}", "=XX");
                line = Regex.Replace(line, @"\d", "9");
                return Regex.Replace(line, @"[\w-[\d_A-Z\p{M}\p{Pc}]]|[א-ת]", "x");
            };
            return string.Join(" || ", parts.Take(cards).Concat(odd.Take(cards))
                .Select(p => string.Join(" | ", p.Split('\n').Select(hide))));
        }

        // UTF-8, ואם זה קובץ בקידוד אחר אז cp1255. תו פגום בודד בתוך טקסט UTF-8 לא משנה את הקידוד.
        static string Decode(byte[] data)
        {
            string text = new UTF8Encoding(false, false).GetString(data);
            int bad = 0, high = 0;
            foreach (char c in text)
            {
                if (c == '\ufffd') bad++;
                if (c > '\x7f' && !char.IsLowSurrogate(c)) high++;
            }
            if (bad > 0 && high - bad < bad)
                return Encoding.GetEncoding(1255, EncoderFallback.ReplacementFallback, new DecoderReplacementFallback("\ufffd")).GetString(data);
            return text;
        }

        static int Hex(byte b)
        {
            if (b >= '0' && b <= '9') return b - '0';
            if (b >= 'A' && b <= 'F') return b - 'A' + 10;
            if (b >= 'a' && b <= 'f') return b - 'a' + 10;
            return -1;
        }

        // כמו quopri.decodestring
        static byte[] QuotedPrintable(byte[] data)
        {
            var o = new MemoryStream();
            int i = 0, n = data.Length;
            while (i < n)
            {
                if (data[i] != '=') { o.WriteByte(data[i++]); continue; }
                if (++i >= n) break;
                if (data[i] == '\n' || data[i] == '\r')
                {
                    while (i < n && data[i] != '\n') i++;
                    if (i < n) i++;
                }
                else if (data[i] == '=') { o.WriteByte((byte)'='); i++; }
                else if (i + 1 < n && Hex(data[i]) >= 0 && Hex(data[i + 1]) >= 0)
                {
                    o.WriteByte((byte)(Hex(data[i]) * 16 + Hex(data[i + 1])));
                    i += 2;
                }
                else o.WriteByte((byte)'=');
            }
            return o.ToArray();
        }

        static string DecodeAs(byte[] data, string charset)
        {
            if (charset == "UTF-8" || charset == "UTF8") return Decode(data);
            try
            {
                int page;
                Encoding e = charset.StartsWith("CP", StringComparison.Ordinal) && int.TryParse(charset.Substring(2), out page)
                    ? Encoding.GetEncoding(page) : Encoding.GetEncoding(charset);
                return e.GetString(data);
            }
            catch (ArgumentException) { return Decode(data); }
            catch (NotSupportedException) { return Decode(data); }
        }

        class Card
        {
            public string Fn = "", N = "", Kind = "", Time = "";
            public List<string> Numbers = new List<string>();
            public StringBuilder Raw = new StringBuilder();
        }

        /// <summary>מחזיר רשימת כרטיסים.</summary>
        public static List<VCard> ParseVCards(byte[] raw) { return ParseText(Decode(raw ?? new byte[0])); }

        public static List<VCard> ParseText(string text)
        {
            text = text.Replace("\ufeff", "");      // סימן BOM בתחילת קובץ (גם באמצע, בקבצים שחוברו) מסתיר את BEGIN
            text = text.Replace("\r\n", "\n").Replace("\r", "\n");
            var lines = new List<StringBuilder>();
            foreach (string ln in text.Split('\n'))
            {
                bool qp = false;
                if (lines.Count > 0)
                {
                    var last = lines[lines.Count - 1];
                    if (last.Length > 0 && last[last.Length - 1] == '=')
                        qp = last.ToString().Split(':')[0].ToUpperInvariant().Contains("QUOTED-PRINTABLE");
                }
                if (qp && !Field.IsMatch(ln))       // יש טלפון שמשאיר = בסוף גם כשהשורה הבאה היא שדה חדש
                {
                    var last = lines[lines.Count - 1];
                    last.Length--;
                    last.Append(ln);
                }
                else if (ln.Length > 0 && (ln[0] == ' ' || ln[0] == '\t') && lines.Count > 0)
                    lines[lines.Count - 1].Append(ln, 1, ln.Length - 1);
                else lines.Add(new StringBuilder(ln));
            }
            var cards = new List<VCard>();
            Card card = null;
            foreach (var line in lines)
            {
                string ln = line.ToString();
                int colon = ln.IndexOf(':');
                if (colon < 0) continue;
                string val = ln.Substring(colon + 1);
                string[] parameters = ln.Substring(0, colon).ToUpperInvariant().Split(';');
                string key = parameters[0].Split('.').Last().Trim();
                if (key == "BEGIN") { card = new Card(); continue; }
                if (card == null) continue;
                card.Raw.Append(ln).Append('\n');
                if (parameters.Any(p => p.Contains("QUOTED-PRINTABLE")))
                {
                    string cs = parameters.Where(p => p.StartsWith("CHARSET=", StringComparison.Ordinal)).Select(p => p.Substring(8)).FirstOrDefault() ?? "UTF-8";
                    val = DecodeAs(QuotedPrintable(Encoding.UTF8.GetBytes(val)), cs);
                }
                val = val.Trim();
                if (key == "FN") card.Fn = val.Replace("\\,", ",").Replace("\\;", ";");
                else if (key == "N")
                {
                    var p = Regex.Split(val, @"(?<!\\);").Select(x => x.Trim().Replace("\\,", ",")).ToList();
                    p.Add(""); p.Add("");
                    card.N = string.Join(" ", new[] { p[1], p[2], p[0] }.Where(x => x.Length > 0));
                }
                else if (key == "TEL" && val.Length > 0) card.Numbers.Add(Clean(val));
                else if (key == "X-IRMC-CALL-DATETIME")
                {
                    card.Kind = Kinds.FirstOrDefault(k => parameters.Any(p => p.Contains(k))) ?? "";
                    card.Time = val;
                }
                else if (key == "END")
                {
                    var numbers = card.Numbers.Where(x => x.Length > 0).ToList();
                    string name = FixName(card.Fn, numbers);
                    if (name.Length == 0) name = FixName(card.N, numbers);
                    if (card.Kind.Length == 0)          // השורה של סוג השיחה נבלעה בשורה אחרת
                    {
                        var m = CallLine.Match(card.Raw.ToString());
                        if (m.Success)
                        {
                            card.Kind = m.Groups[1].Value;
                            if (card.Time.Length == 0) card.Time = m.Groups[2].Value;
                        }
                    }
                    cards.Add(new VCard { Name = name, Numbers = numbers, Kind = card.Kind, Time = card.Time });
                    card = null;
                }
            }
            return cards;
        }

        // ── הצעות בזמן שמקלידים בשדה החיוג ──
        public static bool IsName(string text)
        {
            text = text ?? "";
            return text.Any(char.IsLetter) && !Regex.IsMatch(text, @"^[\d+*#\s\-().]*\d\s*[pPwW][\d*#pPwW,;\s\-]*$");
        }

        /// <summary>הקרובים ביותר קודם. לפי ספרות מחפשים משתי ספרות ומעלה.</summary>
        public static List<Suggestion> Matches(string text, List<Contact> contacts, List<CallEntry> calls)
        {
            var words = (text ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            text = string.Join(" ", words).ToLowerInvariant();
            var found = new List<KeyValuePair<int, Suggestion>>();
            var seen = new HashSet<string>();
            Action<int, string, string> add = (rank, name, number) =>
            {
                string key = Full(number);
                if (key.Length > 0 && seen.Add(name + "\u0001" + key))
                    found.Add(new KeyValuePair<int, Suggestion>(rank, new Suggestion { Name = name, Number = number }));
            };
            contacts = contacts ?? new List<Contact>();
            if (IsName(text))
            {
                var typed = text.Split(' ');
                foreach (var c in contacts)
                {
                    string name = c.Name.ToLowerInvariant();
                    if (!typed.All(w => name.Contains(w))) continue;
                    var parts = Regex.Split(name, @"[\s\-""'()]+");
                    Func<string, bool> starts = w => parts.Any(p => p.StartsWith(w, StringComparison.Ordinal));
                    if (typed.Any(w => w.Length == 1 && !starts(w))) continue;      // אות אחת היא התחלה של מילה, למשל "כהן י"
                    add(name.StartsWith(text, StringComparison.Ordinal) ? 0 : typed.All(starts) ? 1 : 2, c.Name, c.Number);
                }
            }
            else
            {
                string q = Norm(Regex.Replace(text, @"^(\+|00)972[\s-]*0?", "0"));
                if (q.Length < 2) return new List<Suggestion>();
                var known = new HashSet<string>();
                foreach (var c in contacts)
                {
                    string n = Norm(c.Number);
                    known.Add(n);
                    bool start = n.StartsWith(q, StringComparison.Ordinal);
                    if (start || q.Length >= 3 && n.Contains(q)) add(start ? 0 : 2, c.Name, c.Number);
                }
                foreach (var c in calls ?? new List<CallEntry>())       // מספרים בלי שם, מהשיחות האחרונות
                {
                    string n = Norm(c.Number);
                    if (!known.Contains(n) && n.StartsWith(q, StringComparison.Ordinal)) add(1, "", c.Number);
                }
            }
            return found.OrderBy(f => f.Key).Select(f => f.Value).ToList();         // OrderBy שומר על הסדר בתוך אותה דרגה
        }
    }

    public class ContactBook
    {
        const int Keep = 500;                   // כמה שיחות אחרונות נשמרות לכל טלפון
        const string General = "general";       // נוספו כשאף טלפון לא היה מחובר; מופיעים בכל הטלפונים
        const string TimeFormat = "yyyyMMdd'T'HHmmss";

        readonly string _path;
        Map _data;
        bool _unread;
        // טלפון -> (מספר -> שם, 9 ספרות אחרונות -> שם)
        readonly Dictionary<string, KeyValuePair<Dictionary<string, string>, Dictionary<string, string>>> _index =
            new Dictionary<string, KeyValuePair<Dictionary<string, string>, Dictionary<string, string>>>();

        public bool Unsaved { get; private set; }       // הכונן מנותק, והשמירה מחכה שהוא יחזור

        public ContactBook(string path)
        {
            _path = path;
            _data = Empty();
            _unread = !Load();          // הקובץ לא נקרא: לא שומרים מעליו עד שקריאה תצליח
            Unsaved = _unread;          // כך התוכנה הראשית ממשיכה לנסות
        }

        static Map Empty()
        {
            return new Map
            {
                { "version", 2 }, { General, new List<object>() }, { "phones", new Map() },
                { "groups", new Map() },    // שם -> {"ring", "record"}
                { "people", new Map() }     // מספר -> {"group", "ring", "record"}. לפי מספר, כדי שקריאה חוזרת מהטלפון לא תמחק
            };
        }

        // ── כלי עזר ל-JSON ──
        static object Editable(object v)
        {
            var m = v as Map;
            if (m != null)
            {
                var copy = new Map();
                foreach (var p in m) copy[p.Key] = Editable(p.Value);
                return copy;
            }
            var list = v as IEnumerable;
            if (list != null && !(v is string)) return list.Cast<object>().Select(Editable).ToList();
            return v;
        }

        static Map MapOf(Map m, string key)
        {
            object v;
            var found = m.TryGetValue(key, out v) ? v as Map : null;
            if (found == null) m[key] = found = new Map();
            return found;
        }

        static List<object> ListOf(Map m, string key)
        {
            object v;
            var found = m.TryGetValue(key, out v) ? v as List<object> : null;
            if (found == null) m[key] = found = new List<object>();
            return found;
        }

        static string S(Map m, string key) { return Json.Str(m, key); }

        static IEnumerable<Map> Maps(List<object> list) { return list.OfType<Map>(); }

        // מחיקה שלא משנה את הסדר של השאר (Dictionary ממלא חורים בהוספה הבאה)
        static void Drop(Map m, string key)
        {
            if (!m.ContainsKey(key)) return;
            var rest = m.Where(p => p.Key != key).ToList();
            m.Clear();
            foreach (var p in rest) m.Add(p.Key, p.Value);
        }

        static bool Same(object a, object b)
        {
            var x = a as Map;
            var y = b as Map;
            if (x == null || y == null) return Equals(a, b);
            object v;
            return x.Count == y.Count && x.All(p => y.TryGetValue(p.Key, out v) && Same(p.Value, v));
        }

        // ── זמנים ──
        static bool Time(string text, out DateTime at)
        {
            return DateTime.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out at);
        }

        // מרחק בשניות בין שני זמנים
        static double Apart(string a, string b)
        {
            DateTime x, y;
            return Time(a, out x) && Time(b, out y) ? Math.Abs((x - y).TotalSeconds) : double.PositiveInfinity;
        }

        // צורה אחידה: 20261223T101500, או ריק כשאין זמן אמיתי (למשל שעון שהתאפס)
        static string CleanTime(string t)
        {
            var m = Regex.Match(t, @"^(\d{4})\D?(\d\d)\D?(\d\d)\D*(\d\d)\D?(\d\d)\D?(\d\d)?");
            if (!m.Success || string.CompareOrdinal(m.Groups[1].Value, "2005") < 0) return "";
            t = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + "T" + m.Groups[4].Value + m.Groups[5].Value
                + (m.Groups[6].Success ? m.Groups[6].Value : "00");
            DateTime at;
            return Time(t, out at) ? t : "";
        }

        static string Late() { return DateTime.Now.AddDays(2).ToString(TimeFormat, CultureInfo.InvariantCulture); }

        static bool After(string a, string b) { return string.CompareOrdinal(a, b) > 0; }

        // יש טלפון ששולח תאריכים מומצאים: שנת 2049, או קפיצה קבועה בין שיחה לשיחה.
        // מוחקים אותם, ואז הסדר נשאר כמו שהטלפון שלח: מהחדשה לישנה.
        static void DropFakeTimes(List<Map> calls)
        {
            string late = Late();
            var times = calls.Select(c => S(c, "time")).Where(t => t.Length > 0).ToList();
            var at = new List<DateTime>();
            foreach (var t in times)
            {
                DateTime d;
                if (Time(t, out d)) at.Add(d);
            }
            var steps = new List<TimeSpan>();
            for (int i = 1; i < at.Count; i++) steps.Add(at[i] - at[i - 1]);
            int same = steps.Where(s => s != TimeSpan.Zero).GroupBy(s => s).Select(g => g.Count()).DefaultIfEmpty(0).Max();
            bool fake = times.Count(t => After(t, late)) * 2 > times.Count || steps.Count >= 5 && same * 2 > steps.Count;
            foreach (var c in calls)
                if (fake || After(S(c, "time"), late)) c["time"] = "";
        }

        // ── מיזוג רשימות שיחות ──
        // הטלפון לא מבדיל בין שיחה שנדחתה לשיחה שלא נענתה, ולכן בהתאמה הן אותה שיחה
        static string SameKind(string kind) { return kind == "REJECTED" ? "MISSED" : kind; }

        static string CallKey(Map c)
        {
            string n = Contacts.Norm(S(c, "number"));
            return SameKind(S(c, "kind")) + "\u0001" + (n.Length > 0 ? n : S(c, "name"));
        }

        // כמו SequenceMatcher(None, a, b, autojunk=False).get_matching_blocks()
        internal static List<int[]> MatchingBlocks(List<string> a, List<string> b)
        {
            var b2j = new Dictionary<string, List<int>>();
            for (int j = 0; j < b.Count; j++)
            {
                List<int> at;
                if (!b2j.TryGetValue(b[j], out at)) b2j[b[j]] = at = new List<int>();
                at.Add(j);
            }
            var queue = new Stack<int[]>();
            queue.Push(new[] { 0, a.Count, 0, b.Count });
            var blocks = new List<int[]>();
            while (queue.Count > 0)
            {
                var q = queue.Pop();
                int alo = q[0], ahi = q[1], blo = q[2], bhi = q[3];
                int besti = alo, bestj = blo, size = 0;
                var j2len = new Dictionary<int, int>();
                for (int i = alo; i < ahi; i++)
                {
                    var next = new Dictionary<int, int>();
                    List<int> at;
                    if (b2j.TryGetValue(a[i], out at))
                        foreach (int j in at)
                        {
                            if (j < blo) continue;
                            if (j >= bhi) break;
                            int k;
                            j2len.TryGetValue(j - 1, out k);
                            next[j] = ++k;
                            if (k > size) { besti = i - k + 1; bestj = j - k + 1; size = k; }
                        }
                    j2len = next;
                }
                if (size == 0) continue;
                blocks.Add(new[] { besti, bestj, size });
                if (alo < besti && blo < bestj) queue.Push(new[] { alo, besti, blo, bestj });
                if (besti + size < ahi && bestj + size < bhi) queue.Push(new[] { besti + size, ahi, bestj + size, bhi });
            }
            blocks.Sort((x, y) => x[0] != y[0] ? x[0] - y[0] : x[1] - y[1]);
            var joined = new List<int[]>();
            int i1 = 0, j1 = 0, k1 = 0;
            foreach (var m in blocks)
            {
                if (i1 + k1 == m[0] && j1 + k1 == m[1]) { k1 += m[2]; continue; }
                if (k1 > 0) joined.Add(new[] { i1, j1, k1 });
                i1 = m[0]; j1 = m[1]; k1 = m[2];
            }
            if (k1 > 0) joined.Add(new[] { i1, j1, k1 });
            joined.Add(new[] { a.Count, b.Count, 0 });
            return joined;
        }

        // לטלפון שלא מוסר זמנים: הסדר הוא של הטלפון, והזמן והמשך של שיחות שעברו במחשב נלקחים ממה שנרשם כאן
        static List<Map> WithHistory(List<Map> calls, List<Map> old)
        {
            var newKeys = calls.Select(CallKey).ToList();
            var oldKeys = old.Select(CallKey).ToList();
            var count = newKeys.GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
            var merged = new List<Map>();
            int i = 0, j = 0;
            foreach (var block in MatchingBlocks(oldKeys, newKeys))
            {
                int a = block[0], b = block[1], size = block[2];
                for (int x = j; x < b; x++) merged.Add(calls[x]);
                for (int x = i; x < a; x++)
                    if (S(old[x], "time").Length > 0 || !count.ContainsKey(oldKeys[x])) merged.Add(old[x]);
                for (int x = 0; x < size; x++)
                {
                    var c = new Map(calls[b + x]);
                    var o = old[a + x];
                    if (S(o, "time").Length > 0) c["time"] = o["time"];
                    if (S(o, "kind") == "REJECTED") c["kind"] = o["kind"];
                    if (Json.Int(o, "secs") != 0) c["secs"] = o["secs"];
                    merged.Add(c);
                }
                i = a + size;
                j = b + size;
            }
            var done = new List<Map>();
            var timed = new HashSet<string>();
            foreach (var c in merged)       // אותה שיחה פעמיים, פעם מהטלפון ופעם ממה שנרשם כאן
            {
                string key = CallKey(c);
                int n;
                if (S(c, "time").Length > 0) timed.Add(key);
                else if (timed.Contains(key) && count.TryGetValue(key, out n) && n == 1) continue;
                done.Add(c);
            }
            return done;
        }

        // מהחדשה לישנה, כמו במסך הטלפון. שיחה בלי זמן נשארת צמודה לזו שלפניה ברשימה של הטלפון.
        static List<Map> NewestFirst(List<Map> calls)
        {
            var times = calls.Select(c => S(c, "time")).Where(t => t.Length > 0).ToList();
            int rising = 0;
            for (int i = 1; i < times.Count; i++) if (After(times[i], times[i - 1])) rising++;
            if (rising * 2 > times.Count) calls = Enumerable.Reverse(calls).ToList();     // הטלפון שלח מהישנה לחדשה
            string last = "99991231T235959";
            var keyed = new List<KeyValuePair<string, Map>>();
            foreach (var c in calls)
            {
                string t = S(c, "time");
                if (t.Length > 0) last = t;
                keyed.Add(new KeyValuePair<string, Map>(last, c));
            }
            return keyed.OrderByDescending(k => k.Key, StringComparer.Ordinal).Select(k => k.Value).ToList();
        }

        // ── קריאה ושמירה ──

        // קורא את הקובץ לתוך _data. false כשאי אפשר לקרוא אותו כרגע.
        bool Load()
        {
            object d;
            try
            {
                string text = File.ReadAllText(_path, new UTF8Encoding(false, true));
                d = Json.Parse(text);
                if (d == null) throw new ArgumentException("empty file");
            }
            catch (FileNotFoundException)       // כשכל התיקייה איננה, הכונן מנותק ולא ידוע אם יש קובץ
            {
                return Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(_path)));
            }
            catch (ArgumentException) { return SetAside(); }
            catch (InvalidOperationException) { return SetAside(); }
            catch (IOException e) { return NotRead(e); }            // תקלה זמנית (נעול, כונן מנותק): הקובץ כנראה תקין
            catch (UnauthorizedAccessException e) { return NotRead(e); }

            d = Editable(d);
            var list = d as List<object>;
            var map = d as Map;
            if (list != null)                   // הפורמט הישן
                _data[General] = Maps(list).Select(c => (object)new Map { { "name", S(c, "name") }, { "number", S(c, "number") } }).ToList();
            else if (map != null)
            {
                foreach (var p in map) _data[p.Key] = p.Value;
                ListOf(_data, General);
                MapOf(_data, "groups");
                MapOf(_data, "people");
                string late = Late();
                foreach (var p in MapOf(_data, "phones").Values.OfType<Map>())      // עד 1.6 תאריכים מומצאים נשמרו, והרשימה יצאה הפוכה
                {
                    var calls = Maps(ListOf(p, "calls")).ToList();
                    foreach (var c in calls)                                        // וגם מספרים נשמרו בתוך השם
                    {
                        var numbers = new List<string>();
                        if (S(c, "number").Length > 0) numbers.Add(S(c, "number"));
                        c["name"] = Contacts.FixName(S(c, "name"), numbers);
                        c["number"] = numbers.Count > 0 ? numbers[0] : "";
                    }
                    var fake = calls.Where(c => After(S(c, "time"), late)).OrderBy(c => S(c, "time"), StringComparer.Ordinal).ToList();
                    if (fake.Count > 0)
                        p["calls"] = calls.Where(c => !After(S(c, "time"), late)).Concat(fake.Select(c =>
                        {
                            var copy = new Map(c);
                            copy["time"] = "";
                            return copy;
                        })).Cast<object>().ToList();
                }
            }
            return true;
        }

        bool SetAside()         // קובץ פגום: שומרים אותו בצד ולא דורסים
        {
            try
            {
                if (File.Exists(_path + ".bad")) File.Delete(_path + ".bad");
                File.Move(_path, _path + ".bad");
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            return true;
        }

        bool NotRead(Exception e)
        {
            if (!Unsaved) Log.Warn("contacts were not read: {0}", e.Message);
            return false;
        }

        // קריאה חוזרת של קובץ שלא נקרא, בצירוף מה שהצטבר בינתיים בזיכרון
        bool Reread()
        {
            var mine = _data;
            _data = Empty();
            if (!Load())
            {
                _data = mine;
                return false;
            }
            _unread = false;
            var general = ListOf(_data, General);
            general.AddRange(ListOf(mine, General).Where(c => !general.Any(x => Same(x, c))).ToList());
            foreach (var p in MapOf(mine, "groups")) MapOf(_data, "groups")[p.Key] = p.Value;
            foreach (var p in MapOf(mine, "people")) MapOf(_data, "people")[p.Key] = p.Value;
            foreach (var pair in MapOf(mine, "phones"))
            {
                var m = pair.Value as Map;
                if (m == null) continue;
                var p = PhoneData(pair.Key);
                if (S(m, "name").Length > 0) p["name"] = S(m, "name");
                if (ListOf(m, "phone").Count > 0) p["phone"] = m["phone"];
                var added = ListOf(p, "added");
                added.AddRange(ListOf(m, "added").Where(c => !added.Any(x => Same(x, c))).ToList());
                foreach (var e in MapOf(m, "edits")) MapOf(p, "edits")[e.Key] = e.Value;
                ListOf(p, "gone").AddRange(ListOf(m, "gone"));
                if (S(m, "cleared").Length > 0) p["cleared"] = m["cleared"];
                var have = Maps(ListOf(p, "calls")).ToList();
                Func<Map, string> id = c => S(c, "kind") + "\u0001" + Contacts.Norm(S(c, "number")) + "\u0001" + S(c, "time");
                var seen = new HashSet<string>(have.Select(id));
                var fresh = Maps(ListOf(m, "calls")).Where(c => !seen.Contains(id(c))).ToList();
                if (fresh.Count > 0)
                    p["calls"] = NewestFirst(fresh.Concat(have).ToList()).Take(Keep).Cast<object>().ToList();
            }
            return true;
        }

        public void Save()
        {
            _index.Clear();
            if (_unread && !Reread())
            {
                Unsaved = true;
                return;
            }
            try
            {
                Json.Save(_path, _data);
                Unsaved = false;
            }
            catch (IOException e) { NotSaved(e); }              // שמירה שנכשלה לא עוצרת באמצע את סיום השיחה
            catch (UnauthorizedAccessException e) { NotSaved(e); }
        }

        void NotSaved(Exception e)
        {
            if (!Unsaved) Log.Warn("contacts were not saved: {0}", e.Message);
            Unsaved = true;
        }

        // ── אנשי קשר ──
        Map PhoneData(string mac)
        {
            var phones = MapOf(_data, "phones");
            object v;
            var p = phones.TryGetValue(mac ?? "", out v) ? v as Map : null;
            if (p == null)
                phones[mac ?? ""] = p = new Map
                {
                    { "name", "" }, { "phone", new List<object>() }, { "added", new List<object>() },
                    { "edits", new Map() }, { "calls", new List<object>() }
                };
            return p;
        }

        // בלי ליצור: null כשאין כזה טלפון
        Map Find(string mac)
        {
            object v;
            return mac != null && MapOf(_data, "phones").TryGetValue(mac, out v) ? v as Map : null;
        }

        static string Key(Map c) { return Contacts.RowKey(S(c, "number")) + "|" + S(c, "name"); }

        /// <summary>מחליף את מה שהגיע מהטלפון. עריכות ומחיקות שנעשו במחשב נשמרות.</summary>
        public int ImportPhone(string mac, byte[] raw, string phoneName = "")
        {
            var seen = new HashSet<string>();
            var found = new List<object>();
            foreach (var card in Contacts.ParseVCards(raw))
                foreach (var n in card.Numbers)
                {
                    var c = new Map { { "name", card.Name.Length > 0 ? card.Name : n }, { "number", n } };
                    if (seen.Add(Key(c))) found.Add(c);
                }
            if (found.Count > 0)            // תשובה ריקה לא מוחקת רשימה קיימת
            {
                var p = PhoneData(mac);
                p["phone"] = found;
                p["name"] = string.IsNullOrEmpty(phoneName) ? S(p, "name") : phoneName;
                Save();
            }
            return found.Count;
        }

        // אין עדיין טלפון מוכר: מה שנקרא מקובץ מופיע בכל הטלפונים
        public void MoveFileImportToGeneral()
        {
            var p = Find("file");
            Drop(MapOf(_data, "phones"), "file");
            var general = ListOf(_data, General);
            if (p != null) general.AddRange(ListOf(p, "phone").Where(c => !general.Any(x => Same(x, c))).ToList());
            Save();
        }

        static Contact Row(Map c, string source, string id)
        {
            return new Contact { Name = S(c, "name"), Number = S(c, "number"), Source = source, Id = id };
        }

        public List<Contact> View(string mac)
        {
            var rows = new List<Contact>();
            var general = ListOf(_data, General);
            for (int i = 0; i < general.Count; i++)
                if (general[i] is Map) rows.Add(Row((Map)general[i], General, i.ToString(CultureInfo.InvariantCulture)));
            var p = Find(mac);
            if (p != null)
            {
                var added = ListOf(p, "added");
                for (int i = 0; i < added.Count; i++)
                    if (added[i] is Map) rows.Add(Row((Map)added[i], "added", i.ToString(CultureInfo.InvariantCulture)));
                var edits = MapOf(p, "edits");
                foreach (var c in Maps(ListOf(p, "phone")))
                {
                    string k = Key(c);
                    object e;
                    var shown = edits.TryGetValue(k, out e) ? e as Map : c;
                    if (shown != null) rows.Add(Row(shown, "phone", k));
                }
            }
            return rows.OrderBy(c => c.Name.ToLowerInvariant(), StringComparer.Ordinal).ToList();
        }

        public void Add(string mac, string name, string number)
        {
            var list = string.IsNullOrEmpty(mac) ? ListOf(_data, General) : ListOf(PhoneData(mac), "added");
            list.Add(new Map { { "name", string.IsNullOrEmpty(name) ? number : name }, { "number", number } });
            Save();
        }

        /// <summary>עריכה; בלי מספר - מחיקה.</summary>
        public void Change(string mac, Contact row, string name = null, string number = null)
        {
            var fresh = number == null ? null : new Map { { "name", string.IsNullOrEmpty(name) ? number : name }, { "number", number } };
            if (row.Source == "phone") MapOf(PhoneData(mac), "edits")[row.Id] = fresh;
            else
            {
                var list = row.Source == General ? ListOf(_data, General) : ListOf(PhoneData(mac), "added");
                int i = int.Parse(row.Id, CultureInfo.InvariantCulture);
                if (fresh == null) list.RemoveAt(i);
                else list[i] = fresh;
            }
            string old = Contacts.Norm(row.Number);
            var people = MapOf(_data, "people");
            object kept;
            if (people.TryGetValue(old, out kept) && !View(mac).Any(c => Contacts.Norm(c.Number) == old))       // המספר השתנה או נמחק
            {
                Drop(people, old);
                if (fresh != null && Contacts.Norm(number).Length > 0) people[Contacts.Norm(number)] = kept;
            }
            Save();
        }

        // ── קבוצות, וצלצול והקלטה לכל אחד ──
        Map PersonData(string number)
        {
            string n = Contacts.Norm(number);
            var people = MapOf(_data, "people");
            object v;
            if (people.TryGetValue(n, out v)) return v as Map ?? new Map();
            if (n.Length < 9) return new Map();
            string tail = n.Substring(n.Length - 9);
            foreach (var p in people)
                if (p.Key.Length >= 9 && p.Key.Substring(p.Key.Length - 9) == tail) return p.Value as Map ?? new Map();
            return new Map();
        }

        /// <summary>מה שהוגדר למספר הזה עצמו.</summary>
        public Person GetPerson(string number)
        {
            var p = PersonData(number);
            return new Person { Group = S(p, "group"), Ring = S(p, "ring"), Record = S(p, "record") };
        }

        /// <summary>חל על כל המספרים של אותו אדם. null משאיר כמו שהיה, ערך ריק מוחק.</summary>
        public void SetPerson(string mac, string name, string number, string group = null, string ring = null, string record = null)
        {
            var people = MapOf(_data, "people");
            var numbers = new List<string> { Contacts.Norm(number) };
            numbers.AddRange(View(mac).Where(c => c.Name == name).Select(c => Contacts.Norm(c.Number)));
            foreach (var n in numbers.Distinct().Where(x => x.Length > 0))
            {
                object v;
                var p = people.TryGetValue(n, out v) && v is Map ? new Map((Map)v) : new Map();
                if (group != null) p["group"] = group;
                if (ring != null) p["ring"] = ring;
                if (record != null) p["record"] = record;
                foreach (var k in p.Keys.ToList())
                    if (p[k] == null || p[k] as string == "") Drop(p, k);
                Drop(people, n);
                if (p.Count > 0) people[n] = p;
            }
            Save();
        }

        public List<Group> Groups()
        {
            return MapOf(_data, "groups").Select(g => new Group { Name = g.Key, Ring = S(g.Value as Map, "ring"), Record = S(g.Value as Map, "record") }).ToList();
        }

        /// <summary>יוצר קבוצה, או משנה אותה.</summary>
        public void SetGroup(string name, string ring = null, string record = null)
        {
            var groups = MapOf(_data, "groups");
            object v;
            var g = groups.TryGetValue(name, out v) ? v as Map : null;
            if (g == null) groups[name] = g = new Map { { "ring", "" }, { "record", "" } };
            if (ring != null) g["ring"] = ring;
            if (record != null) g["record"] = record;
            Save();
        }

        public void DropGroup(string name)
        {
            Drop(MapOf(_data, "groups"), name);
            var people = MapOf(_data, "people");
            foreach (var pair in people.ToList())
            {
                var p = pair.Value as Map;
                if (p == null || S(p, "group") != name) continue;
                Drop(p, "group");
                if (p.Count == 0) Drop(people, pair.Key);
            }
            Save();
        }

        /// <summary>"ring" או "record" למספר הזה: מה שהוגדר לו עצמו, ואם לא אז לקבוצה שלו.</summary>
        public string Wanted(string number, string what)
        {
            var p = PersonData(number);
            string own = S(p, what);
            if (own.Length > 0) return own;
            object g;
            return MapOf(_data, "groups").TryGetValue(S(p, "group"), out g) ? S(g as Map, what) : "";
        }

        /// <summary>שם המתקשר, או מחרוזת ריקה.</summary>
        public string Find(string number, string mac)
        {
            string n = Contacts.Norm(number);
            if (n.Length == 0) return "";
            KeyValuePair<Dictionary<string, string>, Dictionary<string, string>> index;
            if (!_index.TryGetValue(mac ?? "", out index))
            {
                index = new KeyValuePair<Dictionary<string, string>, Dictionary<string, string>>(new Dictionary<string, string>(), new Dictionary<string, string>());
                foreach (var c in View(mac))
                {
                    string m = Contacts.Norm(c.Number);
                    if (!index.Key.ContainsKey(m)) index.Key[m] = c.Name;
                    if (m.Length >= 9 && !index.Value.ContainsKey(m.Substring(m.Length - 9)))     // למשל קידומת מדינה אחרת בצורת כתיבה שונה
                        index.Value[m.Substring(m.Length - 9)] = c.Name;
                }
                _index[mac ?? ""] = index;
            }
            string name;
            if (index.Key.TryGetValue(n, out name) && name.Length > 0) return name;
            return n.Length >= 9 && index.Value.TryGetValue(n.Substring(n.Length - 9), out name) ? name : "";
        }

        // ── שיחות אחרונות ──
        List<Map> CallData(string mac)
        {
            var p = Find(mac);
            return p == null ? new List<Map>() : Maps(ListOf(p, "calls")).ToList();
        }

        public int ImportCalls(string mac, byte[] raw)
        {
            var calls = Contacts.ParseVCards(raw)
                .Where(c => c.Kind.Length > 0 || c.Time.Length > 0 || c.Numbers.Count > 0 || c.Name.Length > 0)
                .Select(c => new Map { { "number", c.Numbers.Count > 0 ? c.Numbers[0] : "" }, { "name", c.Name }, { "kind", c.Kind }, { "time", CleanTime(c.Time) } })
                .ToList();
            DropFakeTimes(calls);
            if (calls.Count == 0) return 0;
            if (!calls.Any(c => S(c, "time").Length > 0))
            {
                var merged = WithHistory(calls, CallData(mac));
                PhoneData(mac)["calls"] = merged.Take(Keep).Cast<object>().ToList();
                Save();
            }
            else
            {
                calls = NewestFirst(calls);
                string oldest = calls.Select(c => S(c, "time")).Where(t => t.Length > 0).OrderBy(t => t, StringComparer.Ordinal).FirstOrDefault() ?? "";
                var keys = calls.Select(c => SameKind(S(c, "kind")) + "\u0001" + Contacts.Norm(S(c, "number"))).ToList();
                var used = new HashSet<int>();
                var kept = new List<Map>();
                foreach (var old in CallData(mac))
                {
                    string key = SameKind(S(old, "kind")) + "\u0001" + Contacts.Norm(S(old, "number"));
                    int near = -1;
                    double gap = double.MaxValue;
                    for (int i = 0; i < keys.Count; i++)
                    {
                        if (keys[i] != key || used.Contains(i)) continue;
                        double apart = Apart(S(calls[i], "time"), S(old, "time"));
                        if (apart <= 300 && apart < gap) { gap = apart; near = i; }
                    }
                    if (near >= 0)
                    {
                        used.Add(near);
                        if (S(old, "kind") == "REJECTED") calls[near]["kind"] = old["kind"];
                        if (Json.Int(old, "secs") != 0) calls[near]["secs"] = old["secs"];      // הטלפון לא מוסר את משך השיחה, אז שומרים את מה שמדדנו כאן
                    }
                    else if (S(old, "time").Length > 0 && After(oldest, S(old, "time")))
                        kept.Add(old);          // הטלפון זוכר רק את האחרונות; הישנות יותר נשארות אצלנו
                }
                PhoneData(mac)["calls"] = calls.Concat(kept).Take(Keep).Cast<object>().ToList();
                Save();
            }
            return calls.Count;
        }

        public List<CallEntry> Calls(string mac)
        {
            var p = Find(mac);
            var gone = p == null ? new List<Map>() : Maps(ListOf(p, "gone")).ToList();
            string cleared = p == null ? "" : S(p, "cleared");
            return CallData(mac).Where(c => !Gone(c, gone, cleared)).Select(c => new CallEntry
            {
                Number = S(c, "number"), Name = S(c, "name"), Kind = S(c, "kind"), Time = S(c, "time"), Secs = Json.Int(c, "secs")
            }).ToList();
        }

        // מה שנמחק כאן נשאר מחוק גם כשהטלפון שולח אותו שוב
        static bool Gone(Map c, List<Map> gone, string cleared)
        {
            string time = S(c, "time");
            if (cleared.Length > 0 && time.Length > 0 && !After(time, cleared)) return true;
            return gone.Any(g => CallKey(g) == CallKey(c) && (time.Length == 0 ? S(g, "time").Length == 0 : Apart(time, S(g, "time")) <= 120));
        }

        public void HideCalls(string mac, IEnumerable<CallEntry> calls)
        {
            var list = ListOf(PhoneData(mac), "gone");
            foreach (var c in calls)
                list.Add(new Map { { "number", c.Number }, { "name", c.Name }, { "kind", c.Kind }, { "time", c.Time } });
            if (list.Count > Keep) list.RemoveRange(0, list.Count - Keep);
            Save();
        }

        public void ClearCalls(string mac)
        {
            var p = PhoneData(mac);
            var all = Calls(mac).Where(c => c.Time.Length == 0).ToList();        // בלי זמן אי אפשר לסמן לפי תאריך
            p["cleared"] = DateTime.Now.ToString(TimeFormat, CultureInfo.InvariantCulture);
            HideCalls(mac, all);
        }

        /// <summary>כל אנשי הקשר של הטלפון לקובץ vcf, כרטיס אחד לכל שם.</summary>
        public string Export(string mac)
        {
            var text = new StringBuilder();
            foreach (var person in View(mac).GroupBy(c => c.Name))
            {
                string name = Regex.Replace(person.Key, @"[\r\n;]+", " ");
                text.Append("BEGIN:VCARD\r\nVERSION:3.0\r\nFN:").Append(name).Append("\r\nN:").Append(name).Append(";;;;\r\n");
                foreach (var number in person.Select(c => c.Number).Distinct())
                    text.Append("TEL;TYPE=CELL:").Append(number.Replace(',', 'p')).Append("\r\n");
                text.Append("END:VCARD\r\n");
            }
            return text.ToString();
        }

        public string PhoneName(string mac) { return S(Find(mac), "name"); }

        public void AddCall(string mac, string number, string kind, string time, int secs = 0)
        {
            var list = ListOf(PhoneData(mac), "calls");
            list.Insert(0, new Map { { "number", number }, { "name", "" }, { "kind", kind }, { "time", time }, { "secs", secs } });
            if (list.Count > Keep) list.RemoveRange(Keep, list.Count - Keep);
            Save();
        }
    }
}
