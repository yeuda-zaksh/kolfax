"""מקש המענה: שם המקש, ובדיקה אם הוא פנוי. הרישום עצמו נעשה ב-thread של החלונית (popup.py)."""
import ctypes
from ctypes import wintypes as w

u32 = ctypes.WinDLL("user32", use_last_error=True)
u32.RegisterHotKey.argtypes = [w.HWND, ctypes.c_int, w.UINT, w.UINT]
u32.UnregisterHotKey.argtypes = [w.HWND, ctypes.c_int]
ALT, CTRL, SHIFT, NOREPEAT = 1, 2, 4, 0x4000
ESC = 27
MODIFIERS = {16, 17, 18, 20, 91, 92, 144, 160, 161, 162, 163, 164, 165}     # מקשים שלא עומדים לבד
NAMES = {8: "Backspace", 9: "Tab", 13: "אנטר", 19: "Pause", 32: "רווח", 33: "Page Up", 34: "Page Down", 35: "End", 36: "Home",
         37: "חץ שמאלה", 38: "חץ למעלה", 39: "חץ ימינה", 40: "חץ למטה", 44: "Print Screen", 45: "Insert", 46: "Delete", 93: "מקש התפריט",
         106: "* בלוח המספרים", 107: "+ בלוח המספרים", 109: "- בלוח המספרים", 110: ". בלוח המספרים", 111: "/ בלוח המספרים", 145: "Scroll Lock",
         173: "השתקה", 174: "החלשה", 175: "הגברה", 176: "השיר הבא", 177: "השיר הקודם", 178: "עצירה", 179: "נגן/השהה"}
NAMES.update({111 + n: f"F{n}" for n in range(1, 25)})
NAMES.update({96 + n: f"{n} בלוח המספרים" for n in range(10)})
NAMES.update({n: chr(n) for n in (*range(48, 58), *range(65, 91))})


def valid(key):
    """key כפי שנשמר בהגדרות: [תוספות, מקש], או None."""
    return isinstance(key, (list, tuple)) and len(key) == 2 and all(isinstance(n, int) for n in key) \
        and 0 <= key[0] <= 7 and 0 < key[1] < 255 and key[1] not in MODIFIERS and key[1] != ESC


def name(key):
    mods, vk = key
    parts = [t for bit, t in ((CTRL, "Ctrl"), (ALT, "Alt"), (SHIFT, "Shift")) if mods & bit]
    return " + ".join([*parts, NAMES.get(vk, f"מקש {vk}")])


def typing(key):
    """מקש שמשתמשים בו בכתיבה רגילה."""
    mods, vk = key
    return not mods & (CTRL | ALT) and (vk in (8, 9, 13, 32, 46) or 33 <= vk <= 40 or 48 <= vk <= 90 or 96 <= vk <= 111 or 186 <= vk <= 226)


def free(key):
    """האם אפשר להשתמש במקש, או שתוכנה אחרת כבר תפסה אותו."""
    ok = bool(u32.RegisterHotKey(None, 77, key[0] | NOREPEAT, key[1]))
    if ok:
        u32.UnregisterHotKey(None, 77)
    return ok
