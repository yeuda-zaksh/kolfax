"""התיקונים של 1.5 עד 1.14: כל בדיקה עומדת בפני עצמה, והתוצאה של כולן נרשמת."""
import faulthandler, os, sys, tempfile, threading, time, traceback
PART, PARTS = map(int, (sys.argv[1:] or ["1/1"])[0].split("/")); TAG = f"_{PART}" if PARTS > 1 else ""      # test_fixes.py 1/2 מריץ חצי, כדי להריץ שניים במקביל
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
sys.stdout = sys.stderr = open(os.path.join(H, f"result_fixes{TAG}.txt"), "w", encoding="utf-8", buffering=1)
faulthandler.dump_traceback_later(240, exit=True, file=sys.stdout)      # חלון שלא נסגר לא תוקע את הבדיקה
STATE = os.path.join(H, f"phone_state{TAG}.txt"); os.environ["FAKE_STATE"] = STATE
import main; main.BTPhoneApp._in_sight = lambda s: False      # החלונית נבדקת כאילו החלון הראשי סגור
import no_sound; no_sound.patch(main)
fake = [sys.executable, os.path.join(H, "fake_bridge.py")]
main.CONTACTS_PATH = os.path.join(H, f"contacts_fixes{TAG}.json"); main.SETTINGS_PATH = os.path.join(H, f"settings_fixes{TAG}.json")
for p in (main.CONTACTS_PATH, main.SETTINGS_PATH):
    if os.path.exists(p): os.remove(p)
REAL = {f: getattr(main.messagebox, f) for f in ("askyesno", "showerror", "showwarning")}; boxes = []
for f in ("askyesno", "showerror", "showwarning"): setattr(main.messagebox, f, lambda *a: boxes.append(a))
main.ringer.winsound.PlaySound = lambda *a: None; main.install.autostart = lambda on=None: False
main.BTPhoneApp._first_setup = lambda self: None; main.setup_bridge.call_bug = lambda: ""; main.RESCAN_WAIT = 300; main.AUTO_WAIT = 150; main.LOST_WAIT = 400; main.AUTO_LIMIT = main.SCAN_LIMIT = 1200; main.SAVE_AGAIN = 200; main.recorder.FOLDER = tempfile.mkdtemp();
def pump(cond, t=6):
    end = time.time() + t
    while time.time() < end:
        app.update()
        if cond(): return
        time.sleep(.02)
    raise AssertionError("timeout")
def rest(t=.4):
    end = time.time() + t
    while time.time() < end: app.update(); time.sleep(.02)
app = main.BTPhoneApp(); ph = app._phone; app._auto = False; ph.close(); ph.win.exe = fake; rest(); app._devices = []
app._scan(); pump(lambda: app._devices); DEV = app._devices[0]; MAC = "AA:BB:CC:DD:EE:FF"; tips = []; app._tray.set_tip = lambda *a: tips.append(a[-1])
app._sync = lambda mac: None
def phone(state=""): open(STATE, "w").write(state)
phone()
def fresh(*flags):
    phone(); app._auto = False; ph.win.close(); pump(lambda: not ph.connected and not app._call); ph.win.exe = fake + list(flags); ph._repaired = time.monotonic()
    app._connect(DEV); pump(lambda: ph.connected and not app._busy); app._auto = False; app._dial_buf.set(""); tips.clear(); boxes.clear(); rest(.2)
def talk(n="031234567"): app._dial_buf.set(n); app._dial(); pump(lambda: app._call and app._call["status"] == "Talking")
def end(): app._hangup(); pump(lambda: not app._call)
last = lambda: app._book.calls(MAC)[0]
checks = []
def check(f): checks.append(f); return f

@check
def recording_stops_when_the_connection_dies():
    fresh(); talk(); app._toggle_mute(); app._toggle_record(); pump(lambda: app._rec_since); n = len(app._book.calls(MAC))
    ph.win.send("die"); pump(lambda: not ph.connected); rest(2)
    active = app._recorder.active; app._recorder.stop(); pump(lambda: not app._recorder.active)
    assert not active, "ההקלטה ממשיכה"; assert len(app._book.calls(MAC)) == n + 1 and last()["kind"] == "DIALED", "השיחה לא נשמרה"; assert not app._muted

def with_window(title, start, during=lambda: None, close=(0x10, 0)):
    """מפעיל start, מחכה שייפתח חלון Windows אמיתי בשם title, וסוגר אותו. מחזיר (נפתח?, מה ש-during החזיר)."""
    out = []
    def side():
        for _ in range(40):
            h = main.tray.u32.FindWindowW("#32770", title)
            if h: time.sleep(.3); out.append(during()); main.tray.u32.PostMessageW(h, *close, 0); return
            time.sleep(.1)
    t = threading.Thread(target=side); t.start(); start(); pump(lambda: not t.is_alive(), 9); return bool(out), out and out[0]

@check
def real_message_and_file_windows_open():
    fresh(); app._book.add(MAC, "למחיקה", "050-9999999"); app._refresh_contacts(); app._tree.selection_set(next(k for k, c in app._rows.items() if c["name"] == "למחיקה")); app.update()
    mocks = {f: getattr(main.messagebox, f) for f in REAL}; [setattr(main.messagebox, f, v) for f, v in REAL.items()]
    try:
        assert with_window("מחיקת איש קשר", app._delete_contact, close=(0x111, 6))[0]          # לחיצה על "כן"
        assert not app._book.find("050-9999999", MAC), "אי אפשר למחוק איש קשר"
        assert with_window("קובץ אנשי קשר", app._import_file)[0], "אי אפשר לייבא מקובץ"
    finally: [setattr(main.messagebox, f, v) for f, v in mocks.items()]

@check
def message_does_not_block_incoming_calls():
    fresh(); mock = main.messagebox.showerror; main.messagebox.showerror = REAL["showerror"]
    def during(): ph.win.send("ring"); time.sleep(1.5); return app._ring_flash
    try: opened, rang = with_window("שגיאה", lambda: app._eq.put(("error", "בדיקה")), during)
    finally: main.messagebox.showerror = mock
    pump(lambda: app._call); end(); assert opened, "ההודעה לא נפתחה"; assert rang, "לא צלצל כל עוד ההודעה פתוחה"

@check
def finds_phone_when_bluetooth_wakes_late():
    fresh(); ph.win.close(); pump(lambda: not ph.connected); ph.win.exe = fake + ["nodev"]; app._settings["phones"] = [MAC]; app._auto = True
    app._scan(); rest(1); assert not app._devices; ph.win.close(); ph.win.exe = fake; pump(lambda: ph.connected, 5)

@check
def old_calls_are_kept():
    b = main.ContactBook(os.path.join(tempfile.mkdtemp(), "c.json")); card = lambda n, t: f"BEGIN:VCARD\nTEL:{n}\nX-IRMC-CALL-DATETIME;RECEIVED:{t}\nEND:VCARD\n"
    b.import_calls("A", "".join(card(f"03000000{i}", f"2026120{i}T100000") for i in (1, 2, 3)).encode()); new = "".join(card(f"03000000{i}", f"2026120{i}T100000") for i in (3, 4)).encode()
    b.import_calls("A", new); b.import_calls("A", new); assert [c["number"][-1] for c in b.calls("A")] == list("4321"), b.calls("A")

