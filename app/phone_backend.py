"""שכבת הטלפון: דיבורית מלאה דרך Windows (HfpBridge), וגיבוי של חיוג בלבד ב-AT."""
import base64
import json
import logging
import os
import re
import socket
import subprocess
import sys
import threading
import time

import diag
import ringer
import setup_bridge
from contacts import norm

log = logging.getLogger("BTPhone")

REASONS = {
    "WindowsBug": "בגרסת Windows הזו יש תקלה ידועה בשיחות בלוטוס. "
                  "התקן את עדכון KB5143899 או חדש ממנו דרך Windows Update (גם תחת 'עדכונים אופציונליים'), "
                  "הפעל מחדש את המחשב ונסה שוב.",
    "DeniedBySystem": "Windows סירב לתת לתוכנה הרשאת דיבורית. ודא שההכנה החד-פעמית "
                      "הושלמה, ושהטלפון לא מחובר דרך 'קישור לטלפון'.",
    "DeniedByUser": "הגישה לשיחות נחסמה בהגדרות הפרטיות של Windows.",
    "PrivacyPhoneCalls": "ההרשאה \"שיחות טלפון\" חסומה ב-Windows. לחץ על \"פתח הרשאות\", "
                         "הפעל שם את כל המתגים, ואז לחץ \"נסה שוב\".",
    "NotRegistered": "Windows לא רשם את התוכנה כדיבורית. בדוק שהמתגים ב\"פתח הרשאות\" "
                     "פעילים ושכל עדכוני Windows מותקנים. אם כן, מחק את הטלפון מרשימת הבלוטוס, צמד מחדש ונסה שוב.",
    "Timeout": "Windows לא ענה בזמן. כבה והדלק את הבלוטוס בטלפון ונסה שוב.",
    "NoLine": "הטלפון לא פתח קו שיחה. ודא שהבלוטוס בו פועל ושהוא לא מחובר לדיבורית אחרת.",
    "NoCalls": "הטלפון מצומד למחשב, אבל לא התחבר לשיחות. נסה לפי הסדר:\n"
               "1. נתק מהטלפון אוזנייה או דיבורית רכב, אם יש.\n"
               "2. מחק את הצימוד, גם במחשב וגם בטלפון.\n"
               "3. הפעל מחדש את המחשב.\n"
               "4. צמד שוב, ואשר בטלפון כל בקשה שמופיעה.",
    "NoDevice": "הטלפון לא נמצא. סרוק שוב.",
    "NoBridge": "רכיב הדיבורית HfpBridge.exe חסר או לא נפתח.",
    "Closed": "רכיב הדיבורית נסגר באמצע. נסה שוב.",
}

# פקודות שהמשתמש ביקש ולא הצליחו
FAILED = {
    "dial": "החיוג לא הצליח. נסה שוב.",
    "dialmore": "החיוג לשיחה הנוספת לא הצליח. השיחה הראשונה נשארה.",
    "answer": "המענה מהמחשב לא הצליח. אפשר לענות בטלפון עצמו.",
    "reject": "דחיית השיחה לא הצליחה. נסה שוב.",
    "park": "המענה בהמתנה לא הצליח. אפשר לענות כרגיל.",
    "resume": "החזרה לשיחה לא הצליחה. נסה שוב, או חזור בטלפון עצמו.",
    "end": "ניתוק השיחה לא הצליח. נסה שוב.",
    "mute": "ההשתקה לא הצליחה, והמיקרופון עדיין פתוח!",
    "unmute": "המיקרופון עדיין מושתק. נסה שוב.",
    "second": "המעבר לשיחה השנייה לא הצליח. אפשר לעשות זאת בטלפון עצמו.",
    "rejectsecond": "דחיית השיחה לא הצליחה. נסה שוב.",
    "dtmf": "ההקשה לא עברה לשיחה. נסה שוב.",
    "topc": "הקול לא עבר למחשב. נסה שוב.",
    "tophone": "הקול לא עבר לטלפון. נסה שוב.",
}

