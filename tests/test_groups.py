"""קבוצות באנשי הקשר, צלצול לכל אחד והקלטה אוטומטית."""
import faulthandler, json, os, shutil, sys, tempfile, time
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
sys.stdout = sys.stderr = open(os.path.join(H, "result_groups.txt"), "w", encoding="utf-8", buffering=1)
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


import contacts
# הנתונים: לפי מספר, לכל המספרים של אותו אדם, ונשמר אחרי קריאה חוזרת מהטלפון
BP = os.path.join(D, "book.json"); b = contacts.ContactBook(BP); VC = b"".join(f"BEGIN:VCARD\nFN:{n}\nTEL:{x}\nEND:VCARD\n".encode() for n, x in (("אבא", "0501111111"), ("אבא", "03-1111111"), ("דוד", "0522222222")))
b.import_phone("M", VC); b.set_group("משפחה", ring="צלצול 3", record="in"); b.set_person("M", "אבא", "0501111111", group="משפחה")
b = contacts.ContactBook(BP); b.import_phone("M", VC); w_ = b.wanted; assert w_("+972501111111", "ring") == w_("031111111", "ring") == "צלצול 3" and w_("0501111111", "record") == "in" and w_("0522222222", "ring") == w_("", "ring") == ""
b.set_person("M", "אבא", "0501111111", ring="צלצול 5", record="no"); assert w_("0501111111", "ring") == "צלצול 5" and w_("0501111111", "record") == "no" and b.person("0501111111")["group"] == "משפחה"
r = next(c for c in b.view("M") if c["number"] == "0501111111"); b.change("M", r, "אבא", "0533333333"); assert w_("0533333333", "ring") == "צלצול 5" and not b.person("0501111111")
b.drop_group("משפחה"); assert all("group" not in p for p in b.data["people"].values()) and w_("0533333333", "ring") == "צלצול 5"; b.change("M", next(c for c in b.view("M") if c["number"] == "0533333333")); assert not b.person("0533333333")
old = json.load(open(BP, encoding="utf-8")); del old["groups"], old["people"]; json.dump(old, open(BP, "w")); assert contacts.ContactBook(BP).person("0522222222") == {}; print("book OK")

make(); app.deiconify(); rest(); app._book.data["phones"].clear(); app._book.add(ph.mac, "סבא", "03-1234567"); app._book.add(ph.mac, "סבא", "050-9999999"); app._book.add(ph.mac, "דוד", "052-2222222"); app._refresh_contacts(); app._open_tab("people"); rest(); inside(app)
names = lambda: sorted(c["name"] for c in app._rows.values()); assert not app._group_menu.winfo_ismapped() and len(names()) == 3
sounds = []; main.ringer.winsound.PlaySound = lambda p, f: sounds.append(p); R = app._ringer; B = main.ringer.builtin()
app._open_groups(); G = app._groups_win; G.geometry("360x520"); rest(); assert G.empty.winfo_ismapped() and not G.body; G.name.insert(0, "  משפחה "); G.add(); G.name.insert(0, "חברים"); G.add(); rest(.2); inside(G); assert G.group == "חברים" and app._group_menu.winfo_ismapped() and list(app._book.data["groups"]) == ["משפחה", "חברים"]; inside(app)
G.show("משפחה"); rest(.2); G.flip(next(i for i, c in G.rows.items() if c["name"] == "סבא")); assert "2" in G.count.cget("text") and [G.tree.set(i, "in") for i, c in G.rows.items() if c["name"] == "סבא"] == ["✔", "✔"]
G.ring._command("צלצול 4"); assert app._book.data["groups"]["משפחה"]["ring"] == "צלצול 4"; next(c for c in G.ring.master.winfo_children() if getattr(c, "_pic", "") == "play").invoke(); assert sounds[-1] == B["צלצול 4"]; G.record._command("להקליט רק כשאני עונה")
i = next(i for i, c in G.rows.items() if c["name"] == "סבא"); G.tree.see(i); G.update(); x = G.tree.bbox(i); G.tree.event_generate("<ButtonRelease-1>", x=x[0] + 5, y=x[1] + 5); app.update(); assert "0" in G.count.cget("text"); G.tree.event_generate("<ButtonRelease-1>", x=x[0] + 5, y=x[1] + 5); app.update(); assert "2" in G.count.cget("text")
G.search.insert(0, "דוד"); G.fill(); assert len(G.rows) == 1; G.show("חברים"); assert "0" in G.count.cget("text") and G.ring.get() == "הצלצול הרגיל"; print("groups window OK")
app._group.set("משפחה"); app._refresh_contacts(); assert names() == ["סבא", "סבא"]; app._group.set("חברים"); app._refresh_contacts(); assert names() == []; main.messagebox.askyesno = lambda *a, **k: True
next(c for r_ in G.body.winfo_children() for c in r_.winfo_children() if getattr(c, "_text", "") == "מחק").invoke(); assert "חברים" not in app._book.data["groups"] and app._group.get() == main.EVERYONE and len(names()) == 3 and G.group == "משפחה"
# קובץ מהמחשב, קובץ פגום, ושני קבצים באותו שם
mine = os.path.join(D, "ניגון.mp3"); shutil.copy(os.path.join(H, "tone.mp3"), mine); main.filedialog.askopenfilename = lambda **k: mine; G.ring._command(main.FROM_FILE); pump(lambda: G.ring.value == "ניגון", 20); G.ring._command(main.FROM_FILE); pump(lambda: G.ring.value == "ניגון (2)", 20)
assert app._book.data["groups"]["משפחה"]["ring"] == "ניגון (2)" and sorted(os.listdir(R.rings)) == ["ניגון (2).wav", "ניגון.wav"], os.listdir(R.rings)
bad = os.path.join(D, "bad.mp3"); open(bad, "w").write("x"); main.filedialog.askopenfilename = lambda **k: bad; G.ring._command(main.FROM_FILE); pump(lambda: "לא נקרא" in G.ring.get(), 20); assert G.ring.value == "ניגון (2)" and not os.path.exists(R.copy) and len(os.listdir(R.rings)) == 2; G.destroy(); print("own sound OK")

