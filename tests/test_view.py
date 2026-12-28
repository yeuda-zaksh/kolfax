"""תצוגה של מסך אחד גדול מול חלון קטן, והמעבר ביניהן."""
import faulthandler, json, os, shutil, sys, tempfile, time
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
sys.stdout = sys.stderr = open(os.path.join(H, "result_view.txt"), "w", encoding="utf-8", buffering=1)
faulthandler.dump_traceback_later(100, exit=True, file=sys.stdout)
import main, popup; D = tempfile.mkdtemp(); SET = os.path.join(D, "settings.json"); V = main.setup_bridge.VERSION
main.CONTACTS_PATH = os.path.join(D, "contacts.json"); main.SETTINGS_PATH = SET; fake = [sys.executable, os.path.join(H, "fake_bridge.py")]
main.ringer.winsound.PlaySound = lambda *a: None; main.install.autostart = lambda on=None: False; main.BTPhoneApp._first_setup = lambda s: None
real_bug = main.setup_bridge.call_bug; main.setup_bridge.call_bug = lambda: ""; opened = []; main.setup_bridge.open_windows_update = lambda: opened.append(1)
main.messagebox.showwarning = main.messagebox.showerror = lambda *a: print("box", a); main.DIAL_CHECK = 700
def pump(cond, t=8):
    end = time.time() + t
    while time.time() < end:
        app.update()
        if cond(): return
        time.sleep(.02)
    raise AssertionError("timeout")
def rest(t=.3):
    e = time.time() + t
    while time.time() < e: app.update(); time.sleep(.02)
def make(*flags, hidden=False):
    global app, ph, P
    app = main.BTPhoneApp(hidden); ph = app._phone; P = app._popup; app._auto = False; ph.close(); ph.win.exe = fake + list(flags); rest(.4)
    app._scan(); pump(lambda: app._devices); app._connect(app._devices[0]); pump(lambda: ph.connected); app._stop_reading()
def fresh(*flags):
    app._auto = False; ph.win.close(); pump(lambda: not ph.connected and not app._call); ph.win.exe = fake + list(flags); app._connect(app._devices[0]); pump(lambda: ph.connected and not app._busy); app._stop_reading(); app._auto = False; app._dial_buf.set(""); app._dialed = "", 0.0
log = lambda: app._debug_box.get("1.0", "end")
def lines(): return " ".join(l.cget("text") for l in app._box_win.lines)
def box(): return bool(app._box_win and app._box_win.winfo_exists())
def inside(w):
    """כל מה שרואים נמצא בתוך מה שמכיל אותו."""
    for c in w.winfo_children():
        if c.winfo_ismapped() and not isinstance(c, (main.ctk.CTkToplevel, main.ctk.CTkScrollableFrame, main.CallsView)) and c.winfo_class() not in ("Canvas", "Treeview", "Label", "Entry", "Text"):
            assert c.winfo_rooty() + c.winfo_height() <= w.winfo_rooty() + w.winfo_height() + 1 and c.winfo_rootx() + c.winfo_width() <= w.winfo_rootx() + w.winfo_width() + 1, (str(c), getattr(c, "_text", ""), "נחתך")
            inside(c)


def fits(): rest(.25); inside(app); app.update()
def shown(): return {n for n, p in app._pages.items() if p.winfo_ismapped()}
ALL = {"calls", "dial", "phone", "people", "fax"}
make(); app.deiconify(); k = app._get_window_scaling(); small = app.winfo_width(), app.winfo_height(); assert not app._settings["big"] and shown() == {"dial"} and not app._btn_options.winfo_ismapped()
app._open_tab("options"); rest(); app._options_win.view.set("מסך אחד גדול"); app._choose_view("מסך אחד גדול"); fits(); W, HH, *_ = app._sizes()
assert app._load_settings()["big"] and shown() == {"options", "dial", "phone", "people"} and app._options_win.winfo_exists() and not app._bar.winfo_ismapped(), shown()
assert abs(app.winfo_width() - W * k) <= 2 and abs(app.winfo_height() - HH * k) <= 2 and app.winfo_rootx() >= 0 and app.winfo_rootx() + app.winfo_width() <= app.winfo_screenwidth() + 2, (app.winfo_width(), app.winfo_height(), W, HH, app.winfo_rootx())
app._btn_options.invoke(); fits(); assert shown() == ALL and app._calls_title.winfo_ismapped() and app._people_title.winfo_ismapped() and "הגדרות" in app._btn_options.cget("text") and not app._options_win.winfo_exists()
x = lambda n: app._pages[n].winfo_rootx(); assert x("calls") < x("dial") < x("phone") == x("people"); app._btn_options.invoke(); fits(); assert "options" in shown(); app._open_options(); app._btn_options.invoke(); fits(); assert shown() == ALL; print("switch to big OK", app.winfo_width(), app.winfo_height())
full = app.winfo_height(); app._strip(app._btn_bug, True); app._strip(app._btn_update, True); fits(); app._settings["show_tech"] = True; app._show_tech(); fits(); app._settings["show_tech"] = False; app._show_tech(); app._strip(app._btn_bug, False); app._strip(app._btn_update, False); fits(); assert abs(app.winfo_height() - full) <= 2 or app.winfo_height() >= app._sizes()[3] * k - 2; print("strips OK")
app.geometry("x".join(map(str, app._sizes()[2:]))); fits(); app._btn_options.invoke(); fits(); O = app._options_win
def cut(w):
    for c in w.winfo_children():
        if c.winfo_ismapped():
            assert c.winfo_class() != "Label" or c.winfo_reqwidth() <= c.winfo_width() + 2, ("נחתך", c.cget("text"), c.winfo_reqwidth(), c.winfo_width())
            cut(c)
