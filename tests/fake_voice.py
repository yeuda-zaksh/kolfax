"""מוזיקת המתנה מדומה: אותן שורות כמו Voice.exe, בלי לגעת בקול של המחשב."""
import os, sys, time
sys.stdin.reconfigure(encoding="utf-8"); how = os.environ.get("FAKE_HOLD", "")
def say(t): print(t, flush=True)
def log(t): open(os.environ["FAKE_LOG"], "a").write(t + "\n")
cmd, *a = sys.argv[1:]
if cmd == "cable": sys.exit(0 if os.path.exists(os.environ["FAKE_CABLE"]) else 4)
if cmd == "keep": open(a[0], "w").write("x"); log("keep"); sys.exit(0)
if cmd == "restore": log("restore"); os.remove(a[0]); sys.exit(0)
if cmd != "hold": sys.exit(1)
if how == "nostart" or not os.path.getsize(a[0]): sys.exit(1)
open(a[1], "w").write("x"); log("take"); say("ready")
if how == "die": time.sleep(1); os._exit(9)
for line in sys.stdin:
    line = line.strip(); log(line)
    if line == "resume": os.remove(a[1]); say("back")
    if line == "stop": break
if os.path.exists(a[1]): os.remove(a[1])
log("end")
