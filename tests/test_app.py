import os, sys
sys.stdout = sys.stderr = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "result.txt"), "w", encoding="utf-8", buffering=1)
import time, socket, threading, queue
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
import phone_backend as pb
import main; import no_sound; no_sound.patch(main); main.BTPhoneApp._in_sight = lambda s: False      # החלונית נבדקת כאילו החלון הראשי סגור
fake = [sys.executable, os.path.join(H, "fake_bridge.py")]
asked = []
main.messagebox.askyesno = lambda *a: asked.append(a) or False
main.messagebox.showerror = lambda *a: asked.append(a)
main.CONTACTS_PATH = os.path.join(H, "contacts_test.json"); main.SETTINGS_PATH = os.path.join(H, "settings_test.json")
for p in (main.CONTACTS_PATH, main.SETTINGS_PATH):
    if os.path.exists(p): os.remove(p)
main.messagebox.showwarning = lambda *a: asked.append(a)
sounds = []; main.ringer.winsound.PlaySound = lambda *a: sounds.append(a[0])
main.install.autostart = lambda on=None: False
main.AUTO_WAIT = 200

def pump(app, cond, t=8):
    end = time.time() + t
    while time.time() < end:
        app.update()
        if cond(): return
        time.sleep(.02)
    raise AssertionError("timeout")

real_setup = main.BTPhoneApp._first_setup
main.BTPhoneApp._first_setup = lambda self: None; main.setup_bridge.call_bug = lambda: ""
app = main.BTPhoneApp()
app._phone.close(); app._phone.win.exe = fake
time.sleep(.5); app.update(); app._devices = []
app._scan(); pump(app, lambda: app._devices)
assert app._devices[0][1] == "טלפון 4X4"
assert pb.mac_from_id(app._devices[0][0]) == "AA:BB:CC:DD:EE:FF"
app._connect(app._devices[0]); pump(app, lambda: app._phone.connected)
MAC = "AA:BB:CC:DD:EE:FF"; pump(app, lambda: app._settings["phones"] == [MAC]); assert app._phone.mac == MAC
t0 = time.time(); pump(app, lambda: len(app._tree.get_children()) == 3000 and app._calls_view.rows)
CV = app._calls_view; assert CV.rows[0]["name"] == "איש 5" and "לא נענתה" in CV.text(0), CV.text(0)
def pick(name):
    k = next(k for k, c in app._rows.items() if c["name"] == name); app._tree.selection_set(k); app.update()
