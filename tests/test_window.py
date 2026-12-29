"""החלון הקטן והלשוניות, מענה בהמתנה, "מה חדש", אזהרת התקלה של Windows, וחיוג אחד בכל פעם."""
import faulthandler, json, os, shutil, sys, tempfile, time
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
sys.stdout = sys.stderr = open(os.path.join(H, "result_window.txt"), "w", encoding="utf-8", buffering=1)
faulthandler.dump_traceback_later(115, exit=True, file=sys.stdout)
import main, popup; D = tempfile.mkdtemp(); SET = os.path.join(D, "settings.json"); V = main.setup_bridge.VERSION; main.BTPhoneApp._in_sight = lambda s: False      # החלונית נבדקת כאילו החלון הראשי סגור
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

# התקנה ראשונה: בלי "מה חדש". החלון קטן, ובכל לשונית הכול נכנס
make(); k = app._get_window_scaling(); assert not box() and app.winfo_width() <= 420 * k and app.winfo_height() <= 680 * k, (app.winfo_width(), app.winfo_height())
for name, *_ in main.TABS:
    app._open_tab(name); rest(.15); assert app._tab == name and [n for n, p in app._pages.items() if p.winfo_ismapped()] == [name], name; inside(app)
assert app._options_win.winfo_exists(); app._open_tab("dial"); assert not app._options_win.winfo_exists(); print("tabs OK")
size = app.winfo_height(); app._strip(app._btn_bug, True); app._strip(app._btn_update, True); rest(); inside(app); assert app.winfo_height() > size; app._strip(app._btn_bug, False); app._strip(app._btn_update, False); rest(); assert abs(app.winfo_height() - size) <= 2; print("strips OK")
# חיוג מהרשימות, והמעבר למסך השיחה
app._book.add(ph.mac, "סבא", "03-1234567"); app._refresh_contacts(); app._open_tab("people"); rest(.1); button = next(b for b in app._pages["people"].winfo_children() if getattr(b, "_text", "") == "חייג")
button.invoke(); rest(.1); assert not app._call and "בחר קודם" in app._notice.cget("text"); app._tree.selection_set(next(iter(app._rows))); app.update(); button.invoke(); pump(lambda: app._call and app._call["status"] == "Talking"); assert app._tab == "dial"
long = "ישראל ישראלי מהמשרד הראשי בירושלים עיר הקודש"; app._call["name"] = long; app._show_state(app._call); rest(.1); inside(app); app._hangup(); pump(lambda: not app._call); print("dial from lists OK")

