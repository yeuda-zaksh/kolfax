"""עדכונים מול שרת מדומה במחשב, ושמירת הצלצול וההגדרות. שום פנייה לאינטרנט."""
import faulthandler, hashlib, http.server, json, os, shutil, sys, tempfile, threading, time, wave
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
sys.stdout = sys.stderr = open(os.path.join(H, "result_update.txt"), "w", encoding="utf-8", buffering=1)
faulthandler.dump_traceback_later(90, exit=True, file=sys.stdout)
import main; U = main.updater; D = tempfile.mkdtemp()
main.CONTACTS_PATH = os.path.join(D, "contacts.json"); main.SETTINGS_PATH = os.path.join(D, "settings.json")
boxes = []; main.messagebox.askyesno = lambda *a: boxes.append(a) or True; main.messagebox.showerror = lambda *a: boxes.append(a)
main.ringer.winsound.PlaySound = lambda *a: None; main.install.autostart = lambda on=None: False; main.BTPhoneApp._first_setup = lambda s: None; main.setup_bridge.call_bug = lambda: ""
BODY = os.urandom(3_000_000); feed = {}; rel = []; hits = []; LIMITED = []
class Site(http.server.BaseHTTPRequestHandler):
    def log_message(s, *a): pass
    def do_GET(s):
        if s.path == "/limited" and LIMITED: s.send_response(429); s.send_header("Content-Length", "0"); return s.end_headers()
        out = json.dumps(feed).encode() if s.path in ("/feed", "/limited") else json.dumps(rel).encode() if s.path == "/rel" else BODY; tag = '"%s"' % hashlib.md5(out).hexdigest(); same = s.headers.get("If-None-Match") == tag; hits.append((s.path, same))
        s.send_response(304 if same else 200); s.send_header("ETag", tag); s.send_header("Content-Length", "0" if same else str(len(out))); s.end_headers(); same or s.wfile.write(out)
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Site); threading.Thread(target=srv.serve_forever, daemon=True).start(); W = f"http://127.0.0.1:{srv.server_port}/"
def publish(v, sha=None, url=W + "x.exe"): f = {"url": url, "size": len(BODY), "sha256": sha or hashlib.sha256(BODY).hexdigest()}; feed.clear(); feed.update(version=v, notes="דברים חדשים", setup=f, portable=f)
publish(main.setup_bridge.VERSION); REAL_FILES = U.FILES; assert U.FEEDS[0].startswith(U.HOME) and all(f.startswith("https://gitlab.com/") for f in U.FEEDS) and REAL_FILES.startswith("https://") and not U.enabled()
U.FEEDS, U.FILES, U.enabled = (W + "feed",), W, lambda: True; assert main.CHECK_EVERY == 3600000 and main.CHECK_AGAIN == 300000
EVERY, main.CHECK_EVERY = main.CHECK_EVERY, 300
assert U.number("1.16.0") < U.number("1.16.1") < U.number("1.17") < U.number("1.100.0.0") and U.short("1.16.0.0") == U.short("1.16.0") == U.short("1.16") == "1.16" and U.short("1.16.1.0") == "1.16.1"
def pump(cond, t=8):
    end = time.time() + t
    while time.time() < end:
        app.update()
        if cond(): return
        time.sleep(.02)
    raise AssertionError("timeout")
def rest(t):
    e = time.time() + t
    while time.time() < e: app.update(); time.sleep(.02)