pick("איש 5"); assert app._dial_buf.get() == "0520000005"
app._edit_contact(); f = app._form; f.entries[0].delete(0, "end"); f.entries[0].insert(0, "אבא"); f.ok()
assert app._book.find("+972520000005", MAC) == "אבא" and CV.rows[0]["name"] == "אבא"
main.messagebox.askyesno = lambda *a: True
pick("איש 6"); app._delete_contact(); assert len(app._tree.get_children()) == 2999
main.messagebox.askyesno = lambda *a: asked.append(a) or False
app._dial_buf.set("050-000-0000"); app._add_contact(); app._form.entries[0].insert(0, "בדיקה"); app._form.ok()
app._import_phone(); pump(app, lambda: "3000 אנשי קשר" in app._debug_box.get("1.0", "end").split("בדיקה")[-1]); time.sleep(.3); app.update()
names = {c["name"] for c in app._rows.values()}; assert {"אבא", "בדיקה"} <= names and "איש 6" not in names
t = time.time(); app._search_var.set("אבא"); app.update(); assert len(app._tree.get_children()) == 1 and time.time() - t < 1; app._search_var.set("")
print("contacts and calls OK")
dialed = []; real_dial = app._dial; app._dial = lambda: dialed.append(1)
class E: pass
E.widget = app._search_entry._entry; app._dial_buf.set("050-000-0000"); app._enter(E); assert not dialed
app._dial_buf.set(""); E.widget = app._dial_entry._entry; app._enter(E); assert not dialed
app._dial = real_dial; app._dial_buf.set("050-000-0000"); app.deiconify(); app.update(); app._dial_entry._entry.event_generate("<Return>")
pump(app, lambda: "הקול במחשב" in app._lbl_audio_status.cget("text"))
assert app._lbl_caller.cget("text") == "בדיקה" and app._popup.shown
assert app._dial_buf.get() == ""; app._key_press("5"); assert app._dial_buf.get() == "5"
app._toggle_mute(); pump(app, lambda: "mute: Succeeded" in app._debug_box.get("1.0", "end"))
app.update(); time.sleep(.3); app.update()
panel = app._btn_mute.master.master; assert panel.winfo_ismapped() and app._tab == "dial"; app._open_tab("people"); app.update()
b2 = next(b for b in app._pages["people"].winfo_children() if getattr(b, "_text", "") == "חייג"); assert b2.winfo_rooty() + b2.winfo_height() <= b2.master.winfo_rooty() + b2.master.winfo_height(), "כפתור נחתך"
assert app._tree.winfo_height() > 120, app._tree.winfo_height()
app._open_tab("dial"); app.update(); bottom = app._btn_mute.winfo_rooty() + app._btn_mute.winfo_height()
assert bottom <= panel.winfo_rooty() + panel.winfo_height(), "כפתורי הקול נחתכים"
assert not app._tech.winfo_ismapped() and "Succeeded" not in app._notice.cget("text")
app._open_options(); app.update(); app._options_win.tech.toggle(); app.update(); time.sleep(.2); app.update(); assert app._debug_box.winfo_height() > 50 and app._load_settings()["show_tech"]
app._options_win.tech.toggle(); app.update(); assert not app._tech.winfo_ismapped(); app._close_options()
print("layout OK")
app._phone.win.send("heard"); pump(app, lambda: "יש קול" in app._lbl_audio_status.cget("text"))
pump(app, lambda: "פעילה  0:" in app._lbl_call_state.cget("text"), 3)
app._phone.win.send("lost"); pump(app, lambda: "מתחבר שוב" in app._lbl_status.cget("text"))
app._phone.win.send("back"); pump(app, lambda: "מחובר:" in app._lbl_status.cget("text"))
print("sound and link OK")
app._hangup(); pump(app, lambda: app._call is None); assert app._book.calls(MAC)[0]["kind"] == "DIALED" and app._book.calls(MAC)[0]["secs"] >= 1 and "משך 0:" in CV.text(0), CV.text(0);
# שיחות מאוחדות לפי איש קשר: פתיחה, חיוג בלחיצה נוספת, גלילה וסגירה
import calls_view as cv
app.deiconify(); app._open_tab("calls"); app.update(); saved = app._book.data["phones"][MAC]["calls"]; before = app._dial_buf.get(); real_dial = app._dial; dialed = []; app._dial = lambda: dialed.append(app._dial_buf.get())
app._book.add(MAC, "אמא", "050-7777777"); app._book.add(MAC, "אמא", "02-7777777"); app._book.data["phones"][MAC]["calls"] = []
for q in range(3): app._book.add_call(MAC, f"03-800000{q}", "MISSED", f"20261220T10{q}000")
for q in range(8): app._book.add_call(MAC, "02-7777777" if q == 6 else "+972507777777", ("DIALED", "RECEIVED", "MISSED")[q % 3], f"20261221T1{q}0000", q)
app._refresh_calls(); app.update(); assert len(CV.groups) == 4 and CV.rows[0]["name"] == "אמא" and len(CV.groups[0]) == 8 and "10:70" not in CV.text(0)
def at(y, kind="<Button-1>", **kw): CV.canvas.event_generate(kind, x=60, y=int(y * CV.k), **kw); app.update()
shown = lambda: [CV.canvas.itemcget(t, "text") for t in CV.canvas.find_all() if CV.canvas.type(t) == "text"]
assert any("(8)" in t for t in shown()); at(75); assert CV.selected == 1 and app._dial_buf.get() == "03-8000002" and not dialed
at(25); assert CV.selected == 0 and not dialed and any("יצאו 3" in t for t in shown()) and any("לא נענו 2" in t for t in shown())
assert sum("21/12" in t for t in shown()) == 6; at(50 + 26 + 10, "<MouseWheel>", delta=-120); assert CV.offset == 1
at(50 + 10); assert not dialed and CV.selected == 0; at(50 + 26 + 10); assert dialed == ["02-7777777"], dialed
at(25); assert len(dialed) == 2 and "7777777" in dialed[-1]; app._refresh_calls(); assert CV.selected == 0
app._book.add_call(MAC, "03-8000001", "DIALED", "20261222T100000", 3); app._refresh_calls(); assert CV.selected == 1 and CV.rows[1]["name"] == "אמא", "הרשימה הפתוחה קפצה לאיש אחר"
app._lbl_caller._label.event_generate("<Button-1>"); app.update(); assert CV.selected is None
at(25); at(340); assert CV.selected is None or CV.selected == 0; app._calls_view.close(); dialed.clear()
at(75); CV.canvas.event_generate("<Double-1>", x=60, y=int(75 * CV.k)) if False else CV._again(None); assert dialed == [CV.rows[1]["number"]]; CV._again(None); assert len(dialed) == 1
app._phone.call_status = "Talking"; CV._click(type("E", (), {"x": 60, "y": int(75 * CV.k) - CV.canvas.canvasy(0)})); assert len(dialed) == 1 and CV.selected == 1, "לחיצה אחת באמצע שיחה חייגה"; CV._again(None); assert len(dialed) == 2, "לחיצה כפולה באמצע שיחה לא חייגה"; app._phone.call_status = ""; app._dial = real_dial; CV.close()
app._book.data["phones"][MAC]["calls"] = saved; app._refresh_calls(); app._dial_buf.set(before)
print("grouped calls OK")
app._dial_buf.set(""); assert app._dial_buf.get() == ""
app._dial_buf.set("02")
app._to_tray(); app.update(); assert app.state() == "withdrawn"
app._book.add(MAC, "סבתא", "03-1234567"); app._phone.win.send("ring"); pump(app, lambda: app._popup.shown); app.update()
import popup
P = app._popup; pump(app, P.visible); pump(app, lambda: P._move is None)
import ctypes; dwm = ctypes.WinDLL("dwmapi"); dwm.DwmFlush(); t = time.perf_counter(); dwm.DwmFlush(); slow = time.perf_counter() - t > .05; slow and print("the screen is off, frames were not checked")
assert P.info[1] == "סבתא" and P.info[3] and app.state() == "withdrawn" and (slow or len(P.frames) >= popup.SLIDE * 20), len(P.frames)        # לפחות 20 תמונות בשנייה לאורך התנועה: גם במכונה איטית זו אנימציה ולא קפיצה
import ctypes; from ctypes import wintypes; import popup; r = wintypes.RECT(); ctypes.windll.user32.SystemParametersInfoW(0x30, 0, ctypes.byref(r), 0)
bottom = P.y + round((popup.H + popup.PAD) * P.k); assert r.left <= P.x + popup.PAD * P.k < r.left + 40 and r.bottom - 60 < bottom <= r.bottom, (P.x, P.y, r.bottom)
def click(tag): main.tray.u32.PostMessageW(P.hwnd, 0x202, 0, round((popup.PAD + 52) * P.k) << 16 | round((popup.PAD + popup.SPOTS[tag]) * P.k))
click("mute"); pump(app, lambda: sounds[-1] is None); assert not app._muted and P.info[4]
click("mute"); pump(app, lambda: sounds[-1] == main.ringer.DEFAULT); assert not P.info[4]
click("mute"); pump(app, lambda: sounds[-1] is None)
app._popup_mute(); assert sounds[-1] == main.ringer.DEFAULT and not app._muted
click("hangup"); pump(app, lambda: not app._ring_flash and not P.shown); pump(app, lambda: not P.visible(), 2); assert app._book.calls(MAC)[0]["kind"] == "MISSED"; assert app._dial_buf.get() == "02"
R = app._ringer; speech = lambda: str(sounds[-1]).startswith(os.path.join(H, "speech"))
def incoming(): app._phone.win.send("ring"); pump(app, lambda: app._ring_flash)
def ended(): app._hangup(); pump(app, lambda: app._call is None); assert sounds[-1] is None
app._open_options(); app.update(); app._options_win.announce.set("once"); app._choose_announce(); assert app._load_settings()["announce"] == "once"
incoming(); assert app._announcement() == "שיחה נכנסת מסבתא"; pump(app, speech); pump(app, lambda: sounds[-1] == main.ringer.DEFAULT, 5)
ended(); incoming(); pump(app, speech); app._popup_mute(); n = len(sounds)
e = time.time() + 4
while time.time() < e: app.update(); time.sleep(.02)
assert len(sounds) == n and sounds[-1] is None, "הושתק ובכל זאת צלצל"
ended(); app._settings["announce"] = "always"; incoming(); pump(app, speech); app._popup_mute(); app._popup_mute(); pump(app, speech); ended()
real_voice = main.ringer.VOICE; main.ringer.VOICE = "missing.exe"; app._book.add(MAC, "Dan", "03-1234567")
incoming(); assert app._announcement() == "שיחה נכנסת מ-Dan"; pump(app, lambda: sounds[-1] == main.ringer.DEFAULT, 2); ended(); main.ringer.VOICE = real_voice
import shutil, tempfile; tmp = tempfile.mkdtemp(); mine = os.path.join(tmp, "הצלצול שלי.mp3"); shutil.copy(os.path.join(H, "tone.mp3"), mine)
main.filedialog.askopenfilename = lambda **k: mine
app._choose_ring(main.FROM_FILE); pump(app, lambda: app._settings["ring_name"] == "הצלצול שלי"); os.remove(mine)
app._settings["announce"] = "off"; app._book.add(MAC, "סבתא", "03-1234567"); incoming(); assert sounds[-1] == R.copy and os.path.getsize(R.copy) > 100000; ended()
bad = os.path.join(tmp, "bad.mp3"); open(bad, "w").write("x"); main.filedialog.askopenfilename = lambda **k: bad; size = os.path.getsize(R.copy)
app._choose_ring(main.FROM_FILE); pump(app, lambda: "לא הצלחתי" in app._options_win.ring_note.cget("text")); assert os.path.getsize(R.copy) == size and app._load_settings()["ring_name"] == "הצלצול שלי"
app._choose_ring("צלצול 5"); pump(app, lambda: app._settings["ring_name"] == "צלצול 5"); app._options_win.destroy()
os.remove(R.copy); shutil.rmtree(os.path.join(H, "speech")); shutil.rmtree(tmp)
print("ringtone and speech OK")
main.tray.tell_running(main.tray.WM_SHOW); pump(app, lambda: app.state() == "normal")
def tap(): main.tray.u32.PostMessageW(app._tray.hwnd, main.tray.WM_TRAY, 0, 0x202)
def rest(t=.7):
    e = time.time() + t
    while time.time() < e: app.update(); time.sleep(.02)