# הטופס של איש קשר אחד
app._tree.selection_set(next(i for i, c in app._rows.items() if c["name"] == "דוד")); app._edit_contact(); F = app._form; rest(.3); inside(F); assert F.group.get() == "בלי קבוצה"; F.ring._command("צלצול 7"); F.record.set("להקליט כל שיחה"); F.ok(); assert app._book.person("0522222222") == {"ring": "צלצול 7", "record": "all"}
app._tree.selection_set(next(i for i, c in app._rows.items() if c["name"] == "דוד")); app._edit_contact(); F = app._form; assert F.ring.get() == "צלצול 7" and F.record.get() == "להקליט כל שיחה"; F.group.set("משפחה"); F.ok(); assert app._book.person("0522222222")["group"] == "משפחה"; print("contact form OK")

# צלצול: של הקבוצה, של איש הקשר, וקובץ שנעלם
class Rec:
    active = False; log = []
    def start(s, who, muted=False): s.active = True; s.log.append("start " + who)
    def stop(s, wait=False):
        if s.active: s.active = False; s.log.append("stop")
    def mute(s, on): pass
app._recorder = Q = Rec(); mygroup = os.path.join(R.rings, "ניגון (2).wav")
def ring(): app._open_tab("dial"); ph.win.send("ring"); pump(lambda: app._ring_flash and P.shown)
def over(): app._hangup(); pump(lambda: not app._call); rest(.1)
ring(); assert sounds[-1] == mygroup; app._popup_mute(); assert sounds[-1] is None; app._popup_mute(); assert sounds[-1] == mygroup
app._book.set_person(ph.mac, "סבא", "031234567", ring="צלצול 2"); app._handle("call", {"status": "Incoming", "id": "1", "number": "031234567"}); assert sounds[-1] == B["צלצול 2"]; n = len(sounds); app._handle("call", {"status": "Incoming", "id": "1", "number": "031234567"}); assert len(sounds) == n, "מתחיל מהתחלה בלי סיבה"
over(); assert not Q.log, "הקליט שיחה שלא נענתה"; app._book.set_person(ph.mac, "סבא", "031234567", ring=""); os.remove(mygroup); ring(); assert sounds[-1] == main.ringer.DEFAULT; over(); print("ringtones OK")

