"""מראה בהיר וכהה, והעתקה והדבקה של מספרים. הלוח של Windows משותף עם המשתמש, ולכן כאן הוא מדומה."""
import os, sys, time, json
from types import SimpleNamespace as NS
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
sys.stdout = sys.stderr = open(os.path.join(H, "result_theme.txt"), "w", encoding="utf-8", buffering=1)
import tkinter
import main, popup, calls_view
from phone_backend import find_number as F
for text, want in (("050-000-0131", "0500000131"), (" טל: 03-1234567 או 050-7654321", "031234567"), ("+972 (0)50-000-0131", "+972500000131"), ("‏‪02‑500‑0151‬‏", "025000151"),
                   ("050 000 0131 052 000 0141", "0500000131"), ("*2700", "*2700"), ("פגישה ב-25/12, התקשר 0520000141.", "0520000141"), ("שלום", ""), ("", ""), ("(03) 1234567", "031234567"),
                   ("031234567\n0501112222", "031234567"), ("1-800-123-456", "1800123456"), ("https://x.co/a", "")):
    assert F(text) == want, (text, F(text), want)
print("find number OK")
SET = os.path.join(H, "theme_settings.json"); CON = os.path.join(H, "theme_contacts.json")
for p in (SET, CON):
    if os.path.exists(p): os.remove(p)
main.CONTACTS_PATH, main.SETTINGS_PATH = CON, SET
main.ringer.winsound.PlaySound = lambda *a: None; main.BTPhoneApp._first_setup = lambda s: None; main.setup_bridge.call_bug = lambda: ""; main.updater.enabled = lambda: False; main.setup_bridge.old_windows = lambda: False
clip = [""]; notes = []
def get():
    if clip[0] is None: raise main.TclError("no text")
    return clip[0]
def make():
    a = main.BTPhoneApp(); a._phone.close(); a._phone.win.exe = a._phone.side.exe = [sys.executable, os.path.join(H, "fake_bridge.py")]
    a.clipboard_get = get; a.clipboard_clear = lambda: clip.__setitem__(0, ""); a.clipboard_append = lambda t: clip.__setitem__(0, clip[0] + t)
    old = a._add_debug; a._add_debug = lambda t, *x: (notes.append(t), old(t, *x)); return a
def rest(s):
    e = time.time() + s
    while time.time() < e: app.update(); time.sleep(.02)