rest(); app._open_options(); tap(); pump(app, lambda: app.state() == "withdrawn"); assert not app._options_win.winfo_exists()
rest(); tap(); pump(app, lambda: app.state() == "normal"); rest()
tap(); tap(); rest(.4); assert app.state() == "withdrawn", "לחיצה כפולה"
rest(); tap(); tap(); rest(.4); assert app.state() == "normal"
cover = main.ctk.CTkToplevel(app); cover.geometry(f"{app.winfo_width() + 100}x{app.winfo_height() + 100}+{app.winfo_rootx() - 40}+{app.winfo_rooty() - 40}"); cover.attributes("-topmost", True); rest()
assert not main.tray.in_view(app.winfo_id()); tap(); rest(.4); assert app.state() == "normal"; cover.destroy(); rest()
print("popup and tray OK")
# חיבור לבד: שני טלפונים מוכרים, הראשון בתור לא זמין
app._settings["phones"][:] = ["11:22:33:44:55:66", MAC]; app._phone.release(); pump(app, lambda: not app._phone.connected)
pump(app, lambda: app._settings["phones"][0] == MAC); assert app._phone.mac == MAC and app._fail_win is None
app._disconnect(); pump(app, lambda: not app._phone.connected)
e = time.time() + 1
while time.time() < e: app.update(); time.sleep(.02)
assert not app._phone.connected, "התחבר אחרי שהמשתמש ניתק"
app._connect(app._devices[0]); pump(app, lambda: app._phone.connected); app._auto = False
# לחיצה על טלפון ברשימה: מעבר לשני, לחיצה על המחובר, חסימה באמצע שיחה
def tapdev(i): app.deiconify(); app._open_tab("phone"); app.update(); app._dev_rows[i][2]._label.event_generate("<Button-1>")
def state(i): return app._dev_rows[i][2].cget("text")
pump(app, lambda: "מחובר" in state(0)); assert not state(1), (state(0), state(1))
n = app._attempt; tapdev(0); app.update(); assert app._attempt == n and app._phone.connected
app._phone.win.send("ring"); pump(app, lambda: app._call); tapdev(1); app.update(); assert app._phone.mac == MAC and not app._next
app._hangup(); pump(app, lambda: app._call is None)
def seen(tree): return " ".join(c["name"] for c in tree.rows) if tree is CV else " ".join(str(tree.item(k, "values")) for k in tree.get_children())
app._phone.win.close(); app._phone.win.exe = fake + ["busy"]; pump(app, lambda: not app._phone.connected); tapdev(0); pump(app, lambda: app._phone.connected)
pump(app, lambda: app._todo == [] and not app._sync_job); assert "אבא" in seen(CV)
tapdev(1); assert not app._tree.get_children() and not CV.rows, "נשאר מידע של הטלפון הקודם"
pump(app, lambda: "חנות" in seen(app._tree) and "חנות" in seen(CV)); assert "חנות" in seen(app._tree) and "חנות" in seen(CV) and "איש" not in seen(app._tree) + seen(CV)
tapdev(0); app.update(); assert len(app._tree.get_children()) > 2900; pump(app, lambda: app._phone.mac == MAC)
print("switching phones OK")
tapdev(1); pump(app, lambda: app._phone.mac == "11:22:33:44:55:66" and "מחובר" in state(1)); assert not state(0) and not app._busy and app._fail_win is None
app._auto = False; app._disconnect(); pump(app, lambda: not app._phone.connected and not state(1))
app._phone.win.close(); app._phone.win.exe = fake + ["hang"]; tapdev(1); pump(app, lambda: "ניסיון 2" in app._lbl_status.cget("text")); assert "מתחבר" in state(1)
app._phone.win.exe = fake; tapdev(0); pump(app, lambda: app._phone.mac == MAC and "מחובר" in state(0)); assert not state(1) and app._fail_win is None; app._auto = False
print("auto connect and device list OK")
time.sleep(.2); app.update(); app._phone.win.close(); pump(app, lambda: not app._phone.connected)
app._settings["phones"].clear()
app._phone.win.exe = fake + ["deny"]; app._connect(app._devices[0])
pump(app, lambda: app._fail_win is not None); app.update(); time.sleep(.3); app.update()
w = app._fail_win; btns = [c for c in w.winfo_children() if isinstance(c, main.ctk.CTkButton)]
assert "שיחות טלפון" in app._debug_box.get("1.0", "end") and len(btns) == 4
assert btns[-1].winfo_y() + btns[-1].winfo_height() <= w.winfo_height(), "כפתור נחתך"
# חיוג בלבד שנכשל: יש התקדמות, והתוכנה חוזרת להגיב
class Dead:
    def __init__(self, *a): pass
    settimeout = close = lambda *a: None
    def connect(self, a): time.sleep(.04); raise OSError("refused")