# הקלטה: כשעונים, לא בשיחה יוצאת, ומי שעצר לא מתחיל שוב
def dial(n): app._dial_buf.set(n); app._dialed = "", 0.0; app._dial(); pump(lambda: app._call and app._call["status"] == "Talking")
ring(); app._answer(); pump(lambda: Q.log); assert Q.log == ["start סבא"]; app._toggle_record(); rest(2.3); assert Q.log == ["start סבא", "stop"]; over(); Q.log.clear()
dial("031234567"); rest(1.3); assert not Q.log, "יוצאת"; over(); dial("0522222222"); assert Q.log == ["start דוד"]; over(); assert Q.log[-1] == "stop"; Q.log.clear(); dial("0540000000"); rest(1.2); assert not Q.log; over()
app._book.set_person(ph.mac, "סבא", "031234567", record="no"); ring(); app._answer(); pump(lambda: app._call["status"] == "Talking"); rest(1.2); assert not Q.log; over(); app._book.set_person(ph.mac, "סבא", "031234567", record="")
Q.active = True; ring(); app._answer(); pump(lambda: app._call["status"] == "Talking"); rest(.2); assert not Q.log; Q.active = False; pump(lambda: Q.log, 3); assert Q.log == ["start סבא"]; over(); Q.log.clear()        # הקודמת עוד נסגרת
# שיחה שנייה: כל אחת לקובץ שלה, וכשחוזרים ההקלטה ממשיכה
dial("0522222222"); app._start_adding(); app._dial_buf.set("0540000000"); app._dialed = "", 0.0; app._dial(); pump(lambda: app._call and main.norm(app._call["number"]) == "0540000000" and app._call["status"] == "Talking"); rest(1.2); assert Q.log == ["start דוד", "stop"], Q.log
app._answer(); pump(lambda: main.norm(app._call["number"]) == "0522222222" and app._call["status"] == "Talking"); pump(lambda: Q.log == ["start דוד", "stop", "start דוד"], 4); app._hangup(); rest(1); app._call and app._hangup(); pump(lambda: not app._call); Q.log.clear(); print("recording OK")
app._call = {"number": "031234567", "status": "Talking", "incoming": True, "parked": "music", "name": "סבא", "since": 0}; app._auto_record(app._call); assert not Q.log; app._call["parked"] = None; app._auto_record(app._call); assert Q.log == ["start סבא"]; app._call = None; print("not while on hold OK")
# ברירת המחדל בהגדרות, ומה שנקבע לקבוצה או לאיש קשר גובר עליה
app._open_tab("options"); assert app._options_win.record.get() == "לא"; app._options_win.record.set("תמיד"); app._choose_record("תמיד"); assert app._load_settings()["record_all"]; app._open_tab("dial"); Q.active = False; Q.log.clear()
dial("0540000000"); assert Q.log == ["start 0540000000"]; over(); Q.log.clear(); dial("031234567"); rest(1.2); assert not Q.log, "לקבוצה נקבע רק כשעונים"; over(); app._book.set_group("משפחה", record="no"); ring(); app._answer(); pump(lambda: app._call["status"] == "Talking"); rest(1.2); assert not Q.log; over()
app._book.set_group("משפחה", record=""); ring(); app._answer(); pump(lambda: Q.log == ["start סבא"]); over(); Q.log.clear(); app._book.set_group("משפחה", record="in")
app._call = {"number": "", "status": "Talking", "incoming": True, "name": "", "since": time.monotonic()}; app._auto_record(app._call); assert not Q.log; app._call["since"] -= 3; app._auto_record(app._call); assert Q.log == ["start מספר חסוי"]; app._call = None; app._choose_record("לא"); print("default OK")
app._open_tab("options"); app._choose_view("מסך אחד גדול"); app.geometry("x".join(map(str, app._sizes()[2:]))); rest(); inside(app); assert app._group_menu.winfo_ismapped() and app._tree.winfo_height() > 40; app._choose_view("חלון קטן")
app.on_close(); make(); assert app._book.data["groups"]["משפחה"]["record"] == "in" and app._group_menu.winfo_manager(); app.on_close(); print("remembered OK\ngroups ALL OK")
sys.stdout.flush(); shutil.rmtree(D, ignore_errors=True); os._exit(0)
