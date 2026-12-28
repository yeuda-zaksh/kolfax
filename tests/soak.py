"""קו שנתקע: רענון לבד, והפרדת הקריאה מהטלפון מהשיחות."""
import os, sys, time
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
sys.stdout = sys.stderr = open(os.path.join(H, "result_soak.txt"), "w", encoding="utf-8", buffering=1)
import main
fake = [sys.executable, os.path.join(H, "fake_bridge.py")]
main.CONTACTS_PATH = os.path.join(H, "contacts_soak.json"); main.SETTINGS_PATH = os.path.join(H, "settings_soak.json")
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
import ctypes, faulthandler; faulthandler.enable(sys.stderr)
k, u = ctypes.windll.kernel32, ctypes.windll.user32; k.GetCurrentProcess.restype = ctypes.c_void_p
def use():
    h = ctypes.c_void_p(k.GetCurrentProcess()); n = ctypes.c_ulong(); k.GetProcessHandleCount(h, ctypes.byref(n))
    return u.GetGuiResources(h, 0), u.GetGuiResources(h, 1), n.value, len(app.tk.call("after", "info")), main.threading.active_count()
app._to_tray(); end = time.time() + 50; n = 0
while time.time() < end:
    ph.win.send("ring"); pump(app, lambda: app._call); rest(.6); ph.win.send("answer"); rest(.4); app._toggle_mute(); rest(.3)
    app._talk_tick(app._call); app._hangup(); pump(app, lambda: not app._call); rest(.6); n += 1
    if n % 5 == 1: print(n, "gdi,user,handles,after,threads", use())
print("soak OK", n); app.on_close()