# מענה עם מוזיקה: כבוי ולא מופיע, מחכה לרכיב, ופועל
import subprocess; HM = main.holdmusic; REAL = subprocess.Popen; FLOG, STATE = os.path.join(D, "hold.log"), os.path.join(D, "mic.txt"); HM.state_file = lambda: STATE
os.environ.update(FAKE_LOG=FLOG, FAKE_CABLE=os.path.join(D, "cable"), FAKE_HOLD="")
subprocess.Popen = lambda a, **k: REAL([sys.executable, os.path.join(H, "fake_voice.py"), *a[1:]] if a[0] == main.ringer.VOICE and a[1] in ("hold", "cable", "keep", "restore") else a, **k)
hlog = lambda: open(FLOG).read().split() if os.path.exists(FLOG) else []
fresh(); app._open_tab("dial"); ph.win.send("ring"); pump(lambda: P.shown); assert P.info[3] is True and not app._btn_park.winfo_ismapped(), "כבוי, ובכל זאת מופיע"; app._hangup(); pump(lambda: not app._call)
app._open_tab("options"); O = app._options_win; rest(.3); assert not O.hold_row.winfo_children(); O.hold.toggle(); app.update(); assert app._load_settings()["hold"] and "VB-CABLE" in lines() and "עוד לא פועל" in O.hold_note.cget("text"); inside(app._box_win)
got = []; HM.fetch = lambda: got.append("fetch") or (_ for _ in ()).throw(OSError("x")); app._box_win.yes.invoke(); pump(lambda: box() and "אין אינטרנט" in lines()); app._box_win.no.invoke()
HM.fetch = lambda: "setup.exe"; HM.run_setup = lambda exe: False; O.hold_get.invoke(); app._box_win.yes.invoke(); pump(lambda: "לא אושרה" in O.hold_note.cget("text")); assert not app._cable
HM.run_setup = lambda exe: True; O.hold_get.invoke(); app._box_win.yes.invoke(); pump(lambda: box() and "הפעל מחדש" in app._box_win.winfo_children()[0].cget("text") + lines()); assert not app._cable; app._box_win.no.invoke()
ph.win.send("ring"); pump(lambda: P.shown); assert P.info[3] is True, "אין רכיב, ובכל זאת מופיע"; app._hangup(); pump(lambda: not app._call)
open(os.environ["FAKE_CABLE"], "w").close(); app._look_for_cable(); pump(lambda: app._cable); assert "מוכן" in O.hold_note.cget("text"); played = []; app._ringer.play = played.append
app._choose_tune("פעמונים"); pump(lambda: played); assert app._load_settings()["hold_name"] == "פעמונים"; played.clear()
mine = os.path.join(D, "הניגון שלי.mp3"); shutil.copy(os.path.join(H, "tone.mp3"), mine); main.filedialog.askopenfilename = lambda **k: mine; app._choose_tune(main.FROM_FILE); pump(lambda: played, 20); os.remove(mine); assert app._load_settings()["hold_name"] == "הניגון שלי" and O.tune.get() == "הניגון שלי"
bad = os.path.join(D, "bad.mp3"); open(bad, "w").write("x"); size_ = os.path.getsize(app._hold.path); main.filedialog.askopenfilename = lambda **k: bad; app._choose_tune(main.FROM_FILE); pump(lambda: "לא הצלחתי" in O.hold_note.cget("text"), 20); assert os.path.getsize(app._hold.path) == size_ and app._load_settings()["hold_name"] == "הניגון שלי"; inside(O.hold_row)
def tick(*flags, how=""): os.environ["FAKE_HOLD"] = how; os.path.exists(FLOG) and os.remove(FLOG); fresh(*flags); app._open_tab("dial"); ph.win.send("ring"); pump(lambda: P.shown and P.info[3] == "park" and P._move is None)
def tap(tag): x = popup.spots(P.info[3])[tag]; main.tray.u32.PostMessageW(P.hwnd, 0x202, 0, round((popup.PAD + 52) * P.k) << 16 | round((popup.PAD + x) * P.k))
kind = lambda: app._call and app._call.get("parked"); clean = lambda: "end" in hlog() and not os.path.exists(STATE)
tick(); tap("park"); pump(lambda: kind() == "music"); rest(1.2); assert "מוזיקה" in P.info[2] and P.info[5] == "back" and app._muted and os.path.exists(STATE) and "park" not in log() and "חזור לשיחה" in app._btn_answer.cget("text") and "מוזיקה" in app._lbl_call_state.cget("text"); inside(app)
tap("answer"); pump(lambda: not kind()); assert hlog() == ["take", "resume"] and not os.path.exists(STATE) and not app._muted and "פעילה" in P.info[0]; app._hangup(); pump(lambda: not app._call); pump(clean); print("music, back to the call OK")
tick(); tap("park"); pump(lambda: kind() == "music"); app._hangup(); pump(lambda: not app._call); pump(clean)                       # ניתוק באמצע המוזיקה
tick(); tap("park"); pump(lambda: kind() == "music"); ph.win.send("die"); pump(lambda: not ph.connected); pump(clean)                # הטלפון התנתק
tick(); tap("park"); pump(lambda: "take" in hlog()); app._hangup(); pump(lambda: not app._call); pump(clean)                         # ניתקו עוד לפני המענה
tick(how="nostart"); tap("park"); pump(lambda: kind() == "held"); assert "לא הופעלה" in log(); app._hangup(); pump(lambda: not app._call)
sent = []; tick(how="die"); old_mute = ph.mute; ph.mute = lambda on: (sent.append(on), old_mute(on)); tap("park"); pump(lambda: kind() == "music"); pump(lambda: kind() == "muted"); assert app._muted and "המוזיקה נעצרה" in log() and sent[-1:] == [True] and os.path.exists(STATE), "קודם משתיקים"; pump(lambda: "restore" in hlog() and not os.path.exists(STATE)); app._answer(); pump(lambda: not kind()); app._hangup(); pump(lambda: not app._call)
tick(); tap("park"); pump(lambda: kind() == "music"); app._hold.proc.kill(); pump(lambda: kind() == "muted"); pump(lambda: "restore" in hlog() and not os.path.exists(STATE)); app._hangup(); pump(lambda: not app._call); print("microphone always returns OK")
app._open_tab("options"); app._options_win.hold.deselect(); app._choose_hold(); fresh(); ph.win.send("ring"); pump(lambda: P.shown); assert P.info[3] is True; app._hangup(); pump(lambda: not app._call); app._settings["hold"] = True; os.environ["FAKE_HOLD"] = "nostart"; print("off means hidden OK")

