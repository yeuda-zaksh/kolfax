"""אנשי קשר ושיחות אחרונות, לכל טלפון בנפרד לפי כתובת הבלוטוס הקבועה שלו (לא לפי השם)."""
import json
import logging
import os
import quopri
import re
from collections import Counter
from datetime import datetime, timedelta
from difflib import SequenceMatcher

KEEP = 500              # כמה שיחות אחרונות נשמרות לכל טלפון
GENERAL = "general"     # נוספו כשאף טלפון לא היה מחובר; מופיעים בכל הטלפונים


log = logging.getLogger("BTPhone")


def norm(number):
    """צורה אחידה להשוואה: +972-50-123 = 050123"""
    n = re.sub(r"[^\d*#]", "", number or "")
    n = re.sub(r"^(00)?972(?=\d{8,9}$)", "0", n)
    return n


# שורה שמתחילה שדה חדש בכרטיס, ולא המשך של השורה הקודמת
FIELD = re.compile(r"(BEGIN|END|VERSION|N|FN|TEL|URL|EMAIL|ADR|ORG|TITLE|NOTE|BDAY|PHOTO|REV|UID|X-[A-Z-]+)[;:]")
CALL = re.compile(r"X-IRMC-CALL-DATETIME[;:=A-Z]*?(MISSED|RECEIVED|DIALED)[^:\n]*:?([\dTZ:-]*)")


def fix_name(name, numbers):
    """יש טלפון שמערבב בשם שאריות של שדות אחרים: 'TEL CELL:0501234567', או 'URL CHARSET=UTF' ואחריו השם."""
    m = re.match(r"TEL[ ;](?:CELL|HOME|WORK|VOICE|PREF)[^:]*:\s*([\d+*#-]*)$", name)
    if m:
        if m.group(1) and not numbers:
            numbers.append(re.sub(r"[^\d+*#]", "", m.group(1)))
        return ""
    return re.sub(r"^URL[ -~]*", "", name).strip() if re.match(r"URL(?![a-z])", name) else name


def outline(raw, cards=2):
    """המבנה של כמה כרטיסים ליומן, בלי שמות ומספרים, כדי להבין טלפון שכותב אחרת."""
    text = raw.decode("utf-8", "replace").replace("\r", "\\r")
    parts = re.findall(r"BEGIN:VCARD.*?END:VCARD", text, re.S)
    odd = [p for p in parts if not re.search(r"^X-IRMC-CALL-DATETIME", p, re.M)]
    def hide(line):
        if line.startswith("X-IRMC"):
            return line
        return re.sub(r"[^\W\d_A-Z]|[א-ת]", "x", re.sub(r"\d", "9", re.sub(r"=[0-9A-F]{2}", "=XX", line)))
    return " || ".join(" | ".join(hide(ln) for ln in p.split("\n")) for p in parts[:cards] + odd[:cards])


def _decode(data):
    """UTF-8, ואם זה קובץ בקידוד אחר אז cp1255. תו פגום בודד בתוך טקסט UTF-8 לא משנה את הקידוד."""
    text = data.decode("utf-8", "replace")
    bad = text.count("\ufffd")
    if bad and sum(ch > "\x7f" for ch in text) - bad < bad:
        return data.decode("cp1255", "replace")
    return text


