"""חלון פתרון התקלות."""
import logging
import os
import sys
import threading

import customtkinter as ctk

import doctor
import setup_bridge

log = logging.getLogger("BTPhone")
CONNECT_WAIT = 45           # שניות לחכות לטלפון אחרי התיקונים


class Doctor:
    def __init__(self, app):
        self.app, self.ui = app, sys.modules[type(app).__module__]
        self.win = self.state = self.body = self.row = None
        self.running = False
        self.fixed, self.problems, self.notes = [], [], []

    def facts(self):
        """מה שהחלון יודע על הטלפון. נקרא רק מה-thread של החלון."""
        a, ph = self.app, self.app._phone
        return {"connected": ph.connected, "mode": ph.mode, "devices": len(a._devices), "in_call": bool(a._call)}

    def open(self):
        if not (self.win and self.win.winfo_exists()):
            self._build()
        self.win.lift()
        self.start()

    def _build(self):
        ui = self.ui
        w = self.win = ctk.CTkToplevel(self.app)
        w.iconbitmap(ui.ICON_PATH)
        w.title("פתרון תקלות")
        w.geometry("500x600")
        w.configure(fg_color=ui.C_PANEL)
        w.attributes("-topmost", True)
        self.state = ctk.CTkLabel(w, text="", font=(ui.FONT_HE, 16, "bold"), text_color=ui.C_TEXT, justify="right")
        self.state.pack(anchor="e", padx=20, pady=(16, 8))
        self.row = ctk.CTkFrame(w, fg_color="transparent")
        self.row.pack(side="bottom", pady=12)
        kw = dict(height=36, width=140, font=(ui.FONT_HE, 13, "bold"))
        self.again = ui.Button(self.row, text="בדוק שוב", command=self.start, fg_color=ui.C_YES, hover_color=ui.C_YES_HOV, **kw)
        self.again.pack(side="right", padx=5)
        self.copy = ui.Button(self.row, text="העתק את הדוח", command=self._copy, fg_color=ui.C_BTN, hover_color=ui.C_BTN_HOV, **kw)
        self.copy.pack(side="right", padx=5)
        self.body = ctk.CTkScrollableFrame(w, fg_color=ui.C_PANEL, corner_radius=0)
        self.body.pack(fill="both", expand=True, padx=10)

    def _say(self, text):
        if self.win and self.win.winfo_exists():
            self.state.configure(text=self.ui.rtl(text, 440, 16, True))

    def start(self):
        if self.running:
            return
        if self.app._busy:
            self._say("רגע, פעולה אחרת עוד לא הסתיימה. לחץ \"בדוק שוב\" בעוד כמה שניות.")
            return
        self.running = True
        self.again.configure(state="disabled")
        self.copy.configure(state="disabled")
        for c in self.body.winfo_children():
            c.destroy()
        self._say("בודק את המחשב…")
        state, post = self.facts(), self.app._eq.put
        state["setup_waiting"] = bool(self.app._setup_win and self.app._setup_win.winfo_exists())
        state["allow_developer"] = not state["in_call"] and not setup_bridge.developer_mode() and self.ui.messagebox.askyesno(
            "מצב מפתח", "\"מצב מפתח\" כבוי, ובלעדיו לא יהיה קול במחשב.\n\n"
            "להפעיל אותו עכשיו? Windows יבקש אישור מנהל.\n\n"
            "שים לב: המתג מאפשר ל-Windows להתקין גם תוכנות לא חתומות, והוא נשאר פועל עד שמכבים אותו בהגדרות.", parent=self.win)

        self.notes = []

        def confirm(key):
            """נקרא מה-thread של הבדיקה: השאלה נשאלת ב-thread של החלון, וכאן מחכים לתשובה."""
            answer, done = [False], threading.Event()

            def ask():
                try:
                    answer[0] = self.ui.messagebox.askyesno(
                        "קישור לטלפון", "התוכנה \"קישור לטלפון\" של Windows פועלת, ויכולה לתפוס את הטלפון.\n\n"
                        "לסגור אותה עכשיו?", parent=self.win if self.win and self.win.winfo_exists() else self.app)
                finally:
                    done.set()
            post(("do", ask))
            done.wait(300)
            self.notes.append("✔ \"קישור לטלפון\" נסגרה, באישור המשתמש." if answer[0]
                              else "\"קישור לטלפון\" לא נסגרה: המשתמש לא אישר.")
            return answer[0]

        def work():
            try:
                fixed, problems = doctor.repair(state, lambda t: post(("do", lambda: self._say(t))), confirm)
            except Exception:                   # תקלה בבדיקה לא תשאיר את החלון תקוע
                log.exception("doctor")
                fixed, problems = [], [doctor._problem("failed", "הבדיקה עצמה נכשלה", [
                    "הפעל מחדש את המחשב ונסה שוב.", "אם זה חוזר: \"הגדרות\" ← \"שמור יומן לבדיקה\", ושלח את היומן למי שעוזר."])]
            post(("do", lambda: self._reconnect(fixed, problems)))
        threading.Thread(target=work, daemon=True).start()

    # ── הטלפון: אחרי שהמחשב תקין, רכיב חדש, חיפוש וחיבור ──
    def _reconnect(self, fixed, problems):
        a = self.app
        if a._busy == "setup":          # רכיב הקול נרשם עכשיו
            self.app.after(1000, self._reconnect, fixed, problems)
            return
        manual_first = any(p["key"] in ("old_windows", "developer", "no_adapter", "radio", "privacy") for p in problems)
        if a._phone.connected or a._call or a._busy or manual_first:
            self._done(fixed, problems, not manual_first)
            return
        self._say("מחפש את הטלפון ומתחבר, עד דקה…")
        a._auto = True
        a._quiet_scan = True
        threading.Thread(target=a._phone.scan, args=(True, True), daemon=True).start()
        self._wait(fixed, problems, CONNECT_WAIT)

    def _wait(self, fixed, problems, left):
        if self.app._phone.connected or left <= 0:
            self._done(fixed, problems, True)
        else:
            self.app.after(1000, self._wait, fixed, problems, left - 1)

    def _done(self, fixed, problems, check_phone):
        self.running = False
        if check_phone:
            if self.app._phone.connected:           # הטלפון מחובר: תוכנות אחרות לא הפריעו
                problems = [p for p in problems if p["key"] != "phonelink"]
            phone = doctor.phone_problem(self.facts())
            if phone:
                problems = problems + [phone]
        self.fixed, self.problems = fixed, problems
        if self.win and self.win.winfo_exists():
            self._show()

    # ── התוצאה ──
    def _show(self):
        ui = self.ui
        self.again.configure(state="normal")
        self.copy.configure(state="normal")
        in_call = bool(self.app._call)
        n = len(self.problems)
        left = "✔ לא נמצאה תקלה. הכול מוכן." if not n else f"נשאר לטפל ב-{n} דברים, לפי הסדר:" if n > 1 else "נשאר לטפל בדבר אחד:"
        self._say(("יש שיחה, ולכן רק בדקתי ולא שיניתי. " if in_call else "") + left)
        for note in self.notes:
            self._line(self.body, note, 13, ui.C_SUBTEXT)
        for p in self.fixed:
            self._line(self.body, f"✔ תוקן: {p['title']}", 13, ui.C_GREEN)
        for i, p in enumerate(self.problems, 1):
            card = ctk.CTkFrame(self.body, fg_color=ui.C_CARD, corner_radius=8)
            card.pack(fill="x", pady=5)
            self._line(card, f"{i}. {p['title']}", 14, ui.C_AMBER, True)
            for n, step in enumerate(p["steps"], 1):
                self._line(card, f"{n}) {step}", 13, ui.C_TEXT)
            if p["page"]:
                ui.Button(card, text="פתח את ההגדרה", command=lambda page=p["page"]: self._page(page), height=32,
                          font=(ui.FONT_HE, 12, "bold"), fg_color=ui.C_BTN, hover_color=ui.C_BTN_HOV).pack(padx=12, pady=(4, 10), anchor="e")

    def _line(self, parent, text, size, color, bold=False):
        ui = self.ui
        ctk.CTkLabel(parent, text=ui.rtl(text, 410, size, bold), font=(ui.FONT_HE, size, "bold" if bold else "normal"),
                     text_color=color, justify="right").pack(anchor="e", padx=12, pady=2)

    def _page(self, page):
        self.win.attributes("-topmost", False)          # שלא יסתיר את ההגדרות
        try:
            os.startfile(page)
        except OSError as exc:
            log.warning("doctor page %s: %s", page, exc)

    def _copy(self):
        self.app.clipboard_clear()
        self.app.clipboard_append(doctor.report(self.fixed, self.problems, self.notes))
        self._say("✔ הדוח הועתק.")