@check
def settings_survive_a_failed_write():
    app._settings["ring_name"] = "טוב"; app._save_settings(); real = main.json.dump
    def broken(o, fh, **k): fh.write('{"pho'); raise OSError("disk")
    main.json.dump = broken
    try: app._save_settings()
    except OSError: pass
    finally: main.json.dump = real
    assert app._load_settings()["ring_name"] == "טוב"
    open(main.SETTINGS_PATH, "w").write("[1]"); assert app._load_settings()["announce"] == "off"; app._save_settings()

@check
def failed_dial_and_mute_are_shown():
    fresh("faildial"); app._dial_buf.set("03-1"); app._dial(); pump(lambda: "החיוג לא הצליח" in app._notice.cget("text"), 3)
    fresh("failmute"); talk(); app._toggle_mute(); rest(.8); assert not app._muted and app._btn_mute.cget("text") == "השתק מיקרופון", "מראה מושתק כשהמיקרופון פתוח"; end()

@check
def missed_call_is_announced():
    fresh(); ph.win.send("ring"); pump(lambda: app._call); ph.win.send("end"); pump(lambda: not app._call); assert any("שלא נענתה: 031234567" in t for t in tips), tips
    tips.clear(); ph.win.send("ring"); pump(lambda: app._call); end(); assert not tips, "גם שיחה שנדחתה בכוונה"
    ph.win.send("ring"); pump(lambda: app._call); app._answer(); pump(lambda: app._call["status"] == "Talking"); end(); assert not tips and last()["kind"] == "RECEIVED"

@check
def empty_dial_brings_the_last_number():
    fresh(); talk("027654321"); end(); app._dial_buf.set(""); app._dial(); rest(); assert app._dial_buf.get() == "027654321" and not app._call and not boxes, (app._dial_buf.get(), boxes)

@check
def computer_keyboard_sends_tones():
    fresh(); sent = []; ph.dtmf = sent.append; app.deiconify(); talk(); app.focus_force(); rest()
    w = app._dial_entry._entry; w.focus_force(); app.update(); w.event_generate("<Key-5>"); rest(.2); assert sent == ["5"] and app._dial_buf.get() == "5", (sent, app._dial_buf.get())
    w = app._search_entry._entry; w.focus_force(); app.update(); w.event_generate("<Key-7>"); rest(.2); assert sent == ["5"]; app._search_var.set(""); del ph.dtmf; end()

@check
def second_call_is_shown_and_kept_apart():
    fresh(); app._to_tray(); talk(); P = app._popup; app._book.add(MAC, "סבא", "050-1111111")
    ph.win.send("waiting on 0501111111"); pump(lambda: "ממתינה" in P.info[0] and P.info[1] == "סבא", 3); ph.win.send("waiting gone"); pump(lambda: "ממתינה" not in P.info[0], 3)
    assert last()["kind"] == "MISSED" and last()["number"] == "0501111111" and any("סבא" in t for t in tips)
    ph.win.send("waiting on 0501111111"); pump(lambda: app._other); ph.win.send("waiting taken"); ph.win.send("swap 0501111111"); pump(lambda: app._call and app._call["number"] == "0501111111")
    assert last()["kind"] == "DIALED" and last()["number"] == "031234567"; end(); assert last()["kind"] == "RECEIVED" and last()["number"] == "0501111111"; app.deiconify(); rest()

@check
def second_call_is_answered_swapped_and_resumed():
    fresh(); app._to_tray(); P = app._popup; app._book.add(MAC, "סבא", "050-1111111"); n = len(app._book.calls(MAC)); talk(); press = lambda b: app._eq.put(("popup", b)); on = lambda num, st: app._call and (app._call["number"], app._call["status"]) == (num, st)
    ph.win.send("waiting on 0501111111"); pump(lambda: P.info[5] == "answer", 3); assert "ענה" in app._btn_answer.cget("text")
    press("answer"); pump(lambda: on("0501111111", "Talking"), 3); pump(lambda: P.info[5] == "swap" and P.info[1] == "סבא", 3); assert app._other == {"state": "held", "number": "031234567"}, app._other
    assert len(app._book.calls(MAC)) == n, "שיחה שבהמתנה נרשמה כאילו הסתיימה"; assert "החלף" in app._btn_answer.cget("text")
    app._answer(); pump(lambda: on("031234567", "Talking") and app._other and app._other["number"] == "0501111111", 3); rest(.3)
    app._answer(); pump(lambda: on("0501111111", "Talking"), 3); app._hangup(); pump(lambda: on("031234567", "Held"), 3); pump(lambda: P.info[5] == "back", 3); assert "חזור" in app._btn_answer.cget("text")
    press("answer"); pump(lambda: on("031234567", "Talking"), 3); assert P.info[5] == ""; end(); assert app._btn_answer.cget("text") == "ענה"
    got = [(c["number"], c["kind"]) for c in app._book.calls(MAC)[:len(app._book.calls(MAC)) - n]]; assert got == [("031234567", "DIALED"), ("0501111111", "RECEIVED")], got; app.deiconify(); rest()

@check
def second_call_can_be_refused_alone():
    fresh(); app._to_tray(); talk(); ph.win.send("waiting on 0501111111"); pump(lambda: app._other); tips.clear(); app._eq.put(("popup", "hangup")); pump(lambda: not app._other, 3)
    assert app._call and app._call["status"] == "Talking" and app._call["number"] == "031234567", "גם השיחה הראשונה נותקה"; assert last()["kind"] == "MISSED" and not tips, tips; end(); app.deiconify(); rest()

@check
def failed_switch_is_told_and_keeps_both():
    fresh("failsecond"); talk(); ph.win.send("waiting on 0501111111"); pump(lambda: app._other); app._answer(); pump(lambda: "לשיחה השנייה" in app._notice.cget("text"), 3); assert app._call["number"] == "031234567" and app._other; ph.win.send("waiting gone"); pump(lambda: not app._other); end()

def comes_back(gone):
    """הטלפון נעלם באמצע, נשאר רחוק זמן מה, וחוזר. טלפון מוכר אחד בלבד."""
    fresh(); app._settings["phones"] = [MAC]; app._auto = True; phone(gone); ph.win.send("lost"); pump(lambda: not ph.connected, 4); rest(2.5); assert not ph.connected and not boxes, boxes
    phone(); pump(lambda: ph.connected and "מחובר:" in app._lbl_status.cget("text"), 5); rest(.2); app._dial_buf.set("031234567"); app._dial(); pump(lambda: app._call and app._call["status"] == "Talking"); end()

@check
def reconnects_when_the_phone_returns(): comes_back("away")
@check
def reconnects_after_bluetooth_was_off(): comes_back("off")
@check
def reconnects_when_windows_never_answered(): comes_back("stuck")
@check
def reconnects_when_the_helper_crashed(): comes_back("crash")
@check
def reconnects_when_a_search_was_never_answered(): comes_back("mute")

