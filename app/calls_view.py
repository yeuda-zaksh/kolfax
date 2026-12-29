"""רשימת השיחות האחרונות: שורה אחת לכל איש קשר, יוצאות ונכנסות יחד, לפי השיחה האחרונה איתו.

לחיצה פותחת מתחת לשורה רשימה קטנה של כל השיחות איתו, ולחיצה נוספת מחייגת.
מצויר על Canvas, כי Treeview לא שם תמונה מימין."""
import tkinter as tk
from datetime import datetime, timedelta

import customtkinter as ctk

from look import slim
from PIL import Image, ImageDraw, ImageTk

BLUE, GREEN, ORANGE = "#9b9d9e", "#4cbd92", "#ec7168"      # נכנסת, יוצאת, לא נענתה
# נקודות על ריבוע 24x24; הראש של החץ בנקודה האחרונה
ARROWS = {
    "RECEIVED": (BLUE, [(19, 5), (6, 18)], [(6, 8.5), (6, 18), (15.5, 18)]),                # פנימה ולמטה
    "DIALED": (GREEN, [(5, 19), (18, 6)], [(8.5, 6), (18, 6), (18, 15.5)]),                 # החוצה ולמעלה
    "MISSED": (ORANGE, [(21, 7), (13, 16), (4, 7)], [(4, 14.5), (4, 7), (11.5, 7)])}        # יורד מימין ועולה לשמאל
DEEP = {BLUE: "#696965", GREEN: "#0b6e4f", ORANGE: "#bd3027"}        # אותם צבעים, על רקע בהיר
LABELS = {"RECEIVED": "נכנסת", "DIALED": "יוצאת", "MISSED": "לא נענתה"}


def arrow(kind, size, bg, color):
    _, line, head = ARROWS[kind]
    z = size * 4 / 24
    im = Image.new("RGB", (size * 4, size * 4), bg)
    d = ImageDraw.Draw(im)
    t = 2.6 * z
    for pts in (line, head):
        pts = [(x * z, y * z) for x, y in pts]
        d.line(pts, fill=color, width=round(t), joint="curve")
        for x, y in pts:
            d.ellipse((x - t / 2, y - t / 2, x + t / 2, y + t / 2), fill=color)
    return im.resize((size, size), Image.LANCZOS)


def length(secs):
    """35 -> 0:35, ‏3725 -> 1:02:05"""
    h, m, s = secs // 3600, secs // 60 % 60, secs % 60
    return f"{h}:{m:02}:{s:02}" if h else f"{m}:{s:02}"


def when(t, now=None):
    """20261223T101500 -> היום 10:15"""
    try:
        d = datetime.strptime(t[:13], "%Y%m%dT%H%M")
    except ValueError:
        return ""
    today = (now or datetime.now()).date()
    day = "היום" if d.date() == today else "אתמול" if d.date() == today - timedelta(days=1) else \
        f"{d.day}/{d.month}" if d.year == today.year else f"{d.day}/{d.month}/{d.year}"
    return f"{day} {d:%H:%M}"


def details(c):
    if c["kind"] == "MISSED":
        what = LABELS["MISSED"]
    elif c.get("secs"):
        what = "משך " + length(c["secs"])
    else:
        what = LABELS.get(c["kind"], "שיחה")
    return " · ".join(p for p in (when(c["time"]), what) if p)


HEAD, LINE, SUMMARY, SHOWN = 56, 27, 28, 5      # גבהים, וכמה שיחות רואים בבת אחת ברשימה הקטנה

# רקע, כיתוב, כיתוב משני, שורה שנבחרה, הרשימה הקטנה, קו מפריד, כיתוב בשורה שנבחרה
DARK = "#1c1d1e", "#ececea", "#9b9d9e", "#2f3132", "#262829", "#2a2c2d", "#ececea"
LIGHT = "#ffffff", "#1b1b1a", "#696965", "#eeeeec", "#f4f4f3", "#efefed", "#1b1b1a"


