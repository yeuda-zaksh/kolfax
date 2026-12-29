"""לשונית המסמכים: מתי מאזינים, מתי מותר לשלוח, ומה מוצג."""
import os, tempfile
src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "test_more.py"), encoding="utf-8").read()
exec(compile(src[:src.index('"""הרחבה בחלונית')].replace("test_more", "test_fax").replace("result_more", "result_fax").replace("_more.json", "_fax.json"), "head", "exec"))
D = tempfile.mkdtemp(); SEEN = os.environ["FAX_SEEN"] = os.path.join(D, "seen.txt"); F = app._fax; F.fax.exe = [sys.executable, os.path.join(H, "fake_fax.py")]
seen = lambda: open(SEEN, encoding="utf-8").read().split("\n")[:-1] if os.path.exists(SEEN) else []
cmds = lambda: [x for x in seen() if not x.startswith("hush")]
state = lambda b: b.cget("state")
says = lambda t: t in F.text.cget("text").replace("\n", " ").replace("\u202b", "").replace("\u202c", "").replace("\u2068", "").replace("\u2069", "")
# בלי שיחה: לא מאזינים, והכפתורים כבויים
assert state(F.b_send) == state(F.b_letter) == state(F.b_test) == "disabled" and not seen()
ph.win.send("ring"); pump(app, lambda: app._call); rest(.3); assert not seen() and state(F.b_send) == "disabled"
app._answer(); pump(app, lambda: F.ready); pump(app, lambda: seen()[:1] == ["listen"]); assert state(F.b_send) == "normal"
# הקול עבר לטלפון ובחזרה
app._phone.audio_to_pc(False); rest(.6)
if not F.ready: assert cmds()[-1] == "deaf"; ph.win.send("pickup"); pump(app, lambda: F.ready)
F.send("send", r"C:\א\מכתב יפה.docx"); pump(app, lambda: says("הגיע בשלמותו")); assert cmds()[-1] == r"send C:\א\מכתב יפה.docx" and not F.kind
F.send("letter", r"C:\מקבל.docx"); pump(app, lambda: says("התקבל מסמך: מכתב.docx")); assert state(F.b_last) == "normal" and not F.incoming
F.send("letter", "קטוע"); pump(app, lambda: says("נקלטו 37%")); assert not F.incoming and state(F.b_letter) == "normal"
F.test(); pump(app, lambda: says("5/5"))
# שליחה בדרך: אין שליחה שנייה, ואפשר לעצור
F.send("send", "בדרך"); pump(app, lambda: says("25%")); assert state(F.b_send) == "disabled" and F.b_stop.winfo_manager()
n = len(cmds()); F.send("send", "אחר"); assert len(cmds()) == n; F.stop(); pump(app, lambda: says("נעצרה")); assert state(F.b_send) == "normal"
# מיקרופון מושתק: הצלילים לא היו עוברים
app._set_muted(True); main.filedialog.askopenfilename = None; F.choose("send"); assert says("מושתק"); app._set_muted(False)
# הרכיב נפל: אומרים, וחוזרים להאזין
F.send("letter", "נופל"); pump(app, lambda: says("נסגר באמצע")); pump(app, lambda: cmds()[-1] == "listen"); assert state(F.b_send) == "normal"
# ניתוק באמצע שליחה
F.send("send", "בדרך"); pump(app, lambda: F.kind and says("25%")); app._hangup(); pump(app, lambda: says("השיחה הסתיימה")); assert not F.ready and cmds()[-1] == "deaf" and state(F.b_send) == "disabled"
# רכיב חסר
F.fax.close(); F.fax.exe = [os.path.join(D, "אין.exe")]; ph.win.send("ring"); pump(app, lambda: app._call); app._answer(); pump(app, lambda: says("רכיב המסמכים חסר"))
app._hangup(); pump(app, lambda: not app._call); app._choose_view("מסך אחד גדול"); rest(.5); assert F.b_send.winfo_ismapped()
def whole():        # הלוח כולו נראה, גם בחלון הקטן ביותר
    app.geometry("x".join(map(str, app._sizes()[2:]))); rest(.4); page = app._pages["fax"]
    for w in (F.b_send, F.b_letter, F.bar, F.b_stop, F.text, F.b_last, F.b_folder): assert w.winfo_ismapped() and w.winfo_rooty() + w.winfo_height() <= page.winfo_rooty() + page.winfo_height(), (str(w), page.winfo_height())
    assert page.winfo_rooty() + page.winfo_height() <= app.winfo_rooty() + app.winfo_height(), "הלוח יוצא מהחלון"
F.kind = "send"; F.tell("הקול של השיחה לא נמצא במחשב. לחץ בלשונית החיוג על העבר קול למחשב ונסה שוב."); F.draw(); whole(); F.kind = ""; F.draw(); assert not F.b_stop.winfo_manager()
app._open_options(); rest(.3); assert not F.b_send.winfo_ismapped(); app._close_options(); rest(.3); assert F.b_send.winfo_ismapped()
app.on_close(); print("fax OK")
for p in (main.CONTACTS_PATH, main.SETTINGS_PATH):
    if os.path.exists(p): os.remove(p)
print("ALL OK")
