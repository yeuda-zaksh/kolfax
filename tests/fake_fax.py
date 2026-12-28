"""Fax.exe מדומה: עונה מיד, בלי קול."""
import json, os, sys
sys.stdin.reconfigure(encoding="utf-8"); sys.stdout.reconfigure(encoding="utf-8")
def e(ev, **k): print(json.dumps({"event": ev, **k}, ensure_ascii=False), flush=True)
on = False; kind = ""
with open(os.environ["FAX_SEEN"], "a", encoding="utf-8") as seen:
    e("hello", folder=os.path.dirname(os.environ["FAX_SEEN"]))
    for line in sys.stdin:
        line = line.rstrip("\n"); c, _, a = line.partition(" "); print(line, file=seen, flush=True)
        if c == "quit": break
        elif c == "listen": on = True; e("listening")
        elif c == "deaf":
            on = False
            if kind: e("sent", ok="False", why="nocall", kind=kind, seconds="1"); kind = ""
        elif c in ("send", "letter", "test"):
            kind = c; e("sending", kind=c, size="1", packed="1", seconds="100"); e("progress", part="0.250", dir="out", letter=str(c != "send"))
            if "דרך" not in a: e("sent", ok="True", why="", kind=c, seconds="12"); kind = ""
            if c == "test": e("probe", speed="1", heard="5", of="5")
            if "מקבל" in a: e("progress", part="0.500", dir="in", letter="True"); e("received", path=os.path.join(os.path.dirname(os.environ["FAX_SEEN"]), "מכתב.docx"), size="1")
            if "קטוע" in a: e("progress", part="0.370", dir="in", letter="True"); e("cut", part="0.370")
            if "נופל" in a: sys.exit(3)
        elif c == "stop" and kind: e("sent", ok="False", why="stopped", kind=kind, seconds="1"); kind = ""