DIAL_WAIT = 20              # שניות


def base_dir():
    if getattr(sys, "frozen", False):
        return os.path.dirname(sys.executable)
    return os.path.dirname(os.path.abspath(__file__))


def mac_from_id(device_id):
    """כתובת הטלפון מתוך מזהה ההתקן: ...&AABBCCDDEEFF_C00000000#..."""
    m = re.search(r"([0-9A-Fa-f]{12})_C[0-9A-Fa-f]+", device_id)
    return ":".join(re.findall("..", m.group(1).upper())) if m else ""


def clean_number(number):
    return re.sub(r"[^\d+*#]", "", number)


def find_number(text):
    """מספר הטלפון מתוך טקסט שהועתק, גם עם מקפים, רווחים או מילים מסביב. ריק כשאין."""
    text = re.sub(r"[\u200e\u200f\u202a-\u202e\u2066-\u2069]", "", text[:5000]).replace("\xa0", " ")
    text = re.sub(r"(\+\d{1,3}[ -]*)\(0\)", r"\1", text)
    found = []
    for run in re.findall(r"[+*#]?\d[\d*# .()\-\u2010-\u2015\u05be]*", text):
        num = clean_number(run)
        if len(num) > 15:                   # כמה מספרים ברצף, עם רווח ביניהם
            num = ""
            for part in run.split():
                num += clean_number(part)
                if len(num) >= 9:
                    break
        found.append(num)
    return next((n for n in found if len(n) >= 7), max(found, key=len, default=""))


