"""התקנה עצמית: מעתיק את רכיב הדיבורית לתיקייה קבועה בכונן C ורושם אותו ב-Windows."""
import filecmp
import logging
import os
import re
import shutil
import subprocess
import sys
import winreg

log = logging.getLogger("BTPhone")
VERSION = "1.22.0.0"     # חייב להתאים ל-AppxManifest.xml
FILES = ("HfpBridge.exe", "AppxManifest.xml", "logo.png")


def bridge_dir():
    return os.path.join(os.environ["LOCALAPPDATA"], "KosherDialer", "bridge-" + VERSION)


def unpack():
    """מחזיר את נתיב HfpBridge.exe בתיקייה הקבועה."""
    src = os.path.join(getattr(sys, "_MEIPASS", os.path.dirname(os.path.abspath(__file__))), "bridge")
    dst = bridge_dir()
    os.makedirs(dst, exist_ok=True)
    for f in FILES:
        a, b = os.path.join(src, f), os.path.join(dst, f)
        if not os.path.exists(b) or not filecmp.cmp(a, b, shallow=False):
            try:
                shutil.copyfile(a, b)
            except OSError as exc:      # למשל עותק שני של התוכנה פתוח
                log.warning("unpack %s: %s", f, exc)
    return os.path.join(dst, "HfpBridge.exe")


def command():
    """הדרך להפעיל את הרכיב כך ש-Windows יכיר בו כתוכנה מותקנת: דרך הכינוי שנוצר ברישום."""
    exe = unpack()
    name = "KosherDialerBridge.exe"
    alias = os.path.join(os.environ["LOCALAPPDATA"], "Microsoft", "WindowsApps", name)
    if not os.path.lexists(alias):
        alias = next((p for d in os.environ.get("PATH", "").split(os.pathsep) if d
                      for p in [os.path.join(d, name)] if os.path.lexists(p)), None)
    return [alias or exe]


def developer_mode():
    try:
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE,
                            r"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock",
                            0, winreg.KEY_READ | winreg.KEY_WOW64_64KEY) as k:
            return winreg.QueryValueEx(k, "AllowDevelopmentWithoutDevLicense")[0] == 1
    except OSError:
        return False


def open_developer_settings():
    os.startfile("ms-settings:developers")


def open_phone_privacy():
    os.startfile("ms-settings:privacy-phonecalls")


CALLS_BUILD = 20348      # לפי התיעוד של מיקרוסופט, מכאן יש ב-Windows את החלק שמחייג, עונה ומעביר את הקול
OLD_WINDOWS = ("ב-Windows שבמחשב הזה חסר החלק שמחייג, עונה ומעביר את הקול, "
               "ולכן אי אפשר לדבר בו דרך המחשב. כדי להשתמש בדיבורית צריך Windows 11.")
MISSING = "Windows.ApplicationModel.Calls"       # מופיע בשגיאה של Windows כשהחלק הזה חסר (דיווח של משתמש, 2026-12-25)


def old_windows():
    return sys.getwindowsversion().build < CALLS_BUILD


def call_bug():
    """מספר הגרסה של Windows, אם זו גרסה שמיקרוסופט קלקלה בה את שיחות הבלוטוס (KB5135566, תוקן ב-KB5143899). אחרת ריק.
    אותו טווח נמצא גם ב-HfpBridge.cs."""
    try:
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\Microsoft\Windows NT\CurrentVersion", 0, winreg.KEY_READ | winreg.KEY_WOW64_64KEY) as k:
            ubr = winreg.QueryValueEx(k, "UBR")[0]
    except OSError:
        return ""
    build = sys.getwindowsversion().build
    return f"{build}.{ubr}" if build in (26100, 26200, 26300) and 10248 <= ubr < 10253 else ""


def open_windows_update():
    os.startfile("ms-settings:windowsupdate")


def explain(err):
    """הודעת השגיאה של Windows, במילים פשוטות. הנוסח המלא נשאר ביומן."""
    if "80073d0a" in err.lower():
        return ("שירות חומת האש של Windows כבוי במחשב הזה, ובלעדיו Windows לא רושם את הרכיב.\n\n"
                "מה עושים:\n"
                "1. פותחים בתפריט התחל את \"שירותים\" (services.msc).\n"
                "2. לחיצה כפולה על \"חומת האש של Windows Defender\".\n"
                "3. בסוג ההפעלה בוחרים \"אוטומטי\" ולוחצים אישור.\n"
                "4. מפעילים מחדש את המחשב ופותחים שוב את דיבורית.\n\n"
                "אם אי אפשר לשנות את זה, כנראה תוכנה אחרת או הגדרה במחשב כיבתה את השירות.")
    code = re.search(r"0x[0-9A-Fa-f]{8}", err)
    return "הפעל מחדש את המחשב ופתח שוב את דיבורית.\nהפרטים המלאים נשמרו ביומן." + (f"\n\nקוד השגיאה: {code[0]}" if code else "")


def unregister():
    """מסיר מ-Windows את רכיב הדיבורית, בהסרת התוכנה."""
    try:
        subprocess.run(["powershell", "-NoProfile", "-NonInteractive", "-Command",
                        "Get-AppxPackage KosherDialer.* | Remove-AppxPackage"],
                       capture_output=True, timeout=90, creationflags=subprocess.CREATE_NO_WINDOW)
    except (OSError, subprocess.TimeoutExpired) as exc:
        log.warning("unregister: %s", exc)


def register():
    """מחזיר "" בהצלחה, אחרת את הודעת השגיאה של Windows."""
    # מסירים קודם כל רישום ישן או שבור, ואז רושמים נקי
    script = ("[Console]::OutputEncoding=[Text.Encoding]::UTF8;"
              "foreach($p in @(Get-AppxPackage KosherDialer.*)){"
              "try{$p|Remove-AppxPackage -ErrorAction Stop; Write-Output ('removed '+$p.PackageFullName)}"
              "catch{Write-Output ('remove failed: '+$_.Exception.Message)}};"
              "try{Add-AppxPackage -Register (Join-Path $env:KD_DIR 'AppxManifest.xml') "
              "-ForceTargetApplicationShutdown -ErrorAction Stop}"
              "catch{Write-Output $_.Exception.Message; exit 1}")
    try:
        r = subprocess.run(
            ["powershell", "-NoProfile", "-NonInteractive", "-Command", script],
            capture_output=True, encoding="utf-8", errors="replace", timeout=90,
            env={**os.environ, "KD_DIR": bridge_dir()},
            creationflags=subprocess.CREATE_NO_WINDOW)
    except (OSError, subprocess.TimeoutExpired) as exc:
        return str(exc)
    log.info("register: exit=%s %s %s", r.returncode, r.stdout.strip(), r.stderr.strip())
    return "" if r.returncode == 0 else (r.stdout.strip() or r.stderr.strip() or "שגיאה לא ידועה")