# הפעלה בלי אינטרנט: שלושה ניסיונות נוספים, ואז רק פעם בשעה. כשיש אינטרנט: בדיקה אחת. ידנית: תמיד
main.CHECK_EVERY, main.CHECK_AGAIN, real_check, runs = EVERY, 200, U.check, []
def broken(): runs.append(1); raise OSError("no internet")
U.check = broken; app = main.BTPhoneApp(); pump(lambda: len(runs) == 4); rest(1); assert len(runs) == 4, runs; app._check_now(lambda *a: runs.append(a[0])); pump(lambda: len(runs) == 6); rest(.6); assert len(runs) == 6; app.on_close()
runs.clear(); U.check = lambda: runs.append(1); app = main.BTPhoneApp(); pump(lambda: runs); rest(1); assert len(runs) == 1, runs; app.on_close(); U.check = real_check; main.CHECK_EVERY, main.CHECK_AGAIN = 300, 300000; print("once an hour OK")
app = main.BTPhoneApp(); tips = []; app._tray.set_tip = lambda *a: tips.append(a[-1]); B = app._btn_update; B_text = lambda: B.cget("text")
app._open_options(); assert "@YAHBDK" in app._credit.cget("text"); app._close_options()
pump(lambda: len(hits) >= 3); assert not B.winfo_manager() and not tips and hits[-1][1], "הכפתור מופיע בלי עדכון"
app._open_options(); app.update(); O = app._options_win; app._check_by_hand(); pump(lambda: "החדשה ביותר" in O.update_note.cget("text"))
publish("1.99.0"); pump(lambda: B.winfo_ismapped()); assert "1.99" in B_text() and len(tips) == 1; rest(1); assert len(tips) == 1, "ההודעה חוזרת בכל בדיקה"
app._check_by_hand(); pump(lambda: "1.99" in O.update_note.cget("text"))
U.FEEDS = ("http://127.0.0.1:9/", "http://127.0.0.1:9/b"); app._check_by_hand(); pump(lambda: "לא הצלחתי" in O.update_note.cget("text")); assert B.winfo_ismapped(); U.FEEDS = (W + "feed",); print("button OK")
LIMITED.append(1); U.FEEDS = (W + "limited", W + "feed"); publish("1.99.0.5"); assert U.check()["version"] == U.check()["version"] == "1.99.0.5"; LIMITED.clear(); publish("1.99.0.6"); assert U.check()["version"] == U.check()["version"] == "1.99.0.6"; U.FEEDS = (W + "feed",); print("limited address, backup OK")
for bad in ({"version": "1.99; x"}, {"setup": {"url": "https://example.com/a.exe", "size": 5, "sha256": "0" * 64}}, {"setup": {"url": W, "size": 5, "sha256": "zz"}}):
    publish("1.99.1"); feed.update(bad)
    try: U.check(); raise SystemExit("קובץ עדכון פגום התקבל")
    except (ValueError, KeyError): pass
publish("1.99.2", sha="0" * 64); pump(lambda: "1.99.2" in B_text()); boxes.clear(); app._update_now(); app.update(); X = app._box_win; assert [l.cget("text") for l in X.lines] == ["\u202bדברים חדשים\u202c"]; X.no.invoke(); rest(.3); assert not app._getting and not X.winfo_exists(); app._update_now(); app._box_win.yes.invoke(); pump(lambda: boxes); assert "לא הושלמה" in boxes[0][1] and not os.path.exists(U.folder()); assert B.winfo_ismapped() and not app._new_file; print("damaged file refused OK")

# חזרה לגרסה קודמת: רק ישנות יותר, מהחדשה לישנה, ורק קבצים מהאתר שלנו עם חתימה
publish(main.setup_bridge.VERSION); pump(lambda: not B.winfo_manager()); GOOD = hashlib.sha256(BODY).hexdigest(); assert all(f.startswith(REAL_FILES) and f.endswith(("versions.json", "versions.json/raw?ref=main")) for f in U.VERSIONS)
def page(v, sha=GOOD, url=W + "x.exe"): f = {"url": url, "size": len(BODY), "sha256": sha}; return {"version": v, "date": "27.12.2026", "notes": f"- חדש ב-{v}\n- עוד", "setup": f, "portable": f}
U.VERSIONS = (W + "rel",)
for bad in (page("1.20.0", "zz"), page("1.20.0", url="https://example.com/x.exe"), {"version": "1.20.0"}):
    rel[:] = [bad]
    try: U.older(); raise SystemExit("רשימת גרסאות פגומה התקבלה")
    except (ValueError, KeyError): pass
rel[:] = [page("1.19.1", "0" * 64), page("1.99.0"), page("1.20.0"), page("1.18.0"), page(main.setup_bridge.VERSION)]
L = U.older(); assert [x["version"] for x in L] == ["1.20.0", "1.19.1"], L
app._open_versions(); pump(lambda: app._box_win and app._box_win.winfo_exists()); X = app._box_win; assert "1.20" in X.pick.get() and "27.12.2026" in X.pick.get() and "1.20.0" in X.lines[0].cget("text")
X.pick._command(X.pick.cget("values")[1]); pump(lambda: app._box_win is not X and "1.19.1" in app._box_win.lines[0].cget("text")); assert "1.19.1" in app._box_win.pick.get(); X = app._box_win; app.update()
assert all(c.winfo_rooty() + c.winfo_height() <= X.winfo_rooty() + X.winfo_height() for c in X.winfo_children() if c.winfo_ismapped()), "נחתך"
boxes.clear(); X.yes.invoke(); assert B.winfo_manager(); pump(lambda: boxes); assert "לא הושלמה" in boxes[0][1] and not B.winfo_manager() and not app._new_file      # קובץ שלא מתאים לחתימה לא מותקן
went = []; keep = U.launch, app.on_close; U.launch = lambda *a: went.append(a); app.on_close = lambda: went.append("closed")
app._open_versions(); pump(lambda: app._box_win and app._box_win.winfo_exists()); app._box_win.yes.invoke(); pump(lambda: "closed" in went); assert went[0][1] == "--update" and open(went[0][0], "rb").read() == BODY
U.launch, app.on_close = keep; app._new_file = ""; app._show_update(); U.clean()
real_open = U._open; U._open = lambda *a, **k: (_ for _ in ()).throw(OSError("no internet")); app._open_versions(); pump(lambda: "לא הצלחתי" in O.versions_note.cget("text")); U._open = real_open; print("older versions OK")

