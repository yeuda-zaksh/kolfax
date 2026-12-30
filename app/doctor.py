"""פתרון תקלות: בודק את מה שידוע שמפריע, מתקן את מה שאפשר, ועל השאר מסביר בדיוק מה לעשות.
הקובץ הזה לא נוגע בחלון. את החלון ראו ב-doctor_view.py."""
import ctypes
import ctypes.wintypes as wt
import json
import logging
import subprocess

import setup_bridge

log = logging.getLogger("BTPhone")

# קורא בלבד. מדפיס שורה אחת של JSON. מה שלא הצליח לקרוא נשאר null, ואז לא אומרים עליו כלום.
PROBE = r"""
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
$r.package = [bool](Get-AppxPackage KolFax.*)
$r.phonelink = [bool](Get-Process PhoneExperienceHost)
$key = 'Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\'
foreach ($p in @(@('privacy','phoneCall'), @('mic','microphone'))) {
  $v = @((Get-ItemProperty "HKLM:\$key$($p[1])").Value, (Get-ItemProperty "HKCU:\$key$($p[1])").Value, (Get-ItemProperty "HKCU:\$key$($p[1])\NonPackaged").Value)
  if ($p[0] -eq 'privacy') { $v = $v[0..1] }
  $r[$p[0]] = if ($v -contains 'Deny') { 'Deny' } else { 'Allow' }
}
$r | ConvertTo-Json -Compress -Depth 5
"""

RADIO_ON = r"""
Add-Type -AssemblyName System.Runtime.WindowsRuntime
[void][Windows.Devices.Radios.Radio,Windows.System.Devices,ContentType=WindowsRuntime]
$as = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Wait-Op($op, $type) { $t = $as.MakeGenericMethod($type).Invoke($null, @($op)); if (-not $t.Wait(8000)) { exit 2 }; $t.Result }
foreach ($x in (Wait-Op ([Windows.Devices.Radios.Radio]::GetRadiosAsync()) ([System.Collections.Generic.IReadOnlyList[Windows.Devices.Radios.Radio]]))) {
  if ($x.Kind -eq 'Bluetooth') { [void](Wait-Op ($x.SetStateAsync('On')) ([Windows.Devices.Radios.RadioAccessStatus])) }
}
"""

# שם ידידותי לכל שירות, והאם הוא אמור לרוץ תמיד (אחרת מספיק שאינו מושבת)
SERVICES = {
    "bthserv": ("שירות התמיכה בבלוטוס", True),
    "Audiosrv": ("שמע של Windows", True),
    "AudioEndpointBuilder": ("בונה נקודות קצה של שמע של Windows", True),
    "mpssvc": ("חומת האש של Windows Defender", True),
    "PhoneSvc": ("שירות הטלפון", False),
    "BthAvctpSvc": ("שירות AVCTP", False),
    "BTAGService": ("שירות שער שמע של Bluetooth", False),
}


