"""לשונית המסמכים: שליחה וקבלה של קבצים בתוך השיחה."""
import os
import subprocess
import sys
from tkinter import filedialog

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

        col = dict(padx=14, sticky="ew")
        f.columnconfigure((0, 1), weight=1, uniform="fax")
        f.rowconfigure(8, weight=1)
        ctk.CTkLabel(f, text="מסמכים בטלפון", font=ui.FONT_TITLE, text_color=ui.C_ACCENT).grid(row=0, column=1, padx=14, pady=(10, 0), sticky="e")
        self.state = ctk.CTkLabel(f, text="", font=(ui.FONT_HE, 13, "bold"), justify="right")
        self.state.grid(row=1, column=0, columnspan=2, padx=14, pady=(0, 6), sticky="e")
        kw = dict(font=(ui.FONT_HE, 14, "bold"), height=44, width=100, corner_radius=8)
        self.b_send = ui.Button(f, text="שלח מסמך", command=lambda: self.choose("send"), fg_color=ui.C_YES, hover_color=ui.C_YES_HOV, **kw)
        self.b_send.grid(row=2, column=1, padx=(3, 14), sticky="ew")
        self.b_letter = ui.Button(f, text="השמע למקליט", command=lambda: self.choose("letter"), fg_color=ui.C_CALL, hover_color=ui.C_CALL_HOV, **kw)
        self.b_letter.grid(row=2, column=0, padx=(14, 3), sticky="ew")
        self.bar = ctk.CTkProgressBar(f, height=10, progress_color=ui.C_ACCENT, fg_color=ui.C_BTN)
        self.bar.set(0)
        self.bar.grid(row=3, column=0, columnspan=2, pady=(12, 4), **col)
        self.text = ctk.CTkLabel(f, text="", font=(ui.FONT_HE, 13), text_color=ui.C_TEXT, justify="right")
        self.text.grid(row=4, column=0, columnspan=2, padx=14, sticky="e")
        kw = dict(fg_color=ui.C_BTN, hover_color=ui.C_BTN_HOV, font=ui.FONT_LABEL, height=32, width=100, corner_radius=6)
        self.b_stop = ui.Button(f, text="■ עצור", command=self.stop, **kw)
        self.b_stop.grid(row=5, column=0, padx=(14, 3), pady=(6, 0), sticky="ew")
        self.b_test = ui.Button(f, text="בדיקת קו", command=self.test, **kw)
        self.b_test.grid(row=5, column=1, padx=(3, 14), pady=(6, 0), sticky="ew")
        self.b_last = ui.Button(f, text="הצג את המסמך האחרון", command=self.show_last, **kw)
        self.b_last.grid(row=6, column=1, padx=(3, 14), pady=6, sticky="ew")
        self.b_folder = ui.Button(f, text="כל מה שהתקבל", command=self.show_folder, **kw)
        self.b_folder.grid(row=6, column=0, padx=(14, 3), pady=6, sticky="ew")
        self.help = ctk.CTkLabel(f, font=ui.FONT_LABEL, text_color=ui.C_SUBTEXT, justify="right", text=ui.rtl(
            "\"שלח מסמך\": כשגם בצד השני פתוחה קול-פקס. \"השמע למקליט\": לקו שמקליט, או כשאין מי שיענה. קבלה נעשית לבד, בכל שיחה שהקול שלה במחשב.", 340, 11))
        self.help.grid(row=7, column=0, columnspan=2, padx=14, pady=(2, 0), sticky="e")
        self.draw()

    def compact(self, on):
        """במסך הגדול אין מקום להסבר."""
        self.help.grid_remove() if on else self.help.grid()

    # ── מצב השיחה ──
    def call(self, id, status="", audio=""):
        """נקרא בכל שינוי בשיחה. id=None: אין שיחה."""
        ready = id is not None and status == "Talking" and audio == "LocalDevice"
        moved = self.ready and ready and id != self.id
        if ready != self.ready or moved:
            if self.ready:
                self.fax.say("deaf", start=False)
            if ready:
                self.fax.say("listen")
            self.ready = ready
        self.id = id
        self.draw()

    def blocked(self):
        """סיבה שלא לשלוח עכשיו, או ריק."""
        k = self.app._call or {}
        if k.get("parked") or k.get("music"):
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
                                          filetypes=[("מסמכים", "*.docx *.doc *.pdf *.xlsx *.xls *.pptx *.txt *.rtf"), ("כל הקבצים", "*.*")])
        if path:
            self.send(kind, os.path.normpath(path))

    def send(self, kind, path):
        if not self.ready or self.kind:         # השיחה יכלה להסתיים בזמן שבחרו מסמך
            self.tell("אין עכשיו שיחה שהקול שלה במחשב." if not self.ready else WHY["busy"], bad=True)
            return
        self.kind, self.total = kind, 0
        self.bar.set(0)
        self.tell("מכין את המסמך…")
        if not self.fax.say(f"{kind} {path}"):
            self.kind = ""
        self.draw()

    def test(self):
        why = self.blocked()
        if why:
            self.tell(why, bad=True)
        elif self.ready and not self.kind:
            self.kind, self.heard = "test", {}
            self.fax.say("test")
            self.draw()

    def stop(self):
        self.fax.say("stop", start=False)

    def show_last(self):
        if self.last and os.path.exists(self.last):
            subprocess.Popen(f'explorer /select,"{self.last}"')

    def show_folder(self):
        folder = self.folder or os.path.join(os.path.expanduser("~"), "Documents", "קול-פקס", "מסמכים שהתקבלו")
        os.makedirs(folder, exist_ok=True)
        os.startfile(folder)

    def close(self):
        self.fax.close()

    # ── תצוגה ──
    def tell(self, text, bad=False, good=False):
        ui = self.ui
        self.text.configure(text=ui.rtl(text, 340, 13), text_color=ui.C_AMBER if bad else ui.C_GREEN if good else ui.C_TEXT)

    def draw(self):
        ui = self.ui
        text, color = (("שולח…", ui.C_ACCENT) if self.kind else ("מקבל מסמך…", ui.C_ACCENT) if self.incoming else ("✔ מוכן לשליחה ולקבלה", ui.C_GREEN)) \
            if self.ready else ("הקול של השיחה בטלפון, לא במחשב", ui.C_AMBER) if self.id is not None else ("אין שיחה. חייג קודם.", ui.C_SUBTEXT)
        self.state.configure(text=f"\u202b{text}\u202c", text_color=color)
        free = "normal" if self.ready and not self.kind else "disabled"
        for b in (self.b_send, self.b_letter, self.b_test):
            b.configure(state=free)
        self.b_stop.configure(state="normal" if self.kind else "disabled")
        self.b_last.configure(state="normal" if self.last else "disabled")

    def event(self, m):
        ev = m["event"]
        if ev == "hello":
            self.folder = m["folder"]
        elif ev == "sending":
            self.total = int(m["seconds"])
            self.tell({"send": f"מתקשר לקול-פקס בצד השני… בערך {span(self.total)}",
                       "letter": f"משמיע את המסמך, {span(self.total)}. לא לנתק.",
                       "test": f"משמיע צלילי בדיקה, {span(self.total)}."}[m["kind"]])
        elif ev == "progress":
            part, out = float(m["part"]), m["dir"] == "out"
            if out and not self.kind:
                return
            self.incoming = not out and part < 1
            self.bar.set(part)
            if out:
                left = f", נשאר בערך {span(self.total * (1 - part))}" if part < 1 else ""
                self.tell(f"{'משמיע' if self.kind != 'send' else 'שולח'}: {int(part * 100)}%{left}")
            else:
                self.tell(f"מקבל: {int(part * 100)}%")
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
            if m["ok"] == "True":
                self.bar.set(1)
                self.tell({"letter": "✔ המסמך הושמע כולו. סיים את ההקלטה, ואז השמע אותה בשיחה כדי לקבל אותו.",
                           "test": "✔ הצלילים הושמעו. השמע עכשיו את ההקלטה, וכאן יופיע מה נקלט."}.get(
                    kind, f"✔ המסמך הגיע בשלמותו, תוך {span(int(m['seconds']))}."), good=True)
            else:
                self.tell(WHY.get(m["why"], m["why"]), bad=True)
        elif ev == "received":
            self.last, self.incoming = m["path"], False
            self.bar.set(1)
            name = f"\u2068{os.path.basename(self.last)}\u2069"       # הסיומת באנגלית לא קופצת לצד השני
            self.tell(f"✔ התקבל מסמך: {name}", good=True)
            self.app._tray.set_tip(self.app._tray.tip, f"התקבל מסמך: {os.path.basename(self.last)}")
        elif ev == "probe":
            self.heard[int(m["speed"])] = int(m["heard"])
            self.tell("נקלטו בבדיקה, מהאיטי למהיר: " + " · ".join(f"{self.heard.get(i, 0)}/{m['of']}" for i in range(1, SPEEDS + 1)))
        elif ev == "error" and m.get("cmd") == "save":
            self.tell("המסמך התקבל, אבל השמירה נכשלה: " + m["message"], bad=True)
        elif ev in ("missing", "exit"):
            again, self.kind, self.incoming = ev == "exit" and self.ready, "", False
            self.tell(MISSING if ev == "missing" else "רכיב המסמכים נסגר באמצע. נסה שוב.", bad=True)
            if again:
                self.app.after(1500, lambda: self.ready and self.fax.say("listen"))
        self.draw()