def parse_vcards(raw):
    """מחזיר רשימת כרטיסים: {"name", "numbers", "kind", "time"}"""
    text = _decode(raw) if isinstance(raw, bytes) else raw
    text = text.replace("\ufeff", "")       # סימן BOM בתחילת קובץ (גם באמצע, בקבצים שחוברו) מסתיר את BEGIN
    text = text.replace("\r\n", "\n").replace("\r", "\n")
    lines = []
    for ln in text.split("\n"):
        qp = lines and "QUOTED-PRINTABLE" in lines[-1].split(":")[0].upper() and lines[-1].endswith("=")
        if qp and not FIELD.match(ln):      # יש טלפון שמשאיר = בסוף גם כשהשורה הבאה היא שדה חדש
            lines[-1] = lines[-1][:-1] + ln
        elif ln[:1] in (" ", "\t") and lines:
            lines[-1] += ln[1:]
        else:
            lines.append(ln)
    cards, card = [], None
    for ln in lines:
        head, sep, val = ln.partition(":")
        if not sep:
            continue
        params = head.upper().split(";")
        key = params[0].split(".")[-1].strip()
        if key == "BEGIN":
            card = {"fn": "", "n": "", "numbers": [], "kind": "", "time": "", "raw": ""}
            continue
        if card is None:
            continue
        card["raw"] += ln + "\n"
        if any("QUOTED-PRINTABLE" in p for p in params):
            cs = next((p.split("=", 1)[1] for p in params if p.startswith("CHARSET=")), "UTF-8")
            data = quopri.decodestring(val.encode("utf-8", "replace"))
            try:
                val = _decode(data) if cs.upper() == "UTF-8" else data.decode(cs, "replace")
            except LookupError:
                val = _decode(data)
        val = val.strip()
        if key == "FN":
            card["fn"] = val.replace("\\,", ",").replace("\\;", ";")
        elif key == "N":
            p = [x.strip().replace("\\,", ",") for x in re.split(r"(?<!\\);", val)] + ["", ""]
            card["n"] = " ".join(x for x in (p[1], p[2], p[0]) if x)
        elif key == "TEL" and val:
            card["numbers"].append(re.sub(r"[^\d+*#]", "", val))
        elif key == "X-IRMC-CALL-DATETIME":
            card["kind"] = next((k for k in ("MISSED", "RECEIVED", "DIALED") if any(k in p for p in params)), "")
            card["time"] = val
        elif key == "END":
            numbers = [n for n in card["numbers"] if n]
            name = fix_name(card["fn"], numbers) or fix_name(card["n"], numbers)
            m = None if card["kind"] else CALL.search(card["raw"])      # השורה של סוג השיחה נבלעה בשורה אחרת
            if m:
                card["kind"], card["time"] = m.group(1), card["time"] or m.group(2)
            cards.append({"name": name, "numbers": numbers, "kind": card["kind"], "time": card["time"]})
            card = None
    return cards


def _apart(a, b):
    """מרחק בשניות בין שני זמנים."""
    try:
        return abs((datetime.strptime(a, "%Y%m%dT%H%M%S") - datetime.strptime(b, "%Y%m%dT%H%M%S")).total_seconds())
    except ValueError:
        return float("inf")


def clean_time(t):
    """צורה אחידה: 20261223T101500, או ריק כשאין זמן אמיתי (למשל שעון שהתאפס)."""
    m = re.match(r"(\d{4})\D?(\d\d)\D?(\d\d)\D*(\d\d)\D?(\d\d)\D?(\d\d)?", t)
    if not m or m.group(1) < "2005":
        return ""
    t = "{}{}{}T{}{}{}".format(*m.groups("00"))
    try:
        datetime.strptime(t, "%Y%m%dT%H%M%S")
    except ValueError:
        return ""
    return t


def _late():
    return (datetime.now() + timedelta(days=2)).strftime("%Y%m%dT%H%M%S")


def drop_fake_times(calls):
    """יש טלפון ששולח תאריכים מומצאים: שנת 2049, או קפיצה קבועה בין שיחה לשיחה.
    מוחקים אותם, ואז הסדר נשאר כמו שהטלפון שלח: מהחדשה לישנה."""
    late, times = _late(), [c["time"] for c in calls if c["time"]]
    at = [datetime.strptime(t, "%Y%m%dT%H%M%S") for t in times]
    steps = [b - a for a, b in zip(at, at[1:])]
    same = Counter(s for s in steps if s).most_common(1)
    fake = sum(t > late for t in times) > len(times) / 2 or len(steps) >= 5 and same and same[0][1] > len(steps) / 2
    for c in calls:
        if fake or c["time"] > late:
            c["time"] = ""


def _call_key(c):
    return c["kind"], norm(c["number"]) or c["name"]


