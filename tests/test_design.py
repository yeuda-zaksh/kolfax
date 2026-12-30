"""מה שמופיע בכל מצב: הכפתורים, החלונית שבצד המסך, הקרדיט, והשתקת הרמקול."""
import os
src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "test_more.py"), encoding="utf-8").read()
exec(compile(src[:src.index('"""הרחבה בחלונית')].replace("test_more", "test_design").replace("result_more", "result_design").replace("_more.json", "_design.json"), "head", "exec"))
P = app._popup; names = "answer park dial_call clear hangup".split()
def on(): return {n for n in names if getattr(app, "_btn_" + n).winfo_ismapped()}
def texts(w): return [c.cget("text") for c in w.winfo_children() if c.winfo_class() == "Label"] + [t for c in w.winfo_children() for t in texts(c)]
sight = [False]; main.BTPhoneApp._in_sight = lambda s: sight[0]
app.deiconify(); app._open_tab("dial"); rest(.3)
# בלי שיחה: רק חיוג. בשיחה: רק מה ששייך לה
assert on() == {"dial_call"} and not app._aud.winfo_ismapped() and not app._who_box.winfo_ismapped() and app._dial_hint.winfo_ismapped()
ph.win.send("ring"); pump(app, lambda: app._call); rest(.3); assert on() == {"answer", "hangup"} and app._aud.winfo_ismapped() and app._who_box.winfo_ismapped(), on()
pump(app, P.visible)
# החלון פתוח: החלונית נעלמת, והמקש שעונה ממשיך לפעול. החלון נסגר: היא חוזרת
P.key = (0, 120); sight[0] = True; pump(app, lambda: not P.visible(), 3); assert P.shown and app._ring_flash
sight[0] = False; pump(app, P.visible); app._answer(); pump(app, lambda: app._call and app._call["status"] == "Talking"); rest(.3); assert on() == {"dial_call", "hangup"}, on()
def tap(spot): main.tray.u32.PostMessageW(P.hwnd, 0x202, 0, (round((main.popup.PAD + spot[1]) * P.k) + P._above()) << 16 | round((main.popup.PAD + spot[0]) * P.k))
# צמצום: נעלמת עד סוף השיחה, גם כשהזמן ממשיך להתעדכן. השיחה הבאה מופיעה כרגיל
pump(app, lambda: not P._move); tap(main.popup.FOLD); pump(app, lambda: not P.visible(), 3); rest(1.5); assert not P.visible() and app._call["status"] == "Talking"
ph.win.send("waiting"); rest(.6)
if app._other: pump(app, P.visible); assert "ענה" in app._btn_answer.cget("text") and "answer" in on()
app._hangup(); pump(app, lambda: not app._call, 12) if not app._other else None
while app._call: app._hangup(); rest(1)
rest(.6); assert not P.visible(); ph.win.send("ring"); pump(app, lambda: app._call); pump(app, P.visible); app._hangup(); pump(app, lambda: not app._call); rest(.3); assert on() == {"dial_call"}
# הקרדיט רק בהגדרות
assert not any("YAHBDK" in t for t in texts(app)); app._open_options(); rest(.3); assert sum("YAHBDK" in t for t in texts(app)) == 1; app._close_options()
# השתקת הרמקול: נשלחת לרכיב, וכיבוי בהגדרות נשמר
said = []; app._fax.fax.say = lambda t, start=True: said.append(t) or True
app._fax.event({"event": "hello", "folder": ""}); app._open_options(); app._options_win.hush.toggle(); assert said == ["hush on", "hush off"] and app._load_settings()["hush"] is False; app._close_options()
ph.win.send("ring"); pump(app, lambda: app._call); app._answer(); pump(app, lambda: app._fax.ready)      # קבלה מוצגת רק בתוך שיחה
app._fax.event({"event": "hush", "on": "True"}); app._fax.event({"event": "progress", "part": "0.3", "dir": "in", "letter": "True"}); assert "מושתקים" in app._fax.text.cget("text")
app.on_close(); [os.remove(p) for p in (main.CONTACTS_PATH, main.SETTINGS_PATH) if os.path.exists(p)]
print("design ALL OK")
