"""התקנה חד-פעמית: העתקה למחשב, קיצורי דרך, ועלייה עם Windows. בלי הרשאות מנהל."""
import ctypes
import logging
import os
import shutil
import subprocess
import sys
import time
import winreg
from ctypes import wintypes as w

import fax
import setup_bridge
import tray

log = logging.getLogger("BTPhone")
RUN = r"Software\Microsoft\Windows\CurrentVersion\Run"
UNINSTALL = r"Software\Microsoft\Windows\CurrentVersion\Uninstall\KolFax"
NAME = "קול-פקס"
OLD_NAME = "KolFax"
MAKER = "YAHBDK"
LISTED = "קול-פקס"        # היצרן שמופיע ב"אפליקציות מותקנות". הקרדיט לדיבורית נמצא בהגדרות, ב-NOTICE וב-README
CREDIT = f"\u202bמבוסס על דיבורית, תוכנה בקוד פתוח של \u202a@{MAKER}\u202c\u202c"
# מה שהתוכנה שומרת. מוחקים רק את אלה, ורק אם המשתמש ביקש
OWN_FILES = ("contacts.json", "contacts.json.bad", "settings.json", "ringtone.wav", "ringtone.new.wav", "ringtone.new", "crash.txt", "log.txt", "log.txt.1", "log.txt.2",
             "mic-muted.txt", "speakers-muted.txt", "line.txt", "fax-heard.wav")


def data_dir():
    d = os.path.join(os.environ["LOCALAPPDATA"], "KolFax")
    os.makedirs(d, exist_ok=True)
    return d


def installed_exe():
    return os.path.join(os.environ["LOCALAPPDATA"], "Programs", "KolFax", "KolFax.exe")


def portable():
    """הגרסה הניידת נבנית עם קובץ סימון בפנים."""
    return os.path.exists(os.path.join(getattr(sys, "_MEIPASS", ""), "bridge", "portable.txt")) if hasattr(sys, "_MEIPASS") else False


def home():
    """איפה שומרים הכול: בגרסה ניידת ליד הקובץ, ואם אי אפשר לכתוב שם - במחשב."""
    if portable():
        d = os.path.dirname(sys.executable)
        try:
            probe = os.path.join(d, "~בדיקה.tmp")
            with open(probe, "w"):
                pass
            os.remove(probe)
            return d
        except OSError:
            pass
    return data_dir()


def needed():
    """האם זה קובץ ההתקנה, ולא התוכנה שכבר מותקנת או הגרסה הניידת."""
    return bool(getattr(sys, "frozen", False)) and not portable() and \
        os.path.normcase(os.path.realpath(sys.executable)) != os.path.normcase(os.path.realpath(installed_exe()))


def autostart(on=None):
    """on=None: בדיקה בלבד."""
    with winreg.CreateKeyEx(winreg.HKEY_CURRENT_USER, RUN, 0, winreg.KEY_READ | winreg.KEY_WRITE) as k:
        if on:
            winreg.SetValueEx(k, "KolFax", 0, winreg.REG_SZ, f'"{installed_exe()}" --tray')
        elif on is False:
            try:
                winreg.DeleteValue(k, "KolFax")
            except FileNotFoundError:
                pass
        try:
            return bool(winreg.QueryValueEx(k, "KolFax")[0])
        except FileNotFoundError:
            return False


def _guid(s):
    b = (ctypes.c_byte * 16)()
    ctypes.oledll.ole32.CLSIDFromString(s, b)
    return b


def shortcut(lnk, target):
    """IShellLinkW ישירות, כי הדרך הרגילה נכשלת בשמות בעברית."""
    ole = ctypes.oledll.ole32
    ole.CoInitialize(None)
    link, pf = ctypes.c_void_p(), ctypes.c_void_p()

    def call(obj, i, *args):
        types = [ctypes.c_void_p] + [type(a) for a in args]
        vt = ctypes.cast(obj, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p)))[0]
        return ctypes.WINFUNCTYPE(ctypes.HRESULT, *types)(vt[i])(obj, *args)
    try:
        ole.CoCreateInstance(_guid("{00021401-0000-0000-C000-000000000046}"), None, 1,
                             _guid("{000214F9-0000-0000-C000-000000000046}"), ctypes.byref(link))
        call(link, 20, w.LPCWSTR(target))
        call(link, 9, w.LPCWSTR(os.path.dirname(target)))
        iid = _guid("{0000010B-0000-0000-C000-000000000046}")
        call(link, 0, ctypes.cast(iid, ctypes.c_void_p), ctypes.cast(ctypes.byref(pf), ctypes.c_void_p))
        call(pf, 6, w.LPCWSTR(lnk), w.BOOL(True))
    finally:
        for o in (pf, link):
            if o:
                release = ctypes.cast(o, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p)))[0][2]
                ctypes.WINFUNCTYPE(ctypes.c_ulong, ctypes.c_void_p)(release)(o)
        ole.CoUninitialize()


def folder(csidl):
    if os.environ.get("KD_SHORTCUTS"):      # לבדיקות: לא לגעת בשולחן העבודה
        return os.environ["KD_SHORTCUTS"]
    buf = ctypes.create_unicode_buffer(260)
    ctypes.windll.shell32.SHGetFolderPathW(None, csidl, None, 0, buf)
    return buf.value


