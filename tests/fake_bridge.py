import sys, json, base64, os, time, threading
sys.stdin.reconfigure(encoding="utf-8"); sys.stdout.reconfigure(encoding="utf-8")
def e(**k): print(json.dumps(k, ensure_ascii=False), flush=True)
deny = "deny" in sys.argv
hang = "hang" in sys.argv
e(event="hello", package="" if "nopkg" in sys.argv else "Test_1.22.0.0_x64__a")
num = ""
# FAKE_STATE: קובץ שאומר איפה הטלפון. off הבלוטוס כבוי, away רחוק, stuck אין תשובה, crash הרכיב נופל
def where():
    try: return open(os.environ["FAKE_STATE"]).read()
    except (KeyError, OSError): return ""
keys, key_at = "", 0
used = False           # silent: Windows כבר לא שולח בקשת החלפה נוספת
who, active = {}, ""
more = 1; cur = oth = None        # השיחה הראשית (מזהה, מספר, מצב) והשנייה
def late():                             # הדיווח על ההחלפה מגיע רק אחרי זמן
    global cur, oth
    cur, oth = (*oth[:2], "Talking"), (*cur[:2], "Held"); e(event="waiting", state="taken"); e(event="waiting", id=oth[0], state="held", number=oth[1]); show()
def show(): e(event="call", id=cur[0], status=cur[2], number=cur[1], direction="Unknown", audio="LocalDevice")
B = "112233445566"; two = lambda a: a.replace(":", "") == B
def card(n, t, x=""): return f"BEGIN:VCARD\nFN:{n}\nTEL:{t}\n{x}END:VCARD\n"
demo = {False: (["סבא 03-1234567", "אבא 050-0000001", "אמא 050-0000002", "משרד 02-0000003"], ["050-0000002", "03-1234567", "050-0000001"], ["ניגון שקט", "ניגון שמח"]),
        True: (["חנות 04-0000001", "נהג 050-0000008", "שכן 02-0000009"], ["04-0000001", "050-0000008"], ["ניגון לשבת", "מנגינת ערב", "ניגון ריקוד"])}
