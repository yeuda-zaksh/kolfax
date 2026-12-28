"""מוזיקת המתנה: המתקשר שומע מנגינה במקום את המיקרופון.

Windows שולח לשיחה רק את מה שנכנס מהמיקרופון. לכן צריך מיקרופון מדומה, VB-CABLE של VB-Audio.
הרישיון שלו לא מרשה לצרף אותו להתקנה של תוכנה אחרת, ולכן הוא יורד מהאתר שלו רק כשהמשתמש מבקש.
"""
import array
import ctypes
import hashlib
import logging
import math
import os
import subprocess
import threading
import time
import urllib.request
import webbrowser
import wave
import zipfile
from ctypes import wintypes as w

import install
import ringer

log = logging.getLogger("BTPhone")
SITE = "https://vb-audio.com/Cable/"
PACK = "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip"
SIZE, SHA = 1324680, "bc44e8974191a5a2427d6c979e2dab08dbb09925f3f435dfa2f0ba3e45b6eb90"
RATE = 16000
C, D, E, F, G, A, B = 0, 2, 4, 5, 7, 9, 11
# שם -> (שניות לצליל, אקורדים). כל אקורד מנוגן צליל אחרי צליל
TUNES = {
    "מנגינה רגועה": (.34, [(C, E, G, C + 12), (A - 12, C, E, A), (F - 12, C, F, A), (G - 12, D, G, B)] * 2 +
                     [(E, G, C + 12, E + 12), (A - 12, E, A, C + 12), (F - 12, A, C + 12, F + 12), (G - 12, B, D + 12, G)]),
    "מנגינה שמחה": (.2, [(G - 12, D, G, B, D + 12, B), (E, G, B, E + 12, B, G), (C, G, C + 12, E + 12, C + 12, G), (D, A, D + 12, F + 13, D + 12, A)] * 2),
    "פעמונים": (.5, [(G + 12, E + 12, C + 12), (A, D + 12, F + 12), (E + 12, C + 12, A), (D + 12, B, G)] * 2)}


def compose(name, path):
    """כותב את אחת המנגינות המוכנות לקובץ."""
    step, chords = TUNES[name]
    notes = [n for chord in chords for n in chord]
    total = int(len(notes) * step * RATE)
    out = array.array("d", bytes(8 * total))
    for i, n in enumerate(notes):
        freq, start = 2 * math.pi * 261.63 * 2 ** (n / 12) / RATE, int(i * step * RATE)
        for j in range(int(1.4 * RATE)):
            t = j / RATE
            out[(start + j) % total] += min(1, t * 200) * math.exp(-3 * t) * (math.sin(freq * j) + .3 * math.sin(2 * freq * j) * math.exp(-3 * t))
    top = max(map(abs, out))
    with wave.open(path, "wb") as f:
        f.setparams((1, 2, RATE, 0, "NONE", ""))
        f.writeframes(array.array("h", (int(v / top * 14000) for v in out)).tobytes())


def _voice(*args):
    try:
        return subprocess.run([ringer.VOICE, *args], capture_output=True, timeout=20, creationflags=subprocess.CREATE_NO_WINDOW).returncode
    except (OSError, subprocess.SubprocessError) as exc:
        log.warning("voice %s: %s", args[0], exc)
        return -1


def state_file():
    return os.path.join(install.data_dir(), "microphone.txt")


def restore():
    """מחזיר את המיקרופון, אם נשאר מוחלף: המחשב כבה באמצע המתנה, או שהתקנת הרכיב החליפה אותו."""
    if os.path.exists(state_file()):
        log.info("restoring the microphone: %s", _voice("restore", state_file()))


def has_cable():
    """האם הרכיב מותקן ופועל."""
    return _voice("cable") == 0


def fetch():
    """מוריד את הרכיב מהאתר שלו, ובודק שזה בדיוק הקובץ המוכר. מחזיר את תוכנת ההתקנה."""
    folder = os.path.join(install.data_dir(), "cable")
    os.makedirs(folder, exist_ok=True)
    pack = os.path.join(folder, "pack.zip")

    def good():
        try:
            with open(pack, "rb") as f:
                return hashlib.sha256(f.read()).hexdigest() == SHA
        except OSError:
            return False
    if not good():
        with urllib.request.urlopen(urllib.request.Request(PACK, headers={"User-Agent": "Diburit"}), timeout=30) as r, open(pack, "wb") as f:
            f.write(r.read(SIZE + 1))
        if not good():
            os.remove(pack)
            raise ValueError("not the known file")
    with zipfile.ZipFile(pack) as z:
        z.extractall(folder)
    return os.path.join(folder, "VBCABLE_Setup_x64.exe")


