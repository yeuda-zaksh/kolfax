"""דיבורית: דיבורית בלוטוס לטלפון, עם קול ברמקול ובמיקרופון של המחשב."""
import collections
import json
import logging
import faulthandler
import os
import queue
import re
import shutil
import subprocess
import sys
import threading
import time
import webbrowser
from datetime import datetime
from logging.handlers import RotatingFileHandler
from tkinter import font as tkfont
from tkinter import BooleanVar, Entry, Frame, Menu, StringVar, TclError, Text, filedialog, messagebox, ttk

import customtkinter as ctk
from PIL import Image

import diag
import fax_view
import holdmusic
import hotkey
import install
import recorder
import ringer
import setup_bridge
import tray
import updater
from calls_view import CallsView, length
from contacts import ContactBook, norm, outline, parse_vcards
from phone_backend import FAILED, REASONS, Phone, base_dir, clean_number, find_number, mac_from_id
import popup
from popup import CallPopup
from suggest import SuggestList, is_name, matches
import web

APP_TITLE = install.NAME
DATA = install.home() if getattr(sys, "frozen", False) else base_dir()
LOG_PATH = os.path.join(DATA, "log.txt")
CONTACTS_PATH = os.path.join(DATA, "contacts.json")
SETTINGS_PATH = os.path.join(DATA, "settings.json")
WEB_HOME = install.data_dir() if getattr(sys, "frozen", False) else DATA       # התוסף לדפדפן: תמיד במחשב, גם כשהתוכנה בכונן נייד
ICON_PATH = os.path.join(getattr(sys, "_MEIPASS", os.path.dirname(os.path.abspath(__file__))), "bridge", "app.ico")
ANNOUNCE = (("off", "רק צלצול, בלי הקראה"),
            ("once", "להקריא פעם אחת, ואז צלצול"),
            ("always", "להקריא שוב ושוב, במקום צלצול"))
FROM_FILE = "קובץ מהמחשב…"
EVERYONE = "כולם"
RECORD = {"לפי ההגדרות": "", "להקליט כל שיחה": "all", "להקליט רק כשאני עונה": "in", "לא להקליט": "no"}       # לקבוצה
RECORD_ONE = {"לפי הקבוצה או ההגדרות" if not v else k: v for k, v in RECORD.items()}                          # לאיש קשר
RECORD_ALL = {"תמיד": True, "לא": False}
AUTO_WAIT = 5000            # מילישניות בין חיפוש לחיפוש של טלפון מוכר
RESCAN_WAIT = 10000         # וכשהטלפון המוכר לא נמצא ברשימה בכלל, למשל כשהבלוטוס עוד לא עלה
FRESH_EVERY = 6             # כל כמה ניסיונות להתחיל מחדש לגמרי, כמו בפתיחת התוכנה
SCAN_LIMIT = 30000          # חיפוש ברקע ש-Windows לא ענה לו
AUTO_LIMIT = 150000         # ניסיון ברקע ש-Windows לא ענה לו
KEY_GAPS = {"מהיר": .3, "רגיל": .6, "איטי": 1.0}      # שניות בין הקשה להקשה בזמן שיחה
KEEP_KEYS = {"להסיר": False, "להשאיר": True}           # מה קורה להקשות אחרי ניתוק
SAVE_AGAIN = 3000           # כשהכונן מנותק: כל כמה זמן לנסות לשמור שוב
CHECK_EVERY = 3600000       # פעם בשעה בודקים אם יצאה גרסה חדשה. גיטלאב מגביל את מספר הפניות מכל כתובת
CHECK_AGAIN = 300000        # כשהבדיקה שבהפעלה נכשלה, למשל כי האינטרנט עוד לא עלה
DIAL_CHECK = 6000           # כמה לחכות לשיחה אחרי ש-Windows אמר שהחיוג הצליח
NEWS_PATH = os.path.join(getattr(sys, "_MEIPASS", os.path.dirname(os.path.abspath(__file__))), "whatsnew.txt")
WIDTH, HEIGHT = 400, 648    # גודל החלון
BIG_WIDTH, BIG_HEIGHT = 1180, 780      # ובתצוגה של מסך אחד גדול
FAX_HEIGHT = 262            # גובה לוח המסמכים בתצוגה הגדולה
STRIP, TECH = 42, 150       # כמה גובה מוסיפים פס הודעה והלוח הטכני
TABS = (("dial", "\uE75F", "חיוג"), ("fax", "\uE8A5", "מסמכים"), ("calls", "\uE81C", "אחרונות"), ("people", "\uE77B", "אנשי קשר"),
        ("phone", "\uE702", "טלפון"), ("options", "\uE713", "הגדרות"))
LOST_WAIT = 12000           # כמה לחכות שהטלפון יחזור לבד לפני שמתחברים אליו מחדש

log = logging.getLogger("BTPhone")
log.setLevel(logging.DEBUG)


class DriveLog(RotatingFileHandler):
    """כשהכונן של התוכנה מנותק השורות מחכות בזיכרון, ונכתבות כשהוא חוזר."""
    def __init__(self, *args, **kw):
        super().__init__(*args, **kw)
        self.waiting = collections.deque(maxlen=5000)

    def emit(self, record):
        if self.waiting and os.path.isdir(os.path.dirname(self.baseFilename)):
            old = list(self.waiting)
            self.waiting.clear()
            for r in old:
                super().emit(r)
        super().emit(record)

    def handleError(self, record):
        self.waiting.append(record)
        stream, self.stream = self.stream, None     # נפתח מחדש בשורה הבאה
        try:
            if stream:
                stream.close()
        except (OSError, ValueError):
            pass


_h = DriveLog(LOG_PATH, maxBytes=2_000_000, backupCount=2, encoding="utf-8")
_h.setFormatter(logging.Formatter("%(asctime)s [%(levelname)s] %(message)s"))
log.addHandler(_h)
CRASH_PATH = os.path.join(DATA, "crash.txt")


def _watch_crashes():
    """כל קריסה נרשמת ביומן, גם כזו שסוגרת את התוכנה בבת אחת."""
    def record(kind, value, tb, where="main"):
        log.error("unhandled (%s)", where, exc_info=(kind, value, tb))
    sys.excepthook = record
    threading.excepthook = lambda a: record(a.exc_type, a.exc_value, a.exc_traceback, a.thread.name if a.thread else "?")
    try:
        if os.path.exists(CRASH_PATH):
            with open(CRASH_PATH, encoding="utf-8", errors="replace") as fh:
                old = fh.read().strip()
            log.error("the last run did not close normally%s", "\n" + old if old else "")
        fh = open(CRASH_PATH, "w", encoding="utf-8")
        faulthandler.enable(fh)
        return fh
    except OSError as exc:
        log.warning("crash file: %s", exc)


def _closed_normally(fh):
    if fh:
        faulthandler.disable()
        fh.close()
        try:
            os.remove(CRASH_PATH)
        except OSError:
            pass

ctk.set_appearance_mode("dark")
ctk.set_default_color_theme("dark-blue")

# כל צבע: (בהיר, כהה). הספרייה מחליפה ביניהם לבד
C_BG      = ("#e6ecf5", "#0c0f1a")
C_PANEL   = ("#ffffff", "#131829")
C_CARD    = ("#f2f5fa", "#1a2035")
C_BORDER  = ("#c9d3e3", "#252d4a")
C_ACCENT  = ("#2563eb", "#4f8ef7")
C_GREEN   = ("#15803d", "#22c55e")
C_RED     = ("#dc2626", "#ef4444")
C_AMBER   = ("#b45309", "#f59e0b")
C_TEXT    = ("#1a2338", "#dde3f0")
C_SUBTEXT = ("#56657f", "#7a8ba8")
C_BTN     = ("#dde5f1", "#1e2a45")
C_BTN_HOV = ("#c8d5e9", "#2a3a5e")
C_BLUE_HOV = ("#1d4ed8", "#2563eb")
# כפתורים צבעוניים, עם כיתוב בהיר בשני המצבים
C_YES, C_YES_HOV   = ("#15803d", "#14532d"), ("#166534", "#22c55e")
C_CALL, C_CALL_HOV = ("#2563eb", "#1e3a5f"), ("#1d4ed8", "#4f8ef7")
C_END, C_END_HOV   = ("#dc2626", "#7f1d1d"), ("#b91c1c", "#ef4444")
C_HELD, C_HELD_HOV = ("#b45309", "#5b3a0a"), ("#92400e", "#7c4f0e")
C_NEW     = ("#15803d", "#15803d")
C_FLASH   = ("#fde7bd", "#4a3008")      # רקע מהבהב, שהכיתוב הכתום נקרא עליו
STRONG    = (C_ACCENT, C_YES, C_CALL, C_END, C_HELD, C_NEW)
THEMES    = {"כהה": "dark", "בהיר": "light"}
VIEWS     = {"מסך אחד גדול": True, "חלון קטן": False}


class Button(ctk.CTkButton):
    """כפתור שצבע הכיתוב שלו מתאים לרקע, גם כשהרקע מתחלף."""
    def __init__(self, *args, **kw):
        kw.setdefault("text_color", self.ink(kw.get("fg_color")))
        super().__init__(*args, **kw)

    @staticmethod
    def ink(back):
        return ("#ffffff" if back in STRONG else C_TEXT[0], "#DCE4EE")

    def configure(self, *args, **kw):
        if "fg_color" in kw:
            kw.setdefault("text_color", self.ink(kw["fg_color"]))
        super().configure(*args, **kw)


def shade(color):
    """הצבע שמתאים למצב הנוכחי, בשביל מה שהספרייה לא צובעת בעצמה."""
    return color[ctk.get_appearance_mode() == "Dark"]


def wide(text, size, bold=False):
    """רוחב הטקסט, לפני ההגדלה של המסך."""
    return tkfont.Font(family="Segoe UI", size=-size, weight="bold" if bold else "normal").measure(text)


def rtl(text, width, size, bold=False):
    """שובר לשורות בעצמנו: הספרייה מאבדת את הכיוון משורה לשורה, ואז מילה באנגלית קופצת לצד הלא נכון."""
    font, lines = tkfont.Font(family="Segoe UI", size=-size, weight="bold" if bold else "normal"), [""]
    for word in text.split():
        more = f"{lines[-1]} {word}".strip()
        if lines[-1] and font.measure(more) > width:
            lines.append(word)
        else:
            lines[-1] = more
    return "\n".join(f"\u202b{x}\u202c" for x in lines)


FONT_HE     = "Segoe UI"
FONT_LABEL  = (FONT_HE, 11)
FONT_TITLE  = (FONT_HE, 12, "bold")
FONT_BIG    = (FONT_HE, 24, "bold")
FONT_STATUS = (FONT_HE, 12)
FONT_DIAL   = ("Consolas", 20)