app = make(); rest(.3); B, D = app._dial_buf, app._dial_entry
# הדבקה והעתקה
clip[0] = "050-000 0131"; app._paste_number(); assert B.get() == "0500000131"
clip[0] = "03-1234567"; app._paste_number(); assert B.get() == "031234567", "מספר שלם מחליף"
clip[0] = "שלום"; app._paste_number(); assert B.get() == "031234567" and "אין מספר" in notes[-1]
clip[0] = None; app._paste_number(); assert B.get() == "031234567"
clip[0] = "x"; app._copy_number(); assert clip[0] == "031234567" and "הועתק" in notes[-1]
D.select_range(0, 2); app._copy_number(); assert clip[0] == "03"
clip[0] = "99"; app._paste_number(); assert B.get() == "991234567", B.get()
D.select_clear(); B.set(""); clip[0] = "keep"; app._copy_number(); assert clip[0] == "keep" and "אין מספר להעתיק" in notes[-1]
clip[0] = "45"; app._paste_number(); assert B.get() == "45"
# קיצורי מקלדת, גם במקלדת עברית
clip[0] = "0520000141"; B.set("")
app._shortcut(NS(keycode=86, state=4, keysym="hebrew_he", widget=app)); assert B.get() == "0520000141"
clip[0] = "0520000142"; app._shortcut(NS(keycode=86, state=4, keysym="v", widget=app._tree)); assert B.get() == "0520000142"
clip[0] = "0520000143"; app._shortcut(NS(keycode=86, state=4, keysym="hebrew_he", widget=D._entry)); app.update(); assert B.get() == "0520000143", B.get()
clip[0] = "0520000144"; D._entry.event_generate("<<Paste>>"); app.update(); assert B.get() == "0520000144", "הודבק פעמיים: " + B.get()
clip[0] = ""; app._shortcut(NS(keycode=67, state=4, keysym="hebrew_bet", widget=app)); assert clip[0] == "0520000144"
app._shortcut(NS(keycode=86, state=0x20004, keysym="x", widget=app)); app._shortcut(NS(keycode=70, state=4, keysym="f", widget=app)); assert B.get() == "0520000144"
made = []; pop = tkinter.Menu.tk_popup; tkinter.Menu.tk_popup = lambda m, *a: made.extend(m.entrycget(i, "label") for i in range(3)); app._number_menu(NS(x_root=1, y_root=1)); tkinter.Menu.tk_popup = pop; assert made == ["העתק", "הדבק", "נקה"]
print("copy and paste OK")
# מראה
def near(c): return tuple(v // 257 for v in app.winfo_rgb(c))
def lum(c):
    v = [x / 255 for x in near(c)]; v = [x / 12.92 if x <= .03928 else ((x + .055) / 1.055) ** 2.4 for x in v]; return .2126 * v[0] + .7152 * v[1] + .0722 * v[2]
def ratio(a, b): a, b = sorted((lum(a), lum(b))); return (b + .05) / (a + .05)
def weak(w, light, out):
    """כיתוב שלא נקרא על הרקע שלו."""
    if isinstance(w, (main.ctk.CTkButton, main.ctk.CTkLabel)) and w.cget("text"):
        pick = lambda c: c if isinstance(c, str) else c[0 if light else 1]
        back, p = w.cget("fg_color"), w
        while back == "transparent": p = p.master; back = p.cget("fg_color") if isinstance(p, main.ctk.CTkBaseClass) or hasattr(p, "_fg_color") else "transparent"
        r = ratio(pick(w.cget("text_color")), pick(back))
        if r < (3 if light else 2.4): out.append((w.cget("text"), round(r, 1)))
    for c in w.winfo_children(): weak(c, light, out)
    return out
assert app._settings["theme"] == "dark" and main.ctk.get_appearance_mode() == "Dark" and popup.BODY == (22, 29, 51)
app._open_options(); rest(.4); W = app._options_win; assert W.theme.get() == "כהה"
right = max(c.winfo_rootx() + c.winfo_width() for c in W.scroll.winfo_children()); assert right <= W.winfo_rootx() + W.winfo_width() and min(c.winfo_rootx() for c in W.scroll.winfo_children()) >= W.winfo_rootx(), "ההגדרות חורגות מהחלון"
for name, light in (("בהיר", True), ("כהה", False), ("בהיר", True)):
    app._choose_theme(name); rest(.5)
    assert json.load(open(SET, encoding="utf-8"))["theme"] == ("light" if light else "dark") and app.state() == "normal" and W.winfo_viewable()
    assert (popup.BODY[0] > 200) == light and (near(app._calls_view.canvas.cget("bg"))[0] > 200) == light and (near(main.ttk.Style().lookup("K.Treeview", "background"))[0] > 200) == light
    bad = weak(app, light, []); print(name, "weak:", bad); assert not bad
    for back in ((main.C_END, main.C_BTN) if light else ()): app._btn_mute.configure(fg_color=back); assert app._btn_mute.cget("text_color")[0] == ("#ffffff" if back == main.C_END else main.C_TEXT[0])
app._close_options()
app._options_win = None; app.withdraw(); app._choose_theme("כהה"); rest(.4); assert app.state() == "withdrawn", "החלון קפץ מהמגש"; app._choose_theme("בהיר"); rest(.2); app.deiconify()
a, b = (popup.draw("📞 שיחה נכנסת", "סבא", "03", True, False), popup.draw_panel(True, "12#", "", "", 1.0)); assert a.getpixel((a.width // 2 + 20, a.height // 2 - 45))[0] > 200 and b.getpixel((20, 130))[0] > 200
app.on_close()
app = make(); rest(.3); assert main.ctk.get_appearance_mode() == "Light", "המראה לא נשמר"; app.on_close()
w = main.installer_window(); w.update(); assert main.ctk.get_appearance_mode() == "Light"; w.destroy()
for p in (SET, CON):
    if os.path.exists(p): os.remove(p)
print("theme ALL OK")
