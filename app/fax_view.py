"""לשונית המסמכים: שליחה וקבלה של קבצים בתוך השיחה."""
import os
import subprocess
import sys
from tkinter import filedialog, messagebox

import customtkinter as ctk

import fax

WHY = {
    "stopped": "השליחה נעצרה.",
    "nocall": "השיחה הסתיימה לפני שהמסמך נשלח כולו.",
    "nosound": "הקול של השיחה לא נמצא במחשב. לחץ בלשונית החיוג על \"העבר קול למחשב\" ונסה שוב.",
    "sound": "Windows הפסיק את הקול באמצע. נסה שוב.",
    "no answer": "הצד השני לא עונה. ודא שגם אצלו קול-פקס פתוחה והקול במחשב. שליחה חוזרת תמשיך מהמקום שנעצרה.",
    "size": "הקובץ גדול מדי. אפשר לשלוח עד מגה וחצי בערך.",
    "read": "לא הצלחתי לקרוא את הקובץ. אם הוא פתוח בתוכנה אחרת, סגור אותו ונסה שוב.",
    "busy": "עוד שליחה בדרך.",
    "receiving": "מסמך מתקבל עכשיו. חכה שיסתיים, ואז שלח שוב.",
    "collision": "גם הצד השני שלח באותו רגע. קבל קודם את המסמך שלו, ואז שלח שוב.",
    "weak": "הקו חלש מדי, והמסמך לא עובר. קרב את הטלפון למחשב ונסה שוב. שליחה חוזרת תמשיך מהמקום שנעצרה.",
    "unsaved": "המסמך הגיע לצד השני, אבל לא נשמר אצלו. בקש ממנו לבדוק שיש מקום פנוי בדיסק, ושלח שוב.",
}
MISSING = "רכיב המסמכים חסר או לא נפתח. התקן את התוכנה מחדש."
SPEEDS = 5


def span(sec):
    sec = max(1, int(sec))
    return f"{sec} שניות" if sec < 90 else f"{round(sec / 60)} דקות"


