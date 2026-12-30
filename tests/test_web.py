"""חיוג מאתרים: מי רשאי לחייג, ומה קורה בכל מצב. עם "browser" מפעיל גם Chrome ו-Edge נסתרים עם פרופיל נפרד."""
import os
src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "test_more.py"), encoding="utf-8").read()
exec(compile(src[:src.index("app = main.BTPhoneApp()")].replace("test_more", "test_web").replace("result_more", "result_web").replace("_more.json", "_web.json"), "head", "exec"))
import http.client, tempfile, shutil, web, install
main.WEB_HOME = tempfile.mkdtemp(); web.PORT = 47816                # לא על הכתובת של התוכנה שהמשתמש מפעיל
exec(compile(src[src.index("app = main.BTPhoneApp()"):src.index('"""הרחבה בחלונית')], "connect", "exec"))
def post(path="/dial", body="", origin=web.ORIGIN, host="127.0.0.1:47816", method="POST"):
    c = http.client.HTTPConnection("127.0.0.1", web.PORT, timeout=4); h = {"Host": host}
    if origin: h["Origin"] = origin
    c.request(method, path, body.encode(), h); r = c.getresponse().status; c.close(); return r
dialed = []; real = ph.dial; ph.dial = lambda *a, **k: dialed.append(a[0]); boxes = []; app._add_debug = boxes.append; app._to_tray()
def reset(): dialed.clear(); boxes.clear(); app._busy = ""; app._dialed = ("", 0.0)
assert post("/hello") == 200
for bad in (dict(origin=None), dict(origin="https://example.com"), dict(origin="null"), dict(origin="chrome-extension://" + "a" * 32), dict(host="example.com"), dict(path="/x"), dict(body="0" * 300)):
    assert post(**{"body": "0520000001", **bad}) == 403, bad
try: assert post(method="GET", body="0520000001") == 501
except ConnectionError: pass           # השרת סוגר בלי לקרוא את הגוף, ולפעמים Windows קוטע את החיבור לפני התשובה
rest(.3); assert not dialed and not app._dial_buf.get(), dialed
assert post(body="052-000-0001") == 200; rest(.3); assert dialed == ["0520000001"] and app.state() == "withdrawn" and not app._offers.open, dialed
post(body="0520000001"); rest(.3); assert len(dialed) == 1, "לחיצה כפולה"
reset(); post(body="*2700"); rest(.3); assert dialed == ["*2700"]
for odd in ("*21*0520000001#", "*720520000001", "#31#0520000001"):
    reset(); app._to_tray(); post(body=odd); rest(.3); assert not dialed and boxes and app.state() == "normal", (odd, dialed)
