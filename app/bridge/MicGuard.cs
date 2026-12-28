// מחליף את המיקרופון של Windows במיקרופון המדומה, ומחזיר אותו. כל שינוי נרשם בקובץ לפני שעושים אותו,
// כדי שאפשר יהיה להחזיר גם אחרי כיבוי פתאומי.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

interface ISound
{
    string Default(int flow, int role);         // ריק כשאין
    void SetDefault(string id, int role);
    bool Muted(string id);
    void Mute(string id, bool on);
    bool Here(string id);                       // מחובר עכשיו
    string Other(int flow, string not);         // התקן אחר כלשהו שמחובר, או ריק
}

class MicGuard
{
    readonly ISound sound; readonly string file; readonly string[] cable;     // {רמקול מדומה, מיקרופון מדומה}, ריק כשלא מותקן
    public readonly List<string> Problems = new List<string>();

    public MicGuard(ISound sound, string file, string into, string mouth) { this.sound = sound; this.file = file; cable = new[] { into ?? "", mouth ?? "" }; }

    void Try(string what, Action a) { try { a(); } catch (Exception ex) { Problems.Add(what + ": " + ex.Message); } }

    // המיקרופון האמיתי של המשתמש
    public string Real()
    {
        foreach (int role in new[] { 2, 0, 1 }) { string id = sound.Default(1, role); if (id != "" && id != cable[1]) return id; }
        return sound.Other(1, cable[1]);
    }

    public void Take()
    {
        string real = Real();
        var lines = new List<string>(); var mute = new List<string>();
        for (int role = 0; role < 3; role++)
        {
            string id = sound.Default(1, role);
            if (id == cable[1]) id = real;
            if (id == "") continue;
            lines.Add("1|" + role + "|" + id);
            if (!mute.Contains(id) && !sound.Muted(id)) mute.Add(id);           // מי שכבר היה מושתק נשאר מושתק
        }
        foreach (string id in mute) lines.Add("mute|" + id);
        Write(lines);
        foreach (string id in mute) sound.Mute(id, true);       // קודם משתיקים: גם אם המוזיקה לא תעבור, לא שומעים את החדר
        for (int role = 0; role < 3; role++) sound.SetDefault(cable[1], role);
    }

    // לפני התקנת הרכיב, שמחליפה לפעמים את הרמקול ואת המיקרופון
    public void Keep()
    {
        var lines = new List<string>();
        for (int flow = 0; flow < 2; flow++)
            for (int role = 0; role < 3; role++)
            {
                string id = sound.Default(flow, role);
                if (id != "" && id != cable[flow]) lines.Add(flow + "|" + role + "|" + id);
            }
        Write(lines);
    }

    void Write(List<string> lines)
    {
        File.WriteAllLines(file + ".new", lines);
        if (File.Exists(file)) File.Delete(file);
        File.Move(file + ".new", file);
    }

    // מחזיר לפי הקובץ. true: הכול חזר והקובץ נמחק. false: נשאר מה להחזיר, וננסה שוב בפעם הבאה
    public bool GiveBack()
    {
        if (!File.Exists(file)) return true;
        bool all = true;
        var lines = File.ReadAllLines(file).Select(x => x.Split('|')).ToList();
        foreach (var p in lines.Where(p => p.Length == 2 && p[0] == "mute"))
        {
            if (!sound.Here(p[1])) { all = false; continue; }           // נשלף מושתק: ישתחרר כשיחזור
            for (int i = 0; i < 3 && Check(() => sound.Muted(p[1])); i++) Try("unmute", () => sound.Mute(p[1], false));
            if (Check(() => sound.Muted(p[1]))) all = false;
        }
        foreach (var p in lines.Where(p => p.Length == 3))
        {
            int flow, role;
            if (!int.TryParse(p[0], out flow) || !int.TryParse(p[1], out role) || flow < 0 || flow > 1) continue;
            if (cable[flow] == "") { all = false; continue; }           // הרכיב הותקן ומחכה להפעלה מחדש
            if (sound.Default(flow, role) != cable[flow]) continue;     // המשתמש כבר בחר התקן אחר: לא נוגעים
            string id = sound.Here(p[2]) ? p[2] : sound.Other(flow, cable[flow]);
            if (id == "") { all = false; continue; }
            for (int i = 0; i < 3 && sound.Default(flow, role) == cable[flow]; i++) Try("default", () => sound.SetDefault(id, role));
            if (sound.Default(flow, role) == cable[flow]) all = false;
        }
        if (all) Try("file", () => File.Delete(file));
        return all;
    }

    bool Check(Func<bool> f) { try { return f(); } catch (Exception ex) { Problems.Add(ex.Message); return true; } }
}
