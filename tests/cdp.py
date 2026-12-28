"""דפדפן נסתר עם פרופיל נפרד, נשלט דרך צינור (בלי ספריות)."""
import json, os, subprocess, msvcrt, threading, queue, time, itertools
class Browser:
    def __init__(s, exe, profile, *args):
        r1, w1 = os.pipe(); r2, w2 = os.pipe()
        for f in (r1, w2): os.set_inheritable(f, True)
        hs = [msvcrt.get_osfhandle(f) for f in (r1, w2)]
        for h in hs: os.set_handle_inheritable(h, True)
        s.p = subprocess.Popen([exe, "--headless=new", f"--user-data-dir={profile}", "--no-first-run", "--disable-sync", "--remote-debugging-pipe", f"--remote-debugging-io-pipes={hs[0]},{hs[1]}", *args, "about:blank"], close_fds=False)
        os.close(r1); os.close(w2); s.w, s.r = w1, r2; s.ids = itertools.count(1); s.got = {}; s.events = []; s.cv = threading.Condition()
        threading.Thread(target=s._read, daemon=True).start()
    def _read(s):
        b = b""
        while True:
            try: d = os.read(s.r, 1 << 20)
            except OSError: d = b""
            if not d: return
            b += d
            while b"\0" in b:
                m, b = b.split(b"\0", 1); m = json.loads(m)
                with s.cv:
                    if "id" in m: s.got[m["id"]] = m
                    else: s.events.append(m)
                    s.cv.notify_all()
    def __call__(s, method, sess=None, **params):
        i = next(s.ids); m = dict(id=i, method=method, params=params)
        if sess: m["sessionId"] = sess
        os.write(s.w, json.dumps(m).encode() + b"\0")
        with s.cv:
            if not s.cv.wait_for(lambda: i in s.got, 15): raise TimeoutError(method)
            m = s.got.pop(i)
        if "error" in m: raise RuntimeError(method + ": " + str(m["error"]))
        return m["result"]
    def attach(s, target): return s("Target.attachToTarget", targetId=target, flatten=True)["sessionId"]
    def js(s, sess, code):
        r = s("Runtime.evaluate", sess, expression=code, awaitPromise=True, returnByValue=True)
        if "exceptionDetails" in r: raise RuntimeError(str(r["exceptionDetails"])[:500])
        return r["result"].get("value")
    def close(s):
        try: s("Browser.close")
        except Exception: pass
        try: s.p.wait(8)
        except Exception: s.p.kill()
