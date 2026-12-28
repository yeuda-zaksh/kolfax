import os, sys, tempfile, json, time
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
import contacts as c, install, tray
d = tempfile.mkdtemp(); p = os.path.join(d, "contacts.json")
json.dump([{"name": "ישן", "number": "02-111"}], open(p, "w", encoding="utf-8"), ensure_ascii=False)
b = c.ContactBook(p); assert b.view("A")[0]["name"] == "ישן"
raw = ("BEGIN:VCARD\r\nVERSION:2.1\r\nN;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:=D7=93=D7=95;=\r\n=D7=9E=D7=A9=D7=94;;;\r\nTEL;CELL:+972-50-123-4567\r\nTEL;HOME:02-5555555\r\nEND:VCARD\r\n"
       "BEGIN:VCARD\r\nVERSION:3.0\r\nFN:אבא\r\nN:;אבא;;;\r\nitem1.TEL;TYPE=CELL:052 7654321\r\nEND:VCARD\r\n").encode()
assert b.import_phone("A", raw, "טלפון") == 3
assert b.find("0501234567", "A") == "משה דו", b.view("A"); assert b.find("0501234567", "B") == ""
assert b.find("972527654321", "A") == "אבא" and b.find("", "A") == "" and b.find("100", "A") == ""
row = next(r for r in b.view("A") if r["name"] == "אבא"); b.change("A", row, "אבא שלי", "0527654321")
row = next(r for r in b.view("A") if r["number"].startswith("02-5") or r["number"] == "025555555"); b.change("A", row)
b.add("A", "חדש", "03-1"); b.add("", "כללי", "04-1"); b.import_phone("A", raw)
b = c.ContactBook(p); names = [r["name"] for r in b.view("A")]
assert sorted(names) == sorted(["ישן", "משה דו", "אבא שלי", "חדש", "כללי"]), names
assert [r["name"] for r in b.view("B")] == ["ישן", "כללי"] or len(b.view("B")) == 2
assert b.import_phone("A", b"") == 0 and len(b.view("A")) == 5
calls = b"BEGIN:VCARD\r\nN:\r\nTEL:0501234567\r\nX-IRMC-CALL-DATETIME;MISSED:20261223T101500\r\nEND:VCARD\r\nBEGIN:VCARD\r\nTEL:1\r\nX-IRMC-CALL-DATETIME;TYPE=DIALED:20261223T111500\r\nEND:VCARD\r\n"
assert b.import_calls("A", calls) == 2 and [x["kind"] for x in b.calls("A")] == ["DIALED", "MISSED"]
open(p, "w").write("{bad"); assert c.ContactBook(p).view("A") == [] and os.path.exists(p + ".bad")
l = os.path.join(d, "קיצור דרך.lnk"); install.shortcut(l, r"C:\Windows\notepad.exe"); assert os.path.getsize(l) > 100
print("units OK")

# התקנה והסרה בתיקיות זמניות ובמפתח רישום נפרד; בלי הפעלה אוטומטית ובלי נגיעה ברכיב הרשום
import tempfile, sys, winreg, setup_bridge
t = tempfile.mkdtemp(); os.environ.update(LOCALAPPDATA=t, KD_SHORTCUTS=os.path.join(t, "קיצורים")); os.mkdir(os.environ["KD_SHORTCUTS"])
install.UNINSTALL = r"Software\KolFaxTest"; started = []; install.autostart = started.append; setup_bridge.unregister = lambda: None; install.tray.tell_running = lambda *a: None
old = os.path.join(t, "קיצורים", install.OLD_NAME + ".lnk"); open(old, "w").close(); new = os.path.join(t, "קיצורים", install.NAME + ".lnk")
assert install.install() == "" and os.path.exists(install.installed_exe()) and os.path.exists(new) and not os.path.exists(old) and started == [True]
with winreg.OpenKey(winreg.HKEY_CURRENT_USER, install.UNINSTALL) as k: assert winreg.QueryValueEx(k, "DisplayName")[0] == install.NAME == "קול-פקס" and winreg.QueryValueEx(k, "Publisher")[0] == "מבוסס על דיבורית של \u200e@YAHBDK"
d = install.data_dir(); mine = os.path.join(d, "contacts.json"); other = os.path.join(d, "של המשתמש.txt")
for f in (mine, other): open(f, "w").close()
os.makedirs(os.path.join(d, "bridge-1.22.0.0")); install.uninstall(False); assert os.path.exists(mine) and not os.path.exists(new) and not os.path.exists(os.path.join(d, "bridge-1.22.0.0")) and started[-1] is False
try: winreg.OpenKey(winreg.HKEY_CURRENT_USER, install.UNINSTALL); raise AssertionError("הרישום נשאר")
except FileNotFoundError: pass
install.uninstall(True); assert not os.path.exists(mine) and os.path.exists(other), "נמחק קובץ זר"
install.delete_self(); import time
for _ in range(40):
    if not os.path.exists(os.path.dirname(install.installed_exe())): break
    time.sleep(.25)
else: raise AssertionError("הקובץ לא נמחק")
sys.frozen = True; assert install.needed() and not install.portable() and install.home() == install.data_dir()
m = os.path.join(t, "ארוז", "bridge"); os.makedirs(m); sys._MEIPASS = os.path.dirname(m); assert install.needed()
open(os.path.join(m, "portable.txt"), "w").close(); real = sys.executable; sys.executable = os.path.join(t, "דיבורית.exe")
assert install.portable() and not install.needed() and install.home() == t and "~בדיקה.tmp" not in os.listdir(t)
sys.executable = os.path.join(t, "אין", "x.exe"); assert install.home() == install.data_dir(); sys.executable = real; del sys._MEIPASS, sys.frozen
import shutil; shutil.rmtree(t); print("install OK")

from calls_view import length, when
from datetime import datetime
now = datetime(2026, 12, 23, 20, 0); assert [length(x) for x in (5, 95, 3725)] == ["0:05", "1:35", "1:02:05"]
assert [when(x, now) for x in ("20261223T101500", "20261222T0905", "20261201T101500", "20250101T101500", "")] == ["היום 10:15", "אתמול 09:05", "1/12 10:15", "1/1/2025 10:15", ""]
f = os.path.join(tempfile.mkdtemp(), "c.json"); b = c.ContactBook(f); b.add_call("A", "050-1111111", "RECEIVED", "20261223T101500", 95); b.add_call("A", "050-1111111", "RECEIVED", "20261223T120000", 7)
vc = "".join(f"BEGIN:VCARD\nTEL:+972501111111\nX-IRMC-CALL-DATETIME;{k}:{t}\nEND:VCARD\n" for k, t in (("RECEIVED", "20261223T101610"), ("RECEIVED", "20261223T120030"), ("MISSED", "20261223T101600"))).encode()
b.import_calls("A", vc); b.import_calls("A", vc); assert [(x["kind"], x.get("secs")) for x in b.calls("A")] == [("RECEIVED", 7), ("RECEIVED", 95), ("MISSED", None)], b.calls("A"); print("durations OK")