@check
def short_loss_does_not_restart_the_connection():
    fresh(); app._auto = True; app._settings["phones"] = [MAC]; p = ph.win._proc; ph.win.send("lost"); pump(lambda: "נותק" in app._lbl_status.cget("text")); ph.win.send("back"); pump(lambda: "מחובר:" in app._lbl_status.cget("text")); rest(1); assert ph.connected and ph.win._proc is p

@check
def disconnect_button_is_respected():
    fresh(); app._auto = True; app._settings["phones"] = [MAC]; app._disconnect(); pump(lambda: not ph.connected); rest(2); assert not ph.connected and not app._auto

@check
def calls_are_in_the_order_of_the_phone():
    def order(rows):
        b = main.ContactBook(os.path.join(tempfile.mkdtemp(), "c.json")); b.import_calls("A", "".join(f"BEGIN:VCARD\nTEL:{n}\nX-IRMC-CALL-DATETIME;{k}:{t}\nEND:VCARD\n" for n, k, t in rows).encode()); return "".join(c["number"] for c in b.calls("A"))
    G = [("1", "MISSED", "20261225T100000"), ("4", "MISSED", "20261225T070000"), ("2", "RECEIVED", "20261225T090000"), ("5", "RECEIVED", "20261225T060000"), ("3", "DIALED", "20261225T080000")]
    assert order(G) == "12345"; one = order(G + [("6", "DIALED", "")]); assert one == "123645", one         # אחת בלי זמן לא מבטלת את המיון
    assert order([(n, k, f"{t[:4]}-{t[4:6]}-{t[6:8]}T{t[9:11]}:00:00") for n, k, t in G]) == "12345"; assert order([(n, k, "") for n, k, _ in G]) == "14253"    # בלי זמנים: כמו שהטלפון שלח
    assert order(sorted(G, key=lambda g: g[2])) == "12345"; assert order([(n, k, "19700101T000000") for n, k, _ in G]) == "14253"

@check
def one_row_for_each_person():
    fresh(); app._book.add(MAC, "אמא", "050-7777777"); app._book.add(MAC, "אמא", "02-7777777"); V = app._calls_view
    rows = (("0507777777", "DIALED"), ("031111111", "RECEIVED"), ("+972507777777", "RECEIVED"), ("027777777", "MISSED"), ("031111111", "DIALED"), ("", "MISSED"))
    app._book._phone(MAC)["calls"] = [{"number": n, "name": "", "kind": k, "time": ""} for n, k in rows]; app._refresh_calls()
    assert [(r["name"], len(g)) for r, g in zip(V.rows, V.groups)] == [("אמא", 3), ("031111111", 2), ("מספר חסוי", 1)], [(r["name"], len(g)) for r, g in zip(V.rows, V.groups)]
    V.selected = 1; app._book.add_call(MAC, "02-9999999", "DIALED", "20261225T100000"); app._refresh_calls(); assert V.selected == 2 and V.rows[2]["number"] == "031111111"; V.close()

def vcards(rows): return "".join(f"BEGIN:VCARD\r\nVERSION:2.1\r\nN:\r\nTEL;CELL:{n}\r\nX-IRMC-CALL-DATETIME;{k}:{t}\r\nEND:VCARD\r\n" for n, k, t in rows).encode()
def invented(people):
    """כמו הטלפון של המשתמש: מהחדשה לישנה, ותאריכים מומצאים שעולים ב-136 שניות. ל-23 הראשונות בסיס אחר."""
    from datetime import datetime, timedelta
    base = datetime(2049, 9, 23, 16, 56, 12); return vcards([(n, k, f"{base + timedelta(seconds=136 * i + (67508 if i < 23 else 0)):%Y%m%dT%H%M%S}") for i, (n, k) in enumerate(people)])

@check
def invented_dates_do_not_turn_the_list_over():
    b = main.ContactBook(os.path.join(tempfile.mkdtemp(), "c.json")); L = [(f"03{i:07}", ("DIALED", "RECEIVED", "MISSED")[i % 3]) for i in range(89)]; got = lambda: [(c["number"], c["kind"]) for c in b.calls("A")]
    b.import_calls("A", invented(L)); assert got() == L and not any(c["time"] for c in b.calls("A"))
    for n, t in (("031", 1), ("032", 2), ("031", 3)): b.add_call("A", n, "DIALED", f"20261225T04300{t}", t * 10)         # שלוש שיחות מהמחשב
    new = [("031", "DIALED"), ("032", "DIALED")] + L[:87]                                                               # הטלפון זוכר אחת לכל מספר
    for _ in range(3): b.import_calls("A", invented(new)); assert got() == [("031", "DIALED"), ("032", "DIALED"), ("031", "DIALED")] + L, got()[:6]
    assert [(c["time"][-2:], c.get("secs")) for c in b.calls("A")[:4]] == [("03", 30), ("02", 20), ("01", 10), ("", None)]
    newer = [L[40], ("031", "DIALED"), ("032", "DIALED")] + L[:40] + L[41:86]; b.import_calls("A", invented(newer)); assert got()[:4] == [L[40], ("031", "DIALED"), ("032", "DIALED"), ("031", "DIALED")] and got().count(L[40]) == 1    # התקשרו שוב לאחד הישנים, מהטלפון
    c = main.ContactBook(b.path); past = vcards([(n, k, f"20261224T10{i:02}00") for i, (n, k) in enumerate(L[:20])]); c.import_calls("B", past); assert [x["number"] for x in c.calls("B")] == [n for n, _ in L[:20]]       # קפיצה קבועה גם בשנה הנוכחית

@check
def list_saved_by_1_6_is_repaired():
    f = os.path.join(tempfile.mkdtemp(), "c.json"); row = lambda n, t, **k: {"number": n, "name": "", "kind": "DIALED", "time": t, **k}
    main.json.dump({"version": 2, "general": [], "phones": {"A": {"name": "x", "phone": [], "added": [], "edits": {}, "calls": [row("1", "20261225T043505", secs=9), row("5", "20490923T170500"), row("4", "20490923T170244"), {**row("", "20490923T170028"), "name": "TEL CELL:3"}, row("1", "20261225T043351", secs=4)]}}}, open(f, "w"))
    b = main.ContactBook(f); assert [c["number"] for c in b.calls("A")] == ["1", "1", "3", "4", "5"] and not b.calls("A")[2]["time"]

@check
def cards_with_a_broken_line_are_read():
    Q = ";CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:"; end = "END:VCARD\r\n"; import contacts
    raw = (f"BEGIN:VCARD\r\nN{Q};=\r\nTEL;CELL:0501234567\r\nX-IRMC-CALL-DATETIME;MISSED:20490923T165612\r\n{end}"
           f"BEGIN:VCARD\r\nN:\r\nTEL;CELL:0527654321\r\nURL{Q}=\r\nX-IRMC-CALL-DATETIME;DIALED:20490923T165828\r\n{end}"
           f"BEGIN:VCARD\r\nFN:TEL CELL:031234567\r\nX-IRMC-CALL-DATETIME;RECEIVED:20490923T170044\r\n{end}"
           f"BEGIN:VCARD\r\nFN:URL CHARSET=UTFסבא וסבתא\r\nTEL:021111111\r\nX-IRMC-CALL-DATETIME;DIALED:20490923T170300\r\n{end}"
           f"BEGIN:VCARD\r\nFN{Q}=D7=90=D7=91=\r\n=D7=90\r\nTEL:022222222\r\n{end}").encode()
    got = [(c["name"], c["numbers"], c["kind"]) for c in main.parse_vcards(raw)]
    assert got == [("", ["0501234567"], "MISSED"), ("", ["0527654321"], "DIALED"), ("", ["031234567"], "RECEIVED"), ("סבא וסבתא", ["021111111"], "DIALED"), ("אבא", ["022222222"], "")], got
    b = main.ContactBook(os.path.join(tempfile.mkdtemp(), "c.json")); b.import_calls("A", raw); assert [c["number"] for c in b.calls("A")] == ["0501234567", "0527654321", "031234567", "021111111", "022222222"]
    shape = contacts.outline(raw); assert "X-IRMC-CALL-DATETIME;MISSED:20490923T165612" in shape and not any(x in shape for x in ("0501234567", "D7", "סבא")), shape

