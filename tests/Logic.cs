// בדיקות ללוגיקה: כרטיסי vcard, הצעות, ספר הטלפונים והטלפון מול רכיב מדומה.
// הרצה: Logic.exe (מפעיל את עצמו עם --fake בתור רכיב דיבורית מדומה, בלי צורך בטלפון)
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Linq;
using System.Text;
using System.Threading;
using FaksKol.App;

public static class LogicTests
{
    static int _count;

    static void Check(bool ok, string what)
    {
        _count++;
        if (!ok) throw new Exception("failed: " + what);
    }

    static void Rejected(string dir)
    {
        var book = new ContactBook(Path.Combine(dir, "rejected.json"));
        const string mac = "AA:BB:CC:DD:EE:FF";
        book.AddCall(mac, "0501111111", "REJECTED", "20260101T100000", 0);
        book.ImportCalls(mac, U("BEGIN:VCARD\nVERSION:2.1\nTEL:0501111111\nX-IRMC-CALL-DATETIME;MISSED:20260101T100010\nEND:VCARD\n"));
        var calls = book.Calls(mac);
        Check(calls.Count == 1 && calls[0].Kind == "REJECTED", "a rejected call stays rejected after the phone sync");
    }

    static void Updates(string dir)
    {
        string sha = new string('a', 64);
        string json = "{\"tag_name\":\"v30.0.0\",\"assets\":[{\"name\":\"FaksKol.exe\",\"size\":5,\"digest\":\"sha256:" + sha + "\",\"browser_download_url\":\"https://github.com/" + Updater.Repo + "/releases/download/v30.0.0/FaksKol.exe\"}]}";
        var r = Updater.Parse(json);
        Check(r.Version == new Version(30, 0, 0, 0) && r.Sha256 == sha && r.Size == 5, "release is read");
        foreach (var bad in new[] { json.Replace("https://github.com/", "https://example.com/"), json.Replace("sha256:", "md5:"), "{}" })
        {
            bool refused = false;
            try { Updater.Parse(bad); }
            catch (InvalidDataException) { refused = true; }
            Check(refused, "bad release is refused");
        }
        string from = Path.Combine(dir, "new.exe"), to = Path.Combine(dir, "old.exe");
        File.WriteAllText(from, "new");
        File.WriteAllText(to, "old");
        using (new FileStream(to, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(!Updater.Replace(from, to, false, 2), "a running program is not replaced");
        Check(Updater.Replace(from, to, false, 2) && File.ReadAllText(to) == "new", "the program file is replaced");
    }

    static void Reports(string dir)
    {
        var names = new[] { "אמא", "הנוקיה של אבא" };
        string line = "2026-12-30 18:34:28,154 [INFO] bridge << {\"number\":\"054-852-7961\",\"name\":\"זר\"} אמא C:\\Users\\Someone\\doc.pdf AA:BB:CC:DD:EE:FF 0521234567";
        string clean = Report.Scrub(line, names);
        Check(clean.StartsWith("2026-12-30 18:34:28,154"), "the time stays");
        foreach (var secret in new[] { "054", "זר", "אמא", "Someone", "AA:BB", "0521234567" }) Check(!clean.Contains(secret), "hidden: " + secret);
        Check(!Report.Scrub("2026-12-30 18:34:28,154 [INFO] bridge >> dtmf 4471#", names).Contains("4471"), "keys are hidden");
        string log = Path.Combine(dir, "report.log");
        File.WriteAllText(log, line + "\nlast line\n");
        var lines = Report.ReadLog(log, names);
        Check(lines.Count == 2 && lines[1] == "last line", "log is read");
        var many = Enumerable.Range(0, 5000).Select(i => "line number " + i).ToList();
        many.Insert(0, "x [ERROR] boom");
        string built = Report.Build(new[] { new KeyValuePair<string, string>("computer", "pc") }, many, 3000);
        Check(built.Length <= 3100 && built.Contains("pc") && built.Contains("boom") && built.EndsWith("line number 4999"), "report keeps errors and the end of the log");
        Check(Report.Scrub("driver date 2023-05-01 version 22.1.0.4", names).Contains("2023-05-01 version 22.1.0.4"), "dates and versions stay");
        Check(Report.IssueUrl("לא מצלצל", "x").StartsWith("https://github.com/" + Updater.Repo + "/issues/new?title="), "issue address");
    }

    static void SettingsFile(string dir)
    {
        string path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{\"theme\":\"light\",\"big\":true,\"other\":7}");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var locked = new Settings(path);
            locked.Big = false;
            locked.Save();
            Check(locked.Unsaved, "locked settings are not overwritten");
        }
        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var s = new Settings(path);
        held.Dispose();
        s.RecordAll = true;
        s.Save();
        var back = new Settings(path);
        Check(back.ThemeName == "light" && back.Big && back.RecordAll && File.ReadAllText(path).Contains("other"), "settings read later are kept");
    }

    static byte[] U(string s) { return Encoding.UTF8.GetBytes(s); }

    static string Names(IEnumerable<Contact> rows) { return string.Join("|", rows.Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal)); }

