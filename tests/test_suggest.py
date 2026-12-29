"""הצעות בשדה החיוג: לפי שם ולפי ספרות."""
import os
src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "test_more.py"), encoding="utf-8").read()
exec(compile(src[:src.index('"""הרחבה בחלונית')].replace("test_more", "test_suggest").replace("result_more", "result_suggest").replace("_more.json", "_suggest.json"), "head", "exec"))
from suggest import matches
C = [dict(name=n, number=t) for n, t in (("שפיגל משה", "052-0600001"), ("שפיגל יעקב", "052-0611112"), ("משה כהן", "+972520622223"), ("רחל שפיגלמן", "03-5200001"), ("גמ\"ח שמחות", "02-0000152"))]
names = lambda q, calls=(): [n for n, _ in matches(q, C, calls)]
assert names("שפיגל") == ["שפיגל משה", "שפיגל יעקב", "רחל שפיגלמן"] and names("משה שפ") == ["שפיגל משה"], names("משה שפ")
assert names("משה") == ["משה כהן", "שפיגל משה"] and names("אין") == [] and names("0") == [] and names("") == []
assert names("052") == ["שפיגל משה", "שפיגל יעקב", "משה כהן"] and names("05206") == names("052") and names("05206-1") == ["שפיגל יעקב"] and names("+972 52-062") == ["משה כהן"] and names("520")[-1] == "רחל שפיגלמן"
assert matches("0520", C, [dict(number="0520999999"), dict(number="0520600001"), dict(number="0520999999")])[-1] == ("", "0520999999") and len(matches("0520", C, [dict(number="0520999999")] * 3)) == 4
big = [dict(name=f"איש קשר {i}", number=f"052{i:07d}") for i in range(5000)]; t = time.perf_counter(); matches("052", big); matches("קשר", big); t = time.perf_counter() - t; print("5000 contacts, two searches", round(t, 3)); assert t < .5
for c in C: app._book.add(MAC, c["name"], c["number"])
app._refresh_contacts(); dialed = []; real = ph.dial; ph.dial = lambda *a, **k: dialed.append(a[0])
O, B, E = app._offers, app._dial_buf, app._dial_entry; first = len(app._find_offers("052"))
def typ(t): B.set(t); rest(.1)
typ("שפיגל"); assert O.open and O.winfo_ismapped() and len(O.items) == 3 and O.rows[0][0].winfo_ismapped() and not O.rows[3][0].winfo_ismapped()
app._dial(); rest(.1); assert not dialed and O.open and B.get() == "שפיגל", "שם עם כמה התאמות לא מחייג"
O.click(1); rest(.1); assert B.get().replace("-", "") == "0520600001" and O.open; rest(.6); assert not O.open and not dialed, "לחיצה אחת בוחרת"
typ("שפיגל"); O.click(0); O.click(0); rest(.2); assert [d.replace("-", "") for d in dialed] == ["0520611112"] and not O.open, dialed
dialed.clear(); app._busy = ""; app._dialed = ("", 0.0); typ("שפיגל י"); assert len(O.items) == 1; app._dial(); rest(.2); assert [d.replace("-", "") for d in dialed] == ["0520611112"], dialed
dialed.clear(); app._busy = ""; app._dialed = ("", 0.0); typ("קקקק"); app._dial(); rest(.1); assert not dialed and O.open and not O.items and "לא נמצא" in O.more.cget("text"); typ(""); assert not O.open
typ(""); [app._key_press(k) for k in "0520"]; rest(.1); assert O.open and O.winfo_rooty() + O.winfo_height() <= app._pad.winfo_rooty(), "ההצעות מכסות את המקשים"
app._key_press("6"); app._key_press("1"); rest(.1); assert len(O.items) == 1; app._key_back(); rest(.1); assert len(O.items) >= 2
typ("05206"); O.step(1); O.step(1); assert O.at == 1; want = O.items[1][1]; O.step(-1); O.step(-1); assert O.at == len(O.items) - 1; O.mark(1); app._enter(type("E", (), {"widget": E})()); rest(.1); assert B.get() == want and not dialed and not O.open, (B.get(), dialed)
typ("052"); app._click_outside(type("E", (), {"widget": app._con_tree if hasattr(app, "_con_tree") else app})()); assert not O.open
app._put_number("0520"); rest(.1); assert not O.open, "מספר שהתוכנה שמה לא פותח הצעות"
app._busy = ""; B.set(""); ph.dial = real; ph.win.send("answer"); pump(app, lambda: app._call); typ("052"); assert not O.open, "ספרות בשיחה הן לשלוחה"
typ("שפיגל"); assert O.open; typ(""); app._hangup(); pump(app, lambda: not app._call)
got = []; app._contact_form = lambda *a, **k: got.append(a[1:3]); typ("שמואל"); app._add_contact(); typ("0521"); app._add_contact(); assert got == [("שמואל", ""), ("", "0521")], got
app.on_close(); [os.remove(p) for p in (main.CONTACTS_PATH, main.SETTINGS_PATH) if os.path.exists(p)]
print("suggest ALL OK")