class EXEC(ctypes.Structure):
    _fields_ = [("size", w.DWORD), ("mask", w.ULONG), ("hwnd", w.HWND), ("verb", w.LPCWSTR), ("file", w.LPCWSTR), ("args", w.LPCWSTR), ("dir", w.LPCWSTR),
                ("show", ctypes.c_int), ("inst", w.HINSTANCE), ("ids", ctypes.c_void_p), ("cls", w.LPCWSTR), ("key", w.HKEY), ("hot", w.DWORD),
                ("icon", w.HANDLE), ("process", w.HANDLE)]


def run_setup(exe):
    """פותח את חלון ההתקנה של הרכיב, אחרי אישור מנהל, ומחכה שייסגר. False: לא אישרו."""
    if not os.path.exists(state_file()):
        _voice("keep", state_file())            # ההתקנה מחליפה לפעמים את הרמקול ואת המיקרופון
    x = EXEC(mask=0x40, verb="runas", file=exe, dir=os.path.dirname(exe), show=1)
    x.size = ctypes.sizeof(x)
    shell, kernel = ctypes.WinDLL("shell32", use_last_error=True), ctypes.WinDLL("kernel32")
    if not shell.ShellExecuteExW(ctypes.byref(x)):
        code = ctypes.get_last_error()
        if code == 1223:
            return False
        raise OSError(f"setup did not start: {code}")
    if x.process:
        kernel.WaitForSingleObject(w.HANDLE(x.process), 0xFFFFFFFF)
        kernel.CloseHandle(w.HANDLE(x.process))
    return True


def open_site():
    webbrowser.open(SITE)


class Hold:
    """on_event מקבל, מ-thread אחר: "ready" / "back" / "failed" לפני שהתחיל / "lost" נפל באמצע."""

    def __init__(self, folder, on_event):
        self.path, self.on_event = os.path.join(folder, "holdmusic.wav"), on_event
        self.proc = None
        self._lock = threading.Lock()

    def start(self, name):
        if self.proc:
            return
        threading.Thread(target=self._run, args=(name,), daemon=True).start()

    def prepare(self, name):
        if not os.path.exists(self.path):
            compose(name if name in TUNES else next(iter(TUNES)), self.path)

    def _run(self, name):
        try:
            self.prepare(name)
            proc = self.proc = subprocess.Popen([ringer.VOICE, "hold", self.path, state_file()], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                                stderr=subprocess.PIPE, encoding="utf-8", errors="replace", creationflags=subprocess.CREATE_NO_WINDOW)
        except OSError as exc:
            log.error("hold music: %s", exc)
            self.on_event("failed")
            return
        proc.asked = ready = False
        for line in proc.stdout:
            line = line.strip()
            log.info("hold music: %s", line)
            ready = ready or line == "ready"
            if line in ("ready", "back"):
                self.on_event(line)
        err, code = proc.stderr.read().strip(), proc.wait()
        log.info("hold music: exit=%s %s", code, err[:800])
        if not proc.asked:
            self.on_event("lost" if ready else "failed")
            if ready:
                time.sleep(1)           # קודם השיחה מושתקת, ורק אז המיקרופון חוזר: שלא ישמעו פתאום את החדר
        restore()                       # אם נסגר בכוח, הוא לא הספיק להחזיר בעצמו
        if self.proc is proc:
            self.proc = None

    def _say(self, text):
        proc = self.proc
        if proc:
            with self._lock:
                try:
                    proc.stdin.write(text + "\n")
                    proc.stdin.flush()
                except (OSError, ValueError):
                    pass
        return proc

    def resume(self):
        self._say("resume")

    def stop(self, wait=False):
        proc = self.proc
        if proc:
            proc.asked = True
            self._say("stop")
            self.proc = None
            if wait:
                try:
                    proc.wait(3)
                except subprocess.TimeoutExpired:
                    log.warning("hold music did not stop")
                    proc.kill()
                    proc.wait(3)
                restore()

    def choose(self, name, source, done):
        """source: קובץ מהמחשב, או ריק למנגינה מוכנה. done(הצליח?) נקרא מ-thread אחר."""
        new = self.path + ".new.wav"

        def work():
            ok = False
            try:
                if source:
                    ok = ringer._voice("convert", os.path.abspath(source), new, "hold") == 0
                else:
                    compose(name, new)
                    ok = True
                if ok:
                    with wave.open(new) as f:
                        ok = f.getframerate() == RATE and f.getnchannels() == 1 and f.getnframes() > RATE
                if ok:
                    os.replace(new, self.path)
            except (OSError, wave.Error, EOFError, subprocess.SubprocessError) as exc:
                log.warning("hold music: %s", exc)
                ok = False
            if not ok and os.path.exists(new):
                os.remove(new)
            done(ok)
        threading.Thread(target=work, daemon=True).start()