real = pb.socket.socket; pb.socket.socket = Dead; btns[-1].invoke()
pump(app, lambda: "חיוג בלבד" in app._lbl_status.cget("text"))
pump(app, lambda: app._fail_win is not None); pb.socket.socket = real
assert not app._busy
# Windows שלא עונה: "נתק" משחרר מיד
app._phone.win.close(); app._phone.win.exe = fake + ["hang"]; app._connect(app._devices[0])
pump(app, lambda: "ניסיון 2 מתוך 6" in app._lbl_status.cget("text")); app._disconnect()
pump(app, lambda: app._phone.win._proc.poll() is not None)
assert not app._busy; assert not asked, asked
print("failure handling OK")
# הכנה חד-פעמית: מתג כבוי, המשתמש מפעיל, התוכנה נרשמת וסורקת לבד
main.BTPhoneApp._first_setup = real_setup
sb = main.setup_bridge; state = {"dev": False, "reg": 0}
sb.developer_mode = lambda: state["dev"]
def reg():
    assert app._phone.win._proc is None, "הרכיב עדיין פועל בזמן העדכון"
    state["reg"] += 1; app._phone.win.exe = fake; return ""
sb.register = reg
app._phone.win.close(); app._phone.win.exe = fake + ["nopkg"]; app._setup_done = False
app._scan(); pump(app, lambda: app._setup_win is not None)
time.sleep(.3); app.update(); assert state["reg"] == 0
w = app._setup_win; btn = w.winfo_children()[-1]
assert btn.winfo_y() + btn.winfo_height() <= w.winfo_height(), "כפתור ההכנה נחתך"
app._devices = []; state["dev"] = True
pump(app, lambda: "ההכנה הושלמה" in app._debug_box.get("1.0", "end") and app._devices)
assert state["reg"] == 1 and not w.winfo_exists()
print("setup OK")
# רישום שבור: ההפעלה נכשלת, והתוכנה מתקינה מחדש לבד
app._phone.win.close(); app._phone.win.exe = ["no_such_program.exe"]; app._setup_done = app._installed = False; app._devices = []
app._scan(); pump(app, lambda: app._devices); assert state["reg"] == 2
assert app._btn_scan.cget("state") == "normal" and not asked, asked
print("repair OK")
app.on_close(); [os.remove(p) for p in (main.CONTACTS_PATH, main.SETTINGS_PATH) if os.path.exists(p)]
print("UI flow OK")