def heard(): t = [x.rsplit("heard: ", 1)[1].strip("\u202b\u202c \n") for x in app._debug_box.get("1.0", "end").splitlines() if "heard: " in x]; return t[-1] if t else ""
@check
def fast_keys_all_reach_a_slow_phone():
    fresh("slowkeys"); app._debug_box.delete("1.0", "end"); talk(); ph._key_at = -1e9; t = time.monotonic(); [app._key_press(c) for c in "1223#*0"]; pump(lambda: heard() == "1", 1); first = time.monotonic() - t
    assert first < .3, first; assert app._dial_buf.get() == app._popup.typed == "1223#*0"; pump(lambda: len(heard()) >= 7, 6); took = time.monotonic() - t; print("7 fast keys: first after", round(first, 2), "all after", round(took, 1)); assert heard() == "1223#*0", heard()
    for c in "45": app._eq.put(("popup", "key" + c))
    pump(lambda: heard() == "1223#*045", 3); end(); talk(); assert app._popup.typed == "" and "הוקש" not in app._lbl_call_state.cget("text"); end()

@check
def keys_before_the_answer_wait_for_it():
    fresh("slowkeys", "slowdial"); app._debug_box.delete("1.0", "end"); app._dial_buf.set("031234567"); app._dial(); pump(lambda: app._call and app._call["status"] == "Dialing"); app._key_press("7"); app._key_press("8"); rest(.6)
    assert heard() == "" and app._dial_buf.get() == "031234567" and app._popup.typed == "78" and "הוקש" in app._lbl_call_state.cget("text") and ph.keys_waiting == 2, (heard(), app._dial_buf.get()); ph.win.send("pickup"); pump(lambda: heard() == "78", 3); assert app._dial_buf.get() == app._popup.typed == "78", "המספר שחויג לא התחלף בהקשות"; end(); assert app._dial_buf.get() == ""

@check
def waiting_keys_do_not_reach_the_next_call():
    fresh("slowkeys"); app._debug_box.delete("1.0", "end"); talk(); [app._key_press(c) for c in "123456"]; pump(lambda: heard() == "1", 1); end(); rest(.2); talk(); rest(1.5); assert heard() == "1" and not ph.keys_waiting, heard(); end()

@check
def what_happens_to_the_keys_after_hanging_up_is_a_setting():
    fresh(); app._open_options(); app.update(); W = app._options_win; assert W.keep.get() == "להסיר"; app._close_options()
    talk(); assert app._dial_buf.get() == "", "המספר שחויג נשאר אחרי המענה"; [app._key_press(c) for c in "12#"]; assert app._dial_buf.get() == "12#"; end(); assert app._dial_buf.get() == ""
    talk(); app._put_number("0501111111"); end(); assert app._dial_buf.get() == "", "השורה לא התרוקנה"
    app._choose_keep("להשאיר"); assert app._load_settings()["keep_keys"] is True; talk(); [app._key_press(c) for c in "12#"]; end(); assert app._dial_buf.get() == "12#"
    app._key_press("0"); assert app._dial_buf.get() == "0", "הקשה חדשה נדבקה לישנות"; app._key_press("3"); assert app._dial_buf.get() == "03"
    talk(); app._key_press("9"); end(); app.deiconify(); app.focus_force(); w = app._dial_entry._entry; w.focus_force(); w.icursor("end"); app.update(); w.event_generate("<Key-5>"); rest(.1); w.event_generate("<Key-6>"); rest(.1); assert app._dial_buf.get() == "56", app._dial_buf.get()
    app._dial_buf.set(""); talk(); end(); assert app._dial_buf.get() == ""; app._choose_keep("להסיר")

SCREEN = lambda b: app._eq.put(("popup", b))
on = lambda num, st: app._call and (app._call["number"], app._call["status"]) == (num, st)
def two_calls():
    app._book.add(MAC, "סבא", "050-1111111"); talk(); app._popup.typed; assert app._btn_dial_call.cget("text") == "שיחה נוספת"; app._btn_dial_call.invoke(); [app._key_press(c) for c in "0501111111"]; assert app._btn_dial_call.cget("text") == "חייג"; app._btn_dial_call.invoke()
    pump(lambda: on("0501111111", "Talking") and app._other and app._other["state"] == "held", 3); rest(.1)

@check
def another_call_is_dialed_and_the_first_waits():
    fresh("slowdial"); P = app._popup; n = len(app._book.calls(MAC)); app._book.add(MAC, "סבא", "050-1111111"); app._dial_buf.set("031234567"); app._dial(); pump(lambda: on("031234567", "Dialing")); app._dialed = "", 0; app._dial(); rest(.2)
    assert not app._other and "אחרי שיענו" in app._notice.cget("text") and P.extra == ""; ph.win.send("pickup"); pump(lambda: on("031234567", "Talking")); assert P.extra == "dial"
    app._dial(); rest(.1); assert not app._other and "הקש או בחר" in app._notice.cget("text"); SCREEN("add"); [SCREEN("key" + c) for c in "05011111112"]; SCREEN("back"); pump(lambda: P.typed == "0501111111", 2); SCREEN("dial")
    pump(lambda: on("0501111111", "Dialing"), 3); assert app._dial_buf.get() == "0501111111" and app._other == {"state": "held", "number": "031234567"} and not ph.keys_waiting, (app._dial_buf.get(), app._other)
    assert app._two.winfo_manager() and "031234567" in app._btn_held.cget("text"); ph.win.send("pickup"); pump(lambda: on("0501111111", "Talking")); assert app._dial_buf.get() == "" and P.extra == "" and P.info[5] == "swap" and P.info[1] == "סבא"
    app._dial_buf.set("02"); app._dial(); rest(.2); assert "שתי שיחות" in app._notice.cget("text"); app._dial_buf.set(""); app._key_press("4")
    app._btn_held.invoke(); pump(lambda: on("031234567", "Talking") and app._other["number"] == "0501111111", 3); assert app._dial_buf.get() == "" and "סבא" in app._btn_held.cget("text"); app._key_press("8")
    app._answer(); pump(lambda: on("0501111111", "Talking"), 3); assert app._dial_buf.get() == "4", "ההקשות של השיחה הזאת לא חזרו"; end_one(); pump(lambda: on("031234567", "Held"), 3); assert P.extra == "dial" and not app._two.winfo_manager()
    app._answer(); pump(lambda: on("031234567", "Talking"), 3); end(); got = [(c["number"], c["kind"]) for c in app._book.calls(MAC)[:len(app._book.calls(MAC)) - n]]; assert sorted(got) == [("031234567", "DIALED"), ("0501111111", "DIALED")], got; assert app._dial_buf.get() == ""
