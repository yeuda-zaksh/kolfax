"""המראה של התוכנה: צבעים, גופנים ואייקונים. צבע אחד מודגש, רקע אחיד, ובלי מסגרות."""
import ctypes
import os
import tkinter

import customtkinter as ctk
from PIL import Image, ImageDraw, ImageFont

# לפני שנפתח חלון כלשהו. אחרת במסך מוגדל הרשימות מצוירות קטן, וגודל המסך שמתקבל לא נכון
try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except (AttributeError, OSError):
    pass

# כל צבע: (בהיר, כהה). הספרייה מחליפה ביניהם לבד
C_BG      = ("#ffffff", "#1c1d1e")
C_PANEL   = C_BG
C_CARD    = ("#f4f4f3", "#262829")      # שדות ורשימות נפתחות
C_BORDER  = ("#e3e3e0", "#343637")
C_ACCENT  = ("#0b6e4f", "#4cbd92")      # הצבע היחיד. לכיתוב ולסימון
C_GREEN   = C_ACCENT
C_RED     = ("#bd3027", "#ec7168")
C_AMBER   = ("#8f5600", "#dfa648")
C_TEXT    = ("#1b1b1a", "#ececea")
C_SUBTEXT = ("#696965", "#9b9d9e")
C_BTN     = ("#eeeeec", "#2f3132")
C_BTN_HOV = ("#e2e2df", "#3b3e3f")
# כפתורים צבעוניים, עם כיתוב לבן בשני המצבים
C_YES, C_YES_HOV   = ("#0b6e4f", "#1b7a5a"), ("#095c42", "#218c68")
C_CALL, C_CALL_HOV = C_YES, C_YES_HOV
C_END, C_END_HOV   = ("#c0372d", "#b53d34"), ("#a32c23", "#c94a40")
C_HELD, C_HELD_HOV = ("#8f5600", "#7d5312"), ("#784800", "#946418")
C_NEW     = C_YES
C_FLASH   = ("#f6e6c6", "#4a3a1b")      # רקע מהבהב, שהכיתוב הכתום נקרא עליו
C_TOAST, C_TOAST_TEXT = ("#2b2b2a", "#ececea"), ("#ffffff", "#1b1b1a")
STRONG    = (C_YES, C_END, C_HELD)

FONT_HE     = "Segoe UI"
FONT_LABEL  = (FONT_HE, 12)
FONT_TITLE  = (FONT_HE, 13, "bold")
FONT_PAGE   = (FONT_HE, 21, "bold")     # כותרת של עמוד
FONT_BIG    = (FONT_HE, 24, "bold")
FONT_STATUS = (FONT_HE, 13)
FONT_DIAL   = (FONT_HE, 27)

_FONTS = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts")
_FILE = next((p for p in (os.path.join(_FONTS, n) for n in ("SegoeIcons.ttf", "segmdl2.ttf")) if os.path.exists(p)), None)
ICONS = {"call": "\uE717", "hangup": "\uE778", "mic": "\uE720", "mute": "\uF781", "record": "\uE7C8", "stop": "\uE71A", "pause": "\uE769",
         "pc": "\uE7F4", "phone": "\uE8EA", "erase": "\uE750", "paste": "\uE77F", "add": "\uE710", "more": "\uE712", "gear": "\uE713",
         "edit": "\uE70F", "delete": "\uE74D", "refresh": "\uE72C", "search": "\uE721", "document": "\uE8A5", "history": "\uE81C",
         "person": "\uE77B", "pad": "\uE75F", "close": "\uE711", "swap": "\uE8AB", "down": "\uE70D", "play": "\uE768", "back": "\uE7A7"}
_made = {}


def icon(name, size=18, color=C_TEXT):
    """אייקון של Windows כתמונה, שעומד ליד כיתוב באותו כפתור ומתחלף בין בהיר לכהה."""
    if _FILE is None:
        return None
    if _made.get("root") is not tkinter._default_root:       # תמונות שייכות לחלון הראשי שבו נוצרו (ההתקנה ואחריה התוכנה)
        _made.clear()
        _made["root"] = tkinter._default_root
    key = name, size, color
    if key not in _made:
        z = size * 4

        def draw(ink):
            im = Image.new("RGBA", (z, z), ink + "00")
            ImageDraw.Draw(im).text((z / 2, z / 2), ICONS[name], font=ImageFont.truetype(_FILE, round(z * .94)), fill=ink, anchor="mm")
            return im
        _made[key] = ctk.CTkImage(draw(color[0]), draw(color[1]), (size, size))
    return _made[key]


WHITE = ("#ffffff", "#ffffff")


class Button(ctk.CTkButton):
    """כפתור שצבע הכיתוב והאייקון שלו מתאימים לרקע, גם כשהרקע מתחלף. pic: שם אייקון."""
    def __init__(self, *args, pic=None, pic_size=17, **kw):
        self._pic, self._pic_size = pic, pic_size
        kw.setdefault("text_color", self.ink(kw.get("fg_color")))
        kw.setdefault("text_color_disabled", ("#a6a6a2", "#6c6e6f"))
        kw.setdefault("corner_radius", 7)
        if pic:
            kw["image"] = icon(pic, pic_size, kw["text_color"])
        super().__init__(*args, **kw)

    @staticmethod
    def ink(back):
        return WHITE if back in STRONG else C_TEXT

    def configure(self, *args, pic=None, **kw):
        if "fg_color" in kw:
            kw.setdefault("text_color", self.ink(kw["fg_color"]))
        if pic or self._pic and "text_color" in kw:
            self._pic = pic or self._pic
            kw["image"] = icon(self._pic, self._pic_size, kw.get("text_color") or self.cget("text_color"))
        super().configure(*args, **kw)


def rule(parent):
    """קו מפריד דק."""
    return ctk.CTkFrame(parent, fg_color=C_BORDER, bg_color=C_BORDER, height=1, corner_radius=0)


def slim(bar, canvas=None):
    """פס גלילה שנראה רק כשיש מה לגלול. המקום שלו נשאר, ולכן דבר לא זז. canvas: מי שמדווח לו."""
    color, put, last = bar.cget("button_color"), bar.set, [None]

    def show(first, end):
        need = float(first) > 0 or float(end) < 1
        if need != last[0]:
            last[0] = need
            bar.configure(button_color=color if need else C_BG, button_hover_color=C_BTN_HOV if need else C_BG)
        put(first, end)
    bar.set = show
    if canvas:
        canvas.configure(yscrollcommand=show)
    return bar


def plain(parent, name, command, size=36, **kw):
    """כפתור של אייקון בלבד, בלי רקע."""
    return Button(parent, text="", pic=name, command=command, width=size, height=size, fg_color="transparent", hover_color=C_BTN, **kw)


class Status(ctk.CTkLabel):
    """מצב החיבור: הכיתוב בצבע רגיל, והנקודה שלפניו היא שצבועה."""
    def __init__(self, parent, dot, **kw):
        self.dot = dot
        super().__init__(parent, text_color=C_TEXT, **kw)

    def configure(self, *args, **kw):
        if "text" in kw:
            kw["text"] = kw["text"].replace("● ", "")
        color = kw.pop("text_color", None)
        if color:
            self.dot.configure(fg_color=color)
        super().configure(*args, **kw)