def with_history(calls, old):
    """לטלפון שלא מוסר זמנים: הסדר הוא של הטלפון, והזמן והמשך של שיחות שעברו במחשב נלקחים ממה שנרשם כאן."""
    new_keys, old_keys = [_call_key(c) for c in calls], [_call_key(c) for c in old]
    count, out, i, j = Counter(new_keys), [], 0, 0
    for a, b, size in SequenceMatcher(None, old_keys, new_keys, autojunk=False).get_matching_blocks():
        out += calls[j:b]
        out += [o for o in old[i:a] if o["time"] or _call_key(o) not in count]
        for c, o in zip(calls[b:b + size], old[a:a + size]):
            out.append({**c, **{k: o[k] for k in ("time", "secs") if o.get(k)}})
        i, j = a + size, b + size
    done, timed = [], set()
    for c in out:                       # אותה שיחה פעמיים, פעם מהטלפון ופעם ממה שנרשם כאן
        key = _call_key(c)
        if c["time"]:
            timed.add(key)
        elif key in timed and count[key] == 1:
            continue
        done.append(c)
    return done


def newest_first(calls):
    """מהחדשה לישנה, כמו במסך הטלפון. שיחה בלי זמן נשארת צמודה לזו שלפניה ברשימה של הטלפון."""
    times = [c["time"] for c in calls if c["time"]]
    if sum(a < b for a, b in zip(times, times[1:])) > len(times) / 2:       # הטלפון שלח מהישנה לחדשה
        calls = calls[::-1]
    last, keyed = "99991231T235959", []
    for c in calls:
        last = c["time"] or last
        keyed.append((last, c))
    return [c for _, c in sorted(keyed, key=lambda k: k[0], reverse=True)]