def end_one(): app._hangup()

@check
def conference_made_on_the_phone_is_shown():
    fresh(); P = app._popup; two_calls(); n = len(app._book.calls(MAC)); ph.win.send("conf"); pump(lambda: app._other and app._other["state"] == "joined", 3); rest(.1); assert app._lbl_caller.cget("text") == "שיחת ועידה" == P.info[1] and "סבא" in P.info[2] and "031234567" in P.info[2] and P.info[5] == "" and P.extra == "", (P.info, P.extra)
    assert not app._two.winfo_manager(); app._answer(); app._key_press("5"); rest(.2); assert app._other["state"] == "joined"; stays = app._other["number"]; ph.win.send("leave"); pump(lambda: on(stays, "Talking") and not app._other, 3); assert len(app._book.calls(MAC)) == n + 1 and last()["number"] != stays, last()
    assert app._lbl_caller.cget("text") != "שיחת ועידה"; end(); assert len(app._book.calls(MAC)) == n + 2 and not app._held

@check
def the_program_has_no_conference_button():
    import popup; fresh(); two_calls(); P = app._popup; sent = []; real = ph.win.send; ph.win.send = lambda x: sent.append(x) or real(x)
    def texts(w): return ([w.cget("text")] if isinstance(w, main.ctk.CTkButton) else []) + [t for c in w.winfo_children() for t in texts(c)]
    assert not [t for t in texts(app) if "ועידה" in str(t)] and P.extra == "" and set(popup.panel_spots(False, P.extra)) == {"pad", "rec"} and not hasattr(ph, "join"); assert app._two.winfo_manager() and "031234567" in app._btn_held.cget("text")
    rest(.3); assert ph.connected and not sent, sent; del ph.win.send; end_one(); pump(lambda: on("031234567", "Held"), 3); end()


@check
def silent_phone_switches_back_and_forth_and_the_name_is_right():
    fresh("silent"); P = app._popup; sent = []; real = ph.win.send; ph.win.send = lambda x: sent.append(x) or real(x); app._book.add(MAC, "קו ראשון", "03-1234567"); app._book.add(MAC, "סבא", "050-1111111"); n = len(app._book.calls(MAC)); talk(); assert P.info[1] == "קו ראשון"
    app._put_number("0501111111"); app._dial(); pump(lambda: on("0501111111", "Talking") and app._other, 3); rest(.2); assert P.info[1] == "סבא" == app._lbl_caller.cget("text") and "קו ראשון" in P.info[2], P.info
    app._answer(); pump(lambda: on("031234567", "Talking") and app._other["number"] == "0501111111", 3); rest(.2); assert P.info[1] == "קו ראשון" == app._lbl_caller.cget("text") and "סבא" in P.info[2] and P.info[5] == "", P.info
    assert "בהמתנה" in app._btn_held.cget("text") and "סבא" in app._btn_held.cget("text") and "נתק את השיחה" in app._notice.cget("text"), app._notice.cget("text")
    for press in (app._answer, app._btn_held.invoke, app._btn_answer.invoke): press(); rest(.3)          # לחזור אפשר רק בניתוק, ובלי לנתק את הבלוטוס
    assert on("031234567", "Talking") and ph.connected and [x.split(" ")[0] for x in sent if x.startswith(("second", "drop", "join", "disc"))] == ["second"], sent
    app._hangup(); pump(lambda: on("0501111111", "Held"), 3); assert P.info[1] == "סבא", P.info; pump(lambda: on("0501111111", "Talking"), 3); assert P.info[1] == "סבא" == app._lbl_caller.cget("text") and not app._other and last()["number"] == "031234567", (P.info, last())
    end(); del ph.win.send; got = [c["number"] for c in app._book.calls(MAC)[:len(app._book.calls(MAC)) - n]]; assert sorted(got) == ["031234567", "0501111111"], got; ph._silent = False

@check
def a_plain_call_shows_who_was_dialed_and_the_line_empties():
    app._book.add(MAC, "קו קודם", "1-700-000-050"); app._book.add(MAC, "סבא", "050-1111111"); P = app._popup
    for keep in ("להסיר", "להשאיר"):
        fresh("wrongnum"); app._choose_keep(keep); talk("0501111111"); rest(.1); assert P.info[1] == "סבא" == app._lbl_caller.cget("text") and on("0501111111", "Talking"), (P.info, app._call)
        end(); assert app._dial_buf.get() == "" and last()["number"] == "0501111111", (keep, app._dial_buf.get(), last())
    app._choose_keep("להסיר"); fresh("ghost"); talk(); [app._key_press(c) for c in "12"]; app._put_number("0501111111"); app._hangup(); assert app._dial_buf.get() == ""; rest(.3); assert app._call        # Windows עוד מדווח
    app._put_number("0501111111"); app._dial(); pump(lambda: on("0501111111", "Talking"), 3); assert P.info[1] == "סבא"; ph.win.close(); pump(lambda: not app._call)
    fresh("faildial"); app._put_number("0501111111"); app._dial(); rest(.5); assert ph._dialed[0] == "" and app._dial_buf.get() == "0501111111"; app._dial_buf.set("")

@check
def a_missing_drive_does_not_leave_the_last_call_on_the_screen():
    fresh(); P = app._popup; app._book.add(MAC, "קל קו", "03-1234567"); app._book.add(MAC, "אוטנטי פון", "050-1111111"); talk(); n = len(app._book.calls(MAC)); good = app._book.path, main.SETTINGS_PATH, main._h.baseFilename; gone = os.path.join(tempfile.mkdtemp(), "gone")
    class Dead:
        def write(self, *a): raise OSError(22, "no drive")
        flush = close = tell = seek = write
    app._book.path, main.SETTINGS_PATH, main._h.baseFilename = (os.path.join(gone, x) for x in ("contacts.json", "settings.json", "log.txt")); real, main._h.stream = main._h.stream, Dead(); real.close()
    try:
        app._put_number("031234567"); app._hangup(); pump(lambda: not app._call, 3); assert app._dial_buf.get() == "" and app._lbl_caller.cget("text") == "—", app._dial_buf.get()
        talk(); app._save_settings(); ph.win.send("swap 0501111111"); pump(lambda: on("0501111111", "Talking"), 3); assert app._lbl_caller.cget("text") == "אוטנטי פון" == P.info[1], P.info; end(); assert app._dial_buf.get() == ""
        talk(); app._put_number("031234567"); ph.win.send("end"); pump(lambda: not app._call, 3); assert app._dial_buf.get() == "", "הצד השני ניתק והמספר נשאר"
        pump(lambda: "הכונן מנותק" in app._notice.cget("text"), 3); os.mkdir(gone); pump(lambda: "הכול נשמר" in app._notice.cget("text"), 3); rest(.1)
        assert len(main.ContactBook(app._book.path).calls(MAC)) == n + 4 and "ring_name" in open(main.SETTINGS_PATH, encoding="utf-8").read(); text = open(main._h.baseFilename, encoding="utf-8").read(); assert "contacts were not saved" in text and text.count(">> dial") == 2 and not main._h.waiting, text[:500]
    finally: main._h.stream and main._h.stream.close(); main._h.stream = None; app._book.path, main.SETTINGS_PATH, main._h.baseFilename = good

