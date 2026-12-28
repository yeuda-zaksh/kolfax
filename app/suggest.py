"""הצעות בזמן שמקלידים בשדה החיוג: אנשי קשר לפי שם או מספר, ומספרים מהשיחות האחרונות."""
import re

import customtkinter as ctk

from contacts import norm

ROWS = 6


def is_name(text):
    return any(c.isalpha() for c in text)


def matches(text, contacts, calls=()):
    """רשימת (שם, מספר), הקרובים ביותר קודם. לפי ספרות מחפשים משתי ספרות ומעלה."""
    text = " ".join(text.split()).casefold()
    found, seen = [], set()

    def add(rank, name, number):
        key = norm(number)
        if key and (name, key) not in seen:
            seen.add((name, key))
            found.append((rank, len(found), name, number))
    if is_name(text):
        words = text.split()
        for c in contacts:
            name = c["name"].casefold()
            if all(w in name for w in words):
                parts = re.split(r"[\s\-\"'()]+", name)
                if any(len(w) == 1 and not any(p.startswith(w) for p in parts) for w in words):
                    continue                # אות אחת היא התחלה של מילה, למשל "כהן י"
                add(0 if name.startswith(text) else 1 if all(any(p.startswith(w) for p in parts) for w in words) else 2, c["name"], c["number"])
    else:
        q = norm(re.sub(r"^(\+|00)972[\s-]*0?", "0", text))
        if len(q) < 2:
            return []
        known = set()
        for c in contacts:
            n = norm(c["number"])
            known.add(n)
            if n.startswith(q) or len(q) >= 3 and q in n:
                add(0 if n.startswith(q) else 2, c["name"], c["number"])
        for c in calls:                     # מספרים בלי שם, מהשיחות האחרונות
            n = norm(c["number"])
            if n not in known and n.startswith(q):
                add(1, "", c["number"])
    return [(name, number) for _, _, name, number in sorted(found)]


class SuggestList(ctk.CTkFrame):
    """הרשימה שנפתחת. on_pick(מספר), ובלחיצה כפולה on_dial()."""

    def __init__(self, parent, colors, on_pick, on_dial):
        back, line, self.normal, self.chosen, text, sub = colors
        super().__init__(parent, fg_color=back, border_width=1, border_color=line, corner_radius=8)
        self.on_pick, self.on_dial = on_pick, on_dial
        self.items, self.at, self.open, self._job = [], -1, False, None
        self.rows, self.count = [], 0
        for i in range(ROWS):
            r = ctk.CTkFrame(self, fg_color=self.normal, corner_radius=6, cursor="hand2", height=32)
            name = ctk.CTkLabel(r, text="", font=("Segoe UI", 14), text_color=text)
            name.pack(side="right", padx=10, pady=2)
            number = ctk.CTkLabel(r, text="", font=("Segoe UI", 13), text_color=sub)
            number.pack(side="left", padx=10, pady=2)
            for w in (r, name, number):
                w.bind("<Button-1>", lambda e, n=i: self.click(n))
                w.bind("<Enter>", lambda e, n=i: self.mark(n))
            self.rows.append((r, name, number))
        self.more = ctk.CTkLabel(self, text="", font=("Segoe UI", 11), text_color=sub, height=18)

    def show(self, items, rows=ROWS, **place):
        """rows: כמה שורות להציג לכל היותר. בלי פריטים: אומר שלא נמצא."""
        self._cancel()
        self.items, self.at = items, -1
        for i, (r, name, number) in enumerate(self.rows):
            r.pack_forget()
            if i < min(len(items), rows):
                who = items[i][0] or "מהשיחות האחרונות"
                name.configure(text=f"\u202b{who[:26]}{'…' if len(who) > 26 else ''}\u202c")
                number.configure(text=f"\u202a{items[i][1]}\u202c")
                r.configure(fg_color=self.normal)
                r.pack(fill="x", padx=5, pady=(5 if i == 0 else 1, 1))
        self.more.pack_forget()
        self.count = min(len(items), rows)
        rest = len(items) - rows
        self.more.configure(text=f"\u202bועוד {rest}. המשך להקליד כדי לצמצם.\u202c" if rest > 0 else "" if items else "\u202bלא נמצא איש קשר בשם הזה.\u202c")
        self.more.pack(padx=10, pady=(0, 3) if items else 8)
        self.place(**place)
        self.lift()
        self.open = True

    def _cancel(self):
        if self._job:
            self.after_cancel(self._job)
            self._job = None

    def hide(self):
        self._cancel()
        if self.open:
            self.place_forget()
        self.items, self.at, self.open = [], -1, False

    def mark(self, i):
        for n, (r, *_) in enumerate(self.rows):
            r.configure(fg_color=self.chosen if n == i else self.normal)
        self.at = i

    def step(self, by):
        n = min(len(self.items), self.count)
        if self.open and n:
            self.mark((self.at + by) % n if self.at >= 0 else 0 if by > 0 else n - 1)

    def click(self, i):
        """לחיצה בוחרת. הרשימה נשארת עוד רגע, כדי שלחיצה שנייה תחייג ולא תיפול על מקש שמתחתיה."""
        if self._job:
            self.hide()
            self.on_dial()
        elif i < len(self.items):
            self.mark(i)
            self.on_pick(self.items[i][1])
            self._job = self.after(400, self.hide)