busy = 1 if "busy" in sys.argv else 0
for line in sys.stdin:
    c, _, a = line.strip().partition(" ")
    if c == "dial" and "stuckaudio" in sys.argv:
        cur, oth = ("1", a, "Talking"), None; e(event="result", cmd=c, status="Succeeded"); e(event="call", id="1", status="Talking", number=a, direction="Outgoing", audio="RemoteDevice"); e(event="soundstuck", tries="2"); continue
    if c == "quit": break
    if c == "dial" and "nocall" in sys.argv: time.sleep(.5); e(event="step", name="dialed", value=a); e(event="result", cmd=c, status="Succeeded"); continue
    if c == "park":
        if "nopark" in sys.argv: e(event="result", cmd=c, status="OtherFailure"); continue
        kind = "muted" if "nohold" in sys.argv else "open" if "openmic" in sys.argv else "held"; cur, oth = ("1", "031234567", "Held" if kind == "held" and "silent" not in sys.argv else "Talking"), None
        e(event="result", cmd=c, status="Succeeded", kind=kind); show(); continue
    if c == "resume":
        e(event="step", name="resumed", value=a)
        if "stuckhold" in sys.argv: e(event="result", cmd=c, status="OtherFailure"); continue
        cur = (*cur[:2], "Talking"); e(event="result", cmd=c, status="Succeeded"); show(); continue
    if c in ("list", "connect", "connect1") and where() == "off": e(event="list_done", count="0") if c == "list" else e(event="connect_failed", reason="NoDevice"); continue
    if where() == "mute" and c in ("list", "connect1"):         # Windows לא עונה לחיפוש
        if c == "connect1": e(event="connect_failed", reason="NoDevice")
        continue
    if c in ("connect", "connect1") and where() == "away": e(event="connect_failed", reason="NoLine"); continue
    if c in ("connect", "connect1") and where() == "nocalls": e(event="connect_failed", reason="NoCalls"); continue
    if c in ("connect", "connect1") and where() == "stuck": continue
    if c in ("connect", "connect1") and where() == "crash": sys.exit(3)
    if c == "dtmf" and "slowkeys" in sys.argv:
        if time.time() - key_at > .5: keys += a; key_at = time.time()
        e(event="result", cmd=c, status="Succeeded"); e(event="step", name="heard", value=keys); continue
    if c == "dial" and "slowdial" in sys.argv: cur, oth = ("1", a, "Talking"), None; e(event="result", cmd=c, status="Succeeded"); e(event="call", id="1", status="Dialing", number=a, direction="Outgoing", audio="LocalDevice"); continue
    if c == "tophone" and cur and cur[2] == "Talking": e(event="result", cmd=c, status="Succeeded"); e(event="call", id=cur[0], status=cur[2], number=cur[1], direction="Unknown", audio="RemoteDevice"); continue
    if c == "dialmore":
        more += 2; new = str(more)              # Windows נותן מזהה חדש לכל שיחה
        if "failmore" in sys.argv: e(event="result", cmd=c, status="OtherFailure"); continue
        if "silent" in sys.argv:        # כמו ביומן של 2026-12-25: השיחה החדשה מופיעה עם המספר של הראשונה
            who, active, used = {cur[0]: who.get(cur[0], cur[1]), new: a}, new, False; oth, cur = (*cur[:2], "Held"), (new, cur[1], "Talking"); e(event="result", cmd=c, status="Succeeded", note="hold=Succeeded"); e(event="call", id=oth[0], status="Held", number=oth[1], direction="Outgoing", audio="LocalDevice"); time.sleep(.2)
            e(event="waiting", id=oth[0], state="held", number=oth[1]); show(); continue
        oth, cur = (*cur[:2], "Held"), (new, a, "Talking"); e(event="result", cmd=c, status="Succeeded", note="hold=Succeeded"); e(event="waiting", id=oth[0], state="held", number=oth[1]); e(event="call", id=new, status="Dialing", number=a, direction="Outgoing", audio="LocalDevice")
        if "slowdial" not in sys.argv: show()
        continue
    if c == "conf" and cur and oth: cur, oth = (*cur[:2], "Talking"), (*oth[:2], "Joined"); show(); e(event="waiting", id=oth[0], state="joined", number=oth[1]); continue       # חיברו את השיחות בטלפון עצמו
    if c == "leave": cur, oth = (*oth[:2], "Talking"), None; e(event="waiting", state="taken"); show(); continue        # אחד יצא מהוועידה
    if c == "pickup": show(); continue
    if c == "second":
        if oth and "silent" in sys.argv:        # בקשה לשיחה שכבר פעילה בטלפון מאושרת ולא עושה כלום
            if cur[0] in ("7", "8"): who, active = {cur[0]: cur[1], oth[0]: oth[1]}, cur[0]
            if not used: active, used = oth[0], True
            e(event="step", name="active", value=who[active])
            time.sleep(.2); e(event="result", cmd=c, status="Succeeded", kind="Held", seen="same", note=a); continue
        if oth and "late" in sys.argv: e(event="result", cmd=c, status="Succeeded", kind="Held", seen="same", note=a); threading.Timer(.8, late).start(); continue
        if "failsecond" in sys.argv: e(event="result", cmd=c, status="OtherFailure"); continue
        if oth: cur, oth = (*oth[:2], "Talking"), (*cur[:2], "Held"); e(event="waiting", state="taken"); e(event="waiting", id=oth[0], state="held", number=oth[1])
        elif cur and cur[2] == "Held": cur = (*cur[:2], "Talking")
        else: e(event="error", cmd=c, message="no second call", code="0x1"); continue
        show(); e(event="result", cmd=c, status="Succeeded", kind="Held", seen="changed"); continue
    if c == "rejectsecond": oth = None; e(event="waiting", state="gone"); e(event="result", cmd=c, status="Succeeded"); continue
    if c == "end" and oth and oth[2] != "Joined":
        cur, oth = oth, None; e(event="waiting", state="taken"); show()
        if "silent" in sys.argv: time.sleep(.3); cur = (*cur[:2], "Talking"); show()        # הטלפון חוזר לבד לשיחה שנשארה
        continue
    if c == "list" and "nodev" in sys.argv: e(event="list_done", count="0"); continue
    if c == "dial" and "faildial" in sys.argv: e(event="result", cmd=c, status="OtherFailure"); continue
    if c in ("mute", "unmute") and "failmute" in sys.argv: e(event="result", cmd=c, status="OtherFailure"); continue
    if c == "waiting": st, _, n = a.partition(" "); oth = ("2", n, "Incoming" if st == "on" else "Held") if st in ("on", "held") else None; e(event=c, id="2", state=st, number=n); continue
    if c == "swap": e(event="call", id="2", status="Talking", number=a, direction="Incoming", audio="LocalDevice"); continue
    if c == "list":
        e(event="device", id=r"\\?\BTHENUM#{0000111f}#7&1&0&AABBCCDDEEFF_C00000000#{bd41}", name="טלפון 4X4"); e(event="device", id=r"\\?\BTHENUM#{0000111f}#7&1&0&112233445566_C00000000#{bd41}", name="שני"); e(event="list_done", count="2")
    elif c == "connect":
        for i in ("1", "2"): e(event="attempt", n=i, of="6")
        if hang: continue
        if deny: e(event="connect_failed", reason="PrivacyPhoneCalls"); continue
        e(event="connected", network="")
    elif c == "connect1":
        e(event="connect_failed", reason="NoLine") if "112233445566" in a else e(event="connected", network="")
    elif c in ("release", "disconnect"): e(event="disconnected")
    elif c in ("phonebook", "calls") and busy and two(a): busy -= 1; e(event="transfer_failed", cmd=c, code="busy", message="busy")
    elif c in ("phonebook", "calls") and ("demo" in sys.argv or two(a)):
        P, C, S = demo[two(a)]
        d = {"phonebook": "".join(card(*x.split(" ")) for x in P),
             "calls": "".join(card("", t, f"X-IRMC-CALL-DATETIME;{k}:20261223T1{i}1500\n") for i, (t, k) in enumerate(zip(C, ("MISSED", "RECEIVED", "DIALED"))))}[c]
        e(event=c, mac=a, data=base64.b64encode(d.encode()).decode())
    elif c == "phonebook":
        if "nopb" in sys.argv: e(event="transfer_failed", cmd=c, code="10060", message="x"); continue
        e(event=c, mac=a, data=base64.b64encode("".join(f"BEGIN:VCARD\nFN:איש {i}\nTEL:05200{i:05}\nEND:VCARD\n" for i in range(3000)).encode()).decode())
    elif c == "calls": e(event=c, mac=a, data=base64.b64encode(b"BEGIN:VCARD\nTEL:0520000005\nX-IRMC-CALL-DATETIME;MISSED:20261223T101500\nEND:VCARD\n").decode())
    elif c == "dial" and "drop" in sys.argv:
        e(event="call", status="Dialing", number=a, audio="RemoteDevice"); e(event="call", status="Ended", number="", audio="")
    elif c == "die": sys.exit(3)
    elif c == "blind": e(event="error", cmd="answer", message="no active call", code="0x1")
    elif c == "dial":
        if "wrongnum" in sys.argv: a = "1700000050"          # Windows נותן לשיחה חדשה מספר של שיחה קודמת
        num = a; cur, oth = ("1", a, "Talking"), None; e(event="result", cmd="dial", status="Succeeded")
        e(event="call", id="1", status="Dialing", number=a, audio="RemoteDevice")
        e(event="call", id="1", status="Talking", number=a, audio="LocalDevice")
    elif c == "heard": e(event="sound", levels="out Speakers=0.200"); e(event="soundcheck", result="Heard", phone_channel="True")
    elif c in ("lost", "back"): e(event="link", state=c)
    elif c == "answer": cur = ("1", "031234567", "Talking"); e(event="call", status="Talking", number="031234567", audio="LocalDevice")
    elif c == "end" and "ghost" in sys.argv: e(event="result", cmd=c, status="Succeeded")       # ניתקו, ו-Windows ממשיך לדווח על השיחה
    elif c == "end": cur = oth = None; e(event="call", status="Ended", number="", audio="")
    elif c == "ring": e(event="call", status="Incoming", number="031234567", audio="LocalDevice")
    else: e(event="result", cmd=c, status="Succeeded")
