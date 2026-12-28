"""הדגמה על המסך: טלפון מדומה, ו"סבא" מתקשר. שום שיחה אמיתית."""
import os, sys, tempfile
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
import main, ctypes
ctypes.windll.shell32.SetCurrentProcessExplicitAppUserModelID("YAHBDK.Dibburit.Demo")      # שלא יופיע האייקון של Python
d = tempfile.mkdtemp(); main.CONTACTS_PATH = os.path.join(d, "c.json"); main.SETTINGS_PATH = os.path.join(d, "s.json")
main.install.autostart = lambda on=None: False
main.BTPhoneApp._first_setup = lambda s: None; main.setup_bridge.call_bug = lambda: ""
real, main.setup_bridge.command = main.setup_bridge.command, lambda: [sys.executable, os.path.join(H, "fake_bridge.py"), "demo"]
app = main.BTPhoneApp(hidden=True); app.withdraw()
app.protocol("WM_DELETE_WINDOW", app.on_close)
def go():
    if not app._devices: return app.after(300, go)
    app._installed = True; app._btn_scan.configure(state="normal", text="⟳ סרוק"); app._connect(app._devices[0]); app.after(4500, names)
def names():
    m = app._phone.mac
    app.after(1500, window if "window" in sys.argv else settings if "settings" in sys.argv else second if "long" in sys.argv else first)
def lengths():          # משכי שיחה לדוגמה
    for i, (n, k) in enumerate((("050-0000002", "DIALED"), ("050-0000001", "MISSED"), ("050-0000002", "RECEIVED"), ("050-0000002", "DIALED"), ("03-1234567", "RECEIVED"), ("050-0000002", "MISSED"), ("050-0000002", "DIALED"), ("050-0000002", "RECEIVED"), ("050-0000001", "DIALED"))): app._book.add_call(app._phone.mac, n, k, f"20261223T1{i}2000")
    for i, c in enumerate(app._book.calls(app._phone.mac)): c["secs"] = {"RECEIVED": 95 + 40 * i, "DIALED": 12 + 130 * i}.get(c["kind"], 0)
    app._refresh_calls()
def window():           # רק החלון והאייקון, בלי שיחה
    app.protocol("WM_DELETE_WINDOW", app._to_tray); app._tray_event("show"); lengths()
def settings():         # חלון ההגדרות פתוח; אחרי שסוגרים אותו סבא מתקשר, ואז ההגדרות שוב
    app._settings["announce"] = "once"; app._open_options(); app.after(500, closed)
def closed():
    if app._options_win.winfo_exists(): return app.after(500, closed)
    ring(); app.after(1500, ended)
def ended():
    if app._call: return app.after(500, ended)
    app.after(1500, settings)
def ring(): app._phone.win.send("ring")
def waiting(): return app._call and app._call["status"] == "Incoming"
def first():            # סבא מוותר אחרי 9 שניות: החלונית יוצאת לבד
    ring(); app.after(9000, lambda: waiting() and app._phone.win.send("end")); app.after(14000, second)
def second():           # ואז מתקשר שוב, ומחכה לתשובה
    if app._call: return app.after(1000, second)
    ring(); app.after(120000 if "long" in sys.argv else 45000, lambda: waiting() and app._phone.win.send("end")); app.after(5000, finish)
def finish(): app.after(1500, app.on_close) if not app._call else app.after(500, finish)
app.after(500, go); app.after(900000 if {"settings", "window"} & set(sys.argv) else 300000, app.on_close); app.mainloop()
