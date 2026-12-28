"""טלפון מדומה מעל TCP: בודק משיכת אנשי קשר ושיחות דרך HfpBridge.exe האמיתי."""
import time, base64, json, os, socket, struct, subprocess, sys, tempfile, threading
H = os.path.dirname(os.path.abspath(__file__))
VC = ("BEGIN:VCARD\r\nVERSION:2.1\r\nN;CHARSET=UTF-8:כהן;דוד\r\nTEL;CELL:0501111111\r\nEND:VCARD\r\n" * 3000).encode()
CALLS = b"BEGIN:VCARD\r\nTEL:0501111111\r\nX-IRMC-CALL-DATETIME;MISSED:20261223T101500\r\nEND:VCARD\r\n"
def serve(s):
    def full(n):
        b = b""
        while len(b) < n:
            d = s.recv(n - len(b))
            if not d: raise EOFError
            b += d
        return b
    cwd, out = [], b""
    def reply(code, body=b""): s.sendall(struct.pack(">BH", code, len(body) + 3) + body)
    try:
        while True:
            op, n = struct.unpack(">BH", full(3)); p = full(n - 3)
            if op == 0x80: reply(0xA0, b"\x10\x00\x04\x00" + b"\xcb\x00\x00\x00\x07"); continue
            i = 2 if op == 0x85 else 0; h = {}
            while i < len(p):
                if p[i] >= 0xC0: h[p[i]] = p[i+1:i+5]; i += 5
                else: l = struct.unpack(">H", p[i+1:i+3])[0]; h[p[i]] = p[i+3:i+l]; i += l
            assert h[0xCB] == b"\0\0\0\7"
            name = h.get(1, b"").decode("utf-16-be").rstrip("\0")
            if op == 0x85:
                if not name: cwd = []; reply(0xA0)
                elif name == "Locked": reply(0xC3)
                else: cwd.append(name); reply(0xA0)
                continue
            if 0x42 in h or name:
                t = h.get(0x42, b"")
                if b"phonebook" in t: 
                    if name.startswith("SIM1"): reply(0xC4); continue
                    out = CALLS if "cch" in name else VC
                else: raise AssertionError((name, t))
            part, out = out[:60000], out[60000:]
            reply(0x90 if out else 0xA0, bytes([0x48 if out else 0x49]) + struct.pack(">H", len(part) + 3) + part)
    except (EOFError, ConnectionError): pass
srv = socket.create_server(("127.0.0.1", 0)); srv.settimeout(20); ph = f"tcp:{srv.getsockname()[1]}"
def loop():
    while True:
        try: c = srv.accept()[0]
        except OSError: return
        threading.Thread(target=serve, args=(c,), daemon=True).start()
threading.Thread(target=loop, daemon=True).start()
p = subprocess.Popen([os.path.join(H, "..", "app", "bridge", "HfpBridge.exe")], stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf-8", bufsize=1)
guard = threading.Timer(40, p.kill); guard.daemon = True; guard.start()
def ask(c, want):
    p.stdin.write(c + "\n"); p.stdin.flush()
    while True:
        l = p.stdout.readline(); assert l, "bridge died"
        m = json.loads(l)
        if m["event"] in (want, "transfer_failed", "error"): return m
m = ask("phonebook " + ph, "phonebook"); assert base64.b64decode(m["data"]).strip() == VC.strip(), str(m)[:200]
m = ask("calls " + ph, "calls"); assert base64.b64decode(m["data"]) == CALLS, m
m = ask("phonebook tcp:1", "phonebook"); assert m["event"] == "transfer_failed" and m["code"] == "10061", m
p.stdin.write("quit\n"); p.stdin.flush(); print("OBEX OK, exit", p.wait(8)); os._exit(0)
