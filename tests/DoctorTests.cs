// פתרון תקלות: אילו תקלות נמצאות, איזה תיקון מנהל נבנה, ואיך מסבירים שגיאה. בלי לגעת במחשב.
using System;
using System.Collections.Generic;
using System.Linq;
using FaksKol.App;

static class DoctorTests
{
    static int _failed;

    static void Check(bool ok, string what)
    {
        if (ok) return;
        _failed++;
        Console.WriteLine("FAILED: " + what);
    }

    static readonly Doctor.PhoneState Phone = new Doctor.PhoneState { Connected = true, Mode = "windows", Devices = 1 };

    // אותה צורה שמגיעה מהבדיקה של PowerShell, דרך JSON
    static Dictionary<string, object> Facts(params object[] changes)
    {
        var services = Doctor.ServiceNames.ToDictionary(n => n, n => (object)new Dictionary<string, object> { { "status", "Running" }, { "start", "Automatic" } });
        var facts = new Dictionary<string, object>
        {
            { "old_windows", false }, { "call_bug", "" }, { "developer", true }, { "package", true }, { "privacy", "Allow" }, { "mic", "Allow" }, { "radio", "On" },
            { "adapters", new object[] { Adapter("USB\\X", 0) } }, { "phonelink", false }, { "speakers", 1 }, { "microphones", 1 }, { "services", services }
        };
        for (int i = 0; i < changes.Length; i += 2) facts[(string)changes[i]] = changes[i + 1];
        return Json.ParseObject(Json.Write(facts));
    }

    static Dictionary<string, object> Adapter(string id, int problem) { return new Dictionary<string, object> { { "name", "BT" }, { "id", id }, { "problem", problem } }; }

    static string Keys(Dictionary<string, object> facts, Doctor.PhoneState state = null)
    {
        return string.Join(",", Doctor.Examine(facts, state ?? Phone).Select(p => p.Key));
    }

    static void Expect(string got, string wanted) { Check(got == wanted, "expected [" + wanted + "] got [" + got + "]"); }

    static int Main()
    {
        var away = new Doctor.PhoneState();
        Expect(Keys(Facts()), "");
        Expect(Keys(new Dictionary<string, object>()), "");
        Check(Doctor.PhoneProblem(Phone) == null, "connected phone has no problem");
        Expect(Keys(Facts("old_windows", true, "radio", "Off")), "old_windows");
        Expect(Keys(Facts("radio", "Off")), "radio");
        Expect(Keys(Facts("radio", "None", "adapters", new object[0])), "no_adapter");
        Expect(Keys(Facts("radio", null, "adapters", null)), "");
        Expect(Keys(Facts("developer", false, "package", false)), "developer");
        Expect(Keys(Facts("package", false)), "package");
        Expect(Keys(Facts("privacy", "Deny", "mic", "Deny", "microphones", 0)), "privacy,mic,microphones");
        Expect(Keys(Facts("phonelink", true)), "");
        Expect(Keys(Facts("phonelink", true), away), "phonelink");

        // שירות שמופעל לפי צורך ועומד אינו תקלה; מושבת כן
        var services = (Dictionary<string, object>)Facts()["services"];
        services["PhoneSvc"] = new Dictionary<string, object> { { "status", "Stopped" }, { "start", "Manual" } };
        Expect(Keys(Facts("services", services)), "");
        services["PhoneSvc"] = new Dictionary<string, object> { { "status", "Stopped" }, { "start", "Disabled" } };
        services["Audiosrv"] = new Dictionary<string, object> { { "status", "Stopped" }, { "start", "Automatic" } };
        var found = Doctor.Examine(Facts("services", services, "adapters", new object[] { Adapter("USB\\A'B", 22) }), Phone);
        Expect(string.Join(",", found.Select(p => p.Key)), "service:Audiosrv,service:PhoneSvc,adapter");
        string script = Doctor.AdminScript(found);
        Check(script.Contains("Start-Service 'Audiosrv'") && script.Contains("config PhoneSvc start= demand") && script.Contains("'USB\\A''B'") && !script.Contains("\""), script);
        Check(Doctor.AdminScript(Doctor.Examine(Facts(), Phone)) == "", "nothing to fix");
        string dev = Doctor.AdminScript(Doctor.Examine(Facts("developer", false), Phone));
        Check(dev.Contains("AllowDevelopmentWithoutDevLicense") && !dev.Contains("\""), dev);

        Check(Doctor.PhoneProblem(new Doctor.PhoneState()).Key == "no_phone", "no_phone");
        Check(Doctor.PhoneProblem(new Doctor.PhoneState { Devices = 1 }).Key == "no_connect", "no_connect");
        Check(Doctor.PhoneProblem(new Doctor.PhoneState { Connected = true, Mode = "at" }).Key == "dial_only", "dial_only");

        var fixedOnes = new List<Doctor.Problem> { Doctor.Make("radio", "x", new string[0]) };
        Check(Doctor.Report(fixedOnes, new List<Doctor.Problem>(), null).Contains("תוקן"), "report fixed");
        Check(Doctor.Report(new List<Doctor.Problem>(), found, new[] { "note" }).Contains("1."), "report problems");

        Check(Setup.Explain("error 0x80073D0A: x").Contains("services.msc"), "explain firewall");
        Check(Setup.Explain("failed 0x80070005 now").EndsWith("קוד השגיאה: 0x80070005"), "explain code");
        Check(!Setup.Explain("something").Contains("קוד השגיאה"), "explain without code");

        Console.WriteLine(_failed == 0 ? "doctor OK" : _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }
}
