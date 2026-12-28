"""קו שנתקע: רענון לבד, והפרדת הקריאה מהטלפון מהשיחות."""
import os, sys, time
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
sys.stdout = sys.stderr = open(os.path.join(H, "result_line.txt"), "w", encoding="utf-8", buffering=1)
import main
fake = [sys.executable, os.path.join(H, "fake_bridge.py")]
main.CONTACTS_PATH = os.path.join(H, "contacts_line.json"); main.SETTINGS_PATH = os.path.join(H, "settings_line.json")
for p in (main.CONTACTS_PATH, main.SETTINGS_PATH):
    if os.path.exists(p): os.remove(p)
for f in ("askyesno", "showerror", "showwarning"): setattr(main.messagebox, f, lambda *a: print("box", a))
main.ringer.winsound.PlaySound = lambda *a: None; main.install.autostart = lambda on=None: False
main.BTPhoneApp._first_setup = lambda self: None; main.setup_bridge.call_bug = lambda: ""
def pump(app, cond, t=8):
    end = time.time() + t
    while time.time() < end:
        app.update()
        if cond(): return
        time.sleep(.02)
    raise AssertionError("timeout")
def rest(t=.7):
    end = time.time() + t
    while time.time() < end: app.update(); time.sleep(.02)
def linked(): pump(app, lambda: ph.connected and "מחובר:" in app._lbl_status.cget("text") and not app._busy); rest(.2)
app = main.BTPhoneApp(); app._auto = False; app._phone.close(); app._phone.win.exe = fake; rest(.5); app._devices = []
app._scan(); pump(app, lambda: app._devices); ph = app._phone; MAC = "AA:BB:CC:DD:EE:FF"
def tapdev(i): app._pick_device(app._devices[i])
app._connect(app._devices[0]); linked(); rest(2.6)
# הקו נתקע: רענון לבד, פעם אחת, בלי לאבד את החיבור ובלי לקרוא שוב את אנשי הקשר
ph = app._phone; text = lambda: app._debug_box.get("1.0", "end"); pump(app, lambda: not app._todo and not app._sync_job)
ph.win.exe = fake + ["drop"]; ph._repaired = -1e9; ph.win.close(); pump(app, lambda: not ph.connected); tapdev(0); linked(); pump(app, lambda: not app._todo and not app._sync_job)
old = ph.win._proc; n = text().count("חודש"); app._dial_buf.set("03-1234567"); app._dial(); pump(app, lambda: text().count("חודש") == n + 1)
assert ph.connected and ph.mac == MAC and ph.win._proc is not old and old.poll() is not None and "מחובר:" in app._lbl_status.cget("text") and not ph._repair and not app._sync_job
old = ph.win._proc; app._busy = ""; app._dial_buf.set("03-1234567"); app._dial(); rest(1); assert ph.win._proc is old and ph.connected, "רענון חוזר תוך דקה"
ph.win.exe = fake; ph._repaired = ph._ended = -1e9; ph.win.send("blind"); pump(app, lambda: text().count("חודש") == n + 2)
app._busy = ""; app._dial_buf.set("03-1234567"); ph._repaired = -1e9; app._dial(); pump(app, lambda: app._call); app._hangup(); pump(app, lambda: not app._call); rest(.5); assert not ph._repair and text().count("חודש") == n + 2, "ניתוק רגיל לא מרענן"
# רענון שנכשל: מנותק, לא נתקע
ph.win.exe = fake + ["deny"]; ph._repaired = ph._ended = -1e9; app._auto = False; ph.win.send("blind"); pump(app, lambda: not ph.connected); assert not ph._repair
ph.win.close(); ph.win.exe = fake + ["hang"]; app._connect(app._devices[0]); rest(.3); app._disconnect(); ph.win.exe = fake; rest(.5); app._connect(app._devices[0]); linked()
ph.win.exe = fake + ["hang"]; ph._repaired = ph._ended = -1e9; app._auto = False; ph.win.send("blind"); pump(app, lambda: ph._repair == "connecting"); app._disconnect(); pump(app, lambda: not ph.connected and not ph._repair)
ph.win.exe = fake; app._connect(app._devices[0]); linked(); rest(3); pump(app, lambda: not app._todo and not app._sync_job); old = ph.win._proc
ph.side.send("die"); rest(1); assert ph.connected and ph.win._proc is old, "תקלה בקריאה פגעה בשיחות"; app._fetch("calls"); pump(app, lambda: not app._todo and not app._sync_job); assert ph.connected and ph.win._proc is old
ph.win.exe = fake
handle = app._handle; app._eq.put(("call", None)); rest(.3); app._eq.put(("debug", "עדיין חי")); pump(app, lambda: "עדיין חי" in text())
print("line repair OK")
app.on_close(); [os.remove(p) for p in (main.CONTACTS_PATH, main.SETTINGS_PATH) if os.path.exists(p)]
print("closed OK")