class CallsView(ctk.CTkFrame):
    def __init__(self, parent, on_pick, on_dial, busy=lambda: False):
        super().__init__(parent, fg_color=(LIGHT[0], DARK[0]), corner_radius=0)
        self.k = self.winfo_fpixels("1i") / 96
        self.on_pick, self.on_dial, self.busy = on_pick, on_dial, busy      # busy: באמצע שיחה
        self.groups, self.rows, self.selected, self.offset = [], [], None, 0
        self._drawn = set()
        self._owner, self._width, self._number = None, 0, ""
        self.rowconfigure(0, weight=1)
        self.columnconfigure(1, weight=1)
        self.canvas = c = tk.Canvas(self, highlightthickness=0, width=self._px(200), height=100,
                                    yscrollincrement=1)
        c.grid(row=0, column=1, sticky="nsew", padx=4, pady=4)
        bar = slim(ctk.CTkScrollbar(self, command=c.yview, button_color=("#e3e3e0", "#343637")))
        bar.grid(row=0, column=0, sticky="ns")
        self._bar = bar
        c.configure(yscrollcommand=self._scrolled)
        self._load_colors()
        c.bind("<Configure>", self._resized)
        c.bind("<Button-1>", self._click)
        c.bind("<Double-1>", self._again)
        c.bind("<Triple-1>", lambda e: "break")         # לחיצה שלישית לא תחייג שוב
        c.bind("<MouseWheel>", self._wheel)

    def _load_colors(self):
        dark = ctk.get_appearance_mode() == "Dark"
        bg, text, sub, chosen, self.inner, self.line, self.on = DARK if dark else LIGHT
        self.inks = {kind: a[0] if dark else DEEP[a[0]] for kind, a in ARROWS.items()}
        self.colors = bg, text, sub, chosen
        self.canvas.configure(bg=bg)
        self.pics = {(kind, size, back): ImageTk.PhotoImage(arrow(kind, self._px(size), back, self.inks[kind]), master=self)
                     for kind in ARROWS for size, back in ((22, bg), (22, chosen), (15, self.inner))}

    def recolor(self):
        self._load_colors()
        self._paint()

    def _px(self, n):
        return round(n * self.k)

    # ── נתונים ──
    def show(self, calls, owner=""):
        """calls מהחדשה לישנה: name, number, key, kind, time, secs. מאחדים לפי key."""
        opened = self.groups[self.selected][0]["key"] if self.selected is not None and owner == self._owner else None
        top = self.canvas.canvasy(0) if owner == self._owner else 0
        groups = {}
        for c in calls:
            groups.setdefault(c["key"], []).append(c)
        self.groups, self._owner = list(groups.values()), owner
        self.rows = [g[0] for g in self.groups]
        self.selected = next((i for i, r in enumerate(self.rows) if r["key"] == opened), None) if opened else None
        self.offset = 0
        self._paint(top)

    def text(self, i):
        return details(self.rows[i])

    def close(self):
        if self.selected is not None:
            self.selected = None
            self._paint()

    # ── גבהים ──
    def _inner_height(self):
        n = len(self.groups[self.selected])
        return self._px(SUMMARY) + min(n, SHOWN) * self._px(LINE) + self._px(6)

    def _top(self, i):
        extra = self._inner_height() if self.selected is not None and i > self.selected else 0
        return i * self._px(HEAD) + extra

    def _at(self, e):
        """(מספר איש הקשר, מספר השיחה ברשימה הקטנה או None), או None מחוץ לרשימה."""
        y, h = self.canvas.canvasy(e.y), self._px(HEAD)
        if self.selected is not None:
            start = self._top(self.selected) + h
            if start <= y < start + self._inner_height():
                n = int(y - start - self._px(SUMMARY)) // self._px(LINE) if y >= start + self._px(SUMMARY) else -1
                n += self.offset if n >= 0 else 0
                return self.selected, n if 0 <= n < min(len(self.groups[self.selected]), self.offset + SHOWN) else -1
            if y >= start:
                y -= self._inner_height()
        i = int(y) // h
        return (i, None) if 0 <= i < len(self.groups) else None

    # ── עכבר ──
    def _click(self, e):
        hit = self._at(e)
        self._number = ""
        if hit is None:
            return self.close()
        i, line = hit
        if i != self.selected:                          # פותחים, והשורה נשארת מתחת לעכבר
            y = self._top(i) - self.canvas.canvasy(0)
            self.selected, self.offset = i, 0
            self._paint(self._top(i) - y)
            self._number = self.rows[i]["number"]
            self.on_pick(self._number)
        elif line != -1:                                # כבר פתוח: לחיצה נוספת מחייגת
            number = self.groups[i][line or 0]["number"]
            if self.busy():                             # באמצע שיחה רק לחיצה כפולה, כדי שלא יחייגו בטעות
                self._number = number
                if number:
                    self.on_pick(number)
            else:
                self._dial(number)

    def _again(self, _):
        """לחיצה כפולה. הראשונה כבר פתחה, גם אם השורות זזו בינתיים."""
        number, self._number = self._number, ""
        self._dial(number)

    def _dial(self, number):
        if number:
            self.on_pick(number)
            self.on_dial()

    def _wheel(self, e):
        step, hit = (-1 if e.delta > 0 else 1), self._at(e)
        if hit and hit[1] is not None:                  # מעל הרשימה הקטנה: גוללים קודם אותה
            new = max(0, min(self.offset + step, len(self.groups[self.selected]) - SHOWN))
            if new != self.offset:
                self.offset = new
                return self._paint()
        if self._total() > self.canvas.winfo_height():
            self.canvas.yview_scroll(step * self._px(HEAD), "units")

    # ── ציור ──
    def _total(self):
        return self._top(len(self.groups)) if self.groups else 0

    def _resized(self, e):
        if e.width != self._width:
            self._width = e.width
            self._paint()
        else:
            self._draw_seen()

    def _scrolled(self, *pos):
        self._bar.set(*pos)
        self._draw_seen()

    def _draw_seen(self):
        """מצייר רק שורות שרואים ועוד לא צוירו, כדי שגם רשימה ארוכה תהיה מהירה."""
        top = self.canvas.canvasy(0)
        end, h = top + self.canvas.winfo_height(), self._px(HEAD)
        inner = self._inner_height() if self.selected is not None else 0
        for i in range(max(0, int(top - inner) // h), min(len(self.rows), int(end) // h + 1)):
            if i not in self._drawn:
                self._drawn.add(i)
                self._head(i)

    def _paint(self, top=None):
        c = self.canvas
        top = c.canvasy(0) if top is None else top
        self._width = self._width or c.winfo_width()
        c.delete("all")
        self._drawn = set()
        if self.selected is not None:
            self._calls()
        total = max(self._total(), 1)
        c.configure(scrollregion=(0, 0, self._width, total))
        c.yview_moveto(max(0, top) / total)
        self._draw_seen()

    def _write(self, x, y, text, color, size, room=None, bold=False):
        """טקסט מיושר לימין, ומתקצר כשאין מקום."""
        c, font = self.canvas, ("Segoe UI", -self._px(size), "bold" if bold else "normal")
        item = c.create_text(x, y, anchor="e", fill=color, font=font)
        for n in range(len(text), -1, -1):
            c.itemconfigure(item, text=f"\u202b{text[:n]}{'…' if n < len(text) else ''}\u202c")
            if room is None or n < 2 or x - c.bbox(item)[0] <= room:
                break
        return c.bbox(item)[0]

    def _head(self, i):
        c, row, n, on = self.canvas, self.rows[i], len(self.groups[i]), i == self.selected
        bg, text, sub, chosen = self.colors
        y, h, right = self._top(i), self._px(HEAD), self._width - self._px(6)
        if on:
            c.create_rectangle(0, y, self._width, y + h, fill=chosen, width=0)
        elif i:
            c.create_line(self._px(8), y, right, y, fill=self.line)
        if row["kind"] in ARROWS:
            c.create_image(right, y + h // 2, image=self.pics[row["kind"], 22, chosen if on else bg], anchor="e")
        x, badge = right - self._px(32), self._px(34) if n > 1 else 0
        left = self._write(x, y + self._px(19), row["name"], self.on if on else text, 15, x - badge - self._px(4))
        if n > 1:
            self._write(left - self._px(6), y + self._px(19), f"({n})", self.on if on else sub, 13)
        self._write(x, y + self._px(39), self.text(i), self.on if on else sub, 12)

    def _calls(self):
        """הרשימה הקטנה: סיכום, ומתחתיו השיחות."""
        c, calls = self.canvas, self.groups[self.selected]
        _, text, sub, _ = self.colors
        y, right = self._top(self.selected) + self._px(HEAD), self._width - self._px(18)
        c.create_rectangle(0, y, self._width, y + self._inner_height(), fill=self.inner, width=0)
        x, mid = right, y + self._px(SUMMARY) // 2
        for kind, label in (("DIALED", "יצאו"), ("RECEIVED", "נכנסו"), ("MISSED", "לא נענו")):
            n = sum(k["kind"] == kind for k in calls)
            if n:
                x = self._write(x, mid, f"{label} {n}", self.inks[kind], 12, bold=True) - self._px(12)
        y += self._px(SUMMARY)
        numbers = len({k["number"] for k in calls}) > 1
        for n, k in enumerate(calls[self.offset:self.offset + SHOWN]):
            mid = y + n * self._px(LINE) + self._px(LINE) // 2
            if k["kind"] in ARROWS:
                c.create_image(right, mid, image=self.pics[k["kind"], 15, self.inner], anchor="e")
            self._write(right - self._px(22), mid, details(k) + (f" · {k['number']}" if numbers else ""), text, 12,
                        right - self._px(34))
        if len(calls) > SHOWN:                          # סימן קטן של גלילה
            full = SHOWN * self._px(LINE)
            size, at = full * SHOWN // len(calls), full * self.offset // len(calls)
            c.create_rectangle(self._px(4), y + at, self._px(8), y + at + size, fill=sub, width=0)