class FaxPage:
    def __init__(self, app, f):
        ui = sys.modules[type(app).__module__]      # main מייבא אותנו, ולכן הצבעים נלקחים רק כאן
        self.app, self.ui = app, ui
        self.fax = fax.Fax(lambda m: app._eq.put(("fax", m)))
        self.id, self.ready = None, False       # השיחה, והאם הקול שלה במחשב
        self.kind = ""                          # מה נשלח עכשיו: send / letter / test
        self.total, self.last, self.folder, self.heard, self.incoming = 0, "", "", {}, False
        self.quiet = False                      # הרמקול מושתק עכשיו, כי מסמך מתקבל
        self.halted = ""                        # למה השליחה נעצרה באמצע, כשזו לא בחירה של המשתמש

        col = dict(padx=14, sticky="ew")
        f.columnconfigure(0, weight=1)
        f.rowconfigure(4, weight=1)
        ctk.CTkLabel(f, text="מסמכים", font=ui.FONT_PAGE, text_color=ui.C_TEXT).grid(row=0, column=0, padx=18, pady=(8, 0), sticky="e")
        self.state = ctk.CTkLabel(f, text="", font=ui.FONT_STATUS, justify="right", height=20)
        self.state.grid(row=1, column=0, padx=18, sticky="e")

        self.acts = ctk.CTkFrame(f, fg_color="transparent")
        self.acts.grid(row=2, column=0, padx=13, pady=(14, 0), sticky="ew")
        self.acts.columnconfigure((0, 1), weight=1, uniform="fax")
        kw = dict(font=(ui.FONT_HE, 15, "bold"), width=100)
        self.b_send = ui.Button(self.acts, text="שלח מסמך", command=lambda: self.choose("send"), fg_color=ui.C_YES, hover_color=ui.C_YES_HOV, **kw)
        self.b_letter = ui.Button(self.acts, text="השמע למקליט", command=lambda: self.choose("letter"), fg_color=ui.C_BTN, hover_color=ui.C_BTN_HOV, **kw)
        self.helps = [ctk.CTkLabel(self.acts, text=ui.rtl(t, 330, 12), font=ui.FONT_LABEL, text_color=ui.C_SUBTEXT, justify="right") for t in (
            "כשגם בצד השני פתוחה קול-פקס", "לקו שמקליט, או כשאין מי שיענה. אחר כך משמיעים את ההקלטה בשיחה, והמסמך מגיע")]

        # מופיע רק כשקורה משהו
        self.work = ctk.CTkFrame(f, fg_color="transparent")
        self.work.columnconfigure(1, weight=1)
        self.bar = ctk.CTkProgressBar(self.work, height=6, corner_radius=3, progress_color=ui.C_YES, fg_color=ui.C_BTN)
        self.bar.set(0)
        self.b_stop = ui.Button(self.work, text="עצור", command=self.stop, fg_color=ui.C_BTN, hover_color=ui.C_BTN_HOV, font=ui.FONT_LABEL, height=28, width=58)
        self.text = ctk.CTkLabel(self.work, text="", font=ui.FONT_STATUS, text_color=ui.C_TEXT, justify="right")
        self.text.grid(row=1, column=0, columnspan=2, sticky="e")

        links = ctk.CTkFrame(f, fg_color="transparent")
        links.grid(row=5, column=0, padx=8, pady=(4, 10), sticky="ew")
        links.columnconfigure(1, weight=1)
        kw = dict(fg_color="transparent", hover_color=ui.C_BTN, font=ui.FONT_STATUS, height=32, width=60)
        self.b_folder = ui.Button(links, text="כל מה שהתקבל", command=self.show_folder, **kw)
        self.b_folder.grid(row=0, column=3, padx=2)
        self.b_last = ui.Button(links, text="המסמך האחרון", command=self.show_last, **kw)
        self.b_last.grid(row=0, column=2, padx=2)
        self.b_test = ui.Button(links, text="בדיקת קו", command=self.test, **kw)
        self.b_test.grid(row=0, column=0, padx=2)
        self.compact(False)
        self.draw()
        if fax.left_muted():                    # נשאר מושתק מהפעם הקודמת: Fax.exe מחזיר בעלייה, ולא מחכים לשיחה
            self.fax.say("deaf")

    def compact(self, on):
        """במסך הגדול שני הכפתורים זה לצד זה, ובלי הסברים."""
        for w in (self.b_send, self.b_letter, *self.helps):
            w.grid_forget()
        if on:
            self.b_send.configure(height=42)
            self.b_letter.configure(height=42)
            self.b_send.grid(row=0, column=1, padx=3, sticky="ew")
            self.b_letter.grid(row=0, column=0, padx=3, sticky="ew")
        else:
            for i, (b, h) in enumerate(((self.b_send, self.helps[0]), (self.b_letter, self.helps[1]))):
                b.configure(height=52)
                b.grid(row=i * 2, column=0, columnspan=2, padx=3, sticky="ew")
                h.grid(row=i * 2 + 1, column=0, columnspan=2, padx=5, pady=(4, 16), sticky="e")
        self.acts.grid_configure(pady=(8 if on else 14, 0))

    def hush(self):
        """האם להשתיק את הרמקול בזמן שמסמך מתקבל."""
        self.fax.say("hush " + ("on" if self.app._settings["hush"] else "off"), start=False)

    # ── מצב השיחה ──
    def call(self, id, status="", audio=""):
        """נקרא בכל שינוי בשיחה. id=None: אין שיחה."""
        ready = id is not None and status == "Talking" and audio == "LocalDevice"
        moved = self.ready and ready and id != self.id
        if ready != self.ready or moved:
            if self.kind and id is not None:            # השיחה ממשיכה, אבל המסמך לא יכול לעבור
                self.halted = self.halted or ("עברת לשיחה אחרת." if moved else self.blocked(status) or "הקול של השיחה עבר לטלפון.")
            if self.incoming:                           # מה שהתקבל בחלקו לא ימשיך להגיע
                self.incoming = self.quiet = False
                self.tell("קבלת המסמך נעצרה לפני שהסתיימה.", bad=True)
            if self.ready:
                self.fax.say("deaf", start=False)
            if ready:
                self.fax.say("listen")
            self.ready = ready
        self.id = id
        self.draw()

    def check(self):
        """נקרא כשהשתקה או המתנה משתנות. באמצע שליחה הצלילים לא היו עוברים, ולכן עוצרים ואומרים למה."""
        why = self.kind and not self.halted and self.blocked()
        if why:
            self.halted = why
            self.stop()

    def blocked(self, status=""):
        """סיבה שלא לשלוח עכשיו, או ריק."""
        k = self.app._call or {}
        if k.get("parked") or k.get("music") or (status or k.get("status")) == "Held":
            return "השיחה בהמתנה. חזור אליה ונסה שוב."
        if self.app._muted:
            return "המיקרופון מושתק, ולכן הצלילים לא יעברו. לחץ \"בטל השתקה\" בלשונית החיוג."
        return ""

    # ── פעולות ──
    def choose(self, kind):
        why = self.blocked()
        if why:
            self.tell(why, bad=True)
            return
        path = filedialog.askopenfilename(parent=self.app, title="איזה מסמך לשלוח?",
                                          filetypes=[("מסמכים ותמונות", "*.docx *.doc *.pdf *.xlsx *.xls *.pptx *.txt *.rtf *.jpg *.jpeg *.png *.gif *.bmp"), ("כל הקבצים", "*.*")])
        if path:
            self.send(kind, os.path.normpath(path))

    def send(self, kind, path):
        why = "אין עכשיו שיחה שהקול שלה במחשב." if not self.ready else WHY["busy"] if self.kind else \
            WHY["receiving"] if self.incoming else self.blocked()
        if why:                                 # השיחה יכלה להשתנות בזמן שבחרו מסמך
            self.tell(why, bad=True)
            return
        self.kind, self.total, self.halted = kind, 0, ""
        self.bar.set(0)
        self.tell("מכין את המסמך…")
        if not self.fax.say(f"{kind} {path}"):
            self.kind = ""
        self.draw()

    def test(self):
        why = self.blocked()
        if why:
            self.tell(why, bad=True)
        elif self.ready and not self.kind and not self.incoming:
            self.kind, self.heard, self.halted = "test", {}, ""
            self.fax.say("test")
            self.draw()

    def stop(self):
        self.fax.say("stop", start=False)

    def show_last(self):
        if self.last and os.path.exists(self.last):
            subprocess.Popen(f'explorer /select,"{self.last}"')

    def show_folder(self):
        folder = self.folder or fax.received_folder()
        os.makedirs(folder, exist_ok=True)
        os.startfile(folder)

    def close(self):
        self.fax.close()

    # ── תצוגה ──
    def tell(self, text, bad=False, good=False):
        ui = self.ui
        self.text.configure(text=ui.rtl(text, 335, 13), text_color=ui.C_AMBER if bad else ui.C_GREEN if good else ui.C_TEXT)

    def draw(self):
        ui = self.ui
        text, color = (("שולח…", ui.C_ACCENT) if self.kind else ("מקבל מסמך…", ui.C_ACCENT) if self.incoming else ("מוכן לשליחה ולקבלה", ui.C_GREEN)) \
            if self.ready else ("הקול של השיחה בטלפון, לא במחשב", ui.C_AMBER) if self.id is not None else ("אין שיחה. חייג קודם, ואז שלח", ui.C_SUBTEXT)
        self.state.configure(text=f"\u202b{text}\u202c", text_color=color)
        free = "normal" if self.ready and not self.kind and not self.incoming else "disabled"
        for b in (self.b_send, self.b_letter, self.b_test):
            b.configure(state=free)
        self.b_send.configure(fg_color=ui.C_YES if free == "normal" else ui.C_BTN)       # ירוק רק כשאפשר ללחוץ
        busy = bool(self.kind or self.incoming)
        (self.work.grid(row=3, column=0, padx=18, pady=(12, 0), sticky="ew") if busy or self.text.cget("text") else self.work.grid_forget())
        (self.bar.grid(row=0, column=1, sticky="ew", pady=(0, 6)) if busy else self.bar.grid_forget())
        (self.b_stop.grid(row=0, column=0, padx=(0, 10), pady=(0, 6)) if self.kind else self.b_stop.grid_forget())
        self.b_last.configure(state="normal" if self.last else "disabled")

    def event(self, m):
        ev = m["event"]
        if ev == "hello":
            self.folder = m["folder"]
            self.hush()
        elif ev == "sending":
            self.total = int(m["seconds"])
            self.tell({"send": f"מתקשר לקול-פקס בצד השני… בערך {span(self.total)}",
                       "letter": f"משמיע את המסמך, {span(self.total)}. לא לנתק.",
                       "test": f"משמיע צלילי בדיקה, {span(self.total)}."}[m["kind"]])
        elif ev == "progress":
            part, out = float(m["part"]), m["dir"] == "out"
            if out and not self.kind or not out and not self.ready:      # אירוע מאוחר, אחרי שכבר נגמר
                return
            self.incoming = not out and part < 1
            self.bar.set(part)
            if out:
                left = f", נשאר בערך {span(self.total * (1 - part))}" if part < 1 else ""
                self.tell(f"{'משמיע' if self.kind != 'send' else 'שולח'}: {int(part * 100)}%{left}")
            else:
                self.tell(f"מקבל: {int(part * 100)}%" + (". הצלילים מושתקים, והקול יחזור בסוף." if self.quiet and part < 1 else ""))
        elif ev == "hush":
            self.quiet = m["on"] == "True"
        elif ev == "incoming-cancel":
            if self.incoming:
                self.tell("קבלת המסמך נעצרה לפני שהסתיימה.", bad=True)
            self.incoming = self.quiet = False
            self.bar.set(0)
        elif ev == "unsaved":
            self.incoming = self.quiet = False
            self.tell("המסמך הגיע, אבל לא הצלחתי לשמור אותו. בדוק שיש מקום פנוי בדיסק, ובקש לשלוח שוב.", bad=True)
        elif ev == "cut":
            self.incoming = False
            if float(m["part"]) == 0:           # נשמעו צלילים של מסמך, ואף חלק לא נקרא
                self.tell("הצלילים הגיעו מקוטעים, ושום חלק מהמסמך לא נקרא. קרב את הטלפון למחשב, והשמע את ההקלטה שוב. "
                          "אם זה לא עוזר, הקלט מחדש: הפעם זה יהיה איטי ובטוח יותר.", bad=True)
            else:
                self.tell(f"נקלטו {int(float(m['part']) * 100)}%, והשאר לא הגיע ברור. השמע את ההקלטה שוב. אם זה לא מספיק, לחץ שוב \"השמע למקליט\" והקלט מחדש: "
                          "הפעם זה יהיה איטי ובטוח יותר, ומה שכבר נקלט נשמר.", bad=True)
        elif ev == "sent":
            kind, self.kind = self.kind, ""
            halted, self.halted = self.halted, ""
            # "הגיע בשלמותו" מאושר מהצד השני. השמעה ובדיקה שנקטעו לא הצליחו, גם אם הסתיימו
            if halted and (m["ok"] != "True" or kind != "send"):
                self.tell("השליחה נעצרה. " + halted, bad=True)
            elif m["ok"] == "True":
                self.bar.set(1)
                self.tell({"letter": "המסמך הושמע כולו. סיים את ההקלטה, ואז השמע אותה בשיחה כדי לקבל אותו.",
                           "test": "הצלילים הושמעו. השמע עכשיו את ההקלטה, וכאן יופיע מה נקלט."}.get(
                    kind, f"המסמך הגיע בשלמותו, תוך {span(int(m['seconds']))}."), good=True)
            else:
                self.tell("הקובץ גדול מדי להשמעה למקליט. שלח אותו בשיחה ישירות, או בחר קובץ קטן יותר." if m["why"] == "size" and kind == "letter"
                          else WHY.get(m["why"], m["why"]), bad=True)
        elif ev == "received":
            if m.get("risky") == "True":            # קובץ שיכול להריץ פקודות במחשב
                messagebox.showwarning("זהירות, קובץ הרצה", "הקובץ שהתקבל הוא תוכנה או קובץ פקודות.\nפתח אותו רק אם ביקשת אותו ואתה סומך על השולח.")
            self.last, self.incoming = m["path"], False
            self.bar.set(1)
            name = os.path.basename(self.last)
            self.tell(f"התקבל מסמך: {name}", good=True)
            self.app._tray.set_tip(self.app._tray.tip, f"התקבל מסמך: {os.path.basename(self.last)}")
        elif ev == "probe":
            self.heard[int(m["speed"])] = int(m["heard"])
            self.tell("נקלטו בבדיקה, מהאיטי למהיר: " + " · ".join(f"{self.heard.get(i, 0)}/{m['of']}" for i in range(1, SPEEDS + 1)))
        elif ev == "error" and m.get("cmd") == "save":
            self.tell("המסמך התקבל, אבל השמירה נכשלה: " + m["message"], bad=True)
        elif ev in ("missing", "exit"):
            again, self.kind, self.incoming = ev == "exit" and self.ready, "", False
            self.quiet, self.halted = False, ""
            self.tell(MISSING if ev == "missing" else "רכיב המסמכים נסגר באמצע. נסה שוב.", bad=True)
            if again:
                self.app.after(1500, lambda: self.ready and self.fax.say("listen"))
        self.draw()