@check
def quick_second_press_does_not_switch_twice():
    fresh("silent"); sent = []; two_calls(); real = ph.win.send; ph.win.send = lambda x: sent.append(x) or real(x); [app._answer() for i in range(3)]; rest(1.2); app._answer(); rest(.5); assert on("031234567", "Talking") and app._other["number"] == "0501111111" and len(sent) == 1, sent; del ph.win.send
    end_one(); pump(lambda: on("0501111111", "Talking") and not app._other, 3); assert ph.can_switch; end(); ph._silent = False

@check
def a_new_pair_of_calls_can_be_switched_again():
    fresh("silent"); two_calls(); app._answer(); pump(lambda: on("031234567", "Talking"), 3); rest(.2); end_one(); pump(lambda: on("0501111111", "Talking") and not app._other, 3); rest(.5); ph._switch_at = -1e9
    app._put_number("0527777777"); app._dial(); pump(lambda: on("0527777777", "Talking") and app._other, 3); rest(.2); assert app._popup.info[5] == "swap" and "חזור אל" in app._btn_held.cget("text"), app._popup.info
    app._answer(); pump(lambda: on("0501111111", "Talking") and app._other["number"] == "0527777777", 3); rest(.2); assert app._popup.info[5] == ""; end_one(); pump(lambda: on("0527777777", "Talking") and not app._other, 3); end(); ph._silent = False

@check
def stuck_sound_never_disconnects_in_the_middle_of_a_call():
    fresh("stuckaudio"); sent = []; real = ph.win.send; ph.win.send = lambda x: sent.append(x) or real(x); app._put_number("031234567"); app._dial(); pump(lambda: boxes, 5); rest(1); ph.win.send("dtmf 1"); ph._on({"event": "soundstuck", "tries": "3"}); rest(.4)
    assert on("031234567", "Talking") and ph.connected and len(boxes) == 1 and "לכבות את הטלפון" in boxes[0][1] and "להפעיל מחדש את המחשב" in boxes[0][1] and not any(x.startswith(("drop", "disconnect", "connect")) for x in sent), (boxes, sent)
    app._hangup(); pump(lambda: not app._call and not ph.connected, 4); rest(.5); kinds = [x.split(" ")[0] for x in sent]; assert kinds.index("end") < kinds.index("disconnect") and not app._auto and not app._stuck and not any(k.startswith("connect") for k in kinds), sent; del ph.win.send
    if no_sound.SILENT: print("SKIPPED (no sound device): the AudioEndpoint lines of the diagnostics were not checked")
    text = lambda: open(main._h.baseFilename, encoding="utf-8", errors="replace").read(); pump(lambda: "diag: done" in text(), 30); assert "diag: pc up" in text() and (no_sound.SILENT or "diag AudioEndpoint" in text()) and "failed" not in "".join(x for x in text().splitlines() if "diag" in x)

@check
def double_click_adds_a_call_from_both_lists():
    fresh(); app.deiconify(); app.state("normal"); app._open_tab("people"); app._book.add(MAC, "אמא", "050-7777777"); app._search_var.set("אמא"); app._refresh_contacts(); app.update(); row = next(iter(app._rows)); app._tree.selection_set(row); app.update(); box = app._tree.bbox(row); assert box
    talk(); app._open_tab("people"); app.update(); assert app._dial_buf.get() == ""; ev = type("E", (), {"y": box[1] + 3}); app._dial_contact(ev); pump(lambda: on("0507777777", "Talking") and app._other, 3); assert app._other["number"] == "031234567"; end_one(); pump(lambda: on("031234567", "Held"), 3); end(); app._search_var.set("")
    app._book.add_call(MAC, "0507777777", "DIALED", time.strftime("%Y%m%dT%H%M%S")); app._refresh_calls(); talk("021111111"); app._open_tab("calls"); app.update(); V = app._calls_view; V.close(); app._refresh_calls(); i = next(i for i, r in enumerate(V.rows) if r["name"] == "אמא"); E = type("E", (), {}); e = E(); e.x = 60
    e.y = V._top(i) + 5 - V.canvas.canvasy(0); V._click(e); rest(.2); assert not app._other; V._again(e); pump(lambda: on("0507777777", "Talking") and app._other, 3); end_one(); pump(lambda: on("021111111", "Held"), 3); end(); V.close()

@check
def late_report_of_a_switch_changes_nothing():
    fresh("late"); two_calls(); app._answer(); pump(lambda: on("031234567", "Talking"), 3); seen = []; e = time.time() + 1.6
    while time.time() < e: app.update(); seen.append(app._call["number"]); time.sleep(.02)
    assert set(seen) == {"031234567"} and app._other == {"state": "held", "number": "0501111111"} and not ph._silent, (set(seen), app._other); app._answer(); pump(lambda: on("0501111111", "Talking"), 3); rest(1.2); assert on("0501111111", "Talking"); end_one(); pump(lambda: on("031234567", "Held"), 3); end()

@check
def failed_extra_call_is_told():
    fresh("failmore"); talk(); app._put_number("0501111111"); app._dial(); pump(lambda: "הנוספת לא הצליח" in app._notice.cget("text"), 3); assert on("031234567", "Talking") and not app._other and app._dial_buf.get() == "0501111111"
    app._key_press("1"); assert app._dial_buf.get() == "1", "הקשה נדבקה למספר שנבחר"; ph.win.send("waiting held 0501111111"); pump(lambda: app._other); ph.win.send("waiting gone"); pump(lambda: not app._other); end()

@check
def the_panel_buttons_are_where_they_are_drawn():
    import popup; fresh(); P = app._popup; P._toggle; talk(); pump(lambda: P.visible() and not P._move); u = main.tray.u32
    def tap(tag): x, y, _ = popup.panel_spots(P.keypad, P.extra, P.typed)[tag]; y -= popup.GAP + popup.TOOLS_H + (popup.PAD_H if P.keypad else 0); u.PostMessageW(P.hwnd, 0x202, 0, (round((popup.PAD + y) * P.k) + P._above()) << 16 | round((popup.PAD + x) * P.k)); rest(.35)
    u.PostMessageW(P.hwnd, 0x202, 0, round((popup.PAD + popup.MORE[1]) * P.k) << 16 | round((popup.PAD + popup.MORE[0]) * P.k)); rest(.4); assert P.open and not P.keypad; tap("dial"); assert P.keypad and not app._other; tap("dial"); assert P.keypad and not app._other
    for c in "05011111113": tap("key" + c)
    assert P.typed == "05011111113", P.typed; tap("back"); assert P.typed == "0501111111"; tap("dial"); pump(lambda: on("0501111111", "Talking") and app._other, 3); rest(.2); assert P.extra == "" and P.open
    u.PostMessageW(P.hwnd, 0x202, 0, (round((popup.PAD + 60) * P.k) + P._above()) << 16 | round((popup.PAD + 350) * P.k)); pump(lambda: on("031234567", "Talking"), 3); rest(.2); end_one(); pump(lambda: on("0501111111", "Held"), 3); end()