reset(); post(body="שלום"); rest(.2); assert not dialed and not boxes
reset(); app._phone.connected, was = False, app._phone.connected; post(body="0520000002"); rest(.3); assert not dialed and "לא מחובר" in boxes[0] and app._dial_buf.get() == "0520000002"; app._phone.connected = was
reset(); ph.dial = real; ph.win.send("answer"); pump(app, lambda: app._call); boxes.clear(); post(body="0520000003"); rest(.3); assert "באמצע שיחה" in boxes[0] and not app._other; app._hangup(); pump(app, lambda: not app._call)
print("who may dial OK")
clip = [""]; app.clipboard_clear = lambda: clip.__setitem__(0, ""); app.clipboard_append = lambda t: clip.__setitem__(0, t)
app._open_options(); rest(.4); assert app._options_win.web.winfo_ismapped(); app._options_win.web.invoke(); rest(.4); W = app._web_win; D = os.path.join(main.WEB_HOME, web.FOLDER)
W.address.invoke(); assert clip[0] == "chrome://extensions"; W.place_btn.invoke(); assert clip[0] == D and sorted(os.listdir(D)) == ["background.js", "icon.png", "manifest.json", "page.js"]
post("/hello"); rest(.3); assert "מחובר" in W.state_line.cget("text"); W.destroy(); open(os.path.join(D, "page.js"), "w").close(); web.refresh(main.WEB_HOME); assert os.path.getsize(os.path.join(D, "page.js")) > 1000
assert web.listen(print) is None, "כתובת תפוסה"; print("window OK")
if "browser" in sys.argv:
    from cdp import Browser
    p = os.path.join(D, "background.js"); s = open(p, encoding="utf-8").read(); open(p, "w", encoding="utf-8").write(s.replace("47815", "47816"))
    import threading
    from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
    PAGE = """<meta charset=utf-8><style>p{font:16px Arial;margin:14px}</style><p id=a>טלפון: 052-000-0011 בשעות הערב<p id=b>(02) 000-0012<p id=c><a href="tel:+972-3-000-0013">התקשרו אלינו</a><p id=d>תאריך 26.12.2026 בשעה 18:30, מחיר 1,234,567
<p id=e><b>054</b>-<span>0000014</span><p id=f>מוקד *2700<p id=g>052-0000015 / 053-0000016<p id=h>הזמנה 123456789012<p id=i>+972 50 000 0017<p id=j>050-0000018 050-0000019<p id=k>02.05.2026 בשעה 9<p id=l>קרא 5551234<iframe id=m srcdoc="<p id=x>077-0000020</p>" style="height:60px"></iframe>"""
    class Pg(BaseHTTPRequestHandler):
        def do_GET(s): d = PAGE.encode(); s.send_response(200); s.send_header("Content-Type", "text/html"); s.send_header("Content-Length", str(len(d))); s.end_headers(); s.wfile.write(d)
        def log_message(s, *a): pass
    site = ThreadingHTTPServer(("127.0.0.1", 0), Pg); threading.Thread(target=site.serve_forever, daemon=True).start(); URL = f"http://127.0.0.1:{site.server_port}/"
    WANT = dict(a="0520000011", b="020000012", c="+97230000013", d="", e="0540000014", f="*2700", g="0520000015", h="", i="+972500000017", j="0500000018", k="", l="", m="0770000020")
    ph.dial = lambda *a, **k: dialed.append(a[0])
    for exe in (r"C:\Program Files\Google\Chrome\Application\chrome.exe", r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"):
        prof = tempfile.mkdtemp(); hello = []; b = Browser(exe, prof, "--enable-unsafe-extension-debugging", "--window-size=900,900"); done = []; errs = []
        def go():
            try:
                t = b("Target.createTarget", url=URL)["targetId"]; s = b.attach(t); time.sleep(1.2)
                i = b("Extensions.loadUnpacked", path=D)["id"]; assert web.ORIGIN.endswith(i), i; time.sleep(1.5)
                sw = b.attach(next(x["targetId"] for x in b("Target.getTargets")["targetInfos"] if x["type"] == "service_worker" and i in x["url"]))
                b.js(sw, "globalThis.menu=[]; { const u=chrome.contextMenus.update; chrome.contextMenus.update=(i,p,c)=>{menu.push(p); return u.call(chrome.contextMenus,i,p,c)}; } 1")
                for k, want in WANT.items():
                    x, y = b.js(s, f"(()=>{{const e=document.getElementById('{k}');let r;if('{k}'=='m')r=e.getBoundingClientRect(),r={{left:r.left+25,top:r.top+22,height:10}};else{{const g=document.createRange();g.selectNodeContents(e);r=g.getClientRects()[0];if('{k}'=='a')r={{left:r.left-0,top:r.top,height:r.height,width:r.width}}}};return [r.left+('{k}'=='a'?75:20),r.top+r.height/2]}})()")
                    b("Input.dispatchMouseEvent", s, type="mouseMoved", x=x, y=y); time.sleep(.3)
                    b("Input.dispatchMouseEvent", s, type="mousePressed", x=x, y=y, button="right", clickCount=1); time.sleep(.15)
                    got = b.js(sw, "[number, menu.at(-1)?.visible ?? null, menu.at(-1)?.title ?? '']"); b("Input.dispatchMouseEvent", s, type="mouseReleased", x=x, y=y, button="right", clickCount=1)
                    if got[0] != want or bool(got[1]) != bool(want): errs.append((k, want, got))
                b.js(s, "getSelection().selectAllChildren(document.getElementById('l'))"); r = b.js(s, "getSelection().removeAllRanges(); const g=document.createRange(), n=document.getElementById('l').firstChild; g.setStart(n,4); g.setEnd(n,11); getSelection().addRange(g); const q=g.getBoundingClientRect(); [q.left+5,q.top+5]")
                b("Input.dispatchMouseEvent", s, type="mousePressed", x=r[0], y=r[1], button="right", clickCount=1); time.sleep(.2); n = b.js(sw, "number")
                if n != "5551234": errs.append(("selected", n))
                b.js(sw, "chrome.contextMenus.onClicked.dispatch({menuItemId:'dial',frameId:0},{id:1}); 1"); time.sleep(.6)
                done.append(b.js(s, f"fetch('http://127.0.0.1:{web.PORT}/dial',{{method:'POST',body:'0529999999',mode:'no-cors'}}).then(r=>r.type,e=>'blocked')"))
            except Exception as exc: import traceback; errs.append(traceback.format_exc())
            finally: b.close(); done.append("end")
        reset(); app._to_tray(); put = app._web.on_event; app._web.on_event = lambda *a: (hello.append(a[0]), put(*a))
        threading.Thread(target=go, daemon=True).start(); pump(app, lambda: "end" in done, 45); rest(.3); app._web.on_event = put; shutil.rmtree(prof, ignore_errors=True)
        print(os.path.basename(exe), "hello", hello[:1], "dialed", dialed, "site itself:", done[0], "errors", errs); assert not errs and dialed == ["5551234"] and hello[0] == "hello"
    site.shutdown()
app.on_close(); web.remove(main.WEB_HOME); assert not os.path.exists(D); shutil.rmtree(main.WEB_HOME); [os.remove(p) for p in (main.CONTACTS_PATH, main.SETTINGS_PATH) if os.path.exists(p)]
print("web ALL OK")
