"""מקש המענה, והמקלדת בחלונית הקופצת. הלוח של Windows מדומה, והמקש הוא F24 כדי לא להפריע למשתמש."""
import os
src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "test_more.py"), encoding="utf-8").read()
exec(compile(src[:src.index('"""הרחבה בחלונית')].replace("test_more", "test_keys").replace("result_more", "result_keys"), "head", "exec"))
import popup, hotkey, json
from types import SimpleNamespace as NS
u32 = main.tray.u32; P = app._popup; sent = []; ph.dtmf = sent.append; clip = ["050-000 0131"]; events = []; put = P.on_event; P.on_event = lambda t: (events.append(t), put(t))
app.clipboard_get = lambda: clip[0]; app.clipboard_clear = lambda: clip.__setitem__(0, ""); app.clipboard_append = lambda t: clip.__setitem__(0, clip[0] + t)
def post(msg, wp=0, lp=0): u32.PostMessageW(P.hwnd, msg, wp, lp); rest(.25)
def click(tag):
    if tag == "more": x, y = popup.MORE[:2]
    else: x, y = popup.panel_spots(P.keypad, P.extra, P.typed)[tag][:2]; y -= popup.GAP + popup.TOOLS_H + (popup.PAD_H if P.keypad else 0)
    u32.PostMessageW(P.hwnd, 0x202, 0, (round((popup.PAD + y) * P.k) + P._above()) << 16 | round((popup.PAD + x) * P.k)); rest(.4)
F24 = 135
assert hotkey.name((2, 120)) == "Ctrl + F9" and hotkey.name((0, 13)) == "אנטר" and hotkey.typing((0, 65)) and not hotkey.typing((2, 65)) and not hotkey.typing((0, 120))
for bad in (None, [], [0], [0, 27], [0, 17], ["a", 5], [9, 65], {"a": 1}, [0, 300]): assert not hotkey.valid(bad), bad
# בחירה בהגדרות
assert app._settings["answer_key"] is None and P.key is None
app._open_options(); rest(.3); W = app._options_win; assert "ללא" in W.key.cget("text")
app._pick_key(); assert "לחץ עכשיו" in W.key.cget("text")
app._key_picked(NS(keycode=17, state=4)); assert "לחץ עכשיו" in W.key.cget("text"), "Ctrl לבד לא נבחר"
app._key_picked(NS(keycode=27, state=0)); assert "ללא" in W.key.cget("text") and P.key is None
app._pick_key(); app._key_picked(NS(keycode=65, state=0)); assert P.key == (0, 65) and "הקלדה רגילה" in W.key_note.cget("text")
app._pick_key(); app._key_picked(NS(keycode=F24, state=4)); assert P.key == (2, F24) and "Ctrl + F24" in W.key.cget("text")
app._set_answer_key(None); assert P.key is None and app._load_settings()["answer_key"] is None
real = hotkey.free; hotkey.free = lambda k: False; app._pick_key(); app._key_picked(NS(keycode=F24, state=0)); assert P.key is None and "תפוס" in W.key_note.cget("text"); hotkey.free = real
app._pick_key(); W.event_generate("<KeyPress>", keycode=F24); rest(.2); assert P.key == (0, F24), P.key
assert app._load_settings()["answer_key"] == [0, F24]; app._close_options(); print("choose key OK")
# המקש פעיל רק בזמן צלצול, גם כשהחלון סגור
app._to_tray(); assert P._armed is None and hotkey.free((0, F24))
app._answer_by_key(); rest(.3); assert not app._call
ph.win.send("ring"); pump(app, lambda: P.shown and P._armed == (0, F24)); assert not hotkey.free((0, F24)), "המקש לא נתפס"
post(0x312, 1); pump(app, lambda: app._call and app._call["status"] == "Talking"); pump(app, lambda: P._armed is None); assert hotkey.free((0, F24)), "המקש לא שוחרר"
calls = []; second, ph.second = ph.second, lambda *a: calls.append(1); app._key_at = 0; app._answer_by_key(); rest(.2); assert not calls, "המקש פעל בלי צלצול"
other, app._other = app._other, {"state": "on", "number": "031234567"}; app._show_popup(); pump(app, lambda: P._armed == (0, F24)); post(0x312, 1); post(0x312, 1); assert calls == [1], calls
app._other = other; ph.second = second; app._show_popup(); pump(app, lambda: P._armed is None); print("answer key OK")
# המקלדת בחלונית
class Win:
    def __init__(s): s.front, s.log = 4242, []
    def __getattr__(s, n): return getattr(u32, n)
    def GetForegroundWindow(s): return s.front
    def SetForegroundWindow(s, h): s.front = h; s.log.append(h); return 1
    def IsWindow(s, h): return 1
    def SetFocus(s, h): return 0
    HE, EN = 0x40D040D, 0x4090409; layout = EN
    def GetKeyboardLayout(s, t): return s.layout
    def GetKeyboardLayoutList(s, n, a): a[0], a[1] = s.EN, s.HE; return 2
    def ActivateKeyboardLayout(s, h, f): s.layout = h.value; return 1
fake_win = popup.u32 = Win(); held = set(); P._down = lambda vk: vk in held
post(0x100, 53); assert not sent, "מקלדת כשלוח המקשים סגור"
click("more"); assert fake_win.front == 4242, "ההרחבה לא לוקחת את המקלדת"
click("pad"); assert P.keypad and fake_win.front == P.hwnd, "לוח המקשים לוקח את המקלדת"
held.add(17); post(0x100, 86); assert app._dial_buf.get() == "0500000131" and P.typed == "0500000131" and not sent, (app._dial_buf.get(), sent)
assert P.extra == "dial"; clip[0] = "x"; post(0x100, 67); assert clip[0] == "0500000131"
post(0x100, 53); assert not sent; held.clear()
post(0x100, 49); held.add(16); post(0x100, 56); post(0x100, 51); held.clear(); post(0x100, 105); post(0x100, 65); assert sent == list("1*#9") and P.typed == "1*#9", (sent, P.typed)
post(0x100, 8); assert P.typed == "1*#"
post(0x100, 27); assert fake_win.front == 4242; click("key5"); assert fake_win.front == P.hwnd; click("pad"); assert not P.keypad and fake_win.front == 4242, "המקלדת חוזרת לתוכנה הקודמת"
click("pad"); fake_win.front = 777; click("pad"); assert fake_win.front == 777, "לא לקחת מקלדת מתוכנה שהמשתמש עבר אליה"
click("pad"); app._hangup(); pump(app, lambda: not app._call); rest(.8); assert fake_win.front == 777 and not P.visible(); print("popup keyboard OK")
ph.win.send("answer"); pump(app, lambda: P.visible() and app._call and not P._move); rest(.5); fake_win.front = 4242; click("more"); click("pad"); assert fake_win.layout == Win.EN; click("dial"); assert fake_win.layout == Win.HE and P.adding, "החיפוש בעברית"; click("pad"); assert fake_win.layout == Win.EN; click("dial"); click("more"); assert fake_win.layout == Win.EN and fake_win.front == 4242
click("more"); click("dial"); assert fake_win.layout == Win.HE; app._hangup(); pump(app, lambda: not app._call); rest(.8); assert fake_win.layout == Win.EN; print("popup language OK")
popup.u32 = u32; app.on_close(); [os.remove(p) for p in (main.CONTACTS_PATH, main.SETTINGS_PATH) if os.path.exists(p)]
print("keys ALL OK")