@check
def keys_go_to_the_line_or_to_a_new_number():
    import popup; fresh("slowkeys"); app._debug_box.delete("1.0", "end"); P = app._popup; talk(); pump(lambda: P.visible() and not P._move); u = main.tray.u32
    def tap(tag): x, y, _ = popup.panel_spots(P.keypad, P.extra, P.typed)[tag]; y -= popup.GAP + popup.TOOLS_H + (popup.PAD_H if P.keypad else 0); u.PostMessageW(P.hwnd, 0x202, 0, (round((popup.PAD + y) * P.k) + P._above()) << 16 | round((popup.PAD + x) * P.k)); rest(.35)
    more = lambda: (u.PostMessageW(P.hwnd, 0x202, 0, (round((popup.PAD + popup.MORE[1]) * P.k) + P._above()) << 16 | round((popup.PAD + popup.MORE[0]) * P.k)), rest(.4))
    more(); tap("pad"); tap("key1"); tap("key2"); pump(lambda: heard() == "12", 3); assert P.keypad and not P.adding and P.typed == "12"
    tap("dial"); assert P.keypad and P.adding and app._adding and P.typed == "" and app._btn_clear.cget("text") == "ביטול" and not app._other      # גם כשכבר הוקשה שלוחה, היא לא מחויגת
    for c in "0501": tap("key" + c)
    rest(1.2); assert heard() == "12" and not ph.keys_waiting and P.typed == app._dial_buf.get() == "0501", (heard(), P.typed)
    tap("pad"); assert P.keypad and not P.adding and not app._adding and P.typed == "12"; tap("key7"); pump(lambda: heard() == "127", 3); assert P.typed == "127"
    tap("dial"); tap("key9"); more(); assert not P.open and not app._adding and app._dial_buf.get() == "127"; more(); assert not P.keypad and not P.adding     # סגירת החלונית מבטלת
    app._btn_dial_call.invoke(); [app._key_press(c) for c in "03"]; ev = type("E", (), {"char": "5", "widget": app}); assert app._typed(ev) == "break"; ev.widget = app._dial_entry._entry; assert app._typed(ev) is None and app._dial_buf.get() == "035"; app._btn_clear.invoke(); assert app._dial_buf.get() == "127" and not app._adding and app._btn_clear.cget("text") == "נקה"; app._btn_clear.invoke(); assert app._dial_buf.get() == ""
    ph.win.send("waiting on 0502222222"); pump(lambda: app._other); ph.win.send("waiting gone"); pump(lambda: not app._other); tap("dial"); tap("key0"); ph.win.send("waiting on 0502222222"); pump(lambda: app._other); tap("key5"); rest(1.2); assert heard() == "127" and app._dial_buf.get() == "05", "שיחה ממתינה באמצע ההקשה"; ph.win.send("waiting gone"); pump(lambda: not app._other)
    for c in "01111111": tap("key" + c)
    tap("dial"); pump(lambda: on("0501111111", "Talking") and app._other, 3); rest(1); assert not P.adding and not app._adding and not P.keypad and heard() == "127"; app._key_press("8"); pump(lambda: heard() == "1278", 3)
    end_one(); pump(lambda: on("031234567", "Held"), 3); app._answer(); pump(lambda: on("031234567", "Talking"), 3); app._btn_dial_call.invoke(); [app._key_press(c) for c in "0503"]; end(); assert app._dial_buf.get() == "0503" and not app._adding and app._btn_clear.cget("text") == "נקה"; app._dial_buf.set("")

@check
def the_popup_searches_by_name():
    import popup; fresh("slowkeys"); app._debug_box.delete("1.0", "end"); P = app._popup; P._hebrew = lambda on: None; talk(); pump(lambda: P.visible() and not P._move); u = main.tray.u32; bottom = lambda: P.y + P._above(); low = bottom()
    for i in range(6): app._book.add(MAC, f"שפיגל {'אבגדהו'[i]}", f"03-777000{i}")
    def at(x, y, n=1): [u.PostMessageW(P.hwnd, 0x202, 0, (round((popup.PAD + y) * P.k) + P._above()) << 16 | round((popup.PAD + x) * P.k)) for _ in range(n)]; rest(.4)
    def tap(tag): x, y, _ = popup.panel_spots(P.keypad, P.extra, P.typed)[tag]; at(x, y - popup.GAP - popup.TOOLS_H - (popup.PAD_H if P.keypad else 0))
    def row(i, n=1): at(100, 8 + 17 + i * popup.ROW_H - popup.GAP - popup.TOOLS_H - popup.PAD_H - popup.list_height(P.offers), n)
    def write(t): [u.PostMessageW(P.hwnd, 0x102, ord(c), 0) for c in t]; rest(.3)
    key = lambda vk: (u.PostMessageW(P.hwnd, 0x100, vk, 0), rest(.3))
    at(*popup.MORE[:2]); tap("pad"); write("שפ"); assert P.typed == "" and P.offers is None and not app._adding, "אותיות בזמן הקשת שלוחה"
    tap("dial"); write("שפיגל"); assert P.typed == "שפיגל" and len(P.offers[0]) == 4 and P.offers[1] == 6 and bottom() == low and P._surface.h == P._pill.height + P._above(), (P.typed, P.offers)
    key(13); assert app._dial_buf.get() == "03-7770000" and not app._other, "אנטר בוחר קודם"; [key(8) for _ in range(10)]; assert P.typed == "" and P.offers is None and bottom() == low
    write("שפיגל"); key(40); key(40); assert P.mark == 1; key(13); assert app._dial_buf.get() == "03-7770001" and P.offers[0][0][0] == "שפיגל ב" and P.mark == -1
    write("זזז"); assert P.typed == "זזז" and P.offers == ((), 0); tap("dial"); rest(.6); assert not app._other and app._adding
    tap("pad"); assert not P.adding and P.offers is None and P.keypad and bottom() == low; tap("dial"); [tap("key" + c) for c in "0377"]; assert P.offers[1] == 6; row(2); assert app._dial_buf.get() == "03-7770002" and not app._other; rest(.3); assert heard() == "" and not ph.keys_waiting, "משהו נשלח לשיחה"
    tap("dial"); pump(lambda: on("03-7770002", "Talking") or on("037770002", "Talking"), 3); assert app._other and P.offers is None and not P.keypad and bottom() == low; end_one(); pump(lambda: app._call["status"] == "Held", 3); app._answer(); pump(lambda: app._call["status"] == "Talking"); rest(.8)
    P.open or at(*popup.MORE[:2]); tap("dial"); write("שפיגל ד"); assert P.offers[1] == 1; row(0, 2); pump(lambda: app._other, 3); assert "7770003" in app._call["number"], "לחיצה כפולה"; end_one(); pump(lambda: app._call["status"] == "Held", 3); end(); del P._hebrew

