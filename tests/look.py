import os, sys, time
H = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(H, "..", "app"))
from PIL import Image; import popup
class P(popup.CallPopup):
    def __init__(s, k): s.k, s._grow, s.hover = k, None, ""
    def _put(s): pass
def make(keypad, typed, rec, hover="", k=popup.SCALE, open=True, ring=False):
    p = P(k); p.open, p.keypad = open, keypad; t = time.perf_counter()
    p._pill = popup.draw("● שיחה פעילה  1:24", "ישראל ישראלי", "031234567", ring, False, "", hover, k, open); p._panel = popup.draw_panel(keypad, typed, rec, hover, k)
    up = p._above(); im = Image.new("RGBA", (p._pill.width, p._pill.height + up)); im.alpha_composite(p._panel, (round(26 * k),) * 2) if up else 0; im.alpha_composite(p._pill, (0, up))
    print("ms", round((time.perf_counter() - t) * 1000)); return im
a = [make(False, "", "", open=False), make(False, "", ""), make(True, "", "", "key5"), make(True, "12#", "● 0:42")]
s = Image.new("RGB", (a[0].width * 2 * 2, a[3].height * 2), "#7fb069")
s = Image.new("RGB", (a[0].width * 2, a[1].height + a[3].height), "#c9d6e8")
for im, x, y in ((a[0], 0, a[1].height - a[0].height), (a[1], a[0].width, 0), (a[2], 0, a[1].height), (a[3], a[0].width, a[1].height)): s.paste(im, (x, y), im)
s.save(os.path.join(H, "popup.png")); print(s.size)