for w in (O.scroll, app._pages["dial"], app._pages["people"], app._pages["phone"]): cut(w)
app._btn_options.invoke(); fits(); print("smallest OK", app.winfo_width(), app.winfo_height())
app._book.add(ph.mac, "סבא", "03-1234567"); app._refresh_contacts(); app._tree.selection_set(next(i for i, c in app._rows.items() if c["name"] == "סבא")); app.update(); next(b for b in app._pages["people"].winfo_children() if getattr(b, "_text", "") == "📞 חייג").invoke()
pump(lambda: app._call and app._call["status"] == "Talking"); fits(); assert shown() == ALL and app._lbl_caller.cget("text") == "סבא"
app._choose_view("חלון קטן"); fits(); assert shown() == {"dial"} and app._call["status"] == "Talking"; app._choose_view("מסך אחד גדול"); fits(); assert shown() == ALL and app._call["status"] == "Talking"; app._hangup(); pump(lambda: not app._call); print("switch during a call OK")
ph.win.send("ring"); pump(lambda: P.shown); fits(); assert shown() == ALL; app._answer(); pump(lambda: app._call and app._call["status"] == "Talking"); app._hangup(); pump(lambda: not app._call); fits()
app._btn_options.invoke(); fits(); ph.win.send("ring"); pump(lambda: P.shown); rest(); assert "options" in shown(); app._hangup(); pump(lambda: not app._call); app._btn_options.invoke(); print("incoming OK")
app._key_press("0"); app._key_press("3"); rest(.2); assert app._offers.open; app._dial_buf.set(""); app._search_var.set("סב"); rest(.1); assert len(app._rows) == 1; app._search_var.set("")
app.state("zoomed"); fits(); app._choose_view("חלון קטן"); fits(); assert app.state() == "normal" and abs(app.winfo_width() - small[0]) <= 2 and abs(app.winfo_height() - small[1]) <= 2, (app.winfo_width(), app.winfo_height(), small)
for name, *_ in main.TABS: app._open_tab(name); fits(); assert shown() == {name}
app._open_tab("dial"); app._choose_view("מסך אחד גדול"); app.on_close(); make(); fits(); assert shown() == ALL and abs(app.winfo_width() - W * k) <= 2; app._to_tray(); rest(.1); app._tray_event("show"); rest(.2); assert shown() == ALL; app.on_close(); print("remembered OK")
app = None; make(hidden=True); rest(.5); assert app.state() == "withdrawn"; ph.win.send("ring"); pump(lambda: P.shown); rest(); assert app.state() == "withdrawn"; app._hangup(); pump(lambda: not app._call); app.on_close(); print("hidden start OK")
real = main.BTPhoneApp.winfo_screenwidth, main.BTPhoneApp.winfo_screenheight; main.BTPhoneApp.winfo_screenwidth = lambda s: round(1093 * k); main.BTPhoneApp.winfo_screenheight = lambda s: round(720 * k)
make(); fits(); assert app.winfo_width() <= 1093 * k and app.winfo_height() <= 720 * k; app.on_close(); print("small screen OK\nview ALL OK")
sys.stdout.flush(); shutil.rmtree(D, ignore_errors=True); os._exit(0)