# גיבוי AT: טלפון מדומה מעל זוג שקעים
ev = queue.Queue(); at = pb.AtDialer(ev.put); a, b = socket.socketpair(); at._sock = a
def phone():
    while (d := b.recv(100)):
        c = d.decode().strip()
        if c == "AT+CIND=?": b.sendall(b'\r\n+CIND: ("service",(0,1)),("call",(0,1)),("callsetup",(0-3))\r\n\r\nOK\r\n')
        elif c == "AT+CIND?": b.sendall(b"\r\n+CIND: 1,0,0\r\n\r\nOK\r\n")
        elif c.startswith("ATD"): b.sendall(b"\r\nOK\r\n\r\n+CIEV: 3,2\r\n\r\n+CIEV: 2,1\r\n\r\n+CIEV: 3,0\r\n")
        elif c == "AT+CHUP": b.sendall(b"\r\nOK\r\n\r\n+CIEV: 2,0\r\n")
threading.Thread(target=phone, daemon=True).start()
threading.Thread(target=at._read, args=(a,), daemon=True).start()
for c in ("AT+CIND=?", "AT+CIND?"): assert at.send(c)
at.number = "123"; at.send("ATD123;"); at.send("AT+CHUP")
got = [ev.get(timeout=3)["status"] for _ in range(3)]
assert got == ["Dialing", "Talking", "Ended"], got
b.shutdown(socket.SHUT_WR); assert ev.get(timeout=3)["event"] == "disconnected"
print("AT fallback OK")
