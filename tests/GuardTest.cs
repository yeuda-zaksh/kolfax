// בדיקת החזרת המיקרופון, על התקני קול מדומים. לא נוגע בקול של המחשב
using System; using System.Collections.Generic; using System.IO; using System.Linq;
class Fake : ISound
{
    public string[,] D = new string[2, 3]; public HashSet<string> Mutes = new HashSet<string>(), Present = new HashSet<string>(); public int FailSet, FailMute; public int DieAt = -1, Step;
    public Fake() { for (int r = 0; r < 3; r++) { D[0, r] = "spk"; D[1, r] = r == 2 ? "headset" : "mic"; } foreach (var x in new[] { "spk", "mic", "headset", "in", "out" }) Present.Add(x); }
    void Tick() { if (Step++ == DieAt) throw new Killed(); }
    public string Default(int f, int r) { return D[f, r]; }
    public void SetDefault(string id, int r) { Tick(); if (FailSet > 0) { FailSet--; throw new Exception("x"); } if (!Present.Contains(id)) throw new Exception("gone"); D[id == "spk" || id == "in" ? 0 : 1, r] = id; }
    public bool Muted(string id) { return Mutes.Contains(id); }
    public void Mute(string id, bool on) { Tick(); if (FailMute > 0) { FailMute--; throw new Exception("x"); } if (on) Mutes.Add(id); else Mutes.Remove(id); }
    public bool Here(string id) { return Present.Contains(id); }
    public string Other(int f, string not) { return Present.FirstOrDefault(x => x != not && (f == 0) == (x == "spk" || x == "in")) ?? ""; }
    public string State { get { return D[1, 0] + D[1, 1] + D[1, 2] + "/" + D[0, 0] + D[0, 2] + "/" + string.Join(",", Mutes.OrderBy(x => x)); } }
}
class Killed : Exception { }
static class T
{
    static string F = Path.Combine(Path.GetTempPath(), "guard" + System.Diagnostics.Process.GetCurrentProcess().Id + ".txt"); static int n;
    static MicGuard G(Fake f) { return new MicGuard(f, F, "in", "out"); }
    static void Is(bool ok, string what) { n++; if (!ok) { Console.WriteLine("FAIL " + what); Environment.Exit(1); } }
    static void Main()
    {
        const string Good = "micmicheadset/spkspk/";
        var f = new Fake(); var g = G(f); g.Take(); Is(f.State == "outoutout/spkspk/headset,mic", "take " + f.State); Is(g.GiveBack() && f.State == Good && !File.Exists(F), "back"); Is(g.GiveBack() && f.State == Good, "twice");
        f = new Fake(); f.Mutes.Add("mic"); g = G(f); g.Take(); g.GiveBack(); Is(f.State == Good + "mic", "היה מושתק ונשאר מושתק");
        // כיבוי פתאומי בכל אחד מהשלבים, ואחר כך הפעלה חדשה
        for (int die = 0; die < 14; die++)
        {
            f = new Fake { DieAt = die }; try { g = G(f); g.Take(); g.GiveBack(); } catch (Killed) { }
            f.DieAt = -1; Is(G(f).GiveBack() && f.State == Good && !File.Exists(F), "כיבוי בשלב " + die + " " + f.State);
        }
        f = new Fake(); G(f).Take(); f.D[1, 0] = f.D[1, 1] = f.D[1, 2] = "mic"; Is(G(f).GiveBack() && f.State == "micmicmic/spkspk/", "המשתמש בחר בעצמו");
        f = new Fake(); G(f).Take(); f.Present.Remove("headset"); Is(!G(f).GiveBack() && f.State == "micmicmic/spkspk/headset", "אוזניות נשלפו " + f.State);
        f.Present.Add("headset"); Is(G(f).GiveBack() && f.Mutes.Count == 0 && !File.Exists(F), "האוזניות חזרו");
        f = new Fake { }; G(f).Take(); f.FailSet = 2; f.FailMute = 2; Is(G(f).GiveBack() && f.State == Good, "Windows סירב פעמיים");
        f = new Fake(); G(f).Take(); f.FailSet = 99; Is(!G(f).GiveBack() && File.Exists(F), "Windows מסרב"); f.FailSet = 0; Is(G(f).GiveBack() && f.State == Good, "הצליח בפעם הבאה");
        // ההתקנה של הרכיב החליפה את הרמקול ואת המיקרופון
        f = new Fake(); new MicGuard(f, F, "", "").Keep(); Is(!new MicGuard(f, F, "", "").GiveBack() && File.Exists(F), "מחכה להפעלה מחדש");
        for (int r = 0; r < 3; r++) { f.D[0, r] = "in"; f.D[1, r] = "out"; } Is(G(f).GiveBack() && f.State == Good, "אחרי ההתקנה " + f.State);
        f = new Fake(); for (int r = 0; r < 3; r++) f.D[1, r] = "out"; f.Present.Remove("headset"); G(f).Take(); Is(G(f).GiveBack() && f.State == "micmicmic/spkspk/", "הרכיב היה ברירת המחדל");
        f = new Fake(); f.Present.Remove("mic"); f.Present.Remove("headset"); for (int r = 0; r < 3; r++) f.D[1, r] = "out"; g = G(f); g.Take(); g.GiveBack(); Is(f.Mutes.Count == 0, "אין מיקרופון");
        File.WriteAllText(F, "junk\r\n5|x|\r\n1|0"); Is(G(new Fake()).GiveBack(), "קובץ פגום"); Console.WriteLine("guard " + n + " OK");
    }
}