def desktop_link():
    return os.path.join(folder(0x10), NAME + ".lnk")


def list_in_windows(size):
    """הרישום שמציג את התוכנה בהגדרות Windows, תחת "אפליקציות מותקנות"."""
    exe = installed_exe()
    with winreg.CreateKeyEx(winreg.HKEY_CURRENT_USER, UNINSTALL, 0, winreg.KEY_WRITE) as k:
        for name, val in (("DisplayName", NAME), ("Publisher", LISTED), ("DisplayVersion", setup_bridge.VERSION),
                          ("DisplayIcon", exe), ("InstallLocation", os.path.dirname(exe)),
                          ("InstallDate", time.strftime("%Y%m%d")), ("UninstallString", f'"{exe}" --uninstall')):
            winreg.SetValueEx(k, name, 0, winreg.REG_SZ, val)
        for name, val in (("NoModify", 1), ("NoRepair", 1), ("EstimatedSize", size // 1024)):
            winreg.SetValueEx(k, name, 0, winreg.REG_DWORD, val)


def _remove(path):
    try:
        os.remove(path)
    except FileNotFoundError:
        pass
    except OSError as exc:
        log.warning("remove %s: %s", path, exc)


def remove_extension(home):
    """התוסף לדפדפן הוסר מהתוכנה. מוחקים את מה שגרסה קודמת העתיקה למחשב, ורק את זה."""
    d = os.path.join(home, "תוסף לדפדפן")
    for f in ("background.js", "icon.png", "manifest.json", "page.js"):
        _remove(os.path.join(d, f))
    try:
        os.rmdir(d)                         # רק אם לא נשאר בה כלום
    except OSError:
        pass


def uninstall(with_data):
    """מסיר את התוכנה. אנשי הקשר וההגדרות נשארים, אלא אם ביקשו למחוק גם אותם."""
    tray.tell_running(tray.WM_QUITAPP)
    time.sleep(1.5)
    autostart(False)
    for csidl in (0x10, 2):
        for name in (NAME, OLD_NAME):
            _remove(os.path.join(folder(csidl), name + ".lnk"))
    setup_bridge.unregister()
    data = data_dir()
    for d in os.listdir(data):
        if d.startswith("bridge-"):
            shutil.rmtree(os.path.join(data, d), ignore_errors=True)
    shutil.rmtree(os.path.join(data, "update"), ignore_errors=True)
    remove_extension(data)
    fax.restore()                           # מיקרופון או רמקול שנשארו מושתקים, לפני שמוחקים את הרישום שלהם
    if with_data:
        for h in log.handlers[:]:           # היומן עדיין פתוח אצלנו
            log.removeHandler(h)
            h.close()
        for f in OWN_FILES:
            _remove(os.path.join(data, f))
        for d in ("speech", "rings"):
            shutil.rmtree(os.path.join(data, d), ignore_errors=True)
        try:
            os.rmdir(data)                  # רק אם לא נשאר בה כלום
        except OSError:
            pass
    try:
        winreg.DeleteKey(winreg.HKEY_CURRENT_USER, UNINSTALL)
    except FileNotFoundError:
        pass


def delete_self():
    """קובץ שפועל לא יכול למחוק את עצמו, אז פקודה קצרה מחכה שהוא ייסגר."""
    exe = installed_exe()
    subprocess.Popen('cmd /d /c "for /l %i in (1,1,30) do if exist "%KD_EXE%" (del /q "%KD_EXE%" & ping -n 2 127.0.0.1 >nul)'
                     ' & rmdir "%KD_DIR%""', cwd=os.environ["TEMP"], creationflags=subprocess.CREATE_NO_WINDOW,
                     env={**os.environ, "KD_EXE": exe, "KD_DIR": os.path.dirname(exe)})


def install(desktop=True, start=True):
    """מחזיר "" בהצלחה, אחרת הודעת שגיאה."""
    try:
        dst = installed_exe()
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        tray.tell_running(tray.WM_QUITAPP)          # סוגר גרסה קודמת לפני שמחליפים
        for i in range(40):
            try:
                shutil.copyfile(sys.executable, dst + ".new")
                os.replace(dst + ".new", dst)
                break
            except PermissionError:
                if i == 39:
                    return "התוכנה הקודמת עדיין פתוחה. סגור אותה ליד השעון (לחיצה ימנית ← יציאה) ונסה שוב."
                time.sleep(.5)
        old = os.path.join(os.path.dirname(sys.executable), "contacts.json")
        new = os.path.join(data_dir(), "contacts.json")
        if os.path.exists(old) and not os.path.exists(new):
            shutil.copyfile(old, new)
        autostart(start)
        for csidl in (0x10, 2):                     # שולחן העבודה, תפריט התחל
            _remove(os.path.join(folder(csidl), OLD_NAME + ".lnk"))
            if csidl == 0x10 and not desktop:
                continue
            try:
                shortcut(os.path.join(folder(csidl), NAME + ".lnk"), dst)
            except OSError as exc:
                log.warning("shortcut: %s", exc)
        list_in_windows(os.path.getsize(dst))
        remove_extension(data_dir())
        return ""
    except OSError as exc:
        return str(exc)