def _powershell(script, timeout=60):
    r = subprocess.run(["powershell", "-NoProfile", "-NonInteractive", "-Command", "[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script],
                       capture_output=True, encoding="utf-8", errors="replace", timeout=timeout,
                       creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    return r.returncode, r.stdout.strip()


def sound_devices():
    """(כמה רמקולים, כמה מיקרופונים) ש-Windows רואה."""
    try:
        return ctypes.windll.winmm.waveOutGetNumDevs(), ctypes.windll.winmm.waveInGetNumDevs()
    except (AttributeError, OSError):
        return None, None


def probe():
    """מה המצב במחשב. לא משנה כלום."""
    try:
        out = _powershell(PROBE)[1]
        facts = json.loads(out[out.index("{"):])
    except (OSError, subprocess.SubprocessError, ValueError) as exc:
        log.warning("doctor probe: %s", exc)
        facts = {}
    facts["old_windows"] = setup_bridge.old_windows()
    facts["call_bug"] = setup_bridge.call_bug()
    facts["developer"] = setup_bridge.developer_mode()
    facts["speakers"], facts["microphones"] = sound_devices()
    return facts


def _problem(key, title, steps, fix="", page="", target=""):
    """fix: "" רק ידני, "user" מתקנים לבד, "admin" צריך אישור מנהל. page: עמוד ההגדרות שעוזר לתקן ידנית."""
    return {"key": key, "title": title, "steps": steps, "fix": fix, "page": page, "target": target}


def _service(name, label):
    return _problem("service:" + name, f"השירות \"{label}\" לא פועל", [
        "לחץ על מקש Windows ועל R יחד.",
        "הקלד services.msc ולחץ Enter.",
        f"מצא ברשימה את \"{label}\" (השם הפנימי: {name}), ולחץ עליו פעמיים.",
        "בשדה \"סוג הפעלה\" בחר \"אוטומטי\", ולחץ \"החל\".",
        "לחץ \"התחל\", ואז \"אישור\".",
        "הפעל מחדש את המחשב.",
        "אם הכפתורים אפורים: תוכנת אנטי-וירוס או מנהל המחשב חוסמים את השינוי. פנה למי שמנהל את המחשב."],
        "admin", "services.msc", name)


def examine(facts, state):
    """רשימת התקלות, לפי הסדר שבו כדאי לתקן. state: מה שהחלון יודע על הטלפון."""
    found = []
    add = lambda *a, **k: found.append(_problem(*a, **k))

    if facts.get("old_windows"):
        add("old_windows", "גרסת Windows ישנה מדי", [
            "קול-פקס צריך Windows 11. ב-Windows 10 אין אפשרות לדבר דרך המחשב.",
            "פתח את \"הגדרות\" ← \"Windows Update\" ובדוק אם מוצע שדרוג ל-Windows 11.",
            "אם לא מוצע, צריך מחשב אחר."], page="ms-settings:windowsupdate")
        return found
    if facts.get("call_bug"):
        add("call_bug", "יש ב-Windows תקלה מוכרת בשיחות בלוטוס", [
            "פתח את \"הגדרות\" ← \"Windows Update\" ולחץ \"בדוק אם יש עדכונים\".",
            "התקן את כל מה שמוצע.",
            "אם לא מוצע: \"אפשרויות מתקדמות\" ← \"עדכונים אופציונליים\", וחפש את KB5143899 (או חדש ממנו).",
            "הפעל מחדש את המחשב."], page="ms-settings:windowsupdate")

    services = facts.get("services") or {}
    for name, (label, running) in SERVICES.items():
        s = services.get(name)
        if s and (s.get("start") == "Disabled" or running and s.get("status") != "Running"):
            found.append(_service(name, label))

    adapters, radio = facts.get("adapters"), facts.get("radio")
    broken = [a for a in adapters or [] if a.get("problem")]
    if adapters == [] and radio in ("None", None):
        add("no_adapter", "לא נמצא בלוטוס במחשב", [
            "אם זה מתאם בלוטוס USB: נתק אותו וחבר לשקע אחר, עדיף ישירות במחשב ולא במפצל.",
            "אם זה מחשב נייד: בדוק שאין מתג או מקש (עם Fn) שמכבה את האלחוט, ושמצב טיסה כבוי.",
            "פתח את \"מנהל ההתקנים\" (מקש Windows ← הקלד \"מנהל ההתקנים\"), ולחץ \"פעולה\" ← \"סרוק לאיתור שינויי חומרה\".",
            "אם עדיין אין שם \"Bluetooth\": התקן את מנהל ההתקן מאתר יצרן המחשב, או קנה מתאם בלוטוס USB."], page="devmgmt.msc")
    for a in broken:
        disabled = a["problem"] in (22, "CM_PROB_DISABLED")
        add("adapter", f"מתאם הבלוטוס {'מושבת' if disabled else 'לא פועל כראוי'}: {a.get('name')}", [
            "פתח את \"מנהל ההתקנים\" (מקש Windows ← הקלד \"מנהל ההתקנים\").",
            f"פתח את \"Bluetooth\", ולחץ לחיצה ימנית על \"{a.get('name')}\".",
            "בחר \"הפוך התקן לזמין\"." if disabled else f"בחר \"הסר התקן\" (קוד התקלה: {a['problem']}), ואז הפעל מחדש את המחשב. Windows יתקין אותו שוב.",
            "אם זה לא עוזר, התקן את מנהל ההתקן העדכני מאתר יצרן המחשב או המתאם."],
            fix="admin" if disabled else "", page="devmgmt.msc", target=a.get("id", ""))
    if radio in ("Off", "Disabled") and not broken:
        add("radio", "הבלוטוס במחשב כבוי", [
            "פתח את \"הגדרות\" ← \"Bluetooth והתקנים\".",
            "הפעל את המתג \"Bluetooth\" למעלה.",
            "אם המתג אפור או חסר: בדוק שמצב טיסה כבוי."], fix="user", page="ms-settings:bluetooth")

    if facts.get("developer") is False:
        add("developer", "\"מצב מפתח\" כבוי", [
            "לחץ \"פתח את ההגדרה\" (או \"הגדרות\" ← \"מערכת\" ← \"למפתחים\").",
            "הפעל את המתג \"מצב מפתח\" ואשר את האזהרה.",
            "חזור לכאן ולחץ \"בדוק שוב\".",
            "שים לב: המתג מאפשר ל-Windows להתקין גם תוכנות לא חתומות."], fix="admin", page="ms-settings:developers")
    elif facts.get("package") is False:
        add("package", "רכיב הקול לא רשום ב-Windows", [
            "סגור את קול-פקס דרך הסמל ליד השעון.",
            "הפעל מחדש את המחשב ופתח שוב את קול-פקס.",
            "אם זה חוזר: בדוק שהאנטי-וירוס לא מחק או חסם את HfpBridge.exe, והתקן מחדש את קול-פקס."], fix="user")

    if facts.get("privacy") == "Deny":
        add("privacy", "הגישה לשיחות טלפון חסומה בהגדרות הפרטיות", [
            "לחץ \"פתח את ההגדרה\" (או \"הגדרות\" ← \"פרטיות ואבטחה\" ← \"שיחות טלפון\").",
            "הפעל את כל המתגים בעמוד.",
            "חזור לכאן ולחץ \"בדוק שוב\"."], page="ms-settings:privacy-phonecalls")
    if facts.get("mic") == "Deny":
        add("mic", "הגישה למיקרופון חסומה, ולכן לא ישמעו אותך", [
            "לחץ \"פתח את ההגדרה\" (או \"הגדרות\" ← \"פרטיות ואבטחה\" ← \"מיקרופון\").",
            "הפעל את \"גישה למיקרופון\", את \"אפשר לאפליקציות לגשת למיקרופון\" ואת \"אפשר לאפליקציות שולחן עבודה לגשת\"."],
            page="ms-settings:privacy-microphone")
    for key, label, hint in (("speakers", "רמקול", "רמקולים או אוזניות"), ("microphones", "מיקרופון", "מיקרופון או אוזניות עם מיקרופון")):
        if facts.get(key) == 0:
            add(key, f"Windows לא מוצא {label}", [
                f"חבר {hint}.",
                "פתח את \"הגדרות\" ← \"מערכת\" ← \"צליל\" ובדוק שההתקן מופיע ונבחר.",
                "אם הוא לא מופיע: \"מנהל ההתקנים\" ← \"בקרי שמע\" ← לחיצה ימנית ← \"הפוך התקן לזמין\", או התקן מנהל התקן מאתר היצרן."],
                page="ms-settings:sound")

    if not state.get("connected"):
        if facts.get("phonelink"):
            add("phonelink", "התוכנה \"קישור לטלפון\" של Windows פועלת, ויכולה לתפוס את הטלפון", [
                "פתח את \"קישור לטלפון\" ← \"הגדרות\" ונתק ממנה את הטלפון.",
                "\"הגדרות\" ← \"אפליקציות\" ← \"אפליקציות הפעלה\", וכבה את \"קישור לטלפון\"."],
                fix="user", page="ms-settings:startupapps")
    return found


def phone_problem(state):
    """אחרי כל התיקונים והניסיון להתחבר: למה הטלפון עדיין לא מחובר. None אם הוא מחובר."""
    if state.get("connected"):
        if state.get("mode") != "at":
            return None
        return _problem("dial_only", "מחובר לחיוג בלבד, והקול נשאר בטלפון", [
            "לחץ בלשונית \"טלפון\" על \"נתק\".",
            "בחר שוב את הטלפון ברשימה.",
            "אם זה לא עוזר, בצע את הצימוד מחדש לפי ההוראות של \"הטלפון לא מתחבר\"."])
    repair = [
        "בטלפון: נתק כל אוזניית בלוטוס ודיבורית של רכב.",
        "בטלפון: ברשימת הבלוטוס, מחק את המחשב.",
        "במחשב: \"הגדרות\" ← \"Bluetooth והתקנים\" ← שלוש הנקודות ליד הטלפון ← \"הסר התקן\".",
        "הפעל מחדש את המחשב (התחל ← הפעלה מחדש).",
        "כבה והדלק את הטלפון, והדלק בו את הבלוטוס.",
        "במחשב: \"הגדרות\" ← \"Bluetooth והתקנים\" ← \"הוסף התקן\" ← \"Bluetooth\", ובחר את הטלפון.",
        "בדוק שאותו מספר מופיע בשני המסכים, ואשר בטלפון כל בקשה, גם לאנשי קשר ולשיחות.",
        "פתח את קול-פקס ובחר את הטלפון ברשימה."]
    if not state.get("devices"):
        return _problem("no_phone", "לא נמצא טלפון מצומד למחשב", [
            "בטלפון: הדלק את הבלוטוס, והשאר את מסך הבלוטוס פתוח כדי שהטלפון יהיה גלוי.",
            "קרב את הטלפון למחשב, עד מטר או שניים.",
            *repair[2:3], *repair[5:],
            "אם הטלפון מצומד ועדיין לא מופיע כאן: כנראה אין בו פרופיל דיבורית (Handsfree), ואז אי אפשר להשתמש בו."],
            page="ms-settings:bluetooth")
    return _problem("no_connect", "הטלפון מצומד, אבל לא מתחבר לשיחות", [
        "ודא שהטלפון דלוק, קרוב, והבלוטוס בו פועל.",
        "בחר את הטלפון ברשימה בלשונית \"טלפון\" והמתן עד דקה.",
        "אם לא התחבר, צמד מחדש, לפי הסדר:", *repair,
        "אם גם אז לא: בדוק שהטלפון משמיע שיחה באוזניית בלוטוס. אם גם שם אין קול, התקלה בטלפון."],
        page="ms-settings:bluetooth")


def user_fixes(problems):
    """התיקונים שלא צריכים אישור מנהל."""
    for p in problems:
        if p["fix"] != "user":
            continue
        try:
            if p["key"] == "radio":
                log.info("doctor: radio on, exit=%s", _powershell(RADIO_ON)[0])
            elif p["key"] == "package":
                setup_bridge.unpack()
                setup_bridge.register()
            elif p["key"] == "phonelink":
                log.info("doctor: close phone link, exit=%s", _powershell("Stop-Process -Name PhoneExperienceHost -Force")[0])
        except (OSError, subprocess.SubprocessError) as exc:
            log.warning("doctor %s: %s", p["key"], exc)


def admin_script(problems):
    """פקודות התיקון שצריכות מנהל, או ריק. רק גרשיים בודדים, כדי שהשורה תעבור בשלמותה."""
    lines = []
    for p in problems:
        if p["fix"] != "admin":
            continue
        if p["key"].startswith("service:") and p["target"] in SERVICES:
            n = p["target"]
            start = "auto" if SERVICES[n][1] and n != "bthserv" else "demand"
            lines.append(f"if ((Get-Service '{n}').StartType -eq 'Disabled' -or '{start}' -eq 'auto') {{ sc.exe config {n} start= {start} }}; Start-Service '{n}'")
        elif p["key"] == "developer":
            # reg.exe מוסיף ערך בלי לגעת בשאר. מדיניות של ארגון יכולה לחסום, ואז נשארות ההוראות הידניות
            lines.append(r"reg.exe add 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' /v AllowDevelopmentWithoutDevLicense /t REG_DWORD /d 1 /f /reg:64")
        elif p["key"] == "adapter" and p["target"]:
            device = p["target"].replace("'", "''")
            lines.append(f"Enable-PnpDevice -InstanceId '{device}' -Confirm:$false")
    return "; ".join(lines)


class _ShellInfo(ctypes.Structure):
    _fields_ = [("cbSize", wt.DWORD), ("fMask", ctypes.c_ulong), ("hwnd", wt.HWND), ("lpVerb", wt.LPCWSTR), ("lpFile", wt.LPCWSTR),
                ("lpParameters", wt.LPCWSTR), ("lpDirectory", wt.LPCWSTR), ("nShow", ctypes.c_int), ("hInstApp", wt.HINSTANCE),
                ("lpIDList", ctypes.c_void_p), ("lpClass", wt.LPCWSTR), ("hkeyClass", wt.HKEY), ("dwHotKey", wt.DWORD),
                ("hIcon", wt.HANDLE), ("hProcess", wt.HANDLE)]


def run_as_admin(script, seconds=90):
    """מריץ עם חלון האישור של Windows. False כשלא אישרו."""
    info = _ShellInfo(cbSize=ctypes.sizeof(_ShellInfo), fMask=0x40, lpVerb="runas", lpFile="powershell.exe", nShow=0,
                      lpParameters=subprocess.list2cmdline(["-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", script]))
    if not ctypes.windll.shell32.ShellExecuteExW(ctypes.byref(info)):
        return False
    wait, close = ctypes.windll.kernel32.WaitForSingleObject, ctypes.windll.kernel32.CloseHandle
    wait.argtypes, close.argtypes = [wt.HANDLE, wt.DWORD], [wt.HANDLE]
    if info.hProcess:
        wait(info.hProcess, seconds * 1000)
        close(info.hProcess)
    return True


def repair(state, say=lambda text: None, confirm=lambda key: False):
    """בודק, מתקן ובודק שוב. מחזיר (מה תוקן, מה נשאר). state["in_call"]: רק בודקים, לא נוגעים.
    state["allow_developer"]: המשתמש אישר להפעיל מצב מפתח. state["setup_waiting"]: חלון ההכנה פתוח, והוא ירשום את הרכיב בעצמו.
    confirm("phonelink"): שואלים את המשתמש לפני שסוגרים תוכנה אחרת."""
    say("בודק את המחשב…")
    before = examine(probe(), state)
    log.info("doctor: found %s", [p["key"] for p in before])
    if state.get("in_call") or not any(p["fix"] for p in before):
        return [], before
    say("מתקן את מה שאפשר…")
    skip = {"package"}
    if any(p["key"] == "phonelink" for p in before):
        if not confirm("phonelink"):
            skip.add("phonelink")
    user_fixes([p for p in before if p["key"] not in skip])
    script = admin_script([p for p in before if p["key"] != "developer" or state.get("allow_developer")])
    if script:
        say("אם Windows מבקש אישור לשינויים, לחץ \"כן\".")
        if not run_as_admin(script):
            log.info("doctor: admin was refused")
    late = [p for p in before if p["key"] == "package"]         # אחרי שהשירותים ומצב המפתח כבר פועלים
    if not state.get("setup_waiting") and any(p["key"] == "developer" for p in before) and setup_bridge.developer_mode():
        late = [_problem("package", "", [], "user")]
    user_fixes(late)
    say("בודק שוב…")
    after = examine(probe(), state)
    if state.get("setup_waiting"):
        after = [p for p in after if p["key"] != "package"]
    left = {(p["key"], p["target"]) for p in after}
    fixed = [p for p in before if p["fix"] and (p["key"], p["target"]) not in left and p["key"] != "phonelink"]
    log.info("doctor: fixed %s, left %s", [p["key"] for p in fixed], [p["key"] for p in after])
    return fixed, after


def report(fixed, problems, notes=()):
    """הכול בטקסט, להעתקה ולשליחה למי שעוזר. notes: מה עוד נעשה במחשב."""
    lines = ["פתרון תקלות של קול-פקס", "", *notes]
    lines += [f"✔ תוקן: {p['title']}" for p in fixed]
    if not problems:
        lines.append("✔ לא נמצאה תקלה.")
    for i, p in enumerate(problems, 1):
        lines += ["", f"{i}. {p['title']}", *(f"   - {s}" for s in p["steps"])]
    return "\n".join(lines)