class BTPhoneApp(ctk.CTk):

    def __init__(self, hidden=False):
        _use_theme()
        super().__init__()
        if hidden:
            self.withdraw()
        self.title(APP_TITLE)
        self._extra = 0             # גובה שנוסף בגלל פסי הודעה
        self.resizable(True, True)
        self.configure(fg_color=C_BG)
        self.iconbitmap(ICON_PATH)

        self._eq     = queue.Queue()
        self._phone  = Phone(self._eq)

        self._devices  = []
        self._dev_rows = []
        self._busy     = ""         # "connect" / "dial" / "setup" בזמן פעולה
        self._next     = None       # טלפון שעוברים אליו אחרי שהנוכחי ישתחרר
        self._book     = ContactBook(CONTACTS_PATH)
        first = not os.path.exists(SETTINGS_PATH)
        self._settings = self._load_settings()
        if first:
            self._settings["news_seen"] = setup_bridge.VERSION          # התקנה ראשונה: הכול חדש, אין מה לספר
        self._phone.key_gap = KEY_GAPS.get(self._settings["key_speed"], KEY_GAPS["רגיל"])
        self._ringer   = ringer.Ringer(os.path.dirname(SETTINGS_PATH), self._settings, self.after,
                                       lambda f: self._eq.put(("do", f)))
        self._hold     = holdmusic.Hold(os.path.dirname(SETTINGS_PATH), lambda e: self._eq.put(("hold", e)))
        self._cable    = False      # רכיב המיקרופון המדומה מותקן ופועל
        self._cable_busy = False    # מוריד או מתקין אותו עכשיו
        self._groups_win = None
        self._options_win = None    # חלון ההגדרות. לא _options: זה שם פנימי של tkinter, ודריסה שלו מפילה כל הודעה
        self._rows     = {}
        self._auto     = True       # להתחבר לבד לטלפון מוכר. "נתק" מכבה
        self._auto_now = False      # הניסיון הנוכחי הוא ניסיון שקט ברקע
        self._auto_job = None
        self._auto_i   = 0
        self._quiet_scan = False    # סריקה חוזרת ברקע
        self._auto_fails = 0
        self._no_calls = set()      # טלפונים שנמצאים כאן, אבל לא מתחברים לשיחות
        self._lost_job = None
        self._call     = None
        self._stuck    = False      # הקול לא עבר למחשב בשיחה הזאת
        self._other    = None       # שיחה שנייה: {"state": "on" מצלצלת / "held" בהמתנה / "joined" בוועידה, "number"}
        self._unsaved  = False      # ההגדרות מחכות לשמירה
        self._save_told = False
        self._scans    = 0          # חיפושים ברקע
        self._adding   = False      # באמצע שיחה: מה שמקישים הוא מספר לשיחה נוספת, ולא נשלח לשיחה
        self._line_keys = ""        # מה שהוקש ונשלח לשיחה. זה לא מספר לחייג אליו
        self._kept     = ""         # ההקשות שהיו בשדה לפני שהתחילו להקיש מספר חדש
        self._stale    = ""         # מה שנשאר בשדה המספר, וההקשה הבאה באה במקומו
        self._held     = None       # הנתונים של השיחה שבהמתנה
        self._answered = None       # המספר של שיחה ממתינה שענו לה עכשיו
        self._talk_job = None
        self._dialed   = "", 0.0    # המספר האחרון שחויג, ומתי
        self._todo     = []         # מה נשאר לקרוא מהטלפון, לפי הסדר
        self._sent     = False      # הראשון בתור כבר נשלח ומחכים לתשובה
        self._sync_job = None
        self._shown    = None
        self._told_tray = False
        self._boxes    = []         # חלונות הודעה שמחכים לתורם
        self._box_win  = None
        self._calls_seen = self._dial_mark = 0          # כמה שיחות נפתחו, וכמה היו כשחייגו
        self._old_told = False      # כבר נאמר שה-Windows ישן מדי
        self._new      = None       # הגרסה החדשה שמחכה: {"version", "notes", "url", ...}
        self._new_told = ""         # על איזו גרסה כבר קפצה הודעה
        self._new_file = ""         # הקובץ שהורד ומחכה לסוף השיחה
        self._getting  = False      # מוריד עכשיו
        self._checking = False
        self._check_note = None     # מה לעשות עם התוצאה של בדיקה ידנית
        self._check_failed = False
        self._check_tries = 3       # כמה פעמים לנסות שוב אחרי הפעלה בלי אינטרנט
        self._dial_buf = StringVar(value="")
        self._dial_buf.trace_add("write", lambda *_: self._call and self._popup.shown and self._show_popup())
        self._dial_buf.trace_add("write", self._suggest)
        self._quiet_dial = False    # התוכנה עצמה שמה את המספר בשדה, ולכן בלי הצעות
        self._picking = False
        self._from_pad = False      # המספר מוקש בעכבר, ולכן ההצעות לא מכסות את המקשים
        self._muted    = False

        self._ring_flash = False
        self._ring_muted = False
        self._ring_job   = None
        self._setup_win  = None
        self._setup_done = False
        self._installed  = False
        self._quiet_sync = True
        self._target     = None
        self._attempt    = 0
        self._try_text   = ""
        self._fail_win   = None

        self._style_lists()
        self._build_ui()
        self._recorder = recorder.Recorder(lambda e: self._eq.put(("record", e)))
        self._rec_since = None      # מתי התחילה ההקלטה
        self._popup = CallPopup(lambda tag: self._eq.put(("popup", tag)))
        self._popup.key = self._answer_key()
        self._key_at = 0.0          # מתי ענו בפעם האחרונה במקש
        self._tray = tray.Tray(ICON_PATH, APP_TITLE, lambda e: self._eq.put(("tray", e)), self._tray_menu)
        self._web_win = None        # חלון ההסבר של התוסף לדפדפן
        web.refresh(WEB_HOME)
        self._web = web.listen(lambda what, text: self._eq.put(("web", (what, text))))
        self.protocol("WM_DELETE_WINDOW", self._to_tray)
        self.bind("<Button-1>", self._click_outside, add="+")
        for key in ("<Return>", "<KP_Enter>"):
            self.bind(key, self._enter)
        self.bind("<Key>", self._typed, add="+")
        self._dial_entry.bind("<Key>", self._typed, add="+")
        self._dial_entry.bind("<<Paste>>", self._paste_number)
        self._dial_entry.bind("<<Copy>>", self._copy_number)
        self._dial_entry.bind("<Down>", lambda e: self._offers.step(1))
        self._dial_entry.bind("<Up>", lambda e: self._offers.step(-1))
        self._dial_entry.bind("<Escape>", lambda e: self._offers.hide())
        self.bind("<Control-KeyPress>", self._shortcut)
        for w in (self._dial_entry, self._lbl_caller, self._lbl_call_state):
            w.bind("<Button-3>", self._number_menu)
        self._poll_events()
        self.after(SAVE_AGAIN, self._save_later)
        self._refresh_contacts()
        self._refresh_calls()
        self._add_debug(f"📄 קובץ לוג: {LOG_PATH}")
        self._scan()
        self.after(1500, self._check_updates)
        self.after(1000, self._tell_old_windows)
        self.after(1000, self._tell_news)
        self._look_for_cable(True)
        self._bug = ""
        self._tell_call_bug()
        self.after(1200, self._next_box)
        self.after(20000, updater.clean) if updater.enabled() else None
        if "--updated" in sys.argv:
            self._tell_update(f"✔ התוכנה עודכנה לגרסה {updater.short(setup_bridge.VERSION)}.")
        elif "--update-failed" in sys.argv:
            self._tell_update("⚠ העדכון לא הצליח, והגרסה הקודמת ממשיכה לעבוד. אפשר לנסות שוב.")

    # ══════════════════════════════════════ בניית ממשק ═══════════════

    def _build_ui(self):
        top = ctk.CTkFrame(self, fg_color=C_PANEL, corner_radius=0)
        top.pack(fill="x")
        self._lbl_status = ctk.CTkLabel(top, text="● מנותק", font=FONT_STATUS, text_color=C_RED)
        self._lbl_status.pack(side="right", padx=14, pady=(6, 0))
        self._credit = ctk.CTkLabel(top, text=install.CREDIT, font=(FONT_HE, 11), text_color=C_SUBTEXT, cursor="hand2")
        self._credit.pack(side="left", padx=14, pady=(6, 0))
        self._btn_options = Button(top, text="", command=self._toggle_options, width=120, height=30, font=(FONT_HE, 13),
                                   fg_color=C_BTN, hover_color=C_BTN_HOV, corner_radius=6)
        self._credit.bind("<Button-1>", lambda e: webbrowser.open(updater.HOME))

        bar = self._bar = ctk.CTkFrame(self, fg_color=C_PANEL, corner_radius=0)
        self._tab, self._tabs = "dial", {}
        for i, (name, icon, text) in enumerate(TABS):
            bar.columnconfigure(i, weight=1, uniform="tab")
            t = ctk.CTkFrame(bar, fg_color="transparent", corner_radius=0, cursor="hand2")
            t.grid(row=0, column=len(TABS) - 1 - i, sticky="nsew")
            a = ctk.CTkLabel(t, text=icon, font=("Segoe MDL2 Assets", 17), height=26)
            b = ctk.CTkLabel(t, text=text, font=(FONT_HE, 12, "bold"), height=18)
            line = ctk.CTkFrame(t, height=3, corner_radius=2)
            a.pack(pady=(6, 0))
            b.pack()
            line.pack(fill="x", padx=8, pady=(4, 0))
            for w in (t, a, b):
                w.bind("<Button-1>", lambda e, n=name: self._open_tab(n))
            self._tabs[name] = a, b, line
        self._under_bar = ctk.CTkFrame(self, fg_color=C_BORDER, height=1, corner_radius=0)
        self._under_bar.pack(fill="x")

        # שני פסים שמופיעים רק כשצריך
        kw = dict(height=32, font=(FONT_HE, 12, "bold"), corner_radius=8)
        self._btn_update = Button(self, text="", command=self._update_now, fg_color=C_NEW, hover_color=C_YES_HOV, **kw)
        self._btn_bug = Button(self, text="\u202bתקלה ב-Windows שמפריעה לשיחות. לחץ לפרטים\u202c", command=self._explain_bug,
                               fg_color=C_HELD, hover_color=C_HELD_HOV, **kw)

        body = self._body = ctk.CTkFrame(self, fg_color=C_BG)
        body.pack(fill="both", expand=True, padx=8, pady=(8, 2))
        self._pages = {name: ctk.CTkFrame(body, fg_color=C_PANEL, corner_radius=10, border_width=1, border_color=C_BORDER) for name, *_ in TABS}
        self._build_dial(self._pages["dial"])
        self._build_calls(self._pages["calls"])
        self._build_people(self._pages["people"])
        self._build_phone(self._pages["phone"])
        self._fax = fax_view.FaxPage(self, self._pages["fax"])

        self._notice_job = None
        self._notice = ctk.CTkLabel(self, text="", font=FONT_LABEL, text_color=C_SUBTEXT, height=34, justify="right")
        self._notice.pack(side="bottom", anchor="e", padx=16, pady=(0, 2), before=body)

        # לוח טכני, מוסתר. מפעילים אותו בהגדרות כשצריך לבדוק תקלה
        bot = self._tech = ctk.CTkFrame(self, fg_color=C_PANEL, corner_radius=0,
                           border_width=1, border_color=C_BORDER, height=TECH)
        bot.pack_propagate(False)

        ctk.CTkLabel(bot, text="מה קורה בחיבור:", font=(FONT_HE, 10, "bold"),
                     text_color=C_SUBTEXT).pack(anchor="e", padx=8, pady=(4, 0))

        self._debug_box = ctk.CTkTextbox(
            bot, font=(FONT_HE, 11), fg_color=C_CARD,
            text_color=C_TEXT, border_width=1, border_color=C_BORDER)
        self._debug_box.pack(fill="both", expand=True, padx=8, pady=(2, 6))
        self._debug_box.tag_config("rtl", justify="right")
        for name in ("calls", "options", "dial", "people", "fax"):         # שהתוכן לא יזיז את הטורים במסך הגדול
            self._pages[name].pack_propagate(False)
            self._pages[name].grid_propagate(False)
        self._arrange()
        self._show_tech()

    def _show_tech(self):
        if self._settings["show_tech"]:
            self._tech.pack(fill="x", side="bottom", before=self._body)
        else:
            self._tech.pack_forget()
        self._fit()

    def _strip(self, button, on):
        """מציג או מסתיר פס הודעה מתחת ללשוניות."""
        if on:
            button.pack(fill="x", padx=8, pady=(8, 0), before=self._body)
        else:
            button.pack_forget()
        self._fit()

    def _fit(self):
        """החלון גדל וקטן לפי מה שנוסף בו, כדי ששום כפתור לא ייחתך."""
        extra = STRIP * sum(bool(b.winfo_manager()) for b in (self._btn_update, self._btn_bug)) + TECH * bool(self._tech.winfo_manager())
        by, self._extra = extra - self._extra, extra
        if by:
            _, height, *least = self._sizes()
            self.minsize(*least)
            if self.state() != "zoomed":
                now = self._current_height
                self.geometry(f"{self._current_width}x{min(max(now + by, least[1]), max(now, height))}")

    def _sizes(self):
        """רוחב וגובה רצויים, ואחריהם הקטנים ביותר. תצוגה גדולה לא חורגת מהמסך."""
        if not self._settings["big"]:
            return WIDTH, HEIGHT + self._extra, WIDTH - 20, HEIGHT + self._extra
        k = self._get_window_scaling()
        room_x, room_y = int(self.winfo_screenwidth() / k) - 20, int(self.winfo_screenheight() / k) - 90       # שורת המשימות והכותרת
        return (min(BIG_WIDTH, room_x), min(BIG_HEIGHT + self._extra, room_y), min(1000, room_x), min(HEIGHT + self._extra, room_y))

    def _arrange(self):
        """חלון קטן עם לשוניות, או הכול יחד על מסך אחד: אחרונות, חיוג, ומימין הטלפון ואנשי הקשר."""
        big, body = self._settings["big"], self._body
        k = self._get_window_scaling()
        for i, (weight, least) in enumerate(((1, 384), (6, 330), (4, 262)) if big else ((1, 0), (0, 0), (0, 0))):      # ההגדרות צריכות 384
            body.columnconfigure(i, weight=weight, minsize=round(least * k))
        body.rowconfigure(0, weight=0 if big else 1)
        body.rowconfigure(1, weight=1 if big else 0)
        body.rowconfigure(2, weight=0, minsize=round(FAX_HEIGHT * k) if big else 0)
        for page in self._pages.values():
            page.grid_forget()
        if big:
            self._bar.pack_forget()
            self._btn_options.pack(side="left", padx=(12, 0), pady=6, before=self._credit)
            self._calls_title.pack(anchor="e", padx=12, pady=(12, 0), before=self._calls_view)
            self._people_title.grid(row=0, column=0, columnspan=3, sticky="e")
        else:
            self._bar.pack(fill="x", before=self._under_bar)
            self._btn_options.pack_forget()
            self._calls_title.pack_forget()
            self._people_title.grid_forget()
        self._fax.compact(big)
        for key in self._pad.winfo_children():
            key.configure(height=(48 if big else 38) if key.cget("text") in "123456789*0#" else 32)
        self._turn_page(self._tab)
        width, height, *least = self._sizes()
        self.minsize(1, 1)          # הקטן ביותר של התצוגה הקודמת לא מגביל את החדשה
        self.geometry(f"{width}x{height}")
        self.minsize(*least)

    def _choose_view(self, name):
        if VIEWS[name] == self._settings["big"]:
            return
        self._settings["big"] = VIEWS[name]
        self._save_settings()
        if self.state() == "zoomed":
            self.state("normal")
        k = self._get_window_scaling()
        middle, y = self.winfo_x() + self.winfo_width() // 2, self.winfo_y()
        self._offers.hide()
        self._arrange()
        width, height = (round(n * k) for n in self._sizes()[:2])
        x = max(0, min(middle - width // 2, self.winfo_screenwidth() - width - 16))
        self.geometry(f"+{x}+{max(0, min(y, self.winfo_screenheight() - height - round(80 * k)))}")

    def _toggle_options(self):
        if self._tab == "options":
            self._close_options()
        else:
            self._open_options()

    # ── הלשוניות ──
    def _open_tab(self, name):
        """לחיצה על לשונית."""
        if name == "options":
            self._open_options()
            return
        self._show_tab(name)
        if name == "people":
            self._search_entry.focus_set()
        elif name == "dial":
            self._dial_entry.focus_set()

    def _show_tab(self, name):
        old = self._tab
        if name == old:
            return
        self._turn_page(name)
        self.focus_set()                    # שהקלדה לא תלך לשדה שכבר לא רואים
        if old == "options":
            self._close_options()

    def _turn_page(self, name):
        self._tab = name
        for n, (icon, text, line) in self._tabs.items():
            color = C_ACCENT if n == name else C_SUBTEXT
            icon.configure(text_color=color)
            text.configure(text_color=color)
            line.configure(fg_color=C_ACCENT if n == name else C_PANEL)
        if self._settings["big"]:       # הכול מוצג, וההגדרות נפתחות במקום השיחות האחרונות
            left, other = ("options", "calls") if name == "options" else ("calls", "options")
            self._pages[other].grid_forget()
            self._body.rowconfigure(2, minsize=round(FAX_HEIGHT * self._get_window_scaling()) if left == "calls" else 0)
            if left == "calls":             # המסמכים מתחת לשיחות
                self._pages["fax"].grid(row=2, column=0, padx=(0, 4), pady=(8, 0), sticky="nsew")
            else:
                self._pages["fax"].grid_forget()
            self._pages[left].grid(row=0, column=0, rowspan=2 if left == "calls" else 3, padx=(0, 4), sticky="nsew")
            self._pages["dial"].grid(row=0, column=1, rowspan=3, padx=4, sticky="nsew")
            self._pages["phone"].grid(row=0, column=2, padx=(4, 0), pady=(0, 4), sticky="nsew")
            self._pages["people"].grid(row=1, column=2, rowspan=2, padx=(4, 0), pady=(4, 0), sticky="nsew")
            self._btn_options.configure(text="✕ סגור הגדרות" if name == "options" else "⚙ הגדרות")
            return
        for n, page in self._pages.items():
            if n == name:
                page.grid(row=0, column=0, sticky="nsew")
            else:
                page.grid_forget()

    # ── לשונית הטלפון ──────────────────────────────────────────────
    def _build_phone(self, f):
        f.columnconfigure((0, 1), weight=1)
        f.rowconfigure(2, weight=1)
        ctk.CTkLabel(f, text="הטלפון שלי", font=FONT_TITLE, text_color=C_ACCENT).grid(row=0, column=1, padx=12, pady=(12, 0), sticky="e")
        self._btn_scan = Button(
            f, text="⟳ סרוק", command=self._scan,
            fg_color=C_ACCENT, hover_color=C_BLUE_HOV,
            font=FONT_LABEL, height=28, width=90, corner_radius=6)
        self._btn_scan.grid(row=0, column=0, padx=12, pady=(12, 0), sticky="w")
        ctk.CTkLabel(f, text="לחץ על הטלפון שלך כדי להתחבר", font=FONT_LABEL, text_color=C_SUBTEXT).grid(
            row=1, column=0, columnspan=2, padx=12, sticky="e")
        self._device_list = ctk.CTkScrollableFrame(
            f, height=84, fg_color=C_CARD, border_width=1, border_color=C_BORDER, corner_radius=6)
        self._device_list.grid(row=2, column=0, columnspan=2, padx=12, pady=4, sticky="nsew")
        self._device_list._scrollbar.configure(height=0)        # אחרת פס הגלילה כופה גובה של 200
        self._fill_devices("מחפש טלפונים מצומדים…")
        self._btn_disconnect = Button(
            f, text="✕ נתק את הטלפון", command=self._disconnect,
            fg_color=("#fbe3e3", "#3b1f1f"), hover_color=("#f6cccc", "#5a2020"),
            text_color=("#a11616", "#DCE4EE"),
            font=FONT_LABEL, height=32, corner_radius=6)
        self._btn_disconnect.grid(row=3, column=0, columnspan=2, padx=12, pady=(2, 6), sticky="ew")
        Button(f, text="\u202bהגדרות הקול של Windows\u202c", command=self._open_sound, fg_color=C_BTN, hover_color=C_BTN_HOV, font=FONT_LABEL,
               height=32, corner_radius=6).grid(row=4, column=0, columnspan=2, padx=12, pady=(0, 12), sticky="ew")

    # ── לשונית אנשי הקשר ───────────────────────────────────────────
    def _build_people(self, f):
        f.columnconfigure((0, 1), weight=1, uniform="half")
        f.rowconfigure(1, weight=1)
        row_s = ctk.CTkFrame(f, fg_color="transparent")
        row_s.grid(row=0, column=0, columnspan=2, padx=12, pady=(10, 2), sticky="ew")
        row_s.columnconfigure(0, weight=1)
        ctk.CTkLabel(row_s, text="חיפוש", font=FONT_LABEL, text_color=C_SUBTEXT).grid(row=1, column=1, padx=(8, 0))
        self._people_title = ctk.CTkLabel(row_s, text="אנשי קשר", font=FONT_TITLE, text_color=C_ACCENT)      # רק במסך הגדול
        self._search_var = StringVar()
        self._search_var.trace_add("write", self._filter_contacts)
        self._search_entry = ctk.CTkEntry(
            row_s, textvariable=self._search_var,
            fg_color=C_CARD, border_color=C_BORDER,
            font=(FONT_HE, 13), height=32, justify="right")
        self._search_entry.grid(row=1, column=0, sticky="ew", pady=4)
        self._group = StringVar(value=EVERYONE)         # איזו קבוצה מוצגת. הבחירה מופיעה רק כשיש קבוצות
        self._group_menu = self._menu(row_s, [EVERYONE], EVERYONE, lambda _: self._refresh_contacts(), variable=self._group, width=100, height=32)

        box, self._tree = self._make_list(f, (("number", 105), ("name", 180)))
        box.grid(row=1, column=0, columnspan=2, padx=12, pady=(0, 6), sticky="nsew")
        self._tree.bind("<<TreeviewSelect>>", self._pick_contact)
        self._tree.bind("<Double-1>", self._dial_contact)
        self._tree.bind("<Delete>", lambda e: self._delete_contact())

        kw = dict(fg_color=C_BTN, hover_color=C_BTN_HOV, font=FONT_LABEL, height=30, corner_radius=6)
        self._dial_button(f, lambda: self._selected()).grid(row=2, column=0, columnspan=2, padx=12, pady=(0, 6), sticky="ew")
        bar = ctk.CTkFrame(f, fg_color="transparent")
        bar.grid(row=3, column=0, columnspan=2, padx=10, sticky="ew")
        for i, (text, cmd) in enumerate((("קבוצות", self._open_groups), ("מחק", self._delete_contact), ("ערוך", self._edit_contact),
                                         ("＋ הוסף", self._add_contact))):
            bar.columnconfigure(i, weight=1, uniform="b")
            Button(bar, text=text, command=cmd, width=52, **kw).grid(row=0, column=i, padx=2, sticky="ew")
        self._btn_import = Button(f, text="⟳ עדכן מהטלפון", command=self._import_phone, width=100, **kw)
        self._btn_import.grid(row=4, column=1, padx=(3, 12), pady=(6, 12), sticky="ew")
        Button(f, text="ייבא מקובץ", command=self._import_file, width=100, **kw
                      ).grid(row=4, column=0, padx=(12, 3), pady=(6, 12), sticky="ew")

    def _dial_button(self, parent, chosen):
        """כפתור חיוג מתחת לרשימה. chosen מחזיר את השורה שנבחרה, או None."""
        def go():
            c = chosen()
            if not c or not c["number"]:
                self._add_debug("⚠ בחר קודם מישהו מהרשימה.")
                return
            self._put_number(c["number"])
            self._dial()
        return Button(parent, text="📞 חייג", command=go, fg_color=C_CALL, hover_color=C_CALL_HOV, font=(FONT_HE, 13, "bold"), height=40, corner_radius=8)

    # ── לשונית החיוג, וגם מסך השיחה ────────────────────────────────
    def _build_dial(self, f):
        f.columnconfigure(0, weight=1)
        f.rowconfigure(8, weight=1)
        self._lbl_caller = ctk.CTkLabel(f, text="—", font=FONT_BIG, text_color=C_TEXT, height=32)
        self._lbl_caller.grid(row=0, column=0, padx=8, pady=(10, 0))
        self._lbl_call_state = ctk.CTkLabel(f, text="ממתין לחיבור…", font=(FONT_HE, 12), text_color=C_SUBTEXT, height=20)
        self._lbl_call_state.grid(row=1, column=0)
        self._lbl_audio_status = ctk.CTkLabel(f, text="", font=FONT_LABEL, text_color=C_SUBTEXT, height=18, wraplength=WIDTH - 50)
        self._lbl_audio_status.grid(row=2, column=0, pady=(0, 4))

        line = ctk.CTkFrame(f, fg_color="transparent")
        line.grid(row=3, column=0, padx=14, pady=(0, 6), sticky="ew")
        line.columnconfigure(1, weight=1)
        for col, text, cmd in ((0, "העתק", self._copy_number), (2, "הדבק", self._paste_number)):
            Button(line, text=text, command=cmd, width=52, height=42, font=(FONT_HE, 12), fg_color=C_BTN, hover_color=C_BTN_HOV,
                   corner_radius=8).grid(row=0, column=col)
        dial_entry = self._dial_entry = ctk.CTkEntry(
            line, textvariable=self._dial_buf,
            font=FONT_DIAL, height=42,
            fg_color=C_CARD, border_color=C_BORDER,
            justify="center")
        dial_entry.grid(row=0, column=1, padx=6, sticky="ew")

        pad = self._pad = ctk.CTkFrame(f, fg_color="transparent")
        pad.grid(row=4, column=0, padx=11, sticky="ew")
        pad.columnconfigure((0, 1, 2), weight=1, uniform="key")
        for r, row in enumerate(("123", "456", "789", "*0#")):
            for c, ch in enumerate(row):
                Button(
                    pad, text=ch, width=78, height=38,
                    font=("Consolas", 18, "bold"),
                    fg_color=C_BTN, hover_color=C_BTN_HOV,
                    corner_radius=8,
                    command=lambda x=ch: self._key_press(x)
                ).grid(row=r, column=c, padx=3, pady=3, sticky="ew")
        for col, span, text, cmd in ((0, 1, "נקה", self._clear_dial), (1, 2, "⌫ מחק", self._key_back)):
            b = Button(
                pad, text=text, width=78, height=32,
                font=(FONT_HE, 12),
                fg_color=C_BTN, hover_color=C_BTN_HOV,
                corner_radius=8, command=cmd
            )
            b.grid(row=4, column=col, columnspan=span, padx=3, pady=3, sticky="ew")
            if col == 0:
                self._btn_clear = b

        ctrl = ctk.CTkFrame(f, fg_color="transparent")
        ctrl.grid(row=5, column=0, padx=11, pady=(6, 4), sticky="ew")
        ctrl.columnconfigure((0, 1, 2), weight=1, uniform="call")
        kw = dict(width=80, font=(FONT_HE, 13, "bold"), height=44, corner_radius=8)
        self._btn_answer = Button(ctrl, text="✔ ענה", fg_color=C_YES, hover_color=C_YES_HOV, command=self._answer, **kw)
        self._btn_answer.grid(row=0, column=2, padx=3, sticky="ew")
        self._btn_dial_call = Button(ctrl, text="📞 חייג", fg_color=C_CALL, hover_color=C_CALL_HOV, command=self._dial_click, **kw)
        self._btn_dial_call.grid(row=0, column=1, padx=3, sticky="ew")
        self._btn_hangup = Button(ctrl, text="✕ נתק", fg_color=C_END, hover_color=C_END_HOV, command=self._hangup, **kw)
        self._btn_hangup.grid(row=0, column=0, padx=3, sticky="ew")

        aud = ctk.CTkFrame(f, fg_color="transparent")
        aud.grid(row=6, column=0, padx=11, pady=(2, 4), sticky="ew")
        aud.columnconfigure((0, 1), weight=1, uniform="aud")
        kw = dict(fg_color=C_BTN, hover_color=C_BTN_HOV, font=FONT_LABEL, width=100, height=30, corner_radius=6)
        self._btn_mute = Button(aud, text="השתק מיקרופון", command=self._toggle_mute, **kw)
        self._btn_mute.grid(row=0, column=1, padx=3, sticky="ew")
        self._btn_record = Button(aud, text="⏺ הקלט שיחה", command=self._toggle_record, **kw)
        self._btn_record.grid(row=0, column=0, padx=3, sticky="ew")
        Button(aud, text="העבר קול למחשב", command=lambda: self._phone.audio_to_pc(True), **kw).grid(row=1, column=1, padx=3, pady=(5, 0), sticky="ew")
        Button(aud, text="העבר קול לטלפון", command=lambda: self._phone.audio_to_pc(False), **kw).grid(row=1, column=0, padx=3, pady=(5, 0), sticky="ew")

        # כשיש שיחה בהמתנה: מי ממתין, וחזרה אליה
        two = self._two = ctk.CTkFrame(f, fg_color="transparent")
        two.grid(row=7, column=0, padx=11, pady=(2, 6), sticky="ew")
        two.columnconfigure(0, weight=1)
        kw = dict(font=(FONT_HE, 13, "bold"), height=38, corner_radius=8, fg_color=C_HELD, hover_color=C_HELD_HOV)
        self._btn_held = Button(two, text="", command=self._answer, **kw)
        self._btn_held.grid(row=0, column=0, padx=3, sticky="ew")
        two.grid_remove()
        # בזמן צלצול, במקום "חייג": לענות ולהשאיר את המתקשר בהמתנה
        self._btn_park = Button(ctrl, text="בהמתנה", command=self._park, width=80, **{**kw, "height": 44})
        self._btn_park.grid(row=0, column=1, padx=3, sticky="ew")
        self._btn_park.grid_remove()
        self._dial_line, self._aud = line, aud
        self._offers = SuggestList(f, (C_PANEL, C_ACCENT, C_CARD, ("#cbdcfb", "#223560"), C_TEXT, C_SUBTEXT), self._pick_offer, self._dial)

    # ── לשונית השיחות האחרונות ─────────────────────────────────────
    def _build_calls(self, calls):
        self._calls_title = ctk.CTkLabel(calls, text="שיחות אחרונות", font=FONT_TITLE, text_color=C_ACCENT)      # רק במסך הגדול
        self._calls_view = v = CallsView(calls, self._pick_call,
                                     lambda: self._dial(), lambda: self._phone.call_status)
        v.pack(fill="both", expand=True, padx=8, pady=(10, 6))
        self._dial_button(calls, lambda: v.rows[v.selected] if v.selected is not None else None).pack(fill="x", padx=12, pady=(0, 6))
        Button(calls, text="⟳ עדכן מהטלפון", command=lambda: self._fetch("calls"), fg_color=C_BTN, hover_color=C_BTN_HOV, font=FONT_LABEL,
               height=30, corner_radius=6).pack(fill="x", padx=12, pady=(0, 12))

    @staticmethod
    def _style_lists():
        st = ttk.Style()
        st.theme_use("clam")
        st.configure("K.Treeview", background=shade(C_CARD), fieldbackground=shade(C_CARD), foreground=shade(C_TEXT),
                     borderwidth=0, rowheight=28, font=(FONT_HE, 11))
        st.map("K.Treeview", background=[("selected", shade(C_ACCENT))], foreground=[("selected", "white")])
        st.layout("K.Treeview", [("Treeview.treearea", {"sticky": "nswe"})])

    @staticmethod
    def _make_list(parent, cols):
        """רשימה מהירה גם עם אלפי שורות. העמודה הימנית היא האחרונה."""
        box = ctk.CTkFrame(parent, fg_color=C_CARD, corner_radius=6)
        box.rowconfigure(0, weight=1)
        box.columnconfigure(1, weight=1)
        t = ttk.Treeview(box, columns=[c for c, _ in cols], show="", style="K.Treeview", selectmode="browse")
        for c, width in cols:
            t.column(c, width=width, minwidth=40, anchor="e", stretch=c == "name")
        sb = ctk.CTkScrollbar(box, command=t.yview, button_color=C_BORDER)
        t.configure(yscrollcommand=sb.set)
        t.grid(row=0, column=1, sticky="nsew", padx=4, pady=4)
        sb.grid(row=0, column=0, sticky="ns")
        return box, t

    # ══════════════════════════════════════ פעולות ════════════════════

    # ── הכנה חד-פעמית ───────────────────────────────────────────────
    def _first_setup(self):
        if setup_bridge.developer_mode():
            self._install_bridge()
            return
        w = self._setup_win = ctk.CTkToplevel(self)
        w.iconbitmap(ICON_PATH)
        w.title("הכנה חד-פעמית")
        w.geometry("460x250")
        w.configure(fg_color=C_PANEL)
        w.attributes("-topmost", True)
        ctk.CTkLabel(w, text="נשאר אישור אחד, בפעם הראשונה בלבד",
                     font=(FONT_HE, 16, "bold"), text_color=C_TEXT).pack(pady=(20, 8))
        self._setup_text = ctk.CTkLabel(
            w, font=(FONT_HE, 13), text_color=C_TEXT, justify="right", wraplength=410,
            text="כדי שישמעו את השיחה במחשב, Windows דורש להפעיל \"מצב מפתח\".\n"
                 "לחץ על הכפתור, ובחלון שייפתח הפעל את המתג \"מצב מפתח\".\n"
                 "את כל השאר התוכנה תעשה לבד.\n\n"
                 "שים לב: המתג מאפשר ל-Windows להתקין גם תוכנות לא חתומות.")
        self._setup_text.pack(padx=20)
        Button(w, text="פתח את ההגדרה", font=(FONT_HE, 13, "bold"), height=40,
                      fg_color=C_ACCENT, command=setup_bridge.open_developer_settings
                      ).pack(pady=16)
        self._wait_for_switch()

    def _wait_for_switch(self):
        if not self._setup_win or not self._setup_win.winfo_exists():
            self._add_debug("⚠ ההכנה לא הושלמה, ולכן לא יהיה קול במחשב. "
                            "כדי להשלים, סגור את התוכנה ופתח אותה שוב.")
        elif setup_bridge.developer_mode():
            self._setup_win.destroy()
            self._install_bridge()
        else:
            self.after(1000, self._wait_for_switch)

    def _install_bridge(self):
        self._add_debug("מתקין את רכיב הדיבורית, זה לוקח כמה שניות…")
        self._btn_scan.configure(state="disabled", text="מתקין…")
        self._busy = "setup"

        def work():
            self._phone.win.close()     # Windows מסרב לעדכן רכיב שעדיין פועל
            self._eq.put(("registered", setup_bridge.register()))
        threading.Thread(target=work, daemon=True).start()

    def _setup_finished(self, err):
        self._installed = True
        self._busy = ""
        self._btn_scan.configure(state="normal", text="⟳ סרוק")
        if err:
            log.error("the helper was not registered: %s", err)
            self._add_debug("✗ רכיב הקול לא נרשם ב-Windows")
            self._alert(messagebox.showerror, "רכיב הקול לא נרשם", "קול-פקס נפתחה, אבל Windows לא רשם את הרכיב שמעביר את הקול למחשב.\n\n"
                        + setup_bridge.explain(err))
            return
        self._add_debug("✔ ההכנה הושלמה")
        self._scan()

    def _alert(self, box, title, text):
        """הודעה מתוך אירוע. נפתחת אחרי שהאירוע הסתיים, אחרת שיחות נכנסות לא יצלצלו עד שילחצו אישור."""
        self.after(1, lambda: box(title, text))

    def _scan(self):
        self._quiet_scan = False
        self._btn_scan.configure(state="disabled", text="סורק…")
        self._devices = []
        self._fill_devices("מחפש מכשירים…")
        threading.Thread(target=self._phone.scan, daemon=True).start()

    # ── רשימת הטלפונים: לחיצה על טלפון מחברת אותו ──
    def _fill_devices(self, empty=""):
        for c in self._device_list.winfo_children():
            c.destroy()
        self._dev_rows = []
        if not self._devices:
            ctk.CTkLabel(self._device_list, text=empty, font=(FONT_HE, 12), text_color=C_SUBTEXT, justify="right",
                         wraplength=230).pack(anchor="e", padx=4, pady=4)
        for target in self._devices:
            row = ctk.CTkFrame(self._device_list, fg_color=C_BTN, corner_radius=6, cursor="hand2")
            row.pack(fill="x", pady=2)
            ctk.CTkLabel(row, text=f"\u202b{target[1]}\u202c", font=(FONT_HE, 13), text_color=C_TEXT
                         ).pack(side="right", padx=10, pady=3)
            state = ctk.CTkLabel(row, text="", font=FONT_LABEL)
            state.pack(side="left", padx=10)
            for w in (row, *row.winfo_children()):
                w.bind("<Button-1>", lambda e, t=target: self._pick_device(t))
                w.bind("<Enter>", lambda e, r=row: r.configure(fg_color=C_BTN_HOV))
                w.bind("<Leave>", lambda e, r=row: r.configure(fg_color=C_BTN))
            self._dev_rows.append((target, row, state))
        self._mark_devices()

    def _mark_devices(self):
        """מסמן ברשימה מי מחובר ומי בדרך."""
        for target, row, state in self._dev_rows:
            mac = mac_from_id(target[0])
            if self._next == target or (self._busy in ("connect", "dial") and self._target == target):
                text, color = "מתחבר…", C_AMBER
            elif mac and mac == self._phone.mac:
                text, color = "\u202b● מחובר\u202c", C_GREEN
            else:
                text, color = "", C_SUBTEXT
            state.configure(text=text, text_color=color)
            row.configure(border_width=1 if text else 0, border_color=color)

    def _pick_device(self, target):
        if self._busy in ("setup", "dial"):
            self._add_debug("רגע, הפעולה הקודמת עוד לא הסתיימה.")
        elif self._phone.connected:
            if self._phone.mac == mac_from_id(target[0]) and self._phone.mode == "windows":
                return
            if self._phone.call_status:
                self._add_debug("אפשר לעבור לטלפון אחר אחרי שהשיחה תסתיים.")
                return
            waiting, self._next = self._next, target
            self._stop_reading()
            self._show_phone()              # מה שכבר שמור מהטלפון החדש מופיע מיד
            if not waiting:                 # קודם משחררים את הנוכחי, והחיבור החדש מתחיל כשהוא התנתק
                self._add_debug("משחרר את הטלפון הנוכחי…")
                threading.Thread(target=self._phone.disconnect if self._phone.mode == "at" else self._phone.release,
                                 daemon=True).start()
            self._mark_devices()
        elif self._busy != "connect" or self._target != target:
            if self._busy:
                self._phone.abort()         # באמצע חיבור לטלפון אחר
            self._connect(target)

    # ── חיבור לבד כשטלפון מוכר מתקרב ──
    def _auto_later(self, ms=None):
        if self._auto_job:
            self.after_cancel(self._auto_job)
        self._auto_job = self.after(AUTO_WAIT if ms is None else ms, self._auto_next)

    def _auto_next(self):
        self._auto_job = None
        if not self._auto or self._phone.connected or self._busy:
            return
        order = self._settings["phones"]
        found = sorted((d for d in self._devices if mac_from_id(d[0]) in order),
                       key=lambda d: order.index(mac_from_id(d[0])))
        if not found:
            if order:
                self._lbl_status.configure(text="● ממתין לבלוטוס…", text_color=C_AMBER)
                self._rescan_later()
            return
        target = found[self._auto_i % len(found)]
        self._auto_i += 1
        self._auto_now = True
        self._target = target
        self._attempt += 1
        self._lbl_status.configure(text="● הטלפון לא מתחבר לשיחות" if target[0] in self._no_calls else "● ממתין שהטלפון יתקרב…", text_color=C_AMBER)
        threading.Thread(target=self._phone.connect, args=(target, True), daemon=True).start()
        self.after(AUTO_LIMIT, self._auto_stuck, self._attempt)

    def _auto_stuck(self, attempt):
        if self._auto_now and attempt == self._attempt:
            log.warning("quiet connect: no answer")
            self._phone.abort()
            self._auto_failed("")

    def _auto_failed(self, text):
        """ממשיכים לנסות כל עוד הטלפון לא כאן, ומדי פעם מתחילים מחדש כמו בפתיחת התוכנה:
        אחרי שהבלוטוס כבה ונדלק, מה ש-Windows נתן קודם לא תמיד תקף."""
        self._auto_now = False
        self._auto_fails += 1
        if text == REASONS["NoCalls"] and self._target[0] not in self._no_calls:    # פעם אחת, לא בכל ניסיון
            self._no_calls.add(self._target[0])
            self._lbl_status.configure(text="● הטלפון לא מתחבר לשיחות", text_color=C_AMBER)
            self._add_debug("⚠ הטלפון כאן, אבל לא מתחבר לשיחות. בחר אותו ברשימת הטלפונים כדי לראות מה לעשות.")
        if text == REASONS["NoDevice"] or self._auto_fails % FRESH_EVERY == 0:
            self._rescan_later(AUTO_WAIT, True)
        else:
            self._auto_later()

    def _rescan_later(self, ms=None, fresh=False):
        if self._auto_job:
            self.after_cancel(self._auto_job)
        self._auto_job = self.after(RESCAN_WAIT if ms is None else ms, self._rescan, fresh)

    def _rescan(self, fresh=False):
        self._auto_job = None
        if self._auto and not self._phone.connected and not self._busy:
            self._quiet_scan = True
            self._scans += 1
            threading.Thread(target=self._phone.scan, args=(True, fresh), daemon=True).start()
            self.after(SCAN_LIMIT, self._scan_stuck, self._scans)

    def _scan_stuck(self, number):
        """בלי זה, חיפוש אחד שלא נענה היה עוצר את ההתחברות מחדש לתמיד."""
        if number == self._scans and self._quiet_scan and self._phone.scanning and not self._busy:
            log.warning("quiet scan: no answer")
            self._phone.abort()
            self._rescan_later(AUTO_WAIT, True)

    def _lost_too_long(self):
        self._lost_job = None
        if self._auto and self._phone.connected:        # חיבור חדש מההתחלה, לטלפון הזה או לאחר שכבר כאן
            threading.Thread(target=self._phone.release, daemon=True).start()

    def _on_connected(self):
        mac = self._phone.mac
        self._auto, self._auto_now, self._auto_i, self._auto_fails = True, False, 0, 0
        self._no_calls.clear()
        if mac:
            order = self._settings["phones"]
            if mac in order:
                order.remove(mac)
            order.insert(0, mac)
            self._save_settings()
        self._show_phone(True)
        if self._phone.mode == "windows":
            self._stop_reading()
            self._sync_job = self.after(2500, self._sync, mac)

    def _sync(self, mac):
        """מושך אנשי קשר ושיחות. בשקט: טלפון שלא מאפשר לא מקפיץ הודעה."""
        if mac and mac == self._phone.mac:
            self._quiet_sync = True
            self._read_phone(["phonebook", "calls"])

    def _read_phone(self, todo):
        self._todo, self._sent = todo, False
        self._read_next(self._phone.mac)

    def _read_later(self, ms):
        if self._sync_job:
            self.after_cancel(self._sync_job)
        self._sync_job = self.after(ms, self._read_next, self._phone.mac)

    def _read_next(self, mac):
        self._sync_job = None
        if self._call and self._todo:
            self._read_later(3000)          # לא מעמיסים על הבלוטוס באמצע שיחה
        elif self._todo and mac and mac == self._phone.mac:
            self._sent = True
            self._phone.transfer(self._todo[0], mac)

    def _read_done(self, cmd):
        if self._sent and self._todo and self._todo[0] == cmd:
            self._todo.pop(0)
            self._sent = False
            self._read_later(150)

    def _stop_reading(self):
        self._todo, self._sent = [], False
        if self._sync_job:
            self.after_cancel(self._sync_job)
            self._sync_job = None

    def _show_phone(self, force=False):
        """מחליף את אנשי הקשר והשיחות שעל המסך לאלה של הטלפון הנוכחי."""
        mac = self._shown_mac()
        if force or mac != self._shown:
            self._shown = mac
            self._refresh_contacts()
            self._refresh_calls()

    def _connect(self, target):
        self._close_fail()
        if self._auto_now:
            self._auto_now = False
            self._phone.abort()         # המשתמש בחר בעצמו; לא לחכות לניסיון שברקע
        self._target = target
        self._attempt += 1
        self._try_text = ""
        self._busy = "connect"
        self._mark_devices()
        self._show_phone()
        self._add_debug(f"מתחבר אל {target[1]}…")
        self._tick(self._attempt, 0)
        threading.Thread(target=self._phone.connect, args=(target,), daemon=True).start()

    def _tick(self, attempt, sec):
        """מונה שניות, כדי שיהיה ברור שהתוכנה עובדת, ועוצר ניסיון שנתקע."""
        if attempt != self._attempt:
            return
        if sec >= 300:
            self._phone.abort()
            self._show_failure(REASONS["Timeout"])
            return
        self._lbl_status.configure(text=f"● מתחבר… {sec} שניות  {self._try_text}", text_color=C_AMBER)
        self.after(1000, self._tick, attempt, sec + 1)

    def _end_attempt(self):
        self._attempt += 1
        self._busy = ""
        self._mark_devices()

    def _close_fail(self):
        if self._fail_win and self._fail_win.winfo_exists():
            self._fail_win.destroy()
        self._fail_win = None

    def _show_failure(self, text):
        # חלון רגיל ולא הודעה חוסמת, כדי שהתוכנה תמשיך להגיב
        self._end_attempt()
        self._close_fail()
        self._lbl_status.configure(text="● לא מחובר", text_color=C_RED)
        if self._auto:
            self._auto_later(20000)
        self._add_debug(f"✗ {text}")
        w = self._fail_win = ctk.CTkToplevel(self)
        w.iconbitmap(ICON_PATH)
        w.title("החיבור לא הצליח")
        w.geometry(f"470x{270 + 24 * text.count(chr(10))}")
        w.configure(fg_color=C_PANEL)
        w.attributes("-topmost", True)
        ctk.CTkLabel(w, text=text, font=(FONT_HE, 13), text_color=C_TEXT,
                     justify="right", wraplength=420).pack(padx=20, pady=(20, 12))
        for label, cmd, color in (
                ("פתח הרשאות", setup_bridge.open_phone_privacy, C_ACCENT),
                ("נסה שוב", lambda: self._connect(self._target), C_YES),
                ("התחבר לחיוג בלבד (הקול בטלפון)", self._dial_only, C_BTN)):
            Button(w, text=label, command=cmd, fg_color=color, height=36,
                          font=(FONT_HE, 12, "bold")).pack(padx=40, pady=4, fill="x")

    def _dial_only(self):
        self._close_fail()
        self._busy = "dial"
        self._mark_devices()
        self._add_debug("מנסה להתחבר לחיוג בלבד, עד 45 שניות…")
        threading.Thread(target=self._phone.connect_dial_only, daemon=True).start()

    def _disconnect(self):
        self._next = None
        self._auto = self._auto_now = False      # עד שיתחבר שוב בעצמו או שהתוכנה תיפתח מחדש
        if not self._phone.connected:
            self._end_attempt()
            self._lbl_status.configure(text="● מנותק", text_color=C_RED)
        threading.Thread(target=self._phone.disconnect, daemon=True).start()

    def _answer(self):
        """עונה. כשיש שיחה נוספת: עונה לממתינה, או חוזר לזו שבהמתנה."""
        if self._other and self._other["state"] == "joined":
            return
        if self._call and self._call.get("parked") and not self._other:
            self._resume()
            return
        second = self._other or self._call and self._call["status"] == "Held"
        threading.Thread(target=self._phone.second if second else self._phone.answer, daemon=True).start()

    def _can_park(self):
        """הכפתור קיים רק אצל מי שהפעיל אותו בהגדרות והתקין את הרכיב."""
        return self._settings["hold"] and self._cable and bool(self._call) and self._call["status"] == "Incoming" and self._phone.mode == "windows"

    def _park(self):
        """עונה, והמתקשר שומע מוזיקה ולא את המחשב, עד שלוחצים "חזור". המיקרופון מוחלף עוד לפני המענה."""
        if self._can_park() and time.monotonic() - self._call.get("parking", -9) > 3:
            self._call["parking"] = time.monotonic()
            self._hold.start(self._settings["hold_name"])

    def _hold_event(self, e):
        k = self._call
        if e == "ready":
            if k and k["status"] == "Incoming" and not k.get("refused") and self._hold.proc:     # לא לענות אחרי שכבר דחו
                k["music"] = True           # כשהשיחה תיפתח המתקשר כבר ישמע את המוזיקה
                threading.Thread(target=self._phone.answer, daemon=True).start()
            else:
                self._hold.stop()
        elif e == "back":
            if k and k.get("parked") == "music":
                self._parked(None)
        elif e == "failed":
            self._add_debug("⚠ המוזיקה לא הופעלה, ולכן השיחה עוברת להמתנה רגילה.")
            if k and k["status"] == "Incoming" and not k.get("refused"):
                threading.Thread(target=self._phone.park, daemon=True).start()
        elif e == "lost" and k and (k.pop("music", None) or k.get("parked") == "music"):
            threading.Thread(target=self._phone.mute, args=(True,), daemon=True).start()       # המיקרופון עומד לחזור, ולא רוצים שישמעו את החדר
            self._parked("lost")

    def _resume(self):
        k = self._call
        if time.monotonic() - k.get("returning", -9) > 3:
            k["returning"] = time.monotonic()
            if k["parked"] == "music":
                self._hold.resume()
                return
            threading.Thread(target=self._phone.resume, args=(k["parked"],), daemon=True).start()

    def _parked(self, kind):
        """kind: music שומע מוזיקה, held בהמתנה, muted רק המיקרופון מושתק, open שום דבר לא הצליח, None חזרו לשיחה."""
        k = self._call
        if not k:
            return
        self._stop_ring()
        k.update(status="Held" if kind == "held" else "Talking", talked=True)
        k.setdefault("since", time.monotonic())
        k.pop("returning", None)
        k["parked"] = "muted" if kind == "lost" else kind if kind in ("music", "held", "muted") else None
        k["text"] = self._talk_text(k)
        self._set_muted(bool(k["parked"]))
        self._add_debug({"music": "✔ ענית. המתקשר שומע מוזיקה ולא אותך. כדי לדבר, לחץ \"חזור לשיחה\".",
                         "held": "✔ ענית, והמתקשר בהמתנה. הוא לא שומע אותך. כדי לדבר, לחץ \"חזור לשיחה\".",
                         "muted": "⚠ הטלפון לא הסכים להמתנה, ולכן רק המיקרופון שלך מושתק. המתקשר שומע שקט.",
                         "lost": "⚠ המוזיקה נעצרה. המתקשר לא שומע אותך עד שתלחץ \"חזור לשיחה\".",
                         "open": "⚠ ההמתנה וההשתקה לא הצליחו. המתקשר שומע אותך!"}.get(kind, "✔ חזרת לשיחה, והוא שומע אותך."))
        self._show_second()
        self._lbl_call_state.configure(text_color=C_AMBER if k["parked"] else C_GREEN)
        self._show_state(k)
        self._show_popup()
        self._next_tick(k)

    @staticmethod
    def _talk_text(k):
        secs = length(int(time.monotonic() - k["since"]))
        return f"{'שומע מוזיקה, לא אותך' if k['parked'] == 'music' else 'בהמתנה, לא שומע אותך' if k['parked'] == 'held' else 'לא שומע אותך'}  {secs}" if k.get("parked") else f"● שיחה פעילה  {secs}"

    def _answer_key(self):
        key = self._settings["answer_key"]
        return tuple(key) if hotkey.valid(key) else None

    def _answer_by_key(self):
        """מקש המענה עונה רק כשבאמת מצלצל, ולחיצה כפולה עונה פעם אחת."""
        rings = self._call and (self._call["status"] == "Incoming" or self._other and self._other["state"] == "on")
        if rings and time.monotonic() - self._key_at > 2:
            self._key_at = time.monotonic()
            self._answer()

    def _popup_hangup(self):
        if self._other and self._other["state"] == "on":        # החלונית מציגה את הממתינה, ולכן "דחה" הוא עליה
            self._other["refused"] = True
            threading.Thread(target=self._phone.reject_second, daemon=True).start()
        else:
            self._hangup()

    def _hangup(self):
        if self._call and self._call["status"] == "Incoming":
            self._call["refused"] = True
        elif self._call and not self._adding and not self._settings["keep_keys"]:       # מיד, ולא רק כש-Windows ידווח על הסיום
            self._dial_buf.set("")
        threading.Thread(target=self._phone.hangup, daemon=True).start()

    def _can_add(self):
        """האם אפשר עכשיו לחייג לשיחה נוספת."""
        return bool(self._call) and not self._other and not self._call.get("parked") and self._call["status"] in ("Talking", "Held") and self._phone.mode == "windows"

    # ── מספר לשיחה נוספת ──
    def _dial_click(self):
        """הכפתור "שיחה נוספת": קודם מקישים מספר, והוא לא נשלח לשיחה. לחיצה שנייה מחייגת. מספר שנבחר מרשימה מחויג מיד."""
        if self._can_add() and not self._adding and self._line_keys.startswith(self._dial_buf.get()):
            self._start_adding()
        else:
            self._dial()

    def _start_adding(self):
        if not self._can_add() or self._adding:
            return
        self._adding, self._kept, self._stale = True, "", ""
        if self._line_keys.startswith(self._dial_buf.get()):        # הקשות לשיחה הפעילה, לא מספר
            self._kept = self._dial_buf.get()
            self._set_quiet("")
        self._add_debug("הקש מספר לשיחה נוספת, ולחץ \"חייג\". ההקשות לא נשלחות לשיחה הפעילה.")
        self._show_adding()

    def _stop_adding(self):
        if self._adding:
            self._adding = False
            self._offers.hide()
            self._set_quiet(self._kept)
            self._add_debug("ההקשות נשלחות שוב לשיחה הפעילה.")
        self._show_adding()

    def _show_adding(self):
        self._btn_clear.configure(text="ביטול" if self._adding else "נקה")
        self._dial_entry.configure(border_color=C_ACCENT if self._adding else C_BORDER)
        self._show_second()
        if self._call:
            self._show_popup()

    def _clear_dial(self):
        self._stop_adding() if self._adding else self._dial_buf.set("")

    # ── הצעות בזמן הקלדה ──
    def _find_offers(self, text):
        mac = self._shown_mac()
        return matches(text, self._book.view(mac), self._book.calls(mac))

    def _suggest(self, *_):
        if self._picking:
            return
        text = self._dial_buf.get().strip()
        # באמצע שיחה ספרות הן הקשה לשלוחה, ולכן מציעים רק לפי שם
        if self._quiet_dial or not text or self._call and not self._adding and not is_name(text):
            self._offers.hide()
            return
        items = self._find_offers(text)
        if not items and not is_name(text):
            self._offers.hide()
        elif self._from_pad:
            self._offers.show(items, 2, in_=self._aud, relx=0, rely=0, relwidth=1)
        else:
            self._offers.show(items, in_=self._dial_line, relx=0, rely=1, y=2, relwidth=1)

    def _set_quiet(self, text):
        self._quiet_dial = True
        try:
            self._dial_buf.set(text)
        finally:
            self._quiet_dial = False

    def _pick_offer(self, num):
        self._picking = True                # הרשימה נסגרת לבד עוד רגע
        try:
            self._put_number(num)
        finally:
            self._picking = False
        self._dial_entry.icursor("end")

    def _by_name(self, text):
        """שם בשדה החיוג -> המספר, כשיש רק אחד מתאים. אחרת מבקש לבחור, ומחזיר ריק."""
        items = self._find_offers(text)
        if len(items) == 1:
            self._set_quiet(items[0][1])
            return items[0][1]
        self._suggest()
        self._add_debug("יש כמה אנשי קשר מתאימים. בחר אחד מהרשימה." if items else "לא נמצא איש קשר בשם הזה.")
        return ""

    def _dial(self):
        num = self._dial_buf.get().strip()
        if is_name(num):
            num = self._by_name(num)
            if not num:
                return
        self._offers.hide()
        more = bool(self._call) and self._phone.mode == "windows"
        if more and not (num and self._can_add()):
            self._add_debug("⚠ " + ("הקש או בחר מספר, ואז לחץ שוב." if self._can_add() else
                                    {"Dialing": "אפשר לחייג לשיחה נוספת אחרי שיענו לשיחה הזאת.",
                                     "Incoming": "קודם ענה לשיחה הנכנסת או דחה אותה."}.get(self._call["status"]) if not self._other else
                                    "כבר יש שתי שיחות. נתק אחת מהן כדי לחייג לעוד מספר."))
            return
        if not num:
            last = next((c["number"] for c in self._book.calls(self._shown_mac()) if c["kind"] == "DIALED" and c["number"]), "")
            if last:
                self._set_quiet(last)
                self._add_debug("אפשר ללחוץ שוב על \"חייג\" כדי להתקשר למספר האחרון שחייגת.")
            else:
                messagebox.showwarning("אין מספר", "הזן מספר לחיוג.")
            return
        last, at = self._dialed
        if num == last and time.monotonic() - at < 1:       # לחיצה כפולה מחייגת פעם אחת
            return
        if self._phone.dialing:         # Windows מטפל בחיוגים לפי הסדר, ולחיצות נוספות היו מחייגות שוב ושוב
            self._add_debug("רגע, החיוג הקודם עוד לא הסתיים.")
            return
        self._dialed = num, time.monotonic()
        self._dial_mark = self._calls_seen
        if more:
            self._phone.clear_keys()
            self._adding, self._stale = False, num
            self._show_adding()
            self._add_debug("רגע, מעביר את השיחה להמתנה ומחייג…")
        threading.Thread(target=self._phone.dial, args=(num, more), daemon=True).start()

    def _dial_answered(self):
        """Windows אמר שהחיוג הצליח. לפעמים הוא אומר את זה גם כשלא נפתחה שום שיחה."""
        mark = self._dial_mark

        def check():
            if not self._call and self._calls_seen == mark == self._dial_mark and self._phone.connected:
                log.warning("dial: no call appeared")
                self._add_debug("⚠ החיוג לא יצא, בגלל תקלה ב-Windows. לחץ על הפס הכתום למעלה." if self._bug else
                                "⚠ החיוג לא יצא: Windows אישר אותו, אבל לא נפתחה שיחה. נסה שוב.")
        self.after(DIAL_CHECK, check)

    def _enter(self, event):
        """אנטר מחייג מכל מקום בחלון, חוץ מתיבת החיפוש ומאמצע שיחה."""
        if str(event.widget).startswith(str(self._search_entry)) or self._phone.call_status and not self._adding:
            return
        if self._offers.open and self._offers.at >= 0:      # בחרו בחצים: אנטר ראשון בוחר, והבא מחייג
            num = self._offers.items[self._offers.at][1]
            self._offers.hide()
            self._pick_offer(num)
        elif self._dial_buf.get().strip():
            self._dial()

    def _typed(self, event):
        """באמצע שיחה, ספרות מהמקלדת של המחשב נשלחות כהקשה, למשל לבחירת שלוחה."""
        if event.char and event.char in "0123456789*#" and self._phone.call_status in ("Talking", "Dialing") \
                and not str(event.widget).startswith(str(self._search_entry)) \
                and not (self._adding and str(event.widget).startswith(str(self._dial_entry))):
            self._key_press(event.char)
            return "break"
        if event.char and event.char in "0123456789*#" and self._stale and self._stale == self._dial_buf.get():
            self._dial_buf.set("")          # התו עצמו נכנס לשדה מיד אחר כך

    def _add_key(self, ch):
        """מוסיף לשדה המספר. מה שנשאר בו מקודם מתחלף."""
        text, stale = self._dial_buf.get(), self._stale
        self._stale = ""
        self._from_pad = True
        try:
            self._dial_buf.set(ch if stale and text == stale else text + ch)
        finally:
            self._from_pad = False

    def _key_press(self, ch):
        if self._call and self._adding:
            self._add_key(ch)
        elif self._call and self._phone.call_status in ("Talking", "Dialing"):       # גם לפני שענו: יישלח כשיענו
            self._phone.dtmf(ch)
            if self._call["status"] == "Dialing":       # השדה עוד מציג את המספר שמחייגים אליו
                self._call["typed"] += ch
                self._show_state(self._call)
                self._show_popup()
            else:
                self._add_key(ch)
                self._line_keys = self._dial_buf.get()
        else:
            self._add_key(ch)

    # ── חיוג מאתרים ──
    def _from_web(self, text):
        """לחצו בדפדפן על "דיבורית - חיוג". מחייג מיד, ואם אי אפשר - המספר מחכה בשדה."""
        num = find_number(text)
        if sum(c.isdigit() for c in num) < 3:
            return
        # קוד כמו *21*מספר# יכול לשנות הגדרות בקו, ולכן אתר לא מחייג אותו לבד
        code = not re.fullmatch(r"\+?\d+|\*\d{3,6}", num)
        if self._call:
            why = "אתה באמצע שיחה. המספר מהאתר מחכה בשדה החיוג."
        elif not self._phone.connected:
            why = "הטלפון לא מחובר. המספר מהאתר מחכה בשדה החיוג."
        elif code:
            why = "זה קוד מיוחד ולא מספר רגיל. אם אתה בטוח, לחץ על חייג."
        else:
            why = ""
        log.info("from web: %s", why or "dial")
        self._put_number(num)
        if why:
            self._tray_event("show")
            self._show_tab("dial")
            self._add_debug("⚠ " + why)
        else:
            self._dial()

    def _open_web(self):
        """ההסבר איך מוסיפים את התוסף לדפדפן. הדפדפנים לא מרשים לתוכנה לעשות את זה לבד."""
        if self._web_win and self._web_win.winfo_exists():
            self._web_win.lift()
            return
        try:
            place = web.put_files(WEB_HOME)
        except OSError as exc:
            messagebox.showerror("חיוג מאתרים", f"לא הצלחתי לשמור את התוסף.\n{exc}")
            return
        self._close_options()
        w = self._web_win = ctk.CTkToplevel(self)
        w.iconbitmap(ICON_PATH)
        w.title("חיוג מאתרים")
        w.geometry("560x470")
        w.resizable(False, False)
        w.configure(fg_color=C_PANEL)
        w.attributes("-topmost", True)

        def line(text, top=8, font=(FONT_HE, 13), color=C_TEXT):
            lbl = ctk.CTkLabel(w, text="\n".join(f"\u202b{t}\u202c" for t in text.split("\n")), font=font, text_color=color, justify="right")
            lbl.pack(anchor="e", padx=24, pady=(top, 0))
            return lbl

        def copy(show, text):
            r = ctk.CTkFrame(w, fg_color="transparent")
            r.pack(fill="x", padx=24, pady=(4, 0))
            b = Button(r, text="העתק", width=70, fg_color=C_BTN, hover_color=C_BTN_HOV, font=FONT_LABEL, height=28, corner_radius=6)
            b.pack(side="right")
            ctk.CTkLabel(r, text=show, font=("Segoe UI", 12), text_color=C_SUBTEXT).pack(side="right", padx=10)

            def do():
                self.clipboard_clear()
                self.clipboard_append(text)
                b.configure(text="✔ הועתק")
            b.configure(command=do)
            return b
        line("אחרי ההוספה, לחיצה ימנית על מספר טלפון באתר תציג \"דיבורית - חיוג\",\nולחיצה על זה תחייג. עובד ב-Chrome וב-Edge, ועושים את זה פעם אחת בכל דפדפן:", 16)
        line("1. לחץ על \"העתק\", הדבק בשורת הכתובת של הדפדפן ולחץ אנטר.", 14)
        w.address = copy("chrome://extensions", "chrome://extensions")
        line("2. הפעל שם את המתג \"מצב פיתוח\" (ב-Edge הוא נקרא \"מצב מפתח\").", 12)
        line("3. לחץ על הכפתור שהופיע: \"טעינת פריט Unpacked\".", 12)
        line("4. ייפתח חלון לבחירת תיקייה. לחץ כאן על \"העתק\",\nהדבק שם בשורת \"תיקיה\", ולחץ על \"בחר תיקיה\".", 12)
        w.place_btn = copy("המקום של התיקייה במחשב", place)
        line("את התיקייה הזאת לא מוחקים: הדפדפן משתמש בה.", 6, FONT_LABEL, C_SUBTEXT)
        w.state_line = line("מחכה לדפדפן…" if self._web else "⚠ תוכנה אחרת במחשב תופסת את החיבור לדפדפן, \nולכן זה לא יעבוד עכשיו.", 14, (FONT_HE, 14, "bold"), C_SUBTEXT)
        w.shut = Button(w, text="סגור", command=w.destroy, fg_color=C_ACCENT, font=FONT_TITLE)
        w.shut.pack(side="bottom", pady=(4, 14))

    # ── העתקה והדבקה ──
    def _shortcut(self, event):
        """Ctrl+C / Ctrl+V מכל מקום בחלון, גם כשהמקלדת בעברית: אז tkinter לא מזהה אותם בעצמו."""
        what = {86: "<<Paste>>", 67: "<<Copy>>", 88: "<<Cut>>", 65: "<<SelectAll>>"}.get(event.keycode)
        if not what or event.state & 0x20000:            # Alt: זה תו רגיל ולא קיצור
            return
        w = event.widget
        if isinstance(w, (Entry, Text)):
            if event.keysym.lower() not in ("v", "c", "x", "a"):
                w.event_generate(what)
        elif what == "<<Paste>>" and w.winfo_toplevel() is self:
            self._paste_number()
        elif what == "<<Copy>>" and w.winfo_toplevel() is self:
            self._copy_number()

    def _paste_number(self, _=None):
        """מספר שלם מחליף את מה שבשדה. כמה ספרות נכנסות במקום הסמן."""
        try:
            num = find_number(self.clipboard_get())
        except TclError:            # ריק, או תמונה
            num = ""
        box = self._dial_entry
        if not num:
            self._add_debug("אין מספר טלפון במה שהעתקת.")
        elif sum(c.isdigit() for c in num) < 7 and self._dial_buf.get() and self._dial_buf.get() != self._stale:
            at = box.index("sel.first" if box.select_present() else "insert")
            if box.select_present():
                box.delete("sel.first", "sel.last")
            box.insert(at, num)
        else:
            self._put_number(num)
            box.icursor("end")
        return "break"

    def _copy_number(self, _=None):
        """מה שסומן בשדה, או כל המספר. כשהשדה ריק: המספר של השיחה."""
        box = self._dial_entry
        num = box.selection_get() if box.select_present() else self._dial_buf.get().strip() or (self._call or {}).get("number") or ""
        if num:
            self.clipboard_clear()
            self.clipboard_append(num)
            self._add_debug("✔ המספר הועתק.")
        else:
            self._add_debug("אין מספר להעתיק.")
        return "break"

    def _number_menu(self, event):
        m = Menu(self, tearoff=0, font=(FONT_HE, 10))
        m.add_command(label="העתק", command=self._copy_number)
        m.add_command(label="הדבק", command=self._paste_number)
        m.add_command(label="נקה", command=lambda: self._dial_buf.set(""))
        try:
            m.tk_popup(event.x_root, event.y_root)
        finally:
            m.grab_release()

    def _key_back(self):
        self._dial_buf.set(self._dial_buf.get()[:-1])

    @staticmethod
    def _load_settings():
        d = {"phones": [], "ring_name": "צלצול 1", "announce": "off", "show_tech": False, "key_speed": "רגיל", "keep_keys": False, "theme": "dark", "big": False, "record_all": False, "answer_key": None,
             "hold": False, "hold_name": next(iter(holdmusic.TUNES))}
        try:
            with open(SETTINGS_PATH, encoding="utf-8") as fh:
                d.update(json.load(fh))
        except (OSError, ValueError, TypeError):
            pass
        return d

    def _save_settings(self):
        tmp = SETTINGS_PATH + ".tmp"            # כיבוי באמצע כתיבה לא מוחק את ההגדרות
        try:
            with open(tmp, "w", encoding="utf-8") as fh:
                json.dump(self._settings, fh, ensure_ascii=False)
            os.replace(tmp, SETTINGS_PATH)
            self._unsaved = False
        except OSError as exc:
            if not self._unsaved:
                log.warning("settings were not saved: %s", exc)
            self._unsaved = True

    def _save_waiting(self):
        """מה שלא נשמר כי הכונן מנותק נשמר כשהוא חוזר."""
        if self._book.unsaved:
            self._book.save()
        if self._unsaved:
            self._save_settings()
        waits = self._book.unsaved or self._unsaved
        if waits != self._save_told:
            self._save_told = waits
            self._add_debug("⚠ אי אפשר לשמור עכשיו, כנראה הכונן מנותק. אפשר להמשיך לדבר, והשיחות יישמרו כשהוא יחזור." if waits
                            else "✔ הכונן חזר, והכול נשמר.")

    def _save_later(self):
        try:
            self._save_waiting()
        finally:
            self.after(SAVE_AGAIN, self._save_later)

    def _shown_mac(self):
        """הטלפון שרואים את הנתונים שלו: המחובר, ואם אין - האחרון שהיה מחובר."""
        going = self._next or (self._target if self._busy == "connect" else None)
        return (mac_from_id(going[0]) if going else "") or self._phone.mac or next(iter(self._settings["phones"]), "")

    def _filter_contacts(self, *_):
        self._refresh_contacts()

    def _refresh_contacts(self):
        q = self._search_var.get().strip().casefold()
        digits = clean_number(q)
        self._tree.delete(*self._tree.get_children())
        self._rows = {}
        groups = self._book.data["groups"]
        self._group_menu.configure(values=[EVERYONE, *groups])
        if self._group.get() not in groups:
            self._group.set(EVERYONE)
        if groups:
            self._group_menu.grid(row=1, column=2, padx=(8, 0))
        else:
            self._group_menu.grid_forget()
        group = self._group.get() if groups else EVERYONE
        for c in self._book.view(self._shown_mac()):
            if group != EVERYONE and self._book.person(c["number"]).get("group") != group:
                continue
            if q in c["name"].casefold() or (digits and digits in clean_number(c["number"])):
                self._rows[self._tree.insert("", "end", values=(c["number"], c["name"]))] = c

    def _selected(self):
        return self._rows.get(next(iter(self._tree.selection()), ""))

    def _put_number(self, num):
        self._set_quiet(num)
        self._stale = num if self._call else ""         # הקשה לשלוחה לא נדבקת למספר שנבחר

    def _dial_contact(self, event):
        """לחיצה כפולה מחייגת, גם באמצע שיחה וגם כשהשורה כבר הייתה מסומנת והמספר כבר לא בשדה."""
        c = self._rows.get(self._tree.identify_row(event.y))
        if c:
            self._put_number(c["number"])
            self._dial()

    def _pick_contact(self, _=None):
        if self._selected():
            self._put_number(self._selected()["number"])

    def _contact_form(self, title, name, number, done):
        w = self._form = ctk.CTkToplevel(self)
        w.iconbitmap(ICON_PATH)
        w.title(title)
        w.geometry("340x440")
        w.configure(fg_color=C_PANEL)
        w.attributes("-topmost", True)
        e = []
        for label, val in (("שם", name), ("מספר טלפון", number)):
            ctk.CTkLabel(w, text=label, font=FONT_LABEL, text_color=C_SUBTEXT).pack(anchor="e", padx=24, pady=(10, 0))
            x = ctk.CTkEntry(w, font=(FONT_HE, 13), justify="right", fg_color=C_CARD, border_color=C_BORDER)
            x.insert(0, val)
            x.pack(fill="x", padx=24)
            e.append(x)
        me, groups = self._book.person(number), list(self._book.data["groups"])

        def line(text):
            ctk.CTkLabel(w, text=text, font=FONT_LABEL, text_color=C_SUBTEXT).pack(anchor="e", padx=24, pady=(8, 0))
            r = ctk.CTkFrame(w, fg_color="transparent")
            r.pack(fill="x", padx=24)
            return r
        w.group = self._menu(line("קבוצה"), ["בלי קבוצה", *groups], me.get("group") if me.get("group") in groups else "בלי קבוצה")
        w.group.pack(fill="x")
        w.ring = self._ring_choice(line("צלצול"), "הרגיל, או של הקבוצה", me.get("ring", ""))
        w.record = self._menu(line("הקלטה אוטומטית"), [*RECORD_ONE], next(k for k, v in RECORD_ONE.items() if v == me.get("record", "")))
        w.record.pack(fill="x")

        def ok(_=None):
            name, n = e[0].get().strip(), clean_number(e[1].get())
            if n:
                group, ring, record = w.group.get(), w.ring.value, RECORD_ONE[w.record.get()]
                self._stop_trying()
                w.destroy()
                done(name or n, n)
                self._book.set_person(self._shown_mac(), name or n, n, group=group if group in groups else "", ring=ring, record=record)
                self._refresh_contacts()
                self._refresh_calls()
        Button(w, text="שמור", command=ok, fg_color=C_ACCENT, font=FONT_TITLE).pack(pady=16)
        w.bind("<Return>", ok)
        w.bind("<Control-KeyPress>", self._shortcut)
        w.after(200, e[0].focus_set)
        w.entries, w.ok = e, ok
        w.protocol("WM_DELETE_WINDOW", lambda: (self._stop_trying(), w.destroy()))

    @staticmethod
    def _menu(parent, values, value, command=None, **kw):
        m = ctk.CTkOptionMenu(parent, values=values, command=command, **{**dict(font=(FONT_HE, 13), dropdown_font=(FONT_HE, 12), height=30, anchor="e",
                              dynamic_resizing=False, fg_color=C_CARD, button_color=C_BTN, button_hover_color=C_BTN_HOV, text_color=(C_TEXT[0], "#DCE4EE")), **kw})
        m.set(value)
        return m

    def _ring_choice(self, row, default, value, changed=lambda ring: None):
        """בחירת צלצול לקבוצה או לאיש קשר, וכפתור לשמוע אותו. value הוא שם הצלצול, או ריק לרגיל."""
        def show(ring):
            m.value = ring if ring in self._ringer.names() else ""
            m.configure(values=[default, *self._ringer.names(), FROM_FILE])
            m.set(m.value or default)

        def pick(name):
            if name != FROM_FILE:
                show("" if name == default else name)
                changed(m.value)
                return
            path = filedialog.askopenfilename(parent=m, title="בחר צליל", filetypes=[("קובצי שמע", "*.mp3 *.wav *.m4a *.wma *.aac *.flac"), ("הכול", "*.*")])
            show(m.value)
            if path:
                m.set("שומר את הצליל…")
                self._ringer.add(path, added)

        def added(name):
            if not m.winfo_exists():
                return
            show(name or m.value)
            if name:
                changed(name)
            else:
                m.set("הקובץ הזה לא נקרא")
        m = self._menu(row, [default], default, pick)
        Button(row, text="▶", width=34, height=30, fg_color=C_BTN, hover_color=C_BTN_HOV, corner_radius=6,
               command=lambda: self._ring_flash or self._ringer.try_ring(m.value)).pack(side="left", padx=(0, 6))
        m.pack(side="left", fill="x", expand=True)
        show(value)
        return m

    # ── קבוצות ──
    def _open_groups(self):
        """קבוצות של אנשי קשר: מי בכל קבוצה, איזה צלצול, ואם להקליט לבד. כל שינוי נשמר מיד."""
        w = self._groups_win
        if w and w.winfo_exists():
            w.lift()
            w.focus_force()
            return
        w = self._groups_win = ctk.CTkToplevel(self)
        w.iconbitmap(ICON_PATH)
        w.title("קבוצות")
        w.geometry("400x620")
        w.minsize(360, 520)
        w.configure(fg_color=C_PANEL)
        w.attributes("-topmost", True)
        kw = dict(fg_color=C_BTN, hover_color=C_BTN_HOV, font=FONT_LABEL, height=32, corner_radius=6)
        entry = dict(fg_color=C_CARD, border_color=C_BORDER, font=(FONT_HE, 13), height=32, justify="right")

        def row(parent, text, top=8):
            r = ctk.CTkFrame(parent, fg_color="transparent")
            r.pack(fill="x", padx=16, pady=(top, 0))
            ctk.CTkLabel(r, text=text, font=(FONT_HE, 13), text_color=C_TEXT, width=112, anchor="e").pack(side="right")
            return r
        r = row(w, "קבוצה חדשה", 14)
        w.name = ctk.CTkEntry(r, **entry)
        Button(r, text="＋ הוסף", width=70, command=lambda: add(), **kw).pack(side="left", padx=(0, 6))
        w.name.pack(side="left", fill="x", expand=True)
        w.empty = ctk.CTkLabel(w, text="כתוב שם, למשל משפחה או חברים, ולחץ הוסף.", font=FONT_LABEL, text_color=C_SUBTEXT)
        w.body = None

        def add(_=None):
            name = " ".join(w.name.get().split())[:30]
            if name and name != EVERYONE:
                self._book.set_group(name)
                w.name.delete(0, "end")
                w.show(name)
                self._refresh_contacts()

        def drop(name):
            if messagebox.askyesno("מחיקת קבוצה", f"למחוק את הקבוצה {name}?\nאנשי הקשר עצמם יישארו.", parent=w):
                self._book.drop_group(name)
                w.show()
                self._refresh_contacts()

        def show(name=None):
            groups = self._book.data["groups"]
            self._stop_trying()
            if w.body:
                w.body.destroy()
                w.body = None
            w.empty.pack_forget()
            if not groups:
                w.empty.pack(pady=20)
                return
            name = w.group = name or next(iter(groups))
            g = groups[name]
            b = w.body = ctk.CTkFrame(w, fg_color="transparent")
            b.pack(fill="both", expand=True)
            ctk.CTkFrame(b, fg_color=C_BORDER, height=1, corner_radius=0).pack(fill="x", padx=16, pady=(12, 2))
            r = row(b, "הקבוצה")
            Button(r, text="מחק", width=70, command=lambda: drop(name), **kw).pack(side="left", padx=(0, 6))
            w.pick = self._menu(r, [*groups], name, w.show)
            w.pick.pack(side="left", fill="x", expand=True)
            w.ring = self._ring_choice(row(b, "צלצול"), "הצלצול הרגיל", g.get("ring", ""), lambda ring: self._book.set_group(name, ring=ring))
            w.record = self._menu(row(b, "הקלטה אוטומטית"), [*RECORD], next((k for k, v in RECORD.items() if v == g.get("record", "")), "לפי ההגדרות"),
                                  lambda text: self._book.set_group(name, record=RECORD[text]))
            w.record.pack(side="left", fill="x", expand=True)
            if self._settings["announce"] == "always":
                ctk.CTkLabel(b, text="\u202bבהגדרות נבחר להקריא את השם במקום צלצול, ולכן הצלצול לא יישמע.\u202c", font=FONT_LABEL, text_color=C_AMBER).pack(anchor="e", padx=16)
            w.count = ctk.CTkLabel(b, text="", font=FONT_TITLE, text_color=C_ACCENT)
            w.count.pack(anchor="e", padx=16, pady=(12, 0))
            w.search = ctk.CTkEntry(row(b, "חיפוש", 2), **entry)
            w.search.pack(side="left", fill="x", expand=True)
            w.search.bind("<KeyRelease>", lambda e: fill())
            box, t = self._make_list(b, (("number", 105), ("name", 170), ("in", 34)))
            t.column("in", anchor="center")
            w.tree, w.rows = t, {}

            def fill():
                q = w.search.get().strip().casefold()
                digits = clean_number(q)
                people = [(c, self._book.person(c["number"]).get("group") == name) for c in self._book.view(self._shown_mac())]
                t.delete(*t.get_children())
                w.rows = {t.insert("", "end", values=(c["number"], c["name"], "✔" if on else "")): c
                          for c, on in sorted(people, key=lambda p: not p[1])          # מי שבקבוצה למעלה
                          if q in c["name"].casefold() or digits and digits in clean_number(c["number"])}
                w.count.configure(text=f"\u202bמי בקבוצה: {sum(on for _, on in people)}. לחיצה מוסיפה או מורידה\u202c")

            def flip(item):
                c = w.rows.get(item)
                if not c:
                    return
                on = self._book.person(c["number"]).get("group") != name
                self._book.set_person(self._shown_mac(), c["name"], c["number"], group=name if on else "")
                for i, x in w.rows.items():         # בלי לסדר מחדש, שהשורה לא תקפוץ
                    t.set(i, "in", "✔" if self._book.person(x["number"]).get("group") == name else "")
                n = sum(self._book.person(x["number"]).get("group") == name for x in self._book.view(self._shown_mac()))
                w.count.configure(text=f"\u202bמי בקבוצה: {n}. לחיצה מוסיפה או מורידה\u202c")
                self._refresh_contacts()
            w.flip = flip
            t.bind("<ButtonRelease-1>", lambda e: flip(t.identify_row(e.y)))
            t.bind("<space>", lambda e: flip(next(iter(t.selection()), "")))
            fill()
            w.fill = fill
            box.pack(fill="both", expand=True, padx=16, pady=(6, 14))
        w.show, w.add = show, add
        w.name.bind("<Return>", add)
        w.bind("<Control-KeyPress>", self._shortcut)
        w.protocol("WM_DELETE_WINDOW", lambda: (self._stop_trying(), w.destroy()))
        show()
        w.after(200, lambda: w.winfo_exists() and w.name.focus_set())

    def _add_contact(self):
        mac = self._shown_mac()
        text = self._dial_buf.get().strip()
        self._contact_form("הוספת איש קשר", text if is_name(text) else "", "" if is_name(text) else text, lambda n, num: self._book.add(mac, n, num))

    def _edit_contact(self):
        c, mac = self._selected(), self._shown_mac()
        if c:
            self._contact_form("עריכת איש קשר", c["name"], c["number"],
                               lambda n, num: self._book.change(mac, c, n, num))

    def _delete_contact(self):
        c = self._selected()
        if c and messagebox.askyesno("מחיקת איש קשר", f"למחוק את {c['name']} מהרשימה במחשב?\n"
                                     "בטלפון עצמו הוא יישאר."):
            self._book.change(self._shown_mac(), c)
            self._refresh_contacts()

    def _fetch(self, cmd):
        """משיכה שהמשתמש ביקש; כאן כן מודיעים על כישלון."""
        if self._phone.mode != "windows" or not self._phone.mac:
            messagebox.showwarning("אין טלפון מחובר", "חבר קודם את הטלפון.")
            return
        self._quiet_sync = False
        self._add_debug("קורא מהטלפון… אם מופיעה בו בקשת אישור, אשר אותה.")
        todo = ["phonebook", "calls"] if cmd == "phonebook" else [cmd]
        self._read_phone(todo + [c for c in self._todo if c not in todo])

    def _import_phone(self):
        self._fetch("phonebook")

    def _import_file(self):
        path = filedialog.askopenfilename(title="קובץ אנשי קשר", filetypes=[("אנשי קשר", "*.vcf")])
        if path:
            with open(path, "rb") as fh:
                n = self._book.import_phone(self._shown_mac() or "file", fh.read())
            if not self._shown_mac():
                # אין עדיין טלפון מוכר: מופיעים בכל הטלפונים
                p = self._book.data["phones"].pop("file", None)
                general = self._book.data["general"]
                general += [c for c in (p["phone"] if p else []) if c not in general]
                self._book.save()
            self._add_debug(f"✔ נקראו {n} אנשי קשר מהקובץ" if n else "✗ לא נמצאו אנשי קשר בקובץ")
            self._refresh_contacts()

    def _refresh_calls(self):
        mac = self._shown_mac()
        names, rows = {}, []
        for c in self._book.calls(mac):
            num = c["number"]
            if num not in names:
                names[num] = self._book.find(num, mac)
            rows.append({**c, "name": names[num] or c["name"] or num or "מספר חסוי", "key": names[num] or norm(num) or c["name"]})
        self._calls_view.show(rows, mac)

    def _click_outside(self, event):
        if not str(event.widget).startswith(str(self._calls_view)):
            self._calls_view.close()
        if self._offers.open and not str(event.widget).startswith((str(self._offers), str(self._dial_line), str(self._pad))):
            self._offers.hide()

    def _pick_call(self, num):
        if num:
            self._put_number(num)

    def _phone_name(self, mac):
        return next((n for i, n in self._devices if mac_from_id(i) == mac), "") or self._book.phone_name(mac)

    def _transfer_failed(self, m):
        cmd = m["cmd"]
        if not self._sent or not self._todo or self._todo[0] != cmd:
            return                                  # תשובה מאוחרת מהטלפון הקודם
        if m["code"] == "busy":                     # עוד מסיים לקרוא משהו אחר; ננסה שוב לבד
            self._sent = False
            self._read_later(1500)
            return
        self._read_done(cmd)                        # וממשיכים לבא בתור, אולי הוא כן מותר
        text = {"phonebook": "הטלפון לא נתן לקרוא את אנשי הקשר. אפשר לייצא אותם בטלפון לקובץ vcf ולבחור \"ייבא מקובץ\".",
                "calls": "הטלפון לא נתן לקרוא את השיחות האחרונות."}.get(cmd, m["message"])
        self._add_debug(f"⚠ {text} ({m['code'] or m['message']})")
        if not self._quiet_sync:
            self._alert(messagebox.showwarning, "לא הצליח", text)

    # ── ליד השעון ──
    def _tell_old_windows(self, missing=False):
        """הודעה קופצת פעם אחת בלבד, ושורה בתחתית החלון בכל הפעלה. missing: Windows עצמו אמר שהחלק חסר."""
        if self._old_told or not (missing or setup_bridge.old_windows()):
            return
        self._old_told = True
        log.warning("old windows: build %s", sys.getwindowsversion().build)
        self._add_debug("⚠ ב-Windows הזה אי אפשר לדבר דרך המחשב. צריך Windows 11.")
        if not self._settings.get("told_old_windows"):
            self._settings["told_old_windows"] = True
            self._save_settings()
            self._alert(messagebox.showwarning, "צריך Windows 11", setup_bridge.OLD_WINDOWS)

    # ── עדכונים ──
    def _check_updates(self):
        """בהפעלה, ואחר כך פעם בשעה."""
        self.after(CHECK_EVERY, self._check_updates)
        if updater.enabled():
            self._check_now()

    def _check_now(self, tell=None):
        """tell(טקסט, צבע) - רק בבדיקה ידנית."""
        self._check_note = tell or self._check_note
        if self._checking:
            return
        self._checking = True

        def work():
            try:
                out = updater.check(), ""
            except Exception as exc:        # אין אינטרנט, או שהאתר חסום
                out = None, f"{type(exc).__name__}: {exc}"
            self._eq.put(("do", lambda: self._checked(*out)))
        threading.Thread(target=work, daemon=True).start()

    def _checked(self, new, err):
        self._checking = False
        tell, self._check_note = self._check_note, None
        if err:
            if tell or not self._check_failed:          # ביומן פעם אחת, לא בכל בדיקה
                log.warning("update check: %s", err)
            self._check_failed = True
            if tell:
                tell("לא הצלחתי לבדוק. אולי אין אינטרנט, או שהאתר GitLab חסום.", C_RED)
            elif self._check_tries:
                self._check_tries -= 1
                self.after(CHECK_AGAIN, self._check_now)
            return
        self._check_failed, self._check_tries = False, 0
        if self._getting or self._new_file:
            if tell:
                tell("העדכון כבר בדרך.", C_GREEN)
            return
        self._new = new
        if tell:
            tell(f"יש גרסה חדשה: {updater.short(new['version'])}" if new else "✔ זו הגרסה החדשה ביותר.", C_GREEN)
        self._show_update()

    def _show_update(self):
        if not self._new:
            self._strip(self._btn_update, False)
            return
        name = updater.short(self._new["version"])
        self._btn_update.configure(text=f"\u202bיש עדכון: גרסה {name}\u202c", state="normal")
        self._strip(self._btn_update, True)
        if self._new_told != name and not self._call:       # לא קופצים באמצע שיחה
            self._new_told = name
            log.info("new version %s", name)
            self._tray.set_tip(self._tray.tip, f"יש גרסה חדשה: {name}. לחץ כאן, ואז על הכפתור הירוק למעלה.")

    def _tell_update(self, text):
        self._add_debug(text)
        self._tray.set_tip(self._tray.tip, text)

    def _update_now(self):
        new = self._new
        if not new or self._getting or self._new_file:
            return
        self._box("עדכון התוכנה", f"יש גרסה חדשה: {updater.short(new['version'])}", new["notes"],
                  "התוכנה תיסגר לכמה שניות ותיפתח מחדש. אנשי הקשר, ההגדרות והצלצול נשארים.",
                  ("עדכן עכשיו", lambda: self._start_update(new)), "לא עכשיו", now=True)

    def _open_versions(self):
        """חזרה לגרסה קודמת, למשל כשמשהו הפסיק לעבוד אחרי עדכון."""
        w = self._options_win

        def tell(text, color=C_SUBTEXT):
            if w.winfo_exists():
                w.versions_note.configure(text=f"\u202b{text}\u202c", text_color=color)
        if not updater.enabled():
            tell("זמין רק בתוכנה עצמה, לא בהרצה מקוד המקור.")
            return
        if self._getting or self._new_file:
            tell("כבר יורדת גרסה אחרת.")
            return
        tell("בודק…")

        def work():
            try:
                found, err = updater.older(), ""
            except Exception as exc:
                found, err = [], f"{type(exc).__name__}: {exc}"
                log.warning("older versions: %s", err)
            self._eq.put(("do", lambda: show(found, err)))

        def show(found, err):
            tell("לא הצלחתי לבדוק. אולי אין אינטרנט, או שהאתר GitLab חסום." if err else "" if found else "אין גרסאות קודמות להורדה.",
                 C_RED if err else C_SUBTEXT)
            if found and w.winfo_exists():
                self._show_version(found, found[0])
        threading.Thread(target=work, daemon=True).start()

    def _show_version(self, found, one):
        names = {f"גרסה {updater.short(x['version'])}  ({x['date']})": x for x in found}
        self._box("גרסאות קודמות", "לאיזו גרסה לחזור?", one["notes"] or "אין פירוט לגרסה הזאת.",
                  "התוכנה תיסגר לכמה שניות ותיפתח מחדש. אנשי הקשר וההגדרות נשארים. "
                  "מה שנוסף אחרי הגרסה הזאת לא יעבוד בה. כדי לחזור לחדשה לוחצים על הכפתור הירוק למעלה.",
                  ("התקן את הגרסה", lambda: self._start_update(one)), "ביטול", now=True,
                  pick=([*names], next(k for k, x in names.items() if x is one),
                        lambda text: self.after(10, lambda: self._show_version(found, names[text]))))

    def _start_update(self, new):
        if self._getting or self._new_file:
            return
        self._getting, self._going = True, new["version"]
        self._strip(self._btn_update, True)         # בחזרה לגרסה קודמת הכפתור עוד לא מוצג
        self._btn_update.configure(state="disabled", text="מוריד…")
        seen = [0]

        def progress(p):
            if p > seen[0]:
                seen[0] = p
                self._eq.put(("do", lambda: self._getting and self._btn_update.configure(text=f"\u202bמוריד… {p}%\u202c")))

        def work():
            try:
                path = updater.download(new, progress)
            except Exception as exc:
                log.warning("update download: %s: %s", type(exc).__name__, exc)
                path = ""
            self._eq.put(("do", lambda: self._downloaded(path)))
        threading.Thread(target=work, daemon=True).start()

    def _downloaded(self, path):
        self._getting = False
        if not path:
            self._show_update()
            self._alert(messagebox.showerror, "העדכון לא ירד", "ההורדה לא הושלמה. הגרסה הנוכחית ממשיכה לעבוד.\nבדוק שיש אינטרנט ונסה שוב.")
            return
        self._new_file = path
        self._swap_when_free()

    def _swap_when_free(self):
        """לא סוגרים את התוכנה באמצע שיחה."""
        if self._call:
            self._btn_update.configure(text="העדכון יותקן אחרי השיחה")
            self.after(1000, self._swap_when_free)
            return
        try:
            updater.start(self._new_file, self.state() == "withdrawn")
        except OSError as exc:              # למשל אנטי-וירוס שחסם
            log.error("update start: %s", exc)
            self._new_file = ""
            self._show_update()
            self._alert(messagebox.showerror, "העדכון לא הותקן", "Windows לא נתן להפעיל את הקובץ החדש. הגרסה הנוכחית ממשיכה לעבוד.")
            return
        log.info("closing for the update to %s", self._going)
        self.on_close()

    # ── חלונות הודעה ──
    def _box(self, title, head, text, foot="", action=None, close="הבנתי", done=None, now=False, pick=None):
        """חלון הודעה בעברית מסודרת, מימין לשמאל. שורה שמתחילה במקף מוצגת כסעיף. לא עוצר את התוכנה.
        כשהחלון הראשי סגור ההודעה מחכה עד שיפתחו אותו. now: מיד, כי המשתמש לחץ."""
        make = lambda: self._draw_box(title, head, text, foot, action, close, done, pick)
        if now:
            if self._box_win and self._box_win.winfo_exists():
                self._box_win.destroy()
            make()
        else:
            self._boxes.append(make)
            self._next_box()

    def _next_box(self):
        if self._boxes and self.state() != "withdrawn" and not (self._box_win and self._box_win.winfo_exists()):
            self._boxes.pop(0)()

    def _draw_box(self, title, head, text, foot, action, close, done, pick=None):
        w = self._box_win = ctk.CTkToplevel(self)
        w.iconbitmap(ICON_PATH)
        w.title(title)
        w.resizable(False, False)
        w.configure(fg_color=C_PANEL)
        w.attributes("-topmost", True)

        def shut(then=None):
            w.destroy()
            if done:
                done()
            if then:
                then()
            self.after(200, self._next_box)
        lines = [x.strip() for x in text.splitlines() if x.strip()]
        ctk.CTkLabel(w, text=rtl(head, 365, 18, True), font=(FONT_HE, 18, "bold"), text_color=C_TEXT, justify="right").pack(
            anchor="e", padx=22, pady=(18, 8))
        if pick:            # רשימה לבחירה: ערכים, הנבחר, ומה לעשות כשמחליפים
            w.pick = self._menu(w, *pick)
            w.pick.pack(fill="x", padx=16, pady=(0, 10))
        area = ctk.CTkFrame(w, fg_color=C_CARD, corner_radius=8) if len(lines) < 10 else ctk.CTkScrollableFrame(w, fg_color=C_CARD, corner_radius=8, height=320)
        area.pack(fill="x", padx=16)
        w.lines = []
        for i, x in enumerate(lines):
            r = ctk.CTkFrame(area, fg_color="transparent")
            r.pack(fill="x", padx=12, pady=(8 if i == 0 else 2, 8 if i == len(lines) - 1 else 2))
            point = re.match(r"[-•*]\s*", x)
            if point:
                ctk.CTkLabel(r, text="●", font=(FONT_HE, 8), text_color=C_ACCENT, width=14).pack(side="right", anchor="n", padx=(6, 0))
            lbl = ctk.CTkLabel(r, text=rtl(x[point.end():] if point else x, 310 if point else 335, 13), font=(FONT_HE, 13), text_color=C_TEXT, justify="right")
            lbl.pack(side="right", anchor="n")
            w.lines.append(lbl)
        if foot:
            ctk.CTkLabel(w, text=rtl(foot, 365, 11), font=FONT_LABEL, text_color=C_SUBTEXT, justify="right").pack(
                anchor="e", padx=22, pady=(10, 0))
        row = ctk.CTkFrame(w, fg_color="transparent")
        row.pack(pady=16)
        kw = dict(height=38, width=130, font=(FONT_HE, 13, "bold"))
        if action:
            w.yes = Button(row, text=action[0], command=lambda: shut(action[1]), fg_color=C_YES, hover_color=C_YES_HOV, **kw)
            w.yes.pack(side="right", padx=5)
        w.no = Button(row, text=close, command=shut, fg_color=C_BTN if action else C_ACCENT, hover_color=C_BTN_HOV if action else C_BLUE_HOV, **kw)
        w.no.pack(side="right", padx=5)
        w.protocol("WM_DELETE_WINDOW", shut)
        w.update_idletasks()
        k = w._get_window_scaling()
        height = round(w.winfo_reqheight() / k)
        x = self.winfo_rootx() + (self.winfo_width() - round(420 * k)) // 2
        y = self.winfo_rooty() + max(0, (self.winfo_height() - w.winfo_reqheight()) // 3)
        x = max(0, min(x, self.winfo_screenwidth() - round(420 * k)))
        y = max(0, min(y, self.winfo_screenheight() - w.winfo_reqheight() - 80))
        w.geometry(f"420x{height}+{x}+{y}")

    def _show_news(self, now=True):
        try:
            with open(NEWS_PATH, encoding="utf-8-sig") as fh:
                text = fh.read()
        except OSError as exc:
            log.warning("news: %s", exc)
            return

        def seen():
            if self._settings.get("news_seen") != setup_bridge.VERSION:
                self._settings["news_seen"] = setup_bridge.VERSION
                self._save_settings()
        self._box("מה חדש", f"מה חדש בגרסה {updater.short(setup_bridge.VERSION)}", text, done=seen, now=now)

    def _tell_news(self):
        """פעם אחת אחרי כל עדכון."""
        if self._settings.get("news_seen") != setup_bridge.VERSION:
            self._show_news(now=False)

    # ── התקלה של Windows בשיחות בלוטוס ──
    def _tell_call_bug(self):
        """פס כתום בכל הפעלה, וחלון הסבר פעם אחת. אם שיחה עבדה בגרסת Windows הזאת, לא אומרים כלום."""
        self._bug = setup_bridge.call_bug()
        if not self._bug:
            return
        log.warning("windows %s has the bluetooth calls bug", self._bug)
        if self._settings.get("calls_work") == self._bug:
            self._bug = ""
            return
        self._strip(self._btn_bug, True)
        if self._settings.get("told_call_bug") != self._bug:
            self._explain_bug(now=False)

    def _explain_bug(self, now=True):
        ver = self._bug

        def seen():
            if self._settings.get("told_call_bug") != ver:
                self._settings["told_call_bug"] = ver
                self._save_settings()
        self._box("תקלה במחשב", "יש ב-Windows תקלה שמפריעה לשיחות",
                  "בגרסה של Windows שמותקנת כאן יש תקלה מוכרת של מיקרוסופט: הטלפון נראה מחובר, אבל שיחות וחיוג לא עובדים או שאין בהם קול.\n"
                  "- לחץ על הכפתור הירוק, והתקן את כל העדכונים.\n"
                  "- אם העדכון לא מופיע, חפש אותו תחת \"אפשרויות מתקדמות\" ואז \"עדכונים אופציונליים\". מספרו KB5143899, וגם חדש ממנו טוב.\n"
                  "- הפעל מחדש את המחשב.",
                  "אם השיחות עובדות אצלך כרגיל, אין צורך לעשות כלום.",
                  ("פתח את העדכונים", setup_bridge.open_windows_update), "סגור", seen, now)

    def _calls_work(self):
        """נשמע קול בשיחה, ולכן התקלה לא מפריעה כאן."""
        if self._bug:
            self._settings["calls_work"], self._bug = self._bug, ""
            self._save_settings()
            self._strip(self._btn_bug, False)

    def _tray_menu(self):
        auto = [] if install.portable() else [(2, "הפעל עם Windows", install.autostart())]
        return [(1, "פתח וחייג", False), (4, "הגדרות", False), (5, "הקלטות שיחות", False), *auto, (0, None, False), (3, "יציאה", False)]

    def _tray_event(self, e):
        if e == "toggle":
            if tray.in_view(self.winfo_id()):
                self._close_options()
                self.withdraw()
                return
            e = "show"
        if e == "show" or e == ("menu", 1):
            self.deiconify()
            if self.state() != "zoomed":
                self.state("normal")
            self.lift()
            self.focus_force()
            if e != "show":
                self._show_tab("dial")
            self.after(300, self._next_box)
        elif e == ("menu", 2):
            install.autostart(not install.autostart())
        elif e == ("menu", 5):
            os.makedirs(recorder.FOLDER, exist_ok=True)
            os.startfile(recorder.FOLDER)
        elif e == ("menu", 4):
            self._tray_event("show")
            self._open_options()
        elif e in ("quit", ("menu", 3)):
            self.on_close()

    def _to_tray(self):
        self.withdraw()
        if not self._told_tray:
            self._told_tray = True
            self._tray.set_tip(self._tray.tip, "התוכנה ממשיכה לעבוד כאן, ליד השעון. לסגירה מלאה: לחיצה ימנית ← יציאה.")

    def _save_log(self):
        path = filedialog.asksaveasfilename(parent=self, title="שמירת היומן", initialfile="log.txt", defaultextension=".txt")
        if path:
            shutil.copyfile(LOG_PATH, path)

    # ── הקלטה ──
    def _toggle_record(self):
        if self._call:
            self._call["recorded"] = True       # מי שעצר בעצמו לא רוצה שתתחיל שוב לבד
        if self._recorder.active:
            self._recorder.stop()
        elif self._call and self._call["status"] == "Talking":
            self._recorder.start(self._call["name"] or self._call["number"] or "מספר חסוי", self._muted)
        else:
            self._add_debug("אפשר להקליט אחרי שהשיחה נענית.")

    def _auto_record(self, k):
        """מתחיל להקליט לבד, למי שהוגדר כך. נקרא שוב כל שנייה: המספר מגיע לפעמים אחרי המענה, והקלטה קודמת עוד נסגרת."""
        if "recorded" in k or k["status"] != "Talking" or k.get("parked") or k.get("music") \
                or "parking" in k and "parked" not in k or self._recorder.active:
            return
        if not k["number"] and time.monotonic() - k["since"] < 2:
            return                      # אולי המספר עוד יגיע. אם לא, זה מספר חסוי
        want = self._book.wanted(k["number"], "record") or ("all" if self._settings["record_all"] else "no")
        k["recorded"] = True
        if want == "all" or want == "in" and k["incoming"]:
            k["auto"] = True
            self._recorder.start(k["name"] or k["number"] or "מספר חסוי", self._muted)

    def _record_event(self, kind, what, heard=True):
        if kind == "started":
            self._rec_since = time.monotonic()
            self._add_debug("✔ ההקלטה התחילה")
            if not self._call:              # השיחה הסתיימה בינתיים
                self._recorder.stop()
        else:
            self._rec_since = None
            if kind == "failed":
                self._add_debug(f"✗ ההקלטה לא הצליחה ({what})")
                self._tray.set_tip(self._tray.tip, "ההקלטה לא הצליחה.")
            else:
                self._add_debug(f"✔ ההקלטה נשמרה: {os.path.basename(what)}" if heard else "⚠ ההקלטה נשמרה, אבל הצד השני לא נקלט בה")
                self._tray.set_tip(self._tray.tip, "ההקלטה נשמרה. לפתיחה: לחיצה ימנית כאן ← הקלטות שיחות." if heard
                                   else "ההקלטה נשמרה, אבל הצד השני לא נקלט בה.")
        self._show_record()
        if self._call and self._popup.shown:
            self._show_popup()

    def _show_record(self):
        on = self._rec_since is not None
        self._btn_record.configure(
            text=f"⏹ עצור הקלטה  {length(int(time.monotonic() - self._rec_since))}" if on else "⏺ הקלט שיחה",
            fg_color=C_END if on else C_BTN)

    def _popup_mute(self):
        if self._call and self._call["status"] == "Incoming":
            self._ring_muted = not self._ring_muted     # בזמן צלצול: משתיק את הצלצול, ולחיצה שנייה מחזירה
            if self._ring_muted:
                self._ringer.stop()
            else:
                self._ring_now()
            self._show_popup()
        else:
            self._toggle_mute()

    def _toggle_mute(self):
        if self._phone.mode != "windows" or not self._phone.call_status:
            return
        if self._call and self._call.get("parked"):
            self._resume()
            return
        self._set_muted(not self._muted)
        threading.Thread(target=self._phone.mute, args=(self._muted,), daemon=True).start()

    def _set_muted(self, on):
        self._muted = on
        self._btn_mute.configure(
            text="בטל השתקה" if on else "השתק מיקרופון",
            fg_color=C_END if on else C_BTN)
        self._recorder.mute(on)
        if self._call:
            self._show_popup()

    def _command_failed(self, cmd):
        if cmd in ("mute", "unmute") and self._call and self._muted == (cmd == "mute"):
            self._set_muted(cmd != "mute")          # להראות את המצב האמיתי של המיקרופון
        if cmd == "answer":
            self._hold.stop()
            if self._call:
                self._call.pop("music", None)
        if cmd in ("park", "resume", "answer") and self._call:
            self._call.pop("parking", None)
            self._call.pop("returning", None)
        self._add_debug("✗ " + FAILED[cmd])
        if self.state() not in ("normal", "zoomed"):
            self._tray.set_tip(self._tray.tip, FAILED[cmd])

    # ── חלון הגדרות ─────────────────────────────────────────────────
    def _open_options(self):
        if self._options_win and self._options_win.winfo_exists():
            self._show_tab("options")
            return
        w = self._options_win = Frame(self._pages["options"], borderwidth=0, highlightthickness=0, takefocus=0)
        w.pack(fill="both", expand=True, padx=4, pady=6)
        kw = dict(fg_color=C_BTN, hover_color=C_BTN_HOV, font=FONT_LABEL, height=32, corner_radius=6)
        col = w.scroll = ctk.CTkScrollableFrame(w, fg_color=C_PANEL, bg_color=C_PANEL, corner_radius=0)
        col.pack(fill="both", expand=True)
        self._show_tab("options")

        def choice(text, values, value, command, top):
            r = ctk.CTkFrame(col, fg_color="transparent")
            r.pack(fill="x", padx=12, pady=(top, 0))
            ctk.CTkLabel(r, text=text, font=(FONT_HE, 13), text_color=C_TEXT).pack(side="right")
            b = ctk.CTkSegmentedButton(r, values=values, command=command, font=(FONT_HE, 13), height=28,
                                       selected_color=("#9dbdf8", C_ACCENT[1]), selected_hover_color=("#8bb0f5", C_BLUE_HOV[1]), text_color=(C_TEXT[0], "#DCE4EE"), unselected_color=C_BTN, unselected_hover_color=C_BTN_HOV, fg_color=C_BTN)
            b.pack(side="left")
            b.set(value)
            return b

        def title(text, top):
            ctk.CTkLabel(col, text=text, font=(FONT_HE, 15, "bold"), text_color=C_TEXT).pack(anchor="e", padx=12, pady=(top, 4))

        def note(text=""):
            lbl = ctk.CTkLabel(col, text=f"\u202b{text}\u202c" if text else "", font=FONT_LABEL, text_color=C_SUBTEXT, wraplength=320, justify="right")
            lbl.pack(anchor="e", padx=12)
            return lbl

        w.theme = choice("מראה", [*THEMES], next((k for k, v in THEMES.items() if v == self._settings["theme"]), "כהה"), self._choose_theme, 14)
        w.view = choice("תצוגה", [*VIEWS], next(k for k, v in VIEWS.items() if v == bool(self._settings["big"])), self._choose_view, 8)

        title("צלצול", 8)
        w.ring = StringVar(value=self._settings["ring_name"])
        w.menu = ctk.CTkOptionMenu(col, variable=w.ring, values=[*ringer.builtin(), FROM_FILE], command=self._choose_ring,
                                   font=(FONT_HE, 13), dropdown_font=(FONT_HE, 12), fg_color=C_CARD, button_color=C_BTN,
                                   button_hover_color=C_BTN_HOV, text_color=(C_TEXT[0], "#DCE4EE"), height=34, anchor="e", dynamic_resizing=False)
        w.menu.pack(fill="x", padx=12, pady=4)
        row = ctk.CTkFrame(col, fg_color="transparent")
        row.pack(fill="x", padx=8, pady=2)
        Button(row, text="▶ השמע", command=self._ringer.try_ring, **kw).pack(side="right", expand=True, fill="x", padx=4)
        Button(row, text="■ עצור", command=self._stop_trying, **kw).pack(side="right", expand=True, fill="x", padx=4)
        w.ring_note = note("הצליל נשמר בתוך התוכנה, גם אם תמחק את הקובץ מהמחשב.")

        title("הקראת שם המתקשר", 8)
        w.announce = StringVar(value=self._settings["announce"])
        for value, text in ANNOUNCE:
            r = ctk.CTkFrame(col, fg_color="transparent")
            r.pack(fill="x", padx=12, pady=1)
            ctk.CTkRadioButton(r, text="", variable=w.announce, value=value, command=self._choose_announce,
                               width=24, fg_color=C_ACCENT).pack(side="right")
            lbl = ctk.CTkLabel(r, text=text, font=(FONT_HE, 13), text_color=C_TEXT)
            lbl.pack(side="right", padx=6)
            lbl.bind("<Button-1>", lambda e, v=value: (w.announce.set(v), self._choose_announce()))
        Button(col, text="נסה הקראה", command=self._try_speech, **kw).pack(fill="x", padx=12, pady=(8, 2))
        w.say_note = note()

        title("מענה עם מוזיקה בהמתנה", 14)
        r = ctk.CTkFrame(col, fg_color="transparent")
        r.pack(fill="x", padx=12, pady=2)
        w.hold = ctk.CTkCheckBox(r, text="", width=24, fg_color=C_ACCENT, command=self._choose_hold)
        w.hold.pack(side="right")
        if self._settings["hold"]:
            w.hold.select()
        lbl = ctk.CTkLabel(r, text="להפעיל", font=(FONT_HE, 13), text_color=C_TEXT)
        lbl.pack(side="right", padx=6)
        lbl.bind("<Button-1>", lambda e: w.hold.toggle())
        w.hold_note = note(" ")
        w.hold_row = ctk.CTkFrame(col, fg_color="transparent", height=1)
        w.hold_row.pack(fill="x")
        self._show_hold()
        self._look_for_cable()

        w.web = Button(col, text="חיוג מאתרים: הוספה לדפדפן", command=self._open_web, **kw)
        w.web.pack(fill="x", padx=12, pady=(10, 2))

        title("מענה לשיחה במקש", 14)
        r = ctk.CTkFrame(col, fg_color="transparent")
        r.pack(fill="x", padx=12, pady=(0, 2))
        ctk.CTkLabel(r, text="המקש שעונה", font=(FONT_HE, 13), text_color=C_TEXT).pack(side="right")
        w.key = Button(r, text="", command=self._pick_key, width=170, **{**kw, "font": (FONT_HE, 13)})
        w.key.pack(side="left")
        w.no_key = Button(r, text="בטל", command=lambda: self._set_answer_key(None), width=52, **kw)
        w.no_key.pack(side="left", padx=6)
        w.key_note = note(" ")
        self._show_key()

        title("הקלטה אוטומטית", 14)
        w.record = choice("להקליט כל שיחה", [*RECORD_ALL], next(k for k, v in RECORD_ALL.items() if v == bool(self._settings["record_all"])), self._choose_record, 0)
        note("אפשר לקבוע אחרת לקבוצה או לאיש קשר מסוים.")

        title("הקשות בזמן שיחה", 10)
        w.keys = choice("קצב השליחה", [*KEY_GAPS][::-1], self._settings["key_speed"] if self._settings["key_speed"] in KEY_GAPS else "רגיל",
                        self._choose_keys, 0)
        w.keep = choice("אחרי ניתוק", [*KEEP_KEYS][::-1], "להשאיר" if self._settings["keep_keys"] else "להסיר", self._choose_keep, 6)

        title("בדיקת תקלות", 14)
        r = ctk.CTkFrame(col, fg_color="transparent")
        r.pack(fill="x", padx=12, pady=2)
        w.tech = ctk.CTkCheckBox(r, text="", width=24, fg_color=C_ACCENT, command=self._choose_tech)
        w.tech.pack(side="right")
        if self._settings["show_tech"]:
            w.tech.select()
        lbl = ctk.CTkLabel(r, text="להציג פרטים טכניים בתחתית החלון", font=(FONT_HE, 13), text_color=C_TEXT)
        lbl.pack(side="right", padx=6)
        lbl.bind("<Button-1>", lambda e: w.tech.toggle())
        Button(col, text="שמור יומן לבדיקה", command=self._save_log, **kw).pack(fill="x", padx=12, pady=(6, 2))

        title("עדכונים", 14)
        feed = updater.HAVE_FEED or not getattr(sys, "frozen", False)      # בקול-פקס עוד אין מאיפה לעדכן, ולכן הכפתורים מוסתרים
        if feed:
            Button(col, text="בדוק אם יש עדכון", command=self._check_by_hand, **kw).pack(fill="x", padx=12, pady=(2, 2))
        w.update_note = note(f"הגרסה שלך: {updater.short(setup_bridge.VERSION)}")
        Button(col, text="מה חדש בגרסה הזאת", command=self._show_news, **kw).pack(fill="x", padx=12, pady=(4, 2))
        if feed:
            Button(col, text="חזרה לגרסה קודמת", command=self._open_versions, **kw).pack(fill="x", padx=12, pady=(4, 2))
        w.versions_note = note("")

    def _close_options(self):
        if self._options_win and self._options_win.winfo_exists():
            self._stop_trying()
            self._options_win.destroy()
        if self._tab == "options":
            self._show_tab("dial")

    def _check_by_hand(self):
        w = self._options_win

        def tell(text, color):
            if w.winfo_exists():
                w.update_note.configure(text=f"\u202b{text}\u202c", text_color=color)
        tell("בודק…", C_SUBTEXT)
        self._check_now(tell)

    def _stop_trying(self):
        if not self._ring_flash:        # לא לעצור צלצול של שיחה אמיתית
            self._ringer.stop()

    def _choose_ring(self, name):
        w = self._options_win
        path = ringer.builtin().get(name)
        if name == FROM_FILE:
            path = filedialog.askopenfilename(
                parent=w, title="בחר צליל", filetypes=[("קובצי שמע", "*.mp3 *.wav *.m4a *.wma *.aac *.flac"), ("הכול", "*.*")])
            name = os.path.splitext(os.path.basename(path))[0] if path else ""
        w.ring.set(self._settings["ring_name"])
        if not path:
            return
        self._stop_trying()
        w.ring_note.configure(text="שומר את הצליל…", text_color=C_SUBTEXT)

        def done(ok):
            if ok:
                self._settings["ring_name"] = name
                self._save_settings()
            if w.winfo_exists():
                w.ring.set(self._settings["ring_name"])
                w.ring_note.configure(
                    text="\u202b✔ נשמר בתוך התוכנה, ויישאר גם אם תמחק את הקובץ מהמחשב.\u202c" if ok else
                    "\u202bלא הצלחתי לקרוא את הקובץ הזה. הצלצול הקודם נשאר.\u202c", text_color=C_GREEN if ok else C_RED)
                if ok and not self._ring_flash:
                    self._ringer.try_ring()
        self._ringer.choose(path, done)

    # ── מוזיקת המתנה ──
    def _look_for_cable(self, first=False, more=4):
        def work():
            if first and not self._hold.proc:
                holdmusic.restore()
            if first and not self._settings["hold"]:
                return                      # כבוי: לא מפעילים שום דבר נוסף
            found = holdmusic.has_cable()
            self._eq.put(("do", lambda: self._cable_found(found)))
            if first and not found and more:        # כשהמחשב נדלק, הקול של Windows עולה לפעמים אחרינו
                self._eq.put(("do", lambda: self.after(30000, lambda: self._look_for_cable(True, more - 1))))
        threading.Thread(target=work, daemon=True).start()

    def _cable_found(self, found):
        self._cable = found
        if not self._cable_busy:
            self._show_hold()
        if self._call:
            self._show_second()
            self._show_popup()

    def _show_hold(self, text="", color=C_SUBTEXT):
        """מה שרואים בהגדרות, לפי המצב: כבוי, מחכה להתקנה, או פועל."""
        w = self._options_win
        if not w or not w.winfo_exists() or not hasattr(w, "hold_row"):
            return
        on = self._settings["hold"]
        (w.hold.select if on else w.hold.deselect)()
        w.hold_note.configure(text_color=color, text=rtl(text or (
            "בזמן צלצול יופיע גם הכפתור \"בהמתנה\": השיחה נענית, והמתקשר שומע מוזיקה ולא אותך, עד שתלחץ \"חזור לשיחה\". "
            "בפעם הראשונה צריך להתקין רכיב קול קטן." if not on else
            "✔ מוכן. הכפתור \"בהמתנה\" יופיע בכל צלצול." if self._cable else
            "רכיב הקול עוד לא פועל, ולכן הכפתור לא מופיע. אם כבר התקנת אותו, הפעל מחדש את המחשב."), 320, 11))
        for c in w.hold_row.winfo_children():
            c.destroy()
        if not on:
            w.hold_row.configure(height=1)
            return
        kw = dict(fg_color=C_BTN, hover_color=C_BTN_HOV, font=FONT_LABEL, height=32, corner_radius=6)
        if not self._cable:
            w.hold_get = Button(w.hold_row, text="התקן את הרכיב", command=self._ask_cable, state="disabled" if self._cable_busy else "normal", **{**kw, "fg_color": C_ACCENT, "hover_color": C_BLUE_HOV})
            w.hold_get.pack(fill="x", padx=12, pady=(6, 2))
            return
        w.tune = StringVar(value=self._settings["hold_name"])
        ctk.CTkOptionMenu(w.hold_row, variable=w.tune, values=[*holdmusic.TUNES, FROM_FILE], command=self._choose_tune,
                          font=(FONT_HE, 13), dropdown_font=(FONT_HE, 12), fg_color=C_CARD, button_color=C_BTN, button_hover_color=C_BTN_HOV,
                          text_color=(C_TEXT[0], "#DCE4EE"), height=34, anchor="e", dynamic_resizing=False).pack(fill="x", padx=12, pady=4)
        row = ctk.CTkFrame(w.hold_row, fg_color="transparent")
        row.pack(fill="x", padx=8, pady=2)
        Button(row, text="▶ השמע", command=self._try_tune, **kw).pack(side="right", expand=True, fill="x", padx=4)
        Button(row, text="■ עצור", command=self._stop_trying, **kw).pack(side="right", expand=True, fill="x", padx=4)

    def _choose_hold(self):
        on = bool(self._options_win.hold.get())
        self._settings["hold"] = on
        self._save_settings()
        self._show_hold()
        if self._call:
            self._show_second()
            self._show_popup()
        if on and not self._cable:
            self._ask_cable()

    def _ask_cable(self):
        self._box("מוזיקה בהמתנה", "צריך להתקין רכיב קול, פעם אחת",
                  "כדי שהמתקשר ישמע מוזיקה, צריך מיקרופון מדומה בשם VB-CABLE, של חברת VB-Audio.\n"
                  "- לחץ על הכפתור הירוק. הרכיב, בגודל מגה אחד, יורד מהאתר של החברה.\n"
                  "- אשר ל-Windows להתקין אותו.\n"
                  "- בחלון שייפתח לחץ על Install Driver.\n"
                  "- בסוף הפעל מחדש את המחשב.",
                  "הרכיב חינם לשימוש, והיוצר מבקש תרומה ממי שמוצא אותו מועיל. כדי להסיר אותו: הגדרות Windows, אפליקציות.",
                  ("הורד והתקן", self._get_cable), "לא עכשיו", now=True)

    def _get_cable(self):
        if self._cable_busy:
            return
        self._cable_busy = True
        self._show_hold("מוריד את הרכיב…")

        def work():
            try:
                exe = holdmusic.fetch()
            except Exception as exc:
                log.warning("cable download: %s: %s", type(exc).__name__, exc)
                self._eq.put(("do", lambda: self._cable_done("download")))
                return
            self._eq.put(("do", lambda: self._show_hold("עכשיו אשר את ההתקנה בחלון של Windows, ולחץ Install Driver.")))
            try:
                out = "ok" if holdmusic.run_setup(exe) else "refused"
            except OSError as exc:
                log.warning("cable setup: %s", exc)
                out = "setup"
            found = out == "ok" and holdmusic.has_cable()
            self._eq.put(("do", lambda: self._cable_done("works" if found else out)))
        threading.Thread(target=work, daemon=True).start()

    def _cable_done(self, how):
        self._cable_busy = False
        if how == "download":
            self._show_hold("ההורדה לא הצליחה. אולי אין אינטרנט, או שהאתר חסום.", C_RED)
            self._box("מוזיקה בהמתנה", "ההורדה לא הצליחה", "אולי אין אינטרנט, או שהאתר של הרכיב חסום.\nאפשר גם להוריד ולהתקין אותו לבד מהאתר, ואז להפעיל מחדש את המחשב.",
                      action=("פתח את האתר", holdmusic.open_site), close="סגור", now=True)
        elif how == "refused":
            self._show_hold("ההתקנה לא אושרה, ולכן לא הותקן כלום. אפשר לנסות שוב.", C_AMBER)
        elif how == "setup":
            self._show_hold("Windows לא פתח את ההתקנה. אפשר לנסות שוב.", C_RED)
        else:
            self._cable = how == "works"
            self._show_hold()
            self._box("מוזיקה בהמתנה", "נשאר להפעיל מחדש את המחשב", "אם לחצת על Install Driver וקיבלת הודעה שההתקנה הצליחה, הפעל מחדש את המחשב.\n"
                      "אחר כך הכפתור \"בהמתנה\" יופיע בכל צלצול, ובהגדרות תוכל לבחור מנגינה.", now=True)

    def _try_tune(self):
        if self._ring_flash:
            return

        def work():
            self._hold.prepare(self._settings["hold_name"])
            self._eq.put(("do", lambda: self._ring_flash or self._ringer.play(self._hold.path)))
        threading.Thread(target=work, daemon=True).start()

    def _choose_tune(self, name):
        w, path = self._options_win, ""
        if name == FROM_FILE:
            path = filedialog.askopenfilename(
                parent=w, title="בחר מנגינה להמתנה", filetypes=[("קובצי שמע", "*.mp3 *.wav *.m4a *.wma *.aac *.flac"), ("הכול", "*.*")])
            name = os.path.splitext(os.path.basename(path))[0] if path else ""
        w.tune.set(self._settings["hold_name"])
        if not name:
            return
        self._stop_trying()
        self._show_hold("שומר את המנגינה…")

        def done(ok):
            if ok:
                self._settings["hold_name"] = name
                self._save_settings()
            self._show_hold("✔ המנגינה נשמרה בתוך התוכנה. ממנגינה ארוכה נשמרות שלוש דקות, והיא חוזרת על עצמה." if ok else
                            "לא הצלחתי לקרוא את הקובץ הזה. המנגינה הקודמת נשארה.", C_GREEN if ok else C_RED)
            if ok and w.winfo_exists():
                self._try_tune()
        self._hold.choose(name, path, lambda ok: self._eq.put(("do", lambda: done(ok))))

    # ── מקש המענה ──
    def _show_key(self, note=""):
        w, key = self._options_win, self._answer_key()
        w.unbind("<KeyPress>")
        w.key.configure(text=f"\u202a{hotkey.name(key)}\u202c" if key else "ללא, לחץ לבחירה", fg_color=C_BTN)
        note = note or ("בזמן צלצול גם הקלדה רגילה במקש הזה תענה לשיחה." if key and hotkey.typing(key) else
                        "עונה מכל מקום במחשב, ורק כשהטלפון מצלצל." if key else "אפשר לבחור כל מקש, למשל F9.")
        w.key_note.configure(text=f"\u202b{note}\u202c")

    def _pick_key(self):
        w = self._options_win
        w.key.configure(text="לחץ עכשיו על המקש…", fg_color=C_HELD)
        w.key_note.configure(text="\u202bאפשר גם צירוף, למשל Ctrl עם מקש. Esc לביטול.\u202c")
        w.focus_force()
        w.bind("<KeyPress>", self._key_picked)

    def _key_picked(self, event):
        if event.keycode in hotkey.MODIFIERS:           # מחכים למקש שיבוא אחרי Ctrl, Alt או Shift
            return "break"
        key = (event.state & 4 and hotkey.CTRL) | (event.state & 0x20000 and hotkey.ALT) | (event.state & 1 and hotkey.SHIFT), event.keycode
        if event.keycode == hotkey.ESC:
            self._show_key()
        elif not hotkey.valid(key) or not hotkey.free(key):
            self._show_key("המקש הזה תפוס על ידי תוכנה אחרת. בחר מקש אחר.")
        else:
            self._set_answer_key(key)
        return "break"

    def _set_answer_key(self, key):
        self._settings["answer_key"] = list(key) if key else None
        self._save_settings()
        self._popup.key = self._answer_key()
        self._show_key()

    def _choose_theme(self, name):
        self._settings["theme"] = THEMES[name]
        self._save_settings()
        _use_theme(self._settings["theme"])
        self._style_lists()
        self._calls_view.recolor()
        if self._call and self._popup.shown:
            self._show_popup()

    def _choose_keys(self, name):
        self._settings["key_speed"] = name
        self._save_settings()
        self._phone.key_gap = KEY_GAPS[name]

    def _choose_record(self, name):
        self._settings["record_all"] = RECORD_ALL[name]
        self._save_settings()

    def _choose_keep(self, name):
        self._settings["keep_keys"] = KEEP_KEYS[name]
        self._save_settings()

    def _choose_tech(self):
        self._settings["show_tech"] = bool(self._options_win.tech.get())
        self._save_settings()
        self._show_tech()

    def _choose_announce(self):
        self._settings["announce"] = self._options_win.announce.get()
        self._save_settings()

    def _try_speech(self):
        w = self._options_win
        if self._ring_flash:
            return
        w.say_note.configure(text="")

        def failed():
            if w.winfo_exists():
                w.say_note.configure(text_color=C_RED, text="ב-Windows הזה אין קול עברי. אפשר להוסיף אותו בהגדרות Windows: "
                                     "זמן ושפה ← דיבור ← הוספת קולות ← עברית. עד אז התוכנה תצלצל כרגיל.")
        self._ringer.try_speech("שיחה נכנסת מסבא", failed)

    def _open_sound(self):
        # לשונית "תקשורת"/"השמעה" בחלון הקול הישן, שם בוחרים ברירת מחדל לתקשורת
        subprocess.Popen(["control.exe", "mmsys.cpl,,0"])

    def _add_debug(self, text: str):
        log.info("ui: %s", text)
        ts = datetime.now().strftime("%H:%M:%S")
        self._debug_box.insert("end", f"\u202b{ts}  {text}\u202c\n", "rtl")
        self._debug_box.see("end")
        # שורה אחת קצרה למשתמש, רק כשיש מה לומר לו; פרטים בסוגריים נשארים ללוח הטכני
        if re.match(r"[✔✗⚠]\s+[א-ת]|קורא|רגע|אפשר|מתקין", text):
            self._notice.configure(text=rtl(re.sub(r"^[✔✗⚠]\s+| [(][^()]*[)]$", "", text), WIDTH - 45, 11),
                                   text_color=C_AMBER if text[0] in "✗⚠" else C_SUBTEXT)
            if self._notice_job:
                self.after_cancel(self._notice_job)
            self._notice_job = self.after(8000, lambda: self._notice.configure(text=""))

    # ── צלצול מהבהב ─────────────────────────────────────────────────
    def _start_ring(self):
        self._ring_flash = True
        self._ring_muted = False
        # לפעמים המספר מגיע רגע אחרי תחילת הצלצול. בלי מספר מחכים לו קצת, כדי להקריא את השם הנכון
        if self._call["number"] or self._settings["announce"] == "off":
            self._ring_now()
        else:
            self.after(900, lambda: self._ring_flash and not self._ring_muted and self._ringer.text != self._announcement()
                       and self._ring_now())
        self._flash()

    def _ring_now(self):
        self._ringer.start(self._announcement(), self._book.wanted(self._call["number"], "ring"))

    def _announcement(self):
        k = self._call
        if k["name"]:
            return "שיחה נכנסת מ" + ("" if "א" <= k["name"][0] <= "ת" else "-") + k["name"]
        return "שיחה נכנסת ממספר " + ("לא מוכר" if k["number"] else "חסוי")

    def _flash(self):
        if not self._ring_flash:
            return
        cur = self._lbl_call_state.cget("fg_color")
        nxt = C_FLASH if cur != C_FLASH else C_PANEL
        self._lbl_call_state.configure(fg_color=nxt)
        self._ring_job = self.after(500, self._flash)

    def _stop_ring(self):
        if self._ring_flash:
            self._ringer.stop()
            self._ringer.text = ""
        self._ring_flash = False
        if self._ring_job:
            self.after_cancel(self._ring_job)
            self._ring_job = None
        self._lbl_call_state.configure(fg_color="transparent")

    # ══════════════════════════════════════ תור אירועים ══════════════

    def _poll_events(self):
        try:
            while True:
                event, data = self._eq.get_nowait()
                try:
                    self._handle(event, data)
                except Exception:           # תקלה באירוע אחד לא עוצרת את התוכנה
                    log.exception("event %s", event)
        except queue.Empty:
            pass
        finally:
            self.after(25 if self._call else 80, self._poll_events)       # בזמן שיחה מגיבים מהר יותר

    def report_callback_exception(self, kind, value, tb):
        log.error("window", exc_info=(kind, value, tb))

    def _handle(self, event, data):
        if event == "web":
            if data[0] == "dial":
                self._from_web(data[1])
            elif self._web_win and self._web_win.winfo_exists():
                self._web_win.state_line.configure(text="\u202b✔ התוסף מחובר. אפשר לסגור את החלון.\u202c", text_color=C_GREEN)

        elif event == "scan_done":
            same, self._devices = self._dev_rows and self._devices == data, data or []
            self._auto_later(300)
            if not same:
                self._fill_devices("לא נמצא טלפון עם דיבורית.\nצמד אותו בהגדרות הבלוטוס של Windows.")
            if self._installed or not self._setup_done:
                self._btn_scan.configure(state="normal", text="⟳ סרוק")

        elif event == "need_setup":
            if not self._setup_done:
                self._setup_done = True
                self._first_setup()

        elif event == "registered":
            self._setup_finished(data)

        elif event == "scan_failed":
            if self._setup_done and not self._installed:
                return
            self._btn_scan.configure(state="normal", text="⟳ סרוק")
            if setup_bridge.MISSING in str(data):
                log.error("scan: %s", data)
                self._tell_old_windows(missing=True)
            elif not self._quiet_scan:
                self._add_debug(f"✗ הסריקה נכשלה: {data}")
            if self._settings["phones"]:
                self._rescan_later()

        elif event == "bridge_failed":
            if self._auto_now:
                self._auto_failed(data)
            else:
                self._show_failure(data)

        elif event == "popup":
            if data.startswith("key"):
                if self._adding or self._phone.call_status in ("Talking", "Dialing"):
                    self._key_press(data[3:])
            elif data.startswith(("char", "pick")):         # חיפוש לפי שם, רק בזמן שמכינים שיחה נוספת
                if self._adding:
                    self._add_key(data[4:]) if data.startswith("char") else self._put_number(data[4:])
            else:
                {"answer": self._answer, "park": self._park, "hangup": self._popup_hangup, "mute": self._popup_mute, "rec": self._toggle_record,
                 "dial": self._dial, "add": self._start_adding, "noadd": self._stop_adding, "back": self._key_back, "paste": self._paste_number, "copy": self._copy_number,
                 "answerkey": self._answer_by_key}[data]()

        elif event == "fax":
            self._fax.event(data)

        elif event == "record":
            self._record_event(*data)

        elif event == "do":
            data()

        elif event == "tray":
            self._tray_event(data)

        elif event == "phonebook":
            mac, raw = data
            n = self._book.import_phone(mac, raw, self._phone_name(mac))
            self._add_debug(f"✔ התקבלו {n} אנשי קשר מהטלפון" if n else "⚠ הטלפון ענה, אבל בלי אנשי קשר")
            self._refresh_contacts()
            self._refresh_calls()
            if mac == self._phone.mac:
                self._read_done("phonebook")

        elif event == "calls":
            # הסדר שבו הטלפון שלח, בלי מספרים ושמות: סוג השיחה והזמן
            log.info("calls as sent: %s", " ".join(f"{c['kind'][:1] or '?'}{c['time']}" for c in parse_vcards(data[1])[:60]))
            log.info("calls outline: %s", outline(data[1]))
            n = self._book.import_calls(*data)
            self._add_debug(f"✔ התקבלו {n} שיחות אחרונות")
            self._refresh_calls()
            if data[0] == self._phone.mac:
                self._read_done("calls")

        elif event == "transfer_failed":
            self._transfer_failed(data)

        elif event == "attempt":
            self._try_text = data
            if not self._auto_now:
                self._add_debug(f"{data}…")

        elif event == "dialed":
            self._dial_answered()

        elif event == "parked":
            self._parked(data)

        elif event == "hold":
            self._hold_event(data)

        elif event == "soundcheck":
            if data == "Heard":
                self._calls_work()
            elif self._call and self._call.get("parked"):
                return                      # בהמתנה לא אמור להישמע קול
            text, color = {
                "Heard": ("🔊 יש קול במחשב", C_GREEN),
                "NotOnSpeaker": ("⚠ הקול הגיע מהטלפון אבל לא לרמקול. בדוק איזה רמקול נבחר ב-Windows", C_AMBER),
            }.get(data, ("⚠ עדיין לא נשמע קול מהטלפון", C_AMBER))
            self._lbl_audio_status.configure(text=text, text_color=color)
            self._add_debug(text)

        elif event == "link":
            state, name = data
            lost = state == "lost"
            self._lbl_status.configure(
                text="● החיבור נותק, מתחבר שוב…" if lost else f"\u202b● מחובר: {name}",
                text_color=C_AMBER if lost else C_GREEN)
            if self._lost_job:
                self.after_cancel(self._lost_job)
                self._lost_job = None
            if lost and self._call:
                self._show_call({"status": "Ended"})       # בלי קשר לטלפון אין מה להציג
            if lost:
                self._lost_job = self.after(LOST_WAIT, self._lost_too_long)
            self._add_debug("⚠ הטלפון התנתק, מנסה שוב" if lost else "✔ הטלפון חזר")

        elif event == "switched_once":
            if self._other and self._other["state"] == "held":
                self._add_debug("⚠ כדי לחזור לשיחה שבהמתנה, נתק את השיחה הנוכחית. היא תחזור לבד.")

        elif event == "sound_lost":
            if self._phone.connected and self._call and not self._stuck:
                self._stuck = True              # מתנתקים מהטלפון רק כשהשיחה תסתיים
                self._add_debug("⚠ הקול לא עובר למחשב. אפשר לנתק ולחייג מהטלפון עצמו.")
                self._alert(messagebox.showwarning, "הקול לא עובר למחשב",
                            "הקול נתקע. נתק את השיחה, והתוכנה תתנתק מהטלפון. אחר כך אפשר לדבר בטלפון עצמו.\n\n"
                            "קודם כדאי לבדוק שהטלפון משמיע שיחה באוזניית בלוטוס. אם גם שם אין קול, התקלה בטלפון.\n\n"
                            "אם באוזנייה יש קול:\n1. לסגור את קול-פקס.\n"
                            "2. לכבות את הטלפון.\n"
                            "3. להפעיל מחדש את המחשב (התחל ← הפעלה מחדש).\n"
                            "4. להדליק את הטלפון, ורק אז לפתוח את קול-פקס.")

        elif event == "repairing":
            if self._call:
                self._show_call({"status": "Ended"})
            self._lbl_status.configure(text="● מרענן את החיבור לטלפון…", text_color=C_AMBER)
            self._add_debug("⚠ השיחה לא עברה למחשב. מרענן את החיבור לטלפון")

        elif event == "repaired":
            self._lbl_status.configure(text=f"\u202b● מחובר: {data}", text_color=C_GREEN)
            self._add_debug("✔ החיבור לטלפון חודש")
            if self._todo:
                self._sent = False
                self._read_later(1500)

        elif event == "progress":
            self._lbl_status.configure(text=f"● {data}", text_color=C_AMBER)

        elif event == "dial_only_failed":
            self._show_failure(data)

        elif event == "connected":
            self._end_attempt()
            self._close_fail()
            self._add_debug(f"✔ מחובר: {data}")
            self._lbl_status.configure(
                text=f"\u202b● מחובר: {data}", text_color=C_GREEN)
            self._lbl_call_state.configure(
                text="מחובר — ממתין לשיחה", text_color=C_SUBTEXT)
            self._tray.set_tip(f"{APP_TITLE}: {data}")
            self._on_connected()

        elif event == "disconnected":
            if self._call:                  # החיבור נפל באמצע שיחה: לעצור גם את ההקלטה ולשמור את השיחה
                self._show_call({"status": "Ended"})
            if self._lost_job:
                self.after_cancel(self._lost_job)
                self._lost_job = None
            self._lbl_status.configure(text="● מנותק", text_color=C_RED)
            self._lbl_call_state.configure(text="מנותק", text_color=C_SUBTEXT)
            self._lbl_caller.configure(text="—")
            self._stop_reading()
            self._tray.set_tip(APP_TITLE)
            self._mark_devices()
            target, self._next = self._next, None
            if target:
                self._connect(target)
            elif self._auto:
                self._auto_later()

        elif event == "call":
            self._show_call(data)

        elif event == "debug":
            if not self._auto_now:
                self._add_debug(str(data))

        elif event == "error":
            self._add_debug(f"✗ שגיאה: {data}")
            self._alert(messagebox.showerror, "שגיאה", str(data))

        elif event == "failed":
            self._command_failed(data)

        elif event == "waiting":
            self._second_call(data)

    def _moved(self, k, c):
        """האם זו שיחה אחרת, ולא עדכון של אותה שיחה."""
        a, b = norm(k["number"]), norm(c.get("number", ""))
        return c.get("id") != k["id"] and a != b and bool(a and b or self._other or self._held)

    def _switch_call(self, c):
        """עברו לשיחה אחרת. הקודמת נשמרת בצד אם היא בהמתנה, ואחרת היא הסתיימה."""
        if self._call.pop("parked", None) == "music":
            self._hold.resume()             # בשיחה השנייה מדברים כרגיל
        self._phone.clear_keys()
        held, number = self._held, norm(c.get("number", ""))
        back = held if held and (held["id"] == c.get("id") or norm(held["number"]) == number != "") else None       # אחרי חיבור מחדש ה-id חדש
        if self._adding:                # עברו לשיחה אחרת באמצע הקשת מספר
            self._adding = False
            self._set_quiet(self._kept)
        kept, self._kept = self._kept, ""
        text = self._dial_buf.get()
        dialing = bool(number) and norm(text) == number         # המספר של השיחה החדשה נשאר עד שיענו
        if self._other and self._other["state"] in ("held", "joined"):
            self._call["typed"] = kept if dialing else text
            if self._recorder.active and self._call.get("auto"):
                self._call.pop("recorded", None)        # תמשיך כשיחזרו לשיחה הזאת
            self._recorder.stop()
            self._held, self._call = self._call, back
        else:
            self._end_call()
            self._held, self._call = None if back else held, back
        self._set_quiet(text if dialing else back["typed"] if back else "")
        if back:
            self._line_keys = back["typed"]
        self._show_adding()
        self._set_muted(c.get("muted") == "True")

    def _end_call(self):
        self._fax.call(None)
        dialed, self._dialed = norm(self._dialed[0]), ("", 0.0)
        self._stop_ring()
        self._hold.stop()
        self._recorder.stop()
        self._lbl_call_state.configure(text="ממתין לשיחה", text_color=C_SUBTEXT)
        self._lbl_caller.configure(text="—")
        self._lbl_audio_status.configure(text="")
        self._muted = False
        self._btn_mute.configure(text="השתק מיקרופון", fg_color=C_BTN)
        self._popup.hide()
        adding, self._adding, self._kept = self._adding, False, ""
        if self._call:
            k, text = self._call, self._dial_buf.get()
            self._call = None               # קודם מסיימים, ורק אחר כך רושמים
            talked = k["talked"] or not k["incoming"]
            if adding:                      # השיחה נגמרה באמצע הקשת מספר: הוא נשאר, ואפשר לחייג אליו
                self._show_adding()
            elif norm(text) in (norm(k["number"]), dialed) or talked and not self._settings["keep_keys"]:
                self._dial_buf.set("")
            elif talked:                    # נשאר להופיע, עד ההקשה הבאה. מספר שהוקלד בזמן צלצול נשאר תמיד
                self._stale = text
            self._call_done(k)

    def _show_call(self, c):
        status, number = c["status"], c.get("number", "")
        if status == "Ended":
            held, self._other, self._held, self._answered = self._held, None, None, None
            if held:
                self._call_done(held)
            self._end_call()
            self._show_second()
            if self._stuck:
                self._stuck = False
                self._disconnect()
            return
        if self._call and self._moved(self._call, c):
            self._switch_call(c)
        if status != "Incoming":
            self._stop_ring()
        text, color = {
            "Incoming": ("📞 שיחה נכנסת", C_AMBER),
            "Dialing": ("מחייג…", C_ACCENT),
            "Talking": ("● שיחה פעילה", C_GREEN),
            "Held": ("בהמתנה", C_AMBER)}.get(status, (status, C_TEXT))
        if not self._call:
            came = "Incoming" in (status, c.get("direction")) or self._answered == norm(number)     # Windows לא תמיד אומר את הכיוון
            self._answered = None
            self._call = {"start": time.strftime("%Y%m%dT%H%M%S"), "incoming": came, "talked": False,
                          "mac": self._phone.mac, "number": "", "id": c.get("id"), "typed": ""}
            self._calls_seen += 1
            if self._tab != "options":
                self._show_tab("dial")
        k = self._call
        k.update(status=status, text=text, number=number or k.get("number", ""), talked=k["talked"] or status == "Talking")
        k["id"] = c.get("id") or k["id"]
        k["name"] = self._book.find(k["number"], self._phone.mac)
        if k.get("parked"):
            if status == "Held":
                k["was_held"] = True
            elif status == "Talking" and k["parked"] != "music" and k.get("was_held") and "returning" not in k:         # חזרו לשיחה מהטלפון עצמו
                k["parked"] = None
                self._set_muted(False)
                threading.Thread(target=self._phone.mute, args=(False,), daemon=True).start()
            if k["parked"]:
                k["text"], color = self._talk_text(k), C_AMBER
        if status == "Talking":
            if "since" not in k:            # ענו: במקום המספר שחויג מופיע מה שמקישים
                self._set_quiet(k["typed"])
            k.setdefault("since", time.monotonic())
            self._next_tick(k)
        self._show_second()
        self._lbl_call_state.configure(text_color=color)
        self._show_state(k)
        self._lbl_audio_status.configure(
            text={"LocalDevice": "🔊 הקול במחשב", "RemoteDevice": "📱 הקול בטלפון"}
            .get(c.get("audio"), ""), text_color=C_SUBTEXT)
        if status == "Incoming" and not self._ring_flash:
            self._start_ring()
        elif status == "Incoming" and not self._ring_muted and self._ringer.text \
                and (self._ringer.ring != self._book.wanted(k["number"], "ring")
                     or self._settings["announce"] != "off" and self._ringer.text != self._announcement()):
            self._ring_now()        # השם התברר באמצע הצלצול
        self._fax.call(k["id"] or "?", status, c.get("audio", ""))
        self._show_popup()
        if status == "Talking" and k.pop("music", None):
            self._parked("music")
        self._auto_record(k)

    def _second_call(self, m):
        """שיחה נוספת: מצלצלת (on), בהמתנה (held), מחוברת לוועידה (joined), נעשתה הראשית (taken) או הסתיימה (gone)."""
        state, old = m["state"], self._other
        if state in ("on", "held", "joined"):
            same = old and old["state"] == state
            self._other = {**(old if same else {}), "state": state, "number": m["number"]}
            if state == "joined" and not same:
                self._add_debug("✔ שתי השיחות מחוברות לשיחת ועידה.")
            if state == "on" and (not same or old["number"] != m["number"]):
                self._add_debug(f"⚠ שיחה ממתינה: {self._who(m['number'])}")
        else:
            self._other = None
            if state == "taken" and old and old["state"] == "on":
                self._answered = norm(old["number"])
            if state == "gone" and old:
                if old["state"] == "on":
                    self._book.add_call(self._phone.mac, old["number"], "MISSED", time.strftime("%Y%m%dT%H%M%S"))
                    self._refresh_calls()
                    if "refused" not in old:
                        self._tell_missed(old["number"], self._phone.mac)
                elif self._held:
                    held, self._held = self._held, None
                    self._call_done(held)
        self._show_second()
        if self._call:
            self._show_state(self._call)
            self._show_popup()

    def _show_second(self):
        """הכפתורים בחלון הראשי, לפי מה שהם יעשו עכשיו."""
        self._btn_dial_call.configure(text="📞 שיחה נוספת" if self._can_add() and not self._adding else "📞 חייג")
        if self._other and self._other["state"] == "held":
            who = self._who(self._other["number"])
            self._btn_held.configure(text=f"\u202b{'חזור אל' if self._phone.can_switch else 'בהמתנה:'} {who[:17] + '…' if len(who) > 18 else who}\u202c")
            self._two.grid()
        else:
            self._two.grid_remove()
        state = self._other["state"] if self._other else "Held" if self._call and self._call.get("parked") else self._call["status"] if self._call else ""
        if self._can_park() and not self._other:
            self._btn_dial_call.grid_remove()
            self._btn_park.grid()
        else:
            self._btn_park.grid_remove()
            self._btn_dial_call.grid()
        self._btn_answer.configure(text={"on": "✔ ענה לממתינה", "held": "⇄ החלף שיחה" if self._phone.can_switch else "⇄ כבר הוחלף", "Held": "↩ חזור לשיחה"}.get(state, "✔ ענה"))

    def _who(self, number):
        return self._book.find(number, self._phone.mac) or number or "מספר חסוי"

    def _tell_missed(self, number, mac):
        self._tray.set_tip(self._tray.tip, f"שיחה שלא נענתה: {self._book.find(number, mac) or number or 'מספר חסוי'}")

    def _popup_offers(self):
        """ההצעות לחלונית: (עד ארבע שורות, כמה נמצאו), או None כשאין מה להציג."""
        text = self._dial_buf.get().strip()
        if not self._adding or not text:
            return None
        items = self._find_offers(text)
        return (tuple(items[:4]), len(items)) if items or is_name(text) else None

    def _show_popup(self):
        k, other = self._call, self._other
        text, name, number, second = k["text"], k["name"], k["number"] or "מספר חסוי", ""
        if other and other["state"] == "on":
            text, name, number, second = "שיחה ממתינה", self._who(other["number"]), f"בשיחה עם {name or number}", "answer"
        elif other and other["state"] == "joined":
            name, number = "שיחת ועידה", self._both()
        elif other:
            name, number, second = name or number, f"בהמתנה: {self._who(other['number'])}", "swap" if self._phone.can_switch else ""
        elif k["status"] == "Held" or k.get("parked"):
            second = "back"
            if k.get("parked"):             # שיהיה ברור מה קורה, ומה הכפתור הירוק יעשה
                name, number = name or number, "שומע מוזיקה, לא אותך" if k["parked"] == "music" else "לא שומע אותך"
        if k.get("parked") and not other:
            text = f"בהמתנה  {length(int(time.monotonic() - k['since']))}"
        self._popup.show(text, name, number, "park" if self._can_park() else k["status"] == "Incoming",
                         self._ring_muted if k["status"] == "Incoming" else self._muted,
                         f"● {length(int(time.monotonic() - self._rec_since))}" if self._rec_since else "", second,
                         k["typed"] if k["status"] == "Dialing" else self._dial_buf.get(),
                         "dial" if self._can_add() or self._adding else "", self._adding, self._popup_offers())

    def _talk_tick(self, k):
        """מונה את זמן השיחה, גם בחלון הראשי וגם בחלונית."""
        if k is not self._call:
            return
        if k["status"] == "Talking" or k.get("parked"):
            k["text"] = self._talk_text(k)
            self._show_state(k)
            if self._popup.shown:
                self._show_popup()
            self._show_record()
            self._auto_record(k)
        self._next_tick(k)

    def _show_state(self, k):
        """עם מי מדברים, מצב השיחה, ומה שהוקש לפני שענו."""
        joined = self._other and self._other["state"] == "joined"
        who = "שיחת ועידה" if joined else k["name"] or k["number"] or "מספר חסוי"
        size = next((n for n in (24, 20, 17) if wide(who, n, True) < WIDTH - 50), 15)
        self._lbl_caller.configure(text=who if len(who) < 46 else who[:45] + "…", font=(FONT_HE, size, "bold"))
        keys = f"   הוקש: \u202a{k['typed'][-16:]}\u202c" if k["typed"] and k["status"] == "Dialing" else ""
        self._lbl_call_state.configure(text=f"\u202b{k['text']}   {self._both() if joined else k['number'] if k['name'] else ''}{keys}\u202c")

    def _both(self):
        return " + ".join(self._who(x["number"]) for x in (self._call, self._other))

    def _next_tick(self, k):
        if self._talk_job:
            self.after_cancel(self._talk_job)
        self._talk_job = self.after(1000, self._talk_tick, k)

    def _call_done(self, k):
        mac = k["mac"]
        if mac:
            kind = ("RECEIVED" if k["talked"] else "MISSED") if k["incoming"] else "DIALED"
            secs = int(time.monotonic() - k["since"]) if "since" in k else 0
            self._book.add_call(mac, k["number"], kind, k["start"], secs)
            self._refresh_calls()
            if kind == "MISSED" and "refused" not in k:
                self._tell_missed(k["number"], mac)

    def on_close(self):
        self._stop_ring()
        self._hold.stop(wait=True)      # קודם מחזירים את המיקרופון
        self._recorder.stop(wait=True)
        self._fax.close()
        self._tray.close()
        web.close(self._web)
        self._popup.close()
        self._phone.close()
        self._save_waiting()
        self.destroy()


def _use_theme(theme=None):
    """מראה בהיר או כהה, לפי מה שנשמר בהגדרות."""
    theme = theme or BTPhoneApp._load_settings()["theme"]
    ctk.set_appearance_mode("light" if theme == "light" else "dark")
    popup.set_light(theme == "light")


def _wizard(title, height):
    """חלון ההתקנה וההסרה: אייקון, שם ויוצר למעלה, ומתחת מה שמוסיפים."""
    _use_theme()
    root = ctk.CTk()
    root.title(title)
    root.geometry(f"460x{height}")
    root.resizable(False, False)
    root.configure(fg_color=C_PANEL)
    root.iconbitmap(ICON_PATH)
    root.pic = ctk.CTkImage(Image.open(os.path.join(os.path.dirname(ICON_PATH), "logo.png")), size=(84, 84))
    ctk.CTkLabel(root, text="", image=root.pic).pack(pady=(22, 6))
    ctk.CTkLabel(root, text=APP_TITLE, font=(FONT_HE, 26, "bold"), text_color=C_TEXT).pack()
    ctk.CTkLabel(root, text=install.CREDIT, font=(FONT_HE, 13, "bold"), text_color=C_ACCENT).pack()
    root.info = ctk.CTkLabel(root, text="", font=(FONT_HE, 13), text_color=C_TEXT, wraplength=400, justify="right")
    root.info.pack(padx=24, pady=(12, 6), anchor="e")
    root.say = lambda text: root.info.configure(text=f"\u202b{text}\u202c")
    root.box = ctk.CTkFrame(root, fg_color="transparent")
    root.box.pack(fill="x", padx=28)
    root.bar = ctk.CTkProgressBar(root, mode="indeterminate", progress_color=C_ACCENT, height=8)
    root.row = ctk.CTkFrame(root, fg_color="transparent")
    root.row.pack(side="bottom", pady=20)

    def tick(text, value):
        var = BooleanVar(root, value)
        r = ctk.CTkFrame(root.box, fg_color="transparent")
        r.pack(fill="x", pady=3)
        c = ctk.CTkCheckBox(r, text="", variable=var, width=24, fg_color=C_ACCENT)
        c.pack(side="right")
        lbl = ctk.CTkLabel(r, text=f"\u202b{text}\u202c", font=(FONT_HE, 13), text_color=C_TEXT)
        lbl.pack(side="right", padx=6)
        lbl.bind("<Button-1>", lambda e: c.toggle())
        return var

    def button(text, cmd, main=False):
        b = Button(root.row, text=text, command=cmd, height=40, width=150, font=(FONT_HE, 14, "bold"),
                          fg_color=C_ACCENT if main else C_BTN, hover_color=C_BLUE_HOV if main else C_BTN_HOV)
        b.pack(side="right", padx=6)
        return b

    def work(job, done):
        """מריץ ברקע עם פס התקדמות, ואז done(תוצאה)."""
        root.box.pack_forget()
        root.row.pack_forget()
        root.bar.pack(fill="x", padx=40, pady=14)
        root.bar.start()
        root.protocol("WM_DELETE_WINDOW", lambda: None)
        out = []

        def run():
            try:
                out.append(job())
            except Exception as exc:
                log.exception("wizard")
                out.append(str(exc) or type(exc).__name__)

        def check():
            if not out:
                return root.after(150, check)
            root.bar.stop()
            root.bar.pack_forget()
            root.protocol("WM_DELETE_WINDOW", root.destroy)
            for b in root.row.winfo_children():
                b.destroy()
            root.row.pack(side="bottom", pady=20)
            done(out[0])
        threading.Thread(target=run, daemon=True).start()
        check()
    root.tick, root.button, root.work = tick, button, work
    return root


def installer_window(auto=False):
    """מופיע כשפותחים את קובץ ההתקנה, ולא את התוכנה המותקנת."""
    update = os.path.exists(install.installed_exe())
    root = _wizard(("עדכון " if update else "התקנת ") + APP_TITLE, 440)
    text = "התוכנה תעודכן לגרסה החדשה. אנשי הקשר וההגדרות נשארים." if update else \
        "עונים ומחייגים מהמחשב, עם הקול ברמקול ובמיקרופון שלו."
    if setup_bridge.old_windows():
        text += "\n\n⚠ " + setup_bridge.OLD_WINDOWS
    root.say(text)
    # בעדכון מתחילים ממה שהמשתמש כבר בחר
    desktop = root.tick("קיצור דרך בשולחן העבודה", not update or os.path.exists(install.desktop_link()))
    start = root.tick("הפעלה אוטומטית עם Windows", not update or install.autostart())

    def open_app():
        # בלי זה, תוכנה ארוזה שמפעילה את עצמה משתמשת בתיקייה הזמנית של הקודמת
        subprocess.Popen([install.installed_exe()], env={**os.environ, "PYINSTALLER_RESET_ENVIRONMENT": "1"})
        root.destroy()

    def done(err):
        if err:
            log.error("install: %s", err)
            root.say("ההתקנה לא הצליחה. " + err)
            root.button("נסה שוב", go, True)
            root.button("סגור", root.destroy)
        else:
            log.info("installed to %s", install.installed_exe())
            root.say("✔ ההתקנה הסתיימה. התוכנה תשב ליד השעון ותקפיץ חלונית כשמתקשרים.")
            root.button("הפעל עכשיו", open_app, True)
            root.button("סגור", root.destroy)

    def go():
        a, b = desktop.get(), start.get()
        root.say("מתקין…")
        root.work(lambda: install.install(a, b), done)
    root.button("עדכן" if update else "התקן", go, True)
    root.button("ביטול", root.destroy)
    if auto:
        root.after(100, go)
    return root


def uninstaller_window():
    root = _wizard("הסרת " + APP_TITLE, 410)
    root.say("להסיר את התוכנה מהמחשב? הקלטות של שיחות יישארו.")
    data = root.tick("למחוק גם את אנשי הקשר, השיחות וההגדרות", False)

    def done(err):
        root.say(f"ההסרה לא הושלמה. {err}" if err else "✔ התוכנה הוסרה מהמחשב.")
        root.button("סגור", root.destroy, True)
        if not err:
            install.delete_self()

    def go():
        all_data = data.get()
        root.say("מסיר…")
        root.work(lambda: install.uninstall(all_data), done)
    root.button("הסר", go, True)
    root.button("ביטול", root.destroy)
    return root


def main():
    if "--update" in sys.argv[:-1]:         # הקובץ החדש שהורד: מחליף את התוכנה ונסגר
        i = sys.argv.index("--update")
        updater.replace(sys.argv[i + 1], sys.argv[i + 2:])
        return
    if "--uninstall" in sys.argv:
        uninstaller_window().mainloop()
        return
    if install.needed():
        installer_window("--install" in sys.argv).mainloop()
        return
    if not tray.first_instance():
        if "--tray" not in sys.argv:
            tray.tell_running(tray.WM_SHOW, 10)
        return
    crash = _watch_crashes()
    log.info("start %s pid=%s pc up %d minutes", setup_bridge.VERSION, os.getpid(), diag.uptime())
    app = BTPhoneApp(hidden="--tray" in sys.argv)
    app.mainloop()
    log.info("closed normally")
    _closed_normally(crash)


if __name__ == "__main__":
    main()