class WindowsHandsFree:
    """מדבר עם HfpBridge.exe. הקול עצמו עובר דרך Windows, לא דרך פייתון."""

    def __init__(self, on_event, exe=None, name="bridge"):
        self.name = name
        self.on_event = on_event
        self.exe = exe
        self.quiet = False          # חיפוש ברקע
        self._seen = set()
        self._proc = None
        self._lock = threading.Lock()

    def _log(self, text, repeats=True):
        """בחיפוש ברקע אותן שורות חוזרות כל כמה שניות, אז כל אחת נרשמת פעם אחת בלבד."""
        if not self.quiet:
            self._seen.clear()
        elif repeats:
            if text in self._seen:
                return
            self._seen.add(text)
        log.info("%s %s", self.name, text)

    def send(self, line):
        with self._lock:
            if self._proc is None or self._proc.poll() is not None:
                try:
                    self._proc = subprocess.Popen(
                        self.exe() if callable(self.exe) else self.exe, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                        encoding="utf-8", errors="replace", bufsize=1,
                        creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
                except OSError as exc:
                    log.error("bridge start failed: %s", exc)
                    self.on_event({"event": "start_failed"})
                    return False
                threading.Thread(target=self._read, args=(self._proc,), daemon=True).start()
            try:
                self._proc.stdin.write(line + "\n")
                self._proc.stdin.flush()
            except OSError as exc:
                log.error("bridge write failed: %s", exc)
                return False
        cmd = line.split(" ")[0]
        self._log(">> " + cmd, cmd in ("connect1", "list"))
        return True

    def _read(self, proc):
        for raw in proc.stdout:
            try:
                msg = json.loads(raw)
            except ValueError:
                log.warning("bridge: bad line %r", raw)
                continue
            self._log(f"<< { {**msg, 'data': len(msg['data'])} if 'data' in msg else raw.strip()}",
                      msg.get("event") in ("hello", "step", "attempt", "connect_failed", "device", "list_done", "error"))
            self.on_event(msg)
        self._log(f"exited: {proc.wait()}")
        # closed: סגרנו בכוונה, או שכבר פועל תהליך חדש במקומו
        self.on_event({"event": "bridge_exit", "closed": proc is not self._proc or getattr(proc, "given_up", False), "replaced": self._proc not in (None, proc)})

    def running(self):
        proc = self._proc
        return proc is not None and proc.poll() is None

    def close(self):
        with self._lock:
            proc, self._proc = self._proc, None
        if proc and proc.poll() is None:
            try:
                proc.stdin.write("quit\n")
                proc.stdin.close()
                proc.wait(5)
            except (OSError, ValueError, subprocess.TimeoutExpired):
                proc.kill()


class AtDialer:
    """גיבוי: חיוג/מענה/ניתוק בפקודות AT. אין בו קול במחשב, ואי אפשר שיהיה."""

    def __init__(self, on_event):
        self.on_event = on_event
        self._sock = None
        self._ok = threading.Event()
        self._ind = {}
        self._values = {}
        self.number = ""
        self._cancel = threading.Event()

    def connect(self, addr, progress=lambda ch: None, seconds=40):
        self.close()
        end = time.monotonic() + seconds
        down = 0
        self._cancel = cancel = threading.Event()
        # קודם הערוצים הנפוצים; ערוץ נחשב תקין רק אם הוא עונה כשער שמע של HFP
        for ch in range(1, 31):
            if cancel.is_set() or time.monotonic() > end:
                break
            progress(ch)
            log.info("dial-only: channel %d", ch)
            s = socket.socket(socket.AF_BLUETOOTH, socket.SOCK_STREAM, socket.BTPROTO_RFCOMM)
            s.settimeout(8 if ch == 1 else 4)
            try:
                s.connect((addr, ch))
                s.sendall(b"AT+BRSF=16\r")
                if b"+BRSF" not in s.recv(1024):
                    raise OSError("not an HFP channel")
            except OSError as exc:
                log.debug("channel %d: %s", ch, exc)
                s.close()
                if getattr(exc, "winerror", 0) == 10064:    # הטלפון לא עונה בכלל
                    down += 1
                    if down == 2:
                        break
                continue
            if cancel.is_set():
                s.close()
                break
            s.settimeout(None)
            self._sock = s
            threading.Thread(target=self._read, args=(s,), daemon=True).start()
            for cmd in ("AT+CIND=?", "AT+CIND?", "AT+CMER=3,0,0,1", "AT+CLIP=1"):
                self.send(cmd)
            return True
        return False

    def send(self, cmd):
        s = self._sock
        if s is None:
            return False
        self._ok.clear()
        try:
            s.sendall((cmd + "\r").encode("ascii"))
        except OSError as exc:
            log.warning("AT send failed: %s", exc)
            return False
        self._ok.wait(3)
        return True

    def _read(self, s):
        buf = ""
        while True:
            try:
                data = s.recv(1024)
            except OSError:
                break
            if not data:
                break
            buf += data.decode("utf-8", "replace")
            *lines, buf = re.split(r"[\r\n]+", buf)
            for line in lines:
                if line.strip():
                    self.parse(line.strip())
        if self._sock is s:
            self._sock = None
            self.on_event({"event": "disconnected"})

    def _call(self, status):
        self.on_event({"event": "call", "status": status, "number": self.number,
                       "audio": "RemoteDevice"})

    def parse(self, line):
        log.debug("AT << %s", line)
        if line in ("OK", "ERROR") or line.startswith("+CME ERROR"):
            self._ok.set()
        elif line.startswith("+CIND:") and "(" in line:
            names = re.findall(r'"([^"]+)"\s*,\s*\(', line)
            self._ind = {i + 1: n.lower() for i, n in enumerate(names)}
        elif line.startswith("+CIND:"):
            for i, v in enumerate(re.findall(r"\d+", line)):
                self._values[self._ind.get(i + 1)] = int(v)
        elif line == "RING":
            self._call("Incoming")
        elif m := re.match(r'\+CLIP:\s*"([^"]*)"', line):
            self.number = m.group(1)
            self._call("Incoming")
        elif m := re.match(r"\+CIEV:\s*(\d+)\s*,\s*(\d+)", line):
            name, val = self._ind.get(int(m.group(1))), int(m.group(2))
            self._values[name] = val
            if name == "call":
                self._call("Talking" if val else "Ended")
            elif name == "callsetup":
                if val in (2, 3):
                    self._call("Dialing")
                elif val == 0 and not self._values.get("call"):
                    self._call("Ended")
        if line.startswith("+CIEV") and not self._values.get("call") \
                and not self._values.get("callsetup"):
            self.number = ""

    def close(self):
        self._cancel.set()
        s, self._sock = self._sock, None
        if s:
            s.close()


class Phone:
    """מה שהממשק משתמש בו. אירועים נכנסים לתור q כזוגות (שם, נתונים)."""

    def __init__(self, q, bridge_exe=None):
        self.q = q
        self.connected = False
        self.call_status = ""
        self.mode = None            # "windows" או "at"
        self._found = []
        self._target = None
        self.win = WindowsHandsFree(self._on, bridge_exe or setup_bridge.command)
        # קריאה מהטלפון בתהליך נפרד, כדי שתקלה בה לא תפגע בשיחות
        self.side = WindowsHandsFree(self._on_side, lambda: self.win.exe() if callable(self.win.exe) else self.win.exe, "side")
        self._side_cmd = ""         # קריאה שמחכים לתשובה עליה
        self.at = AtDialer(self._on)
        self._pending = ""          # "list" / "connect" כשמחכים לתשובה
        self._repair = ""           # "closing" / "connecting" בזמן רענון הקו
        self._repaired = -1e9
        self._began = self._ended = -1e9
        self._routed = self._hung = False
        self.key_gap = .6           # שניות לפחות בין הקשה להקשה
        self._keys, self._keys_on, self._key_at = [], False, -1e9
        self._keys_lock = threading.Lock()
        self._silent = False        # הטלפון מחליף בין שיחות בלי להודיע ל-Windows
        self._switch_at = -1e9
        self._dialing = -1e9        # חיוג שנשלח ו-Windows עוד לא ענה עליו
        self._forget_calls()

    def _on_side(self, m):
        ev = m.get("event")
        if ev == "bridge_exit":
            if m["closed"]:
                return
            cmd, self._side_cmd = self._side_cmd, ""
            if cmd:
                self.q.put(("transfer_failed", {"cmd": cmd, "code": "exit", "message": "exit"}))
        elif ev == "start_failed":
            pass                    # transfer מטפל
        elif ev not in ("hello", "error"):
            if ev in ("phonebook", "calls") or ev == "transfer_failed" and m.get("code") != "busy":
                self._side_cmd = ""
            self._on(m)

    def _close_side(self):
        self._side_cmd = ""
        if self.side.running():
            threading.Thread(target=self.side.close, daemon=True).start()

    # ── מי נמצא בכל שיחה ──
    # Windows מזהה כל שיחה במספר משלו (id). יש טלפון שמחליף בין השיחות ולא מודיע, ואז Windows ממשיך לחשוב
    # שהקודמת פעילה. לכן אחרי החלפה כזאת מחליפים כאן בין השמות של שתי השיחות, והתצוגה נשארת נכונה גם אחרי ניתוק.
    def _forget_calls(self):
        self._names, self._ids = {}, set()      # id של Windows -> (id, מספר) האמיתיים; וכל ה-id שנראו
        self._active = self._held = None        # מה ש-Windows דיווח לאחרונה
        self._flip = None                       # (פעילה, מוחזקת, מתי) בהחלפה האחרונה
        self._dialed = "", -1e9                 # המספר שחויג עכשיו, עד שהשיחה מופיעה
        self._spent = None                      # שתי השיחות ש-Windows כבר לא שולח עבורן בקשת החלפה

    def _named(self, m):
        slot = m.get("id")
        if not slot:
            return m
        number, at = self._dialed
        if slot not in self._ids:
            self._ids.add(slot)
            # Windows נותן לפעמים לשיחה חדשה את המספר של שיחה קודמת. אנחנו יודעים לאן חייגנו
            if number and time.monotonic() - at < 30 and "Incoming" not in (m.get("status"), m.get("direction")) and m.get("state") != "on":
                self._dialed = "", -1e9
                if norm(m.get("number", "")) != norm(number):
                    log.info("the call came with another number, using the one that was dialed")
                    self._names[slot] = slot, number
        name, number = self._names.get(slot, (slot, m.get("number", "")))
        return {**m, "id": name, "number": number}

    def _swap_names(self, a, b):
        x, y = self._named(a), self._named(b)
        self._names[a["id"]], self._names[b["id"]] = (y["id"], y["number"]), (x["id"], x["number"])

    def _switched(self, seen):
        """הטלפון אישר מעבר לשיחה שבהמתנה."""
        self._silent = seen == "same"
        a, b = self._active, self._held
        if self._silent and a and b:
            self._swap_names(a, b)
            self._flip = a, b, time.monotonic()
            self._spent = {a["id"], b["id"]}
            log.info("switched without a report from the phone")
            self.q.put(("waiting", self._named(b)))
            self.q.put(("call", self._named(a)))
            self.q.put(("switched_once", None))

    def _track(self, m):
        """מעדכן מה Windows רואה, ומחזיר את האירוע עם השמות האמיתיים."""
        if m["event"] == "call":
            if m["status"] == "Ended":
                dialed = self._dialed
                self._forget_calls()
                self._dialed = dialed           # חייגו לפני שהקודמת נעלמה
                return m
            self._active = m if m.get("id") else None
        else:
            state = m["state"]
            if state == "held" and self._flip and m.get("id") == self._flip[0]["id"] and time.monotonic() - self._flip[2] < 6:
                self._swap_names(*self._flip[:2])       # הדיווח הגיע באיחור: Windows כבר החליף בעצמו
                self._flip, self._silent, self._spent = None, False, None
            self._held = m if state == "held" and m.get("id") else None
        return self._named(m)

    # ── רענון הקו ──
    def _line_stuck(self, why):
        """Windows איבד את השיחה או לא רואה אותה: מנקים את הרישום ומתחברים מחדש, פעם בדקה לכל היותר."""
        now = time.monotonic()
        if self.mode != "windows" or self._repair or now - self._repaired < 60:
            return
        self._repair, self._repaired = "closing", now
        log.warning("repair: %s", why)
        self.q.put(("repairing", None))
        threading.Thread(target=self._do_repair, args=(self._target,), daemon=True).start()

    def _do_repair(self, target):
        self._close_side()
        self.win.send("disconnect")
        self.win.close()
        self._forget_calls()
        if self._repair and self._target is target:
            self.win.quiet = False
            sent = self.win.send("connect " + target[0])
            if self._repair:
                self._repair = "connecting"
            end = time.monotonic() + 90
            while sent and self._repair and time.monotonic() < end:
                time.sleep(.05)
        if self._repair:
            self._repair_failed()

    def _repair_failed(self):
        self._repair = ""
        if self.connected:
            self.connected, self.mode, self.call_status = False, None, ""
            self.q.put(("disconnected", None))

    def _watch_call(self, m):
        now, status = time.monotonic(), m["status"]
        if status == "Ended":
            lost = not self._routed and not self._hung and now - self._began < 6
            self._ended = now
            if self.call_status and self.call_status != "Incoming" and lost:
                self._line_stuck("call lost before the sound moved")
            return
        if not self.call_status:
            self._began, self._routed, self._hung = now, False, False
        if m.get("audio") == "LocalDevice":
            self._routed = True

    def _on(self, m):
        ev = m.get("event")
        if ev in ("call", "disconnected", "bridge_exit") or m.get("cmd") in ("dial", "dialmore"):
            self._dialing = -1e9
        if self._repair:
            if ev == "disconnected" or ev == "bridge_exit" and (self._repair == "closing" or m.get("replaced")):
                return
            if ev in ("connect_failed", "bridge_exit", "start_failed") or ev == "error" and m.get("cmd") == "connect":
                self._repair_failed()
                if ev != "start_failed":
                    return
            elif ev == "connected":
                self._repair = ""
                self.q.put(("repaired", self._target[1]))
                return
            elif ev in ("attempt", "hello"):
                return
        if ev == "call":
            self._watch_call(m)
        elif ev == "bridge_exit" and m.get("replaced"):
            return
        elif ev == "soundstuck":
            if self._repair:
                return
            # לא מתנתקים כאן: לפי היומנים, ניתוק באמצע שיחה הוא מה שתוקע את הקול גם בשיחות הבאות
            self.q.put(("sound_lost", None))
            threading.Thread(target=diag.report, daemon=True).start()
            return
        elif ev == "error" and m.get("message") == "no active call" and time.monotonic() - self._ended > 3:
            self._line_stuck("the phone has a call that Windows does not see")
        if ev == "bridge_exit" and not m["closed"]:
            pending, self._pending = self._pending, ""
            if pending:                 # הרכיב נפל באמצע. בלי תשובה, החיפוש ברקע היה נעצר
                self.q.put(("scan_failed" if pending == "list" else "bridge_failed", REASONS["Closed"]))
        elif ev in ("list_done", "connected", "connect_failed") or ev == "error" and m["cmd"] in ("list", "connect", "connect1"):
            self._pending = ""
        if ev == "hello":
            ok = f"_{setup_bridge.VERSION}_" in m.get("package", "")
            if not ok:
                self.q.put(("need_setup", None))
            elif not self.win.quiet:
                self.q.put(("debug", "✔ רכיב הדיבורית מותקן"))
        elif ev == "start_failed":
            self.q.put(("need_setup", None))    # רישום שבור: התקנה מחדש
        elif ev == "device":
            self._found.append((m["id"], m["name"]))
        elif ev == "list_done":
            self.q.put(("scan_done", list(self._found)))
        elif ev == "connected":
            self.connected, self.mode, self.win.quiet = True, "windows", False
            self.q.put(("connected", self._target[1]))
        elif ev == "connect_failed":
            reason = m.get("reason", "")
            self.q.put(("bridge_failed", REASONS.get(reason, f"החיבור נכשל ({reason})")))
        elif ev in ("disconnected", "bridge_exit"):
            if self.connected and (ev == "disconnected" or self.mode == "windows"):
                self.connected, self.mode, self.call_status = False, None, ""
                self._forget_calls()
                self._close_side()
                self.q.put(("disconnected", None))
        elif ev == "call":
            self.call_status = "" if m["status"] == "Ended" else m["status"]
            self.q.put(("call", self._track(m)))
        elif ev == "waiting":
            self.q.put(("waiting", self._track(m)))
        elif ev == "attempt":
            self.q.put(("attempt", f"ניסיון {m['n']} מתוך {m['of']}"))
        elif ev in ("phonebook", "calls"):
            self.q.put((ev, (m["mac"], base64.b64decode(m["data"]))))
        elif ev in ("transfer_failed",):
            self.q.put((ev, m))
        elif ev == "soundcheck":
            self.q.put(("soundcheck", m["result"]))
        elif ev == "link":
            self.q.put(("link", (m["state"], self._target[1])))
        elif ev == "step":
            self.q.put(("debug", f"{m['name']}: {m['value']}"))
        elif ev == "result":
            good = m["status"] in ("Succeeded",)
            # על בקשת חיוג Windows עונה "הצליח" גם כשלא נפתחה שום שיחה
            self.q.put(("debug", "dial: Windows קיבל את הבקשה" if good and m["cmd"] == "dial" else f"{'✔' if good else '⚠'} {m['cmd']}: {m['status']}"))
            if not good and m["cmd"] in FAILED:
                self.q.put(("failed", m["cmd"]))
            if m["cmd"] in ("dial", "dialmore") and not good:
                self._dialed = "", -1e9
            if m["cmd"] == "dial" and good:
                self.q.put(("dialed", None))
            if m["cmd"] == "park" and good:
                self.q.put(("parked", m.get("kind", "")))
            if m["cmd"] == "resume" and good:
                self.call_status = self.call_status and "Talking"
                self.q.put(("parked", None))
            if m["cmd"] == "second":
                self._switch_at = -1e9
                if good and m.get("kind") == "Held":
                    self._switched(m.get("seen"))
        elif ev == "error":
            self.q.put(("debug", f"✗ {m['cmd']}: {m['message']} {m.get('code', '')}"))
            if m["cmd"] == "second":
                self._switch_at = -1e9
            if m["cmd"] in ("list", "connect", "connect1"):
                name = "scan_failed" if m["cmd"] == "list" else "bridge_failed"
                self.q.put((name, m["message"]))
            elif m["cmd"] in FAILED and m["message"] not in ("no active call", "no second call"):
                self.q.put(("failed", m["cmd"]))

    def _win(self, line):
        if not self.win.send(line):
            self.q.put(("error", REASONS["NoBridge"]))

    def scan(self, quiet=False, fresh=False):
        """fresh: רכיב חדש, כמו בפתיחת התוכנה מחדש."""
        if fresh:
            self.win.close()
        self.win.quiet, self._pending = quiet, "list"
        self._found = []
        if not self.win.send("list"):
            self.q.put(("scan_failed", REASONS["NoBridge"]))

    @property
    def scanning(self):
        return self._pending == "list"

    @property
    def mac(self):
        """כתובת הטלפון המחובר, או מחרוזת ריקה."""
        return mac_from_id(self._target[0]) if self.connected and self._target else ""

    def connect(self, target, quiet=False):
        self._target = target
        self.at.close()             # שני חיבורי דיבורית במקביל מפריעים זה לזה
        self.win.quiet, self._pending = quiet, "connect"
        if not self.win.send(("connect1 " if quiet else "connect ") + target[0]):
            self._pending = ""
            self.q.put(("bridge_failed", REASONS["NoBridge"]))

    def release(self):
        """משחרר את הטלפון הנוכחי בלי לבטל את הרישום, כדי לעבור לטלפון אחר."""
        self._win("release")

    def connect_dial_only(self):
        addr = mac_from_id(self._target[0])
        done = []
        # שקע בלוטוס ב-Windows עלול להיתקע בלי להחזיר תשובה, לכן מחכים לו מבחוץ
        t = threading.Thread(target=lambda: done.append(self.at.connect(
            addr, lambda ch: self.q.put(("progress", f"מנסה חיוג בלבד, ערוץ {ch} מתוך 30…")))), daemon=True)
        if addr:
            t.start()
            t.join(45)
        if done and done[0]:
            self.connected, self.mode = True, "at"
            self.q.put(("connected", self._target[1] + " (חיוג בלבד, הקול בטלפון)"))
        else:
            self.at.close()
            self.q.put(("dial_only_failed", "גם החיבור לחיוג בלבד נכשל. ודא שהטלפון דלוק וקרוב."))

    def abort(self):
        """עוצר ניסיון חיבור שנתקע."""
        self.at.close()
        self._pending = ""
        proc = self.win._proc
        if proc and proc.poll() is None:
            proc.given_up = True
            proc.kill()
            proc.wait(3)

    def disconnect(self):
        if self.mode == "at":
            self.at.close()
            self._on({"event": "disconnected"})
        elif self._repair:
            self.abort()
            self._repair_failed()
        elif self.connected:
            self._win("disconnect")
        else:
            self.abort()

    def _do(self, win, at):
        if not self.connected:
            self.q.put(("error", "אין טלפון מחובר."))
        elif self.mode == "windows":
            self._win(win)
        elif at:
            self.at.send(at)

    def dial(self, number, more=False):
        """more: שיחה נוספת. הנוכחית עוברת להמתנה."""
        n = clean_number(number)
        if not n:
            self.q.put(("error", "מספר לא תקין."))
            return
        self._dialing = time.monotonic() if self.connected else -1e9
        self.at.number = n
        self._dialed = n, time.monotonic()
        self._do(("dialmore " if more else "dial ") + n, f"ATD{n};")

    def answer(self):
        self._do("answer", "ATA")

    @property
    def dialing(self):
        """כשיש ב-Windows תקלה, החיוג יכול להיתקע כמה שניות. לחיצות נוספות היו מצטברות לתור של חיוגים."""
        return self.mode == "windows" and time.monotonic() - self._dialing < DIAL_WAIT

    def park(self):
        """עונה ומשאיר את המתקשר בהמתנה."""
        self._hung = True           # אם הוא ינתק באמצע ההמתנה, זו לא תקלה בקו
        self._do("park", None)

    def resume(self, kind):
        self._do("resume " + kind, None)

    def hangup(self):
        self._hung = True
        slot = (self._active or {}).get("id")
        self._do("end", "AT+CHUP")
        if slot:
            check = threading.Timer(6, self._still_there, (slot,))
            check.daemon = True
            check.start()

    def _still_there(self, slot):
        """לאבחון ביומן: ניתקו, ו-Windows עדיין מדווח על אותה שיחה."""
        if self._active and self._active["id"] == slot:
            log.warning("the call is still reported 6 seconds after hanging up: %s", self._active.get("status"))

    @property
    def can_switch(self):
        """Windows שולח לטלפון כזה בקשת החלפה אחת בלבד. לחזור אפשר בניתוק: הטלפון חוזר לבד לשיחה שנשארה."""
        return not (self._active and self._held and self._spent == {self._active["id"], self._held["id"]})

    def second(self):
        """עונה לשיחה הממתינה או חוזר לשיחה שבהמתנה; הנוכחית עוברת להמתנה."""
        if time.monotonic() - self._switch_at < 12:         # עוד מחליף: לחיצה נוספת הייתה מחליפה בחזרה
            return
        if not self.can_switch:
            self.q.put(("switched_once", None))
            return
        self._switch_at = time.monotonic()
        self._do("second" + " quick" * self._silent, None)

    def reject_second(self):
        self._do("rejectsecond", None)

    # ── הקשות בזמן שיחה ──
    def dtmf(self, key):
        """Windows מאשר כל הקשה מיד, אבל טלפון שמקבל הקשה לפני שסיים את הקודמת מדלג עליה.
        לכן הן נשלחות לפי הסדר ובמרווח קבוע, ומה שהוקש לפני שענו מחכה למענה."""
        with self._keys_lock:
            self._keys.append(key)
            log.info("key pressed, waiting: %d", len(self._keys))       # בלי הספרה עצמה, היא יכולה להיות סיסמה
            if self._keys_on:
                return
            self._keys_on = True
        threading.Thread(target=self._send_keys, daemon=True).start()

    def _send_keys(self):
        while True:
            with self._keys_lock:
                if not self.connected or not self.call_status:
                    self._keys.clear()
                if not self._keys:
                    self._keys_on = False
                    return
                wait = self._key_at + self.key_gap - time.monotonic()
                key = self._keys.pop(0) if self.call_status == "Talking" and wait <= 0 else ""
                if key:
                    self._key_at = time.monotonic()
            if key:
                self._do("dtmf " + key, "AT+VTS=" + key)
            else:
                time.sleep(min(max(wait, .02), .05))

    @property
    def keys_waiting(self):
        return len(self._keys)

    def clear_keys(self):
        with self._keys_lock:
            self._keys.clear()

    def mute(self, on):
        self._do("mute" if on else "unmute", None)

    def audio_to_pc(self, on):
        self._do("topc" if on else "tophone", None)

    def transfer(self, cmd, *args):
        self._side_cmd = self._side_cmd or cmd
        if not self.side.send(cmd + " " + "\t".join(args)):
            self._side_cmd = ""
            self.q.put(("transfer_failed", {"cmd": cmd, "code": "start", "message": "start"}))

    def close(self):
        self._repair = ""
        self.at.close()
        self.side.close()
        self.win.close()