# כשהמוזיקה לא נפתחת: המתנה רגילה, מהחלונית ומהחלון
def ring(*flags): fresh(*flags); app._open_tab("dial"); ph.win.send("ring"); pump(lambda: P.shown and P.info[3] == "park" and P._move is None)
def click(tag): x = popup.spots(P.info[3])[tag]; main.tray.u32.PostMessageW(P.hwnd, 0x202, 0, round((popup.PAD + 52) * P.k) << 16 | round((popup.PAD + x) * P.k))
parked = lambda: app._call and app._call.get("parked")
ring(); assert app._btn_park.winfo_ismapped() and not app._btn_dial_call.winfo_ismapped(); inside(app); click("park"); pump(parked); assert parked() == "held" and app._muted and P.info[5] == "back" and not P.info[3] and not app._ring_flash and not app._can_add()
rest(1.3); assert "בהמתנה" in P.info[0] and "0:0" in P.info[0] and not app._btn_dial_call.winfo_ismapped() and "חזור" in app._btn_answer.cget("text") and "לא שומע אותך" in log(); inside(app)
click("answer"); pump(lambda: app._call and not parked()); rest(); assert "resumed: held" in log() and not app._muted and "פעילה" in P.info[0] and app._call["status"] == "Talking"; app._hangup(); pump(lambda: not app._call); assert app._book.calls(ph.mac)[0]["kind"] == "RECEIVED"
ring("silent"); app._btn_park.invoke(); pump(parked); rest(); assert app._call["status"] == "Talking" and "בהמתנה" in P.info[0], "טלפון שלא מדווח על ההמתנה"; click("mute"); pump(lambda: not parked()); assert not app._muted; app._hangup(); pump(lambda: not app._call)
ring("nohold"); click("park"); pump(parked); assert parked() == "muted" and app._muted and "רק המיקרופון" in log(); rest(1.1); assert "לא שומע" in P.info[2]; app._answer(); pump(lambda: not parked()); app._hangup(); pump(lambda: not app._call)
ring("openmic"); click("park"); pump(lambda: "שומע אותך!" in log()); assert not parked() and not app._muted; app._hangup(); pump(lambda: not app._call)
ring("nopark"); click("park"); pump(lambda: "המענה בהמתנה לא הצליח" in log()); assert app._call["status"] == "Incoming" and app._ring_flash; app._hangup(); pump(lambda: not app._call)
ring("stuckhold"); click("park"); pump(parked); click("answer"); pump(lambda: "החזרה לשיחה לא הצליחה" in log()); assert parked() and app._muted; app._hangup(); pump(lambda: not app._call); assert not app._muted
ring(); click("park"); pump(lambda: app._call.get("was_held")); ph.win.send("pickup"); app._eq.put(("call", {"status": "Talking", "id": "1", "number": "031234567", "audio": "LocalDevice"})); pump(lambda: not parked()); assert not app._muted; app._hangup(); pump(lambda: not app._call); print("answer on hold OK")