class ContactBook:
    def __init__(self, path):
        self.path = path
        self.unsaved = False        # הכונן מנותק, והשמירה מחכה שהוא יחזור
        self._index = {}            # טלפון -> (מספר -> שם, 9 ספרות אחרונות -> שם)
        self.data = self._empty()
        self._unread = not self._load()     # הקובץ לא נקרא: לא שומרים מעליו עד שקריאה תצליח
        self.unsaved = self._unread         # כך התוכנה הראשית ממשיכה לנסות

    @staticmethod
    def _empty():
        return {"version": 2, GENERAL: [], "phones": {},
                "groups": {},      # שם -> {"ring", "record"}
                "people": {}}      # מספר -> {"group", "ring", "record"}. לפי מספר, כדי שקריאה חוזרת מהטלפון לא תמחק

    def _load(self):
        """קורא את הקובץ לתוך self.data. False כשאי אפשר לקרוא אותו כרגע."""
        try:
            with open(self.path, encoding="utf-8") as fh:
                d = json.load(fh)
        except FileNotFoundError:       # כשכל התיקייה איננה, הכונן מנותק ולא ידוע אם יש קובץ
            return os.path.isdir(os.path.dirname(os.path.abspath(self.path)))
        except ValueError:
            try:                        # קובץ פגום: שומרים אותו בצד ולא דורסים
                os.replace(self.path, self.path + ".bad")
            except OSError:
                return False
            return True
        except OSError as exc:          # תקלה זמנית (נעול, כונן מנותק): הקובץ כנראה תקין
            if not self.unsaved:
                log.warning("contacts were not read: %s", exc)
            return False
        if isinstance(d, list):         # הפורמט הישן
            self.data[GENERAL] = [{"name": c["name"], "number": c["number"]} for c in d]
        elif isinstance(d, dict):
            self.data.update(d)
            late = _late()
            for p in self.data["phones"].values():      # עד 1.6 תאריכים מומצאים נשמרו, והרשימה יצאה הפוכה
                for c in p.get("calls", []):            # וגם מספרים נשמרו בתוך השם
                    numbers = [c["number"]] if c["number"] else []
                    c["name"] = fix_name(c["name"], numbers)
                    c["number"] = numbers[0] if numbers else ""
                fake = [c for c in p.get("calls", []) if c["time"] > late]
                if fake:
                    fake.sort(key=lambda c: c["time"])
                    p["calls"] = [c for c in p["calls"] if c["time"] <= late] + [{**c, "time": ""} for c in fake]
        return True

    def _reread(self):
        """קריאה חוזרת של קובץ שלא נקרא, בצירוף מה שהצטבר בינתיים בזיכרון."""
        mine, self.data = self.data, self._empty()
        if not self._load():
            self.data = mine
            return False
        self._unread = False
        d = self.data
        d[GENERAL] += [c for c in mine[GENERAL] if c not in d[GENERAL]]
        d["groups"].update(mine["groups"])
        d["people"].update(mine["people"])
        for mac, m in mine["phones"].items():
            p = self._phone(mac)
            p["name"], p["phone"] = m["name"] or p["name"], m["phone"] or p["phone"]
            p["added"] += [c for c in m["added"] if c not in p["added"]]
            p["edits"].update(m["edits"])
            seen = {(c["kind"], norm(c["number"]), c["time"]) for c in p["calls"]}
            new = [c for c in m["calls"] if (c["kind"], norm(c["number"]), c["time"]) not in seen]
            if new:
                p["calls"] = newest_first(new + p["calls"])[:KEEP]
        return True

    def save(self):
        self._index = {}
        if self._unread and not self._reread():
            self.unsaved = True
            return
        tmp = self.path + ".tmp"
        try:
            with open(tmp, "w", encoding="utf-8") as fh:
                json.dump(self.data, fh, ensure_ascii=False, indent=1)
            os.replace(tmp, self.path)
            self.unsaved = False
        except OSError as exc:          # שמירה שנכשלה לא עוצרת באמצע את סיום השיחה
            if not self.unsaved:
                log.warning("contacts were not saved: %s", exc)
            self.unsaved = True

    def _phone(self, mac):
        return self.data["phones"].setdefault(
            mac, {"name": "", "phone": [], "added": [], "edits": {}, "calls": []})

    def known(self, mac):
        return bool(self.data["phones"].get(mac, {}).get("phone"))

    @staticmethod
    def _key(c):
        return norm(c["number"]) + "|" + c["name"]

    def import_phone(self, mac, raw, phone_name=""):
        """מחליף את מה שהגיע מהטלפון. עריכות ומחיקות שנעשו במחשב נשמרות."""
        seen, out = set(), []
        for card in parse_vcards(raw):
            for n in card["numbers"]:
                c = {"name": card["name"] or n, "number": n}
                if self._key(c) not in seen:
                    seen.add(self._key(c))
                    out.append(c)
        if out:                         # תשובה ריקה לא מוחקת רשימה קיימת
            p = self._phone(mac)
            p["phone"], p["name"] = out, phone_name or p["name"]
            self.save()
        return len(out)

    def view(self, mac):
        rows = [{**c, "src": GENERAL, "id": i} for i, c in enumerate(self.data[GENERAL])]
        p = self.data["phones"].get(mac)
        if p:
            rows += [{**c, "src": "added", "id": i} for i, c in enumerate(p["added"])]
            for c in p["phone"]:
                k = self._key(c)
                e = p["edits"].get(k, c)
                if e is not None:
                    rows.append({**e, "src": "phone", "id": k})
        return sorted(rows, key=lambda c: c["name"].casefold())

    def add(self, mac, name, number):
        lst = self._phone(mac)["added"] if mac else self.data[GENERAL]
        lst.append({"name": name or number, "number": number})
        self.save()

    def change(self, mac, row, name=None, number=None):
        """עריכה; בלי שם ומספר - מחיקה."""
        new = None if number is None else {"name": name or number, "number": number}
        if row["src"] == "phone":
            self._phone(mac)["edits"][row["id"]] = new
        else:
            lst = self.data[GENERAL] if row["src"] == GENERAL else self._phone(mac)["added"]
            if new is None:
                del lst[row["id"]]
            else:
                lst[row["id"]] = new
        old, people = norm(row["number"]), self.data["people"]
        if old in people and not any(norm(c["number"]) == old for c in self.view(mac)):     # המספר השתנה או נמחק
            kept = people.pop(old)
            if new and norm(number):
                people[norm(number)] = kept
        self.save()

    # ── קבוצות, וצלצול והקלטה לכל אחד ──
    def person(self, number):
        """מה הוגדר למספר הזה עצמו: {"group", "ring", "record"}, רק מה שיש."""
        n, people = norm(number), self.data["people"]
        if n in people or len(n) < 9:
            return people.get(n, {})
        return next((p for m, p in people.items() if len(m) >= 9 and m[-9:] == n[-9:]), {})

    def set_person(self, mac, name, number, **what):
        """חל על כל המספרים של אותו אדם. ערך ריק מוחק."""
        people = self.data["people"]
        for n in {norm(number), *(norm(c["number"]) for c in self.view(mac) if c["name"] == name)} - {""}:
            p = {k: v for k, v in {**people.get(n, {}), **what}.items() if v}
            people.pop(n, None)
            if p:
                people[n] = p
        self.save()

    def set_group(self, name, **what):
        """יוצר קבוצה, או משנה אותה."""
        self.data["groups"].setdefault(name, {"ring": "", "record": ""}).update(what)
        self.save()

    def drop_group(self, name):
        self.data["groups"].pop(name, None)
        for n, p in list(self.data["people"].items()):
            if p.get("group") == name:
                del p["group"]
                if not p:
                    del self.data["people"][n]
        self.save()

    def wanted(self, number, what):
        """ring או record למספר הזה: מה שהוגדר לו עצמו, ואם לא אז לקבוצה שלו."""
        p = self.person(number)
        return p.get(what) or self.data["groups"].get(p.get("group"), {}).get(what, "")

    def find(self, number, mac):
        """שם המתקשר, או מחרוזת ריקה."""
        n = norm(number)
        if not n:
            return ""
        if mac not in self._index:
            full, tail = self._index[mac] = {}, {}
            for c in self.view(mac):
                m = norm(c["number"])
                full.setdefault(m, c["name"])
                if len(m) >= 9:         # למשל קידומת מדינה אחרת בצורת כתיבה שונה
                    tail.setdefault(m[-9:], c["name"])
        full, tail = self._index[mac]
        return full.get(n) or (tail.get(n[-9:], "") if len(n) >= 9 else "")

    # ── שיחות אחרונות ──
    def import_calls(self, mac, raw):
        calls = [{"number": c["numbers"][0] if c["numbers"] else "", "name": c["name"],
                  "kind": c["kind"], "time": clean_time(c["time"])}
                 for c in parse_vcards(raw) if c["kind"] or c["time"] or c["numbers"] or c["name"]]
        drop_fake_times(calls)
        if calls and not any(c["time"] for c in calls):
            self._phone(mac)["calls"] = with_history(calls, self.calls(mac))[:KEEP]
            self.save()
        elif calls:
            calls = newest_first(calls)
            oldest = min((c["time"] for c in calls if c["time"]), default="")
            keys, used, kept = [(c["kind"], norm(c["number"])) for c in calls], set(), []
            for old in self.calls(mac):
                key = old["kind"], norm(old["number"])
                near = [(gap, i) for i, k in enumerate(keys) if k == key and i not in used
                        and (gap := _apart(calls[i]["time"], old["time"])) <= 300]
                if near:
                    i = min(near)[1]
                    used.add(i)
                    if old.get("secs"):     # הטלפון לא מוסר את משך השיחה, אז שומרים את מה שמדדנו כאן
                        calls[i]["secs"] = old["secs"]
                elif old["time"] and old["time"] < oldest:
                    kept.append(old)        # הטלפון זוכר רק את האחרונות; הישנות יותר נשארות אצלנו
            self._phone(mac)["calls"] = (calls + kept)[:KEEP]
            self.save()
        return len(calls)

    def calls(self, mac):
        return self.data["phones"].get(mac, {}).get("calls", [])

    def phone_name(self, mac):
        return self.data["phones"].get(mac, {}).get("name", "")

    def add_call(self, mac, number, kind, time, secs=0):
        lst = self._phone(mac)["calls"]
        lst.insert(0, {"number": number, "name": "", "kind": kind, "time": time, "secs": secs})
        del lst[KEEP:]
        self.save()
