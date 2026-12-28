"""עדכונים: בודק בגיטלאב אם יצאה גרסה חדשה, מוריד אותה, ומחליף את קובץ התוכנה.

רק הקובץ של התוכנה מוחלף. אנשי הקשר, ההגדרות והצלצול נמצאים בקבצים נפרדים, ולא נוגעים בהם.
"""
import hashlib
import json
import logging
import os
import re
import shutil
import subprocess
import sys
import time
import urllib.error
import urllib.request

import install
import setup_bridge

log = logging.getLogger("BTPhone")
HOME = "https://gitlab.com/YAHBDK/diburit"
# גיטלאב מגביל את מספר הפניות, ובשנייה יותר מבראשונה. לכן היא רק גיבוי
FEEDS = (HOME + "/-/raw/main/latest.json",
         "https://gitlab.com/api/v4/projects/YAHBDK%2Fdiburit/repository/files/latest.json/raw?ref=main")
FILES = "https://gitlab.com/"       # מורידים רק מכאן
VERSIONS = tuple(f.replace("latest.json", "versions.json") for f in FEEDS)      # כל הגרסאות, לחזרה לגרסה קודמת
OLDEST = "1.18.1"                   # גרסאות ישנות מזו בודקות עדכון כל דקה, וגיטלאב חוסם אותן
LIMIT = 200_000_000
HAVE_FEED = False                   # הכתובות כאן הן של דיבורית המקורית. עדכון משם היה מחליף את קול-פקס
_etags, _last = {}, None


def enabled():
    """רק התוכנה הארוזה מעדכנת את עצמה, לא הרצה מקוד המקור."""
    return HAVE_FEED and bool(getattr(sys, "frozen", False))


def number(text):
    """"1.16.0" -> (1, 16, 0, 0)"""
    if not re.fullmatch(r"\d{1,5}(\.\d{1,5}){1,3}", text):
        raise ValueError("bad version")
    parts = [int(x) for x in text.split(".")]
    return tuple(parts + [0] * (4 - len(parts)))


def short(text):
    """"1.16.0.0" -> "1.16", כמו שהמשתמש מכיר"""
    return re.sub(r"(\.0){1,2}$", "", text) if text.count(".") > 1 else text


def _open(url, headers=(), timeout=15):
    return urllib.request.urlopen(urllib.request.Request(
        url, headers={"User-Agent": "Diburit", "Cache-Control": "no-cache", **dict(headers)}), timeout=timeout)


def check():
    """מחזיר {"version", "notes", "url", "sha256", "size"} אם יש גרסה חדשה, אחרת None. זורק שגיאה כשאי אפשר לבדוק."""
    for feed in FEEDS:
        try:
            _read(feed)
            break
        except (OSError, ValueError, KeyError):
            if feed == FEEDS[-1]:
                raise
    return _last if _last and number(_last["version"]) > number(setup_bridge.VERSION) else None


def _entry(data):
    """גרסה אחת מתוך הקובץ באתר, אחרי בדיקה שהכול תקין."""
    mine = data["portable" if install.portable() else "setup"]
    new = {"version": data["version"], "notes": str(data.get("notes", ""))[:600], "url": mine["url"],
           "sha256": mine["sha256"].lower(), "size": int(mine["size"])}
    number(new["version"])
    if not new["url"].startswith(FILES) or not re.fullmatch("[0-9a-f]{64}", new["sha256"]) or not 0 < new["size"] < LIMIT:
        raise ValueError("bad feed")
    return new


def _read(feed):
    global _last
    try:
        with _open(feed, {"If-None-Match": _etags[feed]} if feed in _etags else {}) as r:
            tag, data = r.headers.get("ETag", ""), json.loads(r.read(100_000))
        new = _entry(data)
        _etags.clear()                  # "לא השתנה" נכון רק מול הכתובת שממנה בא מה ששמור
        if tag:
            _etags[feed] = tag
        _last = new
    except urllib.error.HTTPError as exc:
        if exc.code != 304:             # 304: שום דבר לא השתנה מהבדיקה הקודמת
            raise


def older():
    """הגרסאות שפורסמו לפני הנוכחית, מהחדשה לישנה, באותו מבנה כמו check. זורק שגיאה כשאי אפשר לבדוק."""
    for feed in VERSIONS:
        try:
            with _open(feed) as r:
                data = json.loads(r.read(1_000_000))
            found = [{**_entry(x), "date": str(x.get("date", ""))[:10]} for x in data]
            break
        except (OSError, ValueError, KeyError, TypeError):
            if feed == VERSIONS[-1]:
                raise
    found = [x for x in found if number(OLDEST) <= number(x["version"]) < number(setup_bridge.VERSION)]
    return sorted(found, key=lambda x: number(x["version"]), reverse=True)


def folder():
    return os.path.join(install.data_dir(), "update")


def clean():
    """מוחק את הקובץ שהורד לעדכון הקודם."""
    shutil.rmtree(folder(), ignore_errors=True)


def download(new, progress=lambda percent: None):
    """מוריד ובודק שהקובץ שלם ושזה בדיוק הקובץ שפורסם. מחזיר את הנתיב שלו."""
    clean()
    os.makedirs(folder(), exist_ok=True)
    path = os.path.join(folder(), "Diburit-new.exe")
    done, digest = 0, hashlib.sha256()
    with _open(new["url"], timeout=30) as r, open(path, "wb") as out:
        while block := r.read(1 << 16):
            done += len(block)
            if done > new["size"]:
                break
            digest.update(block)
            out.write(block)
            progress(done * 100 // new["size"])
    if done != new["size"] or digest.hexdigest() != new["sha256"]:
        clean()
        raise ValueError(f"the file is not whole: {done} of {new['size']}")
    return path


def launch(path, *args):
    # בלי זה, תוכנה ארוזה שמפעילה תוכנה ארוזה משתמשת בתיקייה הזמנית של הקודמת
    subprocess.Popen([path, *args], env={**os.environ, "PYINSTALLER_RESET_ENVIRONMENT": "1"}, cwd=os.path.dirname(path))


def start(path, hidden):
    """מפעיל את הקובץ החדש, והוא יחליף את הנוכחי אחרי שנסגור."""
    launch(path, "--update", sys.executable, *(["--tray"] if hidden else []))


def replace(target, args=(), tries=60):
    """רץ מתוך הקובץ החדש: מחכה שהתוכנה תיסגר, מחליף את הקובץ שלה ומפעיל אותה. אם לא הצליח, מפעיל את הישנה."""
    ok = False
    for i in range(tries):
        try:
            shutil.copyfile(sys.executable, target + ".new")
            os.replace(target + ".new", target)         # בבת אחת: כיבוי באמצע לא משאיר חצי קובץ
            ok = True
            break
        except OSError as exc:                          # התוכנה עוד לא נסגרה
            if i == tries - 1:
                log.error("update: %s", exc)
            time.sleep(.5)
    if ok and os.path.normcase(os.path.realpath(target)) == os.path.normcase(os.path.realpath(install.installed_exe())):
        try:
            install.list_in_windows(os.path.getsize(target))
        except OSError as exc:
            log.warning("update list: %s", exc)
    if not ok:
        install._remove(target + ".new")
    log.info("update to %s: %s", setup_bridge.VERSION, "ok" if ok else "failed")
    launch(target, *args, "--updated" if ok else "--update-failed")
    return ok