# לחיצות חוזרות על חיוג, ו-Windows שאומר "הצליח" בלי שיחה
fresh("nocall")
for i in range(6): app._dial_buf.set("0501111111"); app._dialed = "", 0.0; app._dial(); rest(.05)
rest(1.5); assert log().count("dialed: 0501111111") == 1 and "עוד לא הסתיים" in log() and "dial: Succeeded" not in log() and "לא נפתחה שיחה" in log(), log()[-500:]
n = log().count("לא נפתחה"); fresh(); app._dial_buf.set("0502222222"); app._dial(); pump(lambda: app._call); app._hangup(); pump(lambda: not app._call); rest(1); assert log().count("לא נפתחה") == n; print("one dial OK")
# X באמצע שיחה: החלון נסגר, השיחה ממשיכה, והחלונית נשארת
fresh(); app.deiconify(); app._dial_buf.set("0504444444"); app._dialed = "", 0.0; app._dial(); pump(lambda: app._call and app._call["status"] == "Talking"); rest(.3); main.tray.u32.PostMessageW(int(app.wm_frame(), 16), 0x10, 0, 0); pump(lambda: app.state() == "withdrawn"); rest(1)
assert app._call["status"] == "Talking" and ph.connected and P.shown and P.visible(); app._tray_event("show"); rest(.2); assert app.state() == "normal" and app._call; app._hangup(); pump(lambda: not app._call); print("X keeps the call OK")
os.environ["FAKE_HOLD"] = ""; tick(); tap("park"); pump(lambda: kind() == "music"); app.on_close(); assert clean(), "דיבורית נסגרה, והמיקרופון לא חזר"
open(STATE, "w").write("x"); make(); pump(lambda: not os.path.exists(STATE)); app.on_close(); print("closing and starting again OK")
s = json.load(open(SET, encoding="utf-8")); s["hold"] = False; json.dump(s, open(SET, "w", encoding="utf-8"))

# עדכון: "מה חדש" פעם אחת, וכשהחלון סגור - רק כשפותחים אותו
s = json.load(open(SET, encoding="utf-8")); s.pop("news_seen", None); json.dump(s, open(SET, "w", encoding="utf-8")); news = open(main.NEWS_PATH, encoding="utf-8").read().strip().splitlines()
make(hidden=True); rest(1.2); assert not box() and app.state() == "withdrawn"; app._tray_event("show"); pump(box); assert len(app._box_win.lines) == len(news) and V[:4] in app._box_win.winfo_children()[0].cget("text"); rest(.2); inside(app._box_win)
app._box_win.no.invoke(); rest(); assert app._load_settings()["news_seen"] == V; app.on_close(); make(); rest(1.2); assert not box(); app.on_close(); print("news OK")

# התקלה של Windows: פס וחלון, ואחרי שיחה שעבדה לא אומרים יותר
class W: 
    build = 26200
ver, main.sys.getwindowsversion = main.sys.getwindowsversion, lambda: W; q, main.setup_bridge.winreg.QueryValueEx = main.setup_bridge.winreg.QueryValueEx, lambda *a: (UBR, 4)
for UBR, bad in ((10247, ""), (10248, "26200.10248"), (10252, "26200.10252"), (10253, "")): assert real_bug() == bad, UBR
W.build = 22631; UBR = 10250; assert real_bug() == ""; main.sys.getwindowsversion, main.setup_bridge.winreg.QueryValueEx = ver, q
main.setup_bridge.call_bug = lambda: "26200.10250"; make("nocall"); pump(box); rest(.2); assert app._btn_bug.winfo_ismapped() and "KB5143899" in lines(); inside(app._box_win); app._box_win.yes.invoke(); assert opened; rest(); app.on_close()
make("nocall"); rest(.8); assert not box() and app._btn_bug.winfo_ismapped(); app._dial_buf.set("0503333333"); app._dial(); pump(lambda: "הפס הכתום" in log()); app._btn_bug.invoke(); assert box(); app._box_win.no.invoke()
app._handle("soundcheck", "Heard"); rest(.1); assert not app._btn_bug.winfo_ismapped(); app.on_close(); make(); rest(.5); assert not app._btn_bug.winfo_manager() and not box(); app.on_close(); print("windows bug OK\nwindow ALL OK")
sys.stdout.flush(); shutil.rmtree(D, ignore_errors=True); os._exit(0)