@check
def key_speed_is_a_setting():
    fresh(); app._open_options(); app.update(); W = app._options_win; assert W.keys.get() == "רגיל" and ph.key_gap == .6; app._choose_keys("איטי"); assert ph.key_gap == 1 and app._load_settings()["key_speed"] == "איטי"
    app._close_options(); app._open_options(); assert app._options_win.keys.get() == "איטי"; app._choose_keys("רגיל"); app._close_options()

@check
def double_click_dials_once():
    fresh(); sent = []; real = ph.dial; ph.dial = lambda n, more=False: (sent.append(n), real(n, more)); app._dial_buf.set("031234567"); app._dial(); app._dial(); pump(lambda: app._call and app._call["status"] == "Talking"); end(); talk(); end(); del ph.dial; assert sent == ["031234567"] * 2, sent

@check
def search_goes_on_without_filling_the_log():
    TRIES = int(os.environ.get("SEARCH_TRIES", 90)); names = lambda: len(app.tk.splitlist(app.tk.call("info", "commands")))
    """מאות ניסיונות: לא מתייאש, לא צובר טיימרים או תהליכונים, לא ממלא את היומן, ובסוף מתחבר."""
    fresh(); app._settings["phones"] = [MAC]; app._auto = True; waits = main.AUTO_WAIT, main.RESCAN_WAIT; main.AUTO_WAIT = main.RESCAN_WAIT = 5
    seen = []; h = main.logging.Handler(); h.emit = lambda r: seen.append(r.getMessage()); main.logging.getLogger("BTPhone").addHandler(h); jobs = lambda: len(app.tk.call("after", "info"))
    try:
        phone("away"); ph.win.send("lost"); pump(lambda: not ph.connected, 4); app._auto_fails = 0; pump(lambda: app._auto_fails >= 30, 20); early = len(seen), threading.active_count(), names()
        pump(lambda: app._auto_fails >= TRIES, TRIES / 4); late = len(seen), threading.active_count(), names(); print("search: tries", app._auto_fails, "log lines", early[0], "->", late[0], "threads", early[1], "->", late[1], "timers", jobs(), "tk commands", early[2], "->", late[2])
        assert late[0] - early[0] <= 4, seen[early[0]:][:12]; assert late[1] <= early[1] + 3
        phone(); pump(lambda: ph.connected, 5)
    finally: main.AUTO_WAIT, main.RESCAN_WAIT = waits; main.logging.getLogger("BTPhone").removeHandler(h)

@check
def paired_but_no_calls_is_not_connected():
    """טלפון שמצומד אבל לא מתחבר לשיחות: לא כותבים "מחובר", ומסבירים מה לעשות."""
    fresh(); app._settings["phones"] = [MAC]; app._auto = True; waits = main.AUTO_WAIT; main.AUTO_WAIT = 50; status = lambda: app._lbl_status.cget("text"); told = lambda: app._debug_box.get("1.0", "end").count("הטלפון כאן, אבל")
    try:
        before = told(); phone("nocalls"); ph.win.send("lost"); ph.win.send("release"); pump(lambda: not ph.connected, 4); app._auto_fails = 0; pump(lambda: app._auto_fails >= 5, 10)
        assert status() == "הטלפון לא מתחבר לשיחות" and not ph.connected and told() == before + 1, (status(), told(), before)
        app._auto = False; app._connect(app._devices[0]); pump(lambda: app._fail_win, 5); rest(); w = app._fail_win; assert not ph.connected
        labels = [c for c in w.winfo_children() if c.winfo_ismapped()]; assert labels, "החלון ריק"
        assert all(c.winfo_rooty() + c.winfo_height() <= w.winfo_rooty() + w.winfo_height() for c in labels), "נחתך"
        assert "הפעל מחדש" in labels[0].cget("text"); phone(); app._connect(app._devices[0]); pump(lambda: ph.connected and "מחובר:" in status(), 5); assert not app._no_calls
    finally: main.AUTO_WAIT = waits; phone(); app._auto = False

@check
def record_button_fits_and_works():
    fresh(); app.state("normal"); app._show_tab("dial"); app.geometry("380x620"); assert not app._btn_record.winfo_ismapped(); talk(); rest(); b, panel = app._btn_record, app._btn_record.master.master
    assert b.winfo_ismapped() and b.winfo_rooty() + b.winfo_height() <= panel.winfo_rooty() + panel.winfo_height(), "הכפתור נחתך"
    app._toggle_mute(); b.invoke(); pump(lambda: "עצור הקלטה" in b.cget("text")); b.invoke(); pump(lambda: b.cget("text") == "הקלט שיחה"); end()

@check
def popup_comes_with_an_outgoing_call_and_keeps_the_window():
    fresh("slowdial"); P = app._popup; app.deiconify(); app.state("normal"); rest(); app._dial_buf.set("031234567"); app._dial(); pump(lambda: P.shown and P.visible(), 2); assert "מחייג" in P.info[0] and P.info[2] == "031234567" and not P.info[3] and not P.info[5], P.info
    assert app.state() == "normal"; ph.win.send("pickup"); pump(lambda: "פעילה" in P.info[0], 2); end(); pump(lambda: not P.visible(), 2)
    fresh(); app.state("zoomed"); rest(); talk(); shown = app._popup.shown; end()
    main_state = app.state(); app._tray_event("show"); kept = app.state(); app.state("normal"); assert shown and main_state == kept == "zoomed", (shown, kept)

@check
def long_lists_are_fast():
    b = app._book; b.import_phone(MAC, "".join(f"BEGIN:VCARD\nFN:איש {i}\nTEL:05200{i:05}\nEND:VCARD\n" for i in range(3000)).encode())
    b._phone(MAC)["calls"] = [{"number": f"05390{i % 170:05}", "name": "", "kind": "MISSED", "time": "20261223T101500"} for i in range(500)]
    app.deiconify(); app.update(); t = time.perf_counter(); app._refresh_calls(); app.update(); ms = round((time.perf_counter() - t) * 1000); print("500 calls, 170 people: ms", ms); assert ms < 400, ms
    V = app._calls_view; V.canvas.yview_moveto(1); app.update(); assert len(V.rows) - 1 in V._drawn and len(V._drawn) < 60, "השורות האחרונות לא צוירו"

checks = [f for f in checks if f.__name__ in sys.argv[2:]] or checks         # test_fixes.py 1/1 שם מריץ בדיקה אחת
bad = 0; checks = checks[(PART - 1) * len(checks) // PARTS:PART * len(checks) // PARTS]
for f in checks:
    try: f(); print("OK  ", f.__name__)
    except Exception as exc:
        bad += 1; line = [t.lineno for t in traceback.extract_tb(exc.__traceback__) if t.filename == __file__ and t.name not in ("pump", "<module>")]
        print("FAIL", f.__name__, "|", type(exc).__name__, exc, "| line", line[-1:])
        main._h.flush(); print("  log:", *open(main._h.baseFilename, encoding="utf-8", errors="replace").read().splitlines()[-15:], sep="\n  log: ")
app.on_close(); [os.remove(p) for p in (main.CONTACTS_PATH, main.SETTINGS_PATH, STATE) if os.path.exists(p)]
print(f"fixes {len(checks) - bad}/{len(checks)}"); sys.stdout.flush(); os._exit(1 if bad else 0)
