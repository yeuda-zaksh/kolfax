"""קו שנתקע: רענון לבד, והפרדת הקריאה מהטלפון מהשיחות."""
import os, sys, time
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
sys.stdout = sys.stderr = open(os.path.join(H, "result_more.txt"), "w", encoding="utf-8", buffering=1)
import main
import no_sound; no_sound.patch(main)
main.BTPhoneApp._in_sight = lambda s: False      # החלונית נבדקת כאילו החלון הראשי סגור
fake = [sys.executable, os.path.join(H, "fake_bridge.py")]
main.CONTACTS_PATH = os.path.join(H, "contacts_more.json"); main.SETTINGS_PATH = os.path.join(H, "settings_more.json")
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
"""הרחבה בחלונית: מקלדת והקלטה."""
import popup, tempfile, wave, struct, math, subprocess, shutil
P = app._popup; sent = []; ph.dtmf = sent.append; R = main.recorder; R.FOLDER = tempfile.mkdtemp(); tips = []; app._tray.set_tip = lambda *a: tips.append(a)
def click(tag, msg=0x202):
    if tag == "more": x, y = popup.MORE[:2]
    elif tag in popup.SPOTS: x, y = popup.SPOTS[tag], 52
    else: x, y = popup.panel_spots(P.keypad, P.extra, P.typed)[tag][:2]; y -= popup.GAP + popup.TOOLS_H + (popup.PAD_H if P.keypad else 0)
    main.tray.u32.PostMessageW(P.hwnd, msg, 0, (round((popup.PAD + y) * P.k) + P._above()) << 16 | round((popup.PAD + x) * P.k)); rest(.4); pump(app, lambda: not P._grow)
def bottom(): return P.y + P._surface.h
app._to_tray(); ph.win.send("ring"); pump(app, lambda: P.shown and not P._move and P.visible()); low = bottom()
click("more"); assert not P.open, "אין הרחבה בזמן צלצול"
app._answer(); pump(app, lambda: app._call["status"] == "Talking"); rest(.2); click("more"); assert P.open and not P.keypad and bottom() == low and not P._grow
click("pad"); assert P.keypad and bottom() == low, (bottom(), low)
for ch in "120#": click("key" + ch)
assert sent == list("120#") and P.typed == "120#", (sent, P.typed); assert P._hit(round((popup.PAD - popup.GAP - popup.TOOLS_H - popup.PAD_H + 128) * P.k + P._above()) << 16 | round((popup.PAD + popup.PANEL_W / 2) * P.k)) == "key5"
click("mute"); assert app._muted                    # המיקרופון מושתק: לא נשמר קול מהחדר
wav = os.path.join(H, "quiet.wav")
with wave.open(wav, "wb") as f: f.setparams((1, 2, 44100, 0, "NONE", "")); f.writeframes(b"".join(struct.pack("<h", round(12000 * math.sin(i * .0627))) for i in range(44100 * 3)))
click("rec"); pump(app, lambda: app._rec_since); rest(.3); assert P.rec.startswith("●")
play = subprocess.Popen([sys.executable, "-c", f"import winsound; winsound.PlaySound({wav!r}, 0x20000)"], creationflags=0x08000000); rest(4)
P._paint(); im = P._compose(); click("rec"); pump(app, lambda: not app._recorder.active and not app._rec_since); play.wait(); os.remove(wav)
name, = os.listdir(R.FOLDER); f = wave.open(os.path.join(R.FOLDER, name)); n = f.getnframes(); d = struct.unpack(f"<{n}h", f.readframes(n)); f.close()
print(name, "secs", n / 16000, "peak", max(map(abs, d)), "tip", tips[-1][-1]); assert 4 < n / 16000 < 6.5
loud = [i for i in range(0, n, 160) if max(map(abs, d[i:i + 160])) > 60]; print("tone secs", len(loud) / 100); assert no_sound.SILENT or "nosound" in sys.argv or 2.5 < len(loud) / 100 < 3.4
if no_sound.SILENT: print("SKIPPED (no sound device): the recorded tone was not checked")
click("rec"); pump(app, lambda: app._rec_since); app._hangup(); pump(app, lambda: not app._call and not app._recorder.active, 5); assert len(os.listdir(R.FOLDER)) == 2, "ניתוק עוצר ושומר"
rest(.6); assert not P.visible(); ph.win.send("ring"); pump(app, lambda: P.shown); assert not P.open and not P.typed; app._hangup(); pump(app, lambda: not app._call)
main.ringer.VOICE = "missing.exe"; ph.win.send("answer"); pump(app, lambda: app._call); app._toggle_record(); rest(.2); assert "לא הצליחה" in tips[-1][-1] and not app._recorder.active; app._hangup(); pump(app, lambda: not app._call)
assert (5, "הקלטות שיחות", False) in app._tray_menu(); app.on_close(); shutil.rmtree(R.FOLDER); [os.remove(p) for p in (main.CONTACTS_PATH, main.SETTINGS_PATH) if os.path.exists(p)]
print("expand, keypad and recording OK")