# צלצול מקובץ שנמחק, והגדרות, נשארים אחרי עדכון
mine = os.path.join(D, "הניגון שלי.mp3"); shutil.copy(os.path.join(H, "tone.mp3"), mine); main.filedialog.askopenfilename = lambda **k: mine
app._choose_ring(main.FROM_FILE); pump(lambda: app._settings["ring_name"] == "הניגון שלי", 20); os.remove(mine); app._choose_keep("להשאיר"); app._book.add("", "סבא", "03-1234567"); app._close_options()
sizes = lambda: {f: hashlib.sha256(open(os.path.join(D, f), "rb").read()).hexdigest() for f in ("ringtone.wav", "settings.json", "contacts.json")}
before = sizes(); launched = []; U.launch = lambda *a: launched.append(a)
publish("1.99.3"); pump(lambda: "1.99.3" in B_text()); app._call = {"status": "x"}; show = app._show_popup; app._show_popup = lambda: None; app._update_now(); app._box_win.yes.invoke(); pump(lambda: "אחרי השיחה" in B_text()); rest(1.5); assert not launched, "נסגר באמצע שיחה"
closed = []; real_close = app.on_close; app.on_close = lambda: closed.append(1); app._call = None; pump(lambda: closed); path, *args = launched.pop(); assert args == ["--update", sys.executable] and open(path, "rb").read() == BODY; real_close()
old = os.path.join(D, "דיבורית - ניידת.exe"); open(old, "wb").write(b"old"); real, sys.executable = sys.executable, path
lock = open(old, "rb"); threading.Timer(1.2, lock.close).start(); assert U.replace(old, ["--tray"]) and open(old, "rb").read() == BODY and launched.pop() == (old, "--tray", "--updated")
lock = open(old, "rb"); assert not U.replace(old, tries=2) and launched.pop() == (old, "--update-failed") and not os.path.exists(old + ".new"); lock.close(); sys.executable = real
sys.argv.append("--updated"); app = main.BTPhoneApp(); app.update(); assert "עודכנה" in app._debug_box.get("1.0", "end")
assert app._settings["ring_name"] == "הניגון שלי" and app._settings["keep_keys"] and app._ringer._file() == os.path.join(D, "ringtone.wav") and [c["name"] for c in app._book.view("")] == ["סבא"] and sizes() == before
with wave.open(app._ringer._file()) as w: assert w.getnframes() / w.getframerate() > 1
app.on_close(); U.clean(); W10 = main.setup_bridge
E = "Deployment failed with HRESULT: 0x80073D0A, The package could not be installed because the Windows Firewall service is not running."
assert "חומת האש" in W10.explain(E) and "Deployment" not in W10.explain(E) and "0x80070005" in W10.explain("x 0x80070005 y") and "קוד" not in W10.explain("אחר") and not W10.old_windows()
app = main.BTPhoneApp(); boxes.clear(); main.messagebox.showwarning = lambda *a: boxes.append(a); app._setup_finished(E); pump(lambda: boxes); assert boxes[0][0] == "רכיב הקול לא נרשם" and "חומת האש" in boxes[0][1] and "Deployment" not in boxes[0][1]; rest(1.3); assert len(boxes) == 1, "אזהרת Windows ישן ב-Windows חדש"
boxes.clear(); SCAN = "לא ניתן לאתר את Windows Runtime מסוג 'Windows.ApplicationModel.Calls.PhoneCall'."; app._setup_done = app._installed = True
app._eq.put(("scan_failed", SCAN)); pump(lambda: boxes); app._eq.put(("scan_failed", SCAN)); rest(.5); T = app._debug_box.get("1.0", "end"); assert len(boxes) == 1 and "Windows 11" in boxes[0][1] and "Runtime" not in T and T.count("אי אפשר לדבר") == 1 and app._load_settings()["told_old_windows"]; app.on_close()
W10.CALLS_BUILD = 10 ** 6; boxes.clear(); app = main.BTPhoneApp(); pump(lambda: "אי אפשר לדבר" in app._debug_box.get("1.0", "end")); rest(.5); assert not boxes, "ההודעה קופצת בכל הפעלה"; app.on_close()
w = main.installer_window(); w.update(); assert "Windows 11" in w.info.cget("text") and w.row.winfo_rooty() >= w.box.winfo_rooty() + w.box.winfo_height(), "ההתקנה חורגת מהחלון"; w.destroy(); print("clear messages OK")
print("ringtone and settings stay OK\nupdate ALL OK"); sys.stdout.flush(); shutil.rmtree(D, ignore_errors=True); os._exit(0)