    // קובץ עדכון שמגיע בטלפון (Patch.cs)
    static void Patches(string dir)
    {
        var random = new Random(1);
        var old = new byte[200000];
        random.NextBytes(old);
        var next = (byte[])old.Clone();
        next[1000] ^= 1;
        next[150000] ^= 1;
        string a = Path.Combine(dir, "old.bin"), b = Path.Combine(dir, "new.bin"), p = Path.Combine(dir, "u.kfu"), o = Path.Combine(dir, "out.bin");
        File.WriteAllBytes(a, old);
        File.WriteAllBytes(b, next);
        byte[] secret, open, other;
        var options = new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.AllowPlaintextExport };
        using (var k = CngKey.Create(CngAlgorithm.ECDsaP256, null, options))
        {
            secret = k.Export(CngKeyBlobFormat.EccPrivateBlob);
            open = k.Export(CngKeyBlobFormat.EccPublicBlob);
        }
        using (var k = CngKey.Create(CngAlgorithm.ECDsaP256)) other = k.Export(CngKeyBlobFormat.EccPublicBlob);
        Patch.Make(a, b, p, secret);
        Check(new FileInfo(p).Length < 2000, "patch is small");
        Check(Patch.Apply(a, p, o, open) == "" && Convert.ToBase64String(File.ReadAllBytes(o)) == Convert.ToBase64String(next), "patch applies exactly");
        Check(Patch.Apply(b, p, o, open).Contains("כבר מותקן"), "patch already installed");
        File.WriteAllBytes(o, new byte[10]);
        Check(Patch.Apply(o, p, o + "2", open).Contains("לגרסה אחרת"), "patch for another version");
        Check(Patch.Apply(a, p, o, other).Contains("לא חתום"), "patch of another publisher");
        // קובץ עם שני מסלולים: כל גרסה ישנה מגיעה לחדשה
        var older = (byte[])old.Clone();
        older[50] ^= 1;
        string c = Path.Combine(dir, "older.bin"), m = Path.Combine(dir, "multi.kfu");
        File.WriteAllBytes(c, older);
        Patch.Make(new[] { a, c }, b, m, secret);
        foreach (var from in new[] { a, c })
            Check(Patch.Apply(from, m, o, open) == "" && Convert.ToBase64String(File.ReadAllBytes(o)) == Convert.ToBase64String(next), "multi patch from " + Path.GetFileName(from));
        Check(Patch.Apply(b, m, o, open).Contains("כבר מותקן"), "multi patch already installed");
        File.WriteAllBytes(o, new byte[10]);
        Check(Patch.Apply(o, m, o + "2", open).Contains("לגרסה אחרת"), "multi patch for another version");
        Check(Patch.Apply(a, m, o, other).Contains("לא חתום"), "multi patch of another publisher");
        File.WriteAllBytes(m, File.ReadAllBytes(m).Take(100).ToArray());
        Check(Patch.Apply(a, m, o, open).Contains("פגום"), "cut multi patch");
        var bytes = File.ReadAllBytes(p);
        bytes[bytes.Length - 1] ^= 1;
        File.WriteAllBytes(p, bytes);
        Check(Patch.Apply(a, p, o, open).Contains("לא חתום"), "changed patch");
        File.WriteAllBytes(p, new byte[5]);
        Check(Patch.Apply(a, p, o, open).Contains("פגום"), "broken patch");
    }

    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--fake") return FakeBridge();
        string dir = Path.Combine(Path.GetTempPath(), "fakskol-logic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Parsing();
            Suggestions();
            Numbers();
            Book(dir);
            Groups(dir);
            History(dir);
            Reports(dir);
            Updates(dir);
            Rejected(dir);
            Patches(dir);
            SettingsFile(dir);
            PhoneWithFake();
            Console.WriteLine("logic ALL OK ({0} checks)", _count);
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            return 1;
        }
        finally
        {
            try { Directory.Delete(dir, true); }
            catch (IOException) { }
        }
    }

    const string Raw = "BEGIN:VCARD\r\nVERSION:2.1\r\nN;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:=D7=93=D7=95;=\r\n=D7=9E=D7=A9=D7=94;;;\r\nTEL;CELL:+972-50-123-4567\r\nTEL;HOME:02-5555555\r\nEND:VCARD\r\n"
        + "BEGIN:VCARD\r\nVERSION:3.0\r\nFN:אבא\r\nN:;אבא;;;\r\nitem1.TEL;TYPE=CELL:052 7654321\r\nEND:VCARD\r\n";

    static void Parsing()
    {
        var cards = Contacts.ParseVCards(U("\ufeff" + Raw));
        Check(cards.Count == 2 && cards[0].Name == "משה דו" && cards[0].Numbers.SequenceEqual(new[] { "+972501234567", "025555555" }), "quoted-printable");
        Check(cards[1].Name == "אבא" && cards[1].Numbers[0] == "0527654321", "folded and plain");
        var old = Contacts.ParseVCards(Encoding.GetEncoding(1255).GetBytes("BEGIN:VCARD\nFN:שלום עליכם\nTEL:1\nEND:VCARD\n"));
        Check(old[0].Name == "שלום עליכם", "cp1255");
        var odd = Contacts.ParseVCards(U("BEGIN:VCARD\nFN:TEL CELL:0501234567\nEND:VCARD\nBEGIN:VCARD\nN:URL CHARSET=UTFדוד\nNOTE:x X-IRMC-CALL-DATETIME;DIALED:20261223T101500\nEND:VCARD\n"));
        Check(odd[0].Name == "" && odd[0].Numbers[0] == "0501234567" && odd[1].Name == "דוד" && odd[1].Kind == "DIALED" && odd[1].Time == "20261223T101500", "odd fields");
        var soft = Contacts.ParseVCards(U("BEGIN:VCARD\nFN;ENCODING=QUOTED-PRINTABLE:=D7=90=\nTEL:5\nEND:VCARD\n"));
        Check(soft[0].Name == "א=" || soft[0].Name == "א", "soft break before field");
        Check(soft[0].Numbers.Count == 1, "field not swallowed");
        string outline = Contacts.Outline(U(Raw));
        Check(!outline.Contains("אבא") && !outline.Contains("5555555") && outline.Contains("=XX"), "outline hides data");
    }

    static void Suggestions()
    {
        var pairs = new[] { "שפיגל משה", "052-0600001", "שפיגל יעקב", "052-0611112", "משה כהן", "+972520622223", "רחל שפיגלמן", "03-5200001", "גמ\"ח שמחות", "02-0000152" };
        var list = new List<Contact>();
        for (int i = 0; i < pairs.Length; i += 2) list.Add(new Contact { Name = pairs[i], Number = pairs[i + 1] });
        Func<string, string> names = q => string.Join("|", Contacts.Matches(q, list, null).Select(s => s.Name));
        Check(names("שפיגל") == "שפיגל משה|שפיגל יעקב|רחל שפיגלמן", names("שפיגל"));
        Check(names("משה שפ") == "שפיגל משה", names("משה שפ"));
        Check(names("משה") == "משה כהן|שפיגל משה" && names("אין") == "" && names("0") == "" && names("") == "", "names");
        Check(names("052") == "שפיגל משה|שפיגל יעקב|משה כהן" && names("05206") == names("052") && names("05206-1") == "שפיגל יעקב", names("052"));
        Check(names("+972 52-062") == "משה כהן" && names("520").EndsWith("רחל שפיגלמן"), "country code");
        var calls = new[] { "0520999999", "0520600001", "0520999999" }.Select(n => new CallEntry { Number = n }).ToList();
        var found = Contacts.Matches("0520", list, calls);
        Check(found.Last().Name == "" && found.Last().Number == "0520999999" && found.Count == 4, "recent calls");
        Check(Contacts.IsName("a1") && !Contacts.IsName("050-1"), "is name");
    }

    static void Numbers()
    {
        Check(Contacts.Norm("+972-50-123-4567") == "0501234567" && Contacts.Norm("00972 3 1234567") == "031234567" && Contacts.Norm(null) == "" && Contacts.Norm("*3 #") == "*3#", "norm");
        Check(PhoneText.FindNumber("התקשר אל \u200f050-123 4567 מחר") == "0501234567", "find in text");
        Check(PhoneText.FindNumber("+972 (0)50-1234567") == "+972501234567", "(0)");
        Check(PhoneText.FindNumber("0501234567 0527654321") == "0501234567", "two numbers");
        Check(PhoneText.FindNumber("חדר 12 קומה 345") == "345" && PhoneText.FindNumber("שלום") == "", "short");
        Check(PhoneText.MacFromId(@"\\?\BTHENUM#{0000111f}#7&1&0&aabbccddeeff_C00000000#{bd41}") == "AA:BB:CC:DD:EE:FF" && PhoneText.MacFromId("x") == "", "mac");
        Check(PhoneText.CleanNumber("(03) 123-45") == "0312345", "clean");
        Check(PhoneText.CleanNumber("03-1234567p12#") == "031234567,12#" && PhoneText.CleanNumber("031234567PP1w2") == "031234567,,1,2" && PhoneText.CleanNumber("paw 050 p") == "050", "pauses are kept");
        Check(Contacts.Norm("03-1234567,12") == "031234567" && PhoneText.FindNumber("חייג 031234567,,4# היום") == "031234567,,4#", "pause in text");
        Check(PhoneText.FindNumber("0501234567,0527654321") == "0501234567", "a comma between two numbers is not a pause");
        Check(!Contacts.IsName("031234567p12") && Contacts.IsName("p12") && Contacts.IsName("a1"), "pause is not a name");
        Check(Contacts.ParseVCards(U("BEGIN:VCARD\nFN:x\nTEL:03-1234567P123\nEND:VCARD\n"))[0].Numbers[0] == "031234567,123", "pause in vcard");
    }

    static void Book(string dir)
    {
        string p = Path.Combine(dir, "contacts.json");
        File.WriteAllText(p, "[{\"name\":\"ישן\",\"number\":\"02-111\"}]", new UTF8Encoding(false));
        var b = new ContactBook(p);
        Check(b.View("A")[0].Name == "ישן", "old format");
        Check(b.ImportPhone("A", U(Raw), "טלפון") == 3, "import");
        Check(b.Find("0501234567", "A") == "משה דו" && b.Find("0501234567", "B") == "", "find");
        Check(b.Find("972527654321", "A") == "אבא" && b.Find("", "A") == "" && b.Find("100", "A") == "", "find forms");
        b.Change("A", b.View("A").First(r => r.Name == "אבא"), "אבא שלי", "0527654321");
        b.Change("A", b.View("A").First(r => r.Number == "025555555"));
        b.Add("A", "חדש", "03-1");
        b.Add("", "כללי", "04-1");
        b.ImportPhone("A", U(Raw));
        b = new ContactBook(p);
        Check(Names(b.View("A")) == Names(new[] { "ישן", "משה דו", "אבא שלי", "חדש", "כללי" }.Select(n => new Contact { Name = n })), "round trip: " + Names(b.View("A")));
        Check(b.View("B").Count == 2 && b.PhoneName("A") == "טלפון" && !b.Unsaved, "general");
        Check(b.ImportPhone("A", new byte[0]) == 0 && b.View("A").Count == 5, "empty answer keeps list");

        string calls = "BEGIN:VCARD\r\nN:\r\nTEL:0501234567\r\nX-IRMC-CALL-DATETIME;MISSED:20261223T101500\r\nEND:VCARD\r\nBEGIN:VCARD\r\nTEL:1\r\nX-IRMC-CALL-DATETIME;TYPE=DIALED:20261223T111500\r\nEND:VCARD\r\n";
        Check(b.ImportCalls("A", U(calls)) == 2 && string.Join(",", b.Calls("A").Select(c => c.Kind)) == "DIALED,MISSED", "calls");

        var d = new ContactBook(Path.Combine(dir, "d.json"));
        d.AddCall("A", "050-1111111", "RECEIVED", "20261223T101500", 95);
        d.AddCall("A", "050-1111111", "RECEIVED", "20261223T120000", 7);
        var vc = U(string.Join("", new[] { "RECEIVED:20261223T101610", "RECEIVED:20261223T120030", "MISSED:20261223T101600" }
            .Select(x => "BEGIN:VCARD\nTEL:+972501111111\nX-IRMC-CALL-DATETIME;" + x + "\nEND:VCARD\n")));
        d.ImportCalls("A", vc);
        d.ImportCalls("A", vc);
        Check(string.Join(",", d.Calls("A").Select(c => c.Kind + c.Secs)) == "RECEIVED7,RECEIVED95,MISSED0", "durations: " + string.Join(",", d.Calls("A").Select(c => c.Kind + c.Secs)));

        // טלפון בלי זמנים: הזמן והמשך נלקחים ממה שנרשם כאן
        d.AddCall("H", "050-2", "DIALED", "20261223T090000", 12);
        d.ImportCalls("H", U("BEGIN:VCARD\nTEL:050-3\nX-IRMC-CALL-DATETIME;MISSED:\nEND:VCARD\nBEGIN:VCARD\nTEL:050-2\nX-IRMC-CALL-DATETIME;DIALED:\nEND:VCARD\n"));
        var h = d.Calls("H");
        Check(h.Count == 2 && h[0].Number == "0503" && h[1].Time == "20261223T090000" && h[1].Secs == 12, "history: " + string.Join(" / ", h.Select(c => c.Kind + " " + c.Number + " " + c.Time + " " + c.Secs)));
        // תאריכים מומצאים
        d.ImportCalls("F", U("BEGIN:VCARD\nTEL:1\nX-IRMC-CALL-DATETIME;MISSED:20490101T101500\nEND:VCARD\n"));
        Check(d.Calls("F")[0].Time == "", "fake time");

        d.ImportPhone("file", U(Raw));
        d.MoveFileImportToGeneral();
        Check(new ContactBook(Path.Combine(dir, "d.json")).View("Z").Count == 3, "file import becomes general");

        File.WriteAllText(p, "{bad");
        Check(new ContactBook(p).View("A").Count == 0 && File.Exists(p + ".bad"), "bad file set aside");

        var gone = new ContactBook(Path.Combine(dir, "no", "c.json"));
        Check(gone.Unsaved, "missing folder");
        gone.Add("", "x", "1");
        Check(gone.Unsaved, "still unsaved");
        Directory.CreateDirectory(Path.Combine(dir, "no"));
        File.WriteAllText(Path.Combine(dir, "no", "c.json"), "[{\"name\":\"y\",\"number\":\"2\"}]");
        gone.Save();
        Check(!gone.Unsaved && Names(gone.View("")) == "x|y", "reread merges");
    }

    static void History(string dir)
    {
        var b = new ContactBook(Path.Combine(dir, "history.json"));
        b.AddCall("M", "0501111111", "MISSED", "20260101T100000", 0);
        b.AddCall("M", "0502222222", "DIALED", "20260101T110000", 30);
        b.HideCalls("M", new[] { b.Calls("M")[0] });
        b.ImportCalls("M", U("BEGIN:VCARD\nTEL:0502222222\nX-IRMC-CALL-DATETIME;DIALED:20260101T110020\nEND:VCARD\n"));
        Check(b.Calls("M").Count == 1 && b.Calls("M")[0].Number == "0501111111", "a deleted call stays deleted");
        b.ClearCalls("M");
        b.AddCall("M", "0503333333", "DIALED", DateTime.Now.AddMinutes(1).ToString("yyyyMMdd'T'HHmmss"), 3);
        Check(new ContactBook(Path.Combine(dir, "history.json")).Calls("M").Count == 1, "cleared history");

        b.Add("M", "דוד כהן", "03-1234567,12");
        b.Add("M", "דוד כהן", "0521234567");
        var back = Contacts.ParseVCards(U(b.Export("M")));
        Check(back.Count == 1 && back[0].Name == "דוד כהן" && back[0].Numbers.SequenceEqual(new[] { "031234567,12", "0521234567" }), "export");

        string old = Recorder.Folder;
        Recorder.Folder = dir;
        File.WriteAllText(Path.Combine(dir, "x 2026-01-01 10-00-20.wav"), "");
        Check(Recorder.Of("20260101T100000", 60).EndsWith("10-00-20.wav") && Recorder.Of("20260101T120000", 60) == "", "recording of a call");
        Recorder.Folder = old;
    }

    static void Groups(string dir)
    {
        string p = Path.Combine(dir, "book.json");
        var b = new ContactBook(p);
        var vc = U(string.Join("", new[] { "אבא:0501111111", "אבא:03-1111111", "דוד:0522222222" }
            .Select(x => "BEGIN:VCARD\nFN:" + x.Split(':')[0] + "\nTEL:" + x.Split(':')[1] + "\nEND:VCARD\n")));
        b.ImportPhone("M", vc);
        b.SetGroup("משפחה", "צלצול 3", "in");
        b.SetGroup("חברים");
        b.SetGroup("שכנים");
        b.DropGroup("חברים");
        b.SetGroup("אחרים");
        Check(string.Join(",", b.Groups().Select(g => g.Name)) == "משפחה,שכנים,אחרים", "group order");
        b.SetPerson("M", "אבא", "0501111111", group: "משפחה");
        b = new ContactBook(p);
        b.ImportPhone("M", vc);
        Check(b.Wanted("+972501111111", "ring") == "צלצול 3" && b.Wanted("031111111", "ring") == "צלצול 3" && b.Wanted("0501111111", "record") == "in", "group wanted");
        Check(b.Wanted("0522222222", "ring") == "" && b.Wanted("", "ring") == "", "nothing");
        b.SetPerson("M", "אבא", "0501111111", ring: "צלצול 5", record: "no");
        Check(b.Wanted("0501111111", "ring") == "צלצול 5" && b.Wanted("0501111111", "record") == "no" && b.GetPerson("0501111111").Group == "משפחה", "own wins");
        b.Change("M", b.View("M").First(c => c.Number == "0501111111"), "אבא", "0533333333");
        Check(b.Wanted("0533333333", "ring") == "צלצול 5" && b.GetPerson("0501111111").Ring == "", "moved");
        b.DropGroup("משפחה");
        Check(b.GetPerson("0533333333").Group == "" && b.Wanted("0533333333", "ring") == "צלצול 5", "drop group");
        b.Change("M", b.View("M").First(c => c.Number == "0533333333"));
        Check(b.GetPerson("0533333333").Ring == "", "deleted");
    }

    static void Say(params string[] pairs)
    {
        var m = new Dictionary<string, object>();
        for (int i = 0; i < pairs.Length; i += 2) m[pairs[i]] = pairs[i + 1];
        var line = Encoding.UTF8.GetBytes(Json.Write(m) + "\n");
        var o = Console.OpenStandardOutput();
        o.Write(line, 0, line.Length);
        o.Flush();
    }

    static int FakeBridge()
    {
        var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        string line;
        Say("event", "hello", "package", "Test_" + AppInfo.Version + "_x64__a");
        while ((line = input.ReadLine()) != null)
        {
            var parts = line.Trim().Split(new[] { ' ' }, 2);
            string c = parts[0], a = parts.Length > 1 ? parts[1] : "";
            if (c == "quit") break;
            if (c == "list")
            {
                Say("event", "device", "id", "x&AABBCCDDEEFF_C00000000#y", "name", "טלפון 4X4");
                Say("event", "device", "id", "x&112233445566_C00000000#y", "name", "שני");
                Say("event", "list_done", "count", "2");
            }
            else if (c == "connect") Say("event", "connected");
            else if (c == "disconnect") Say("event", "disconnected");
            else if (c == "dial")
            {
                Say("event", "result", "cmd", c, "status", "Succeeded");
                foreach (var s in new[] { "Dialing", "Talking" }) Say("event", "call", "id", "1", "status", s, "number", a, "audio", "LocalDevice");
            }
            else if (c == "end") Say("event", "call", "status", "Ended", "number", "", "audio", "");
            else if (c == "calls") Say("event", "calls", "mac", a, "data", Convert.ToBase64String(U("BEGIN:VCARD\nTEL:1\nEND:VCARD\n")));
            else Say("event", "result", "cmd", c, "status", "Succeeded");
        }
        return 0;
    }

    static void PhoneWithFake()
    {
        var events = new List<KeyValuePair<string, object>>();
        var phone = new Phone((n, d) => { lock (events) events.Add(new KeyValuePair<string, object>(n, d)); },
            () => new[] { System.Reflection.Assembly.GetExecutingAssembly().Location, "--fake" });
        Func<string, object> wait = name =>
        {
            double end = Clock.Now + 10;
            while (Clock.Now < end)
            {
                lock (events)
                    for (int i = 0; i < events.Count; i++)
                        if (events[i].Key == name)
                        {
                            var data = events[i].Value;
                            events.RemoveAt(i);
                            return data;
                        }
                Thread.Sleep(20);
            }
            throw new Exception("no event " + name);
        };
        try
        {
            phone.Scan();
            var devices = (List<Device>)wait("scan_done");
            Check(devices.Count == 2 && devices[0].Name == "טלפון 4X4" && !phone.Scanning, "scan");
            phone.Connect(devices[0]);
            Check((string)wait("connected") == "טלפון 4X4" && phone.Connected && phone.Mode == "windows" && phone.Mac == "AA:BB:CC:DD:EE:FF", "connect");
            phone.Dial("03-1234567");
            wait("dialed");
            Dictionary<string, object> call;
            do call = (Dictionary<string, object>)wait("call");
            while (Json.Str(call, "status") != "Talking");
            Check(Json.Str(call, "number") == "031234567" && phone.CallStatus == "Talking", "call");
            phone.Dtmf("1");
            phone.Dtmf("2");
            double until = Clock.Now + 5;
            while (phone.KeysWaiting > 0 && Clock.Now < until) Thread.Sleep(20);
            Check(phone.KeysWaiting == 0, "keys sent");
            phone.Hangup();
            do call = (Dictionary<string, object>)wait("call");
            while (Json.Str(call, "status") != "Ended");
            Check(phone.CallStatus == "", "ended");
            phone.Dial("03-1234567,56");
            do call = (Dictionary<string, object>)wait("call");
            while (Json.Str(call, "status") != "Talking");
            Check(Json.Str(call, "number") == "031234567", "dial stops at the pause");
            until = Clock.Now + 10;
            while (phone.KeysWaiting > 0 && Clock.Now < until) Thread.Sleep(20);
            Check(phone.KeysWaiting == 0, "the digits after the pause are sent");
            phone.Hangup();
            do call = (Dictionary<string, object>)wait("call");
            while (Json.Str(call, "status") != "Ended");
            phone.Transfer("calls", phone.Mac);
            var data = (object[])wait("calls");
            Check((string)data[0] == phone.Mac && ((byte[])data[1]).Length > 0, "transfer");
            phone.Disconnect();
            wait("disconnected");
            Check(!phone.Connected && phone.Mac == "", "disconnect");
            Console.WriteLine("phone OK");
        }
        finally { phone.Close(); }
    }
}
