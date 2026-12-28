"""הצלצול של שיחה נכנסת: צליל לבחירה שנשמר בתוכנה, והקראת שם המתקשר."""
import glob
import hashlib
import logging
import os
import re
import shutil
import subprocess
import sys
import threading
import wave
import winsound

log = logging.getLogger("BTPhone")
MEDIA = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Media")
DEFAULT = os.path.join(MEDIA, "Ring01.wav")
VOICE = os.path.join(getattr(sys, "_MEIPASS", os.path.dirname(os.path.abspath(__file__))), "bridge", "Voice.exe")
PAUSE = 1.0             # שניות של שקט אחרי כל הקראה
PATIENCE = 2500         # מילישניות לחכות להקראה לפני שמצלצלים רגיל


def builtin():
    """הצלצולים של Windows: שם לתצוגה -> קובץ."""
    out = {}
    for prefix, title in (("Ring", "צלצול"), ("Alarm", "שעון מעורר")):
        for p in sorted(glob.glob(os.path.join(MEDIA, prefix + "[0-9][0-9].wav"))):
            out[f"{title} {int(os.path.basename(p)[len(prefix):-4])}"] = p
    return out


def _voice(*args):
    r = subprocess.run([VOICE, *args], capture_output=True, encoding="utf-8", errors="replace",
                       timeout=60, creationflags=subprocess.CREATE_NO_WINDOW)
    if r.returncode:
        log.warning("voice %s: exit=%s %s", args[0], r.returncode, r.stderr.strip()[:500])
    return r.returncode


class Ringer:
    """כל הקריאות מה-thread הראשי. post(f) מריץ את f ב-thread הראשי."""

    def __init__(self, folder, settings, after, post):
        self.folder, self.settings, self.after, self.post = folder, settings, after, post
        self.copy = os.path.join(folder, "ringtone.wav")        # העותק שלנו: לא תלוי בקובץ המקורי
        self.rings = os.path.join(folder, "rings")              # צלילים מהמחשב, לקבוצות ולאנשי קשר
        self._turn = 0
        self.text = self.ring = ""

    # ── ניגון ──
    def start(self, text, ring=""):
        """ring: שם של צלצול מיוחד למתקשר הזה, או ריק."""
        self._turn += 1
        self.ring = ring
        self.text, turn, mode = text, self._turn, self.settings.get("announce", "off")
        if mode == "off" or not text:
            return self._ring()
        state = {"late": False}

        def spoken(path):
            if turn != self._turn or (state["late"] and (mode == "once" or not path)):
                return
            if not path:
                self._turn += 1
                return self._ring()
            state["done"] = True
            if mode == "always":
                self._play(path, winsound.SND_LOOP)
            else:
                self._play(path)
                self.after(self._length(path), lambda: turn == self._turn and self._ring())

        def too_slow():
            if turn == self._turn and "done" not in state:
                state["late"] = True
                self._ring()
        self.after(PATIENCE, too_slow)
        self._speech(text, spoken)

    def stop(self):
        self._turn += 1
        winsound.PlaySound(None, 0)

    def try_ring(self, ring=""):
        self._turn += 1
        self._play(self._file(ring))

    def play(self, path):
        self._turn += 1
        self._play(path)

    def try_speech(self, text, failed):
        self._turn += 1
        turn = self._turn
        self._speech(text, lambda p: turn == self._turn and (self._play(p) if p else failed()))

    def names(self):
        """כל הצלצולים שאפשר לבחור לקבוצה או לאיש קשר."""
        return [*builtin(), *sorted(os.path.splitext(os.path.basename(p))[0] for p in glob.glob(os.path.join(glob.escape(self.rings), "*.wav")))]

    def add(self, source, done):
        """מוסיף צליל מהמחשב. done(השם שלו, או ריק כשלא הצליח)"""
        name = first = re.sub(r'[<>:"/\\|?*\x00-\x1f]', "", os.path.splitext(os.path.basename(source))[0]).strip(". ")[:60] or "צליל"
        taken, i = {n.casefold() for n in self.names()}, 2
        while name.casefold() in taken:
            name, i = f"{first} ({i})", i + 1
        os.makedirs(self.rings, exist_ok=True)
        self.choose(source, lambda ok: done(name if ok else ""), os.path.join(self.rings, name + ".wav"))

    def _file(self, ring=""):
        special = ring and (builtin().get(ring) or os.path.join(self.rings, ring + ".wav"))
        if special and os.path.exists(special):
            return special
        return self.copy if os.path.exists(self.copy) else DEFAULT

    def _ring(self):
        self._play(self._file(self.ring), winsound.SND_LOOP)

    @staticmethod
    def _play(path, flags=0):
        try:
            winsound.PlaySound(path, winsound.SND_FILENAME | winsound.SND_ASYNC | winsound.SND_NODEFAULT | flags)
        except RuntimeError as exc:
            log.warning("play %s: %s", path, exc)

    @staticmethod
    def _length(path):
        with wave.open(path) as w:
            return round(w.getnframes() / w.getframerate() * 1000)

    # ── הקראה ──
    def _speech(self, text, done):
        path = os.path.join(self.folder, "speech", hashlib.sha1(text.encode()).hexdigest()[:20] + ".wav")
        if os.path.exists(path):
            return done(path)

        def work():
            ok = False
            tmp = f"{path}.{threading.get_ident()}"
            try:
                os.makedirs(os.path.dirname(path), exist_ok=True)
                if _voice("say", tmp, text) == 0:
                    with wave.open(tmp) as w:
                        params, data = w.getparams(), w.readframes(w.getnframes())
                    with wave.open(tmp, "wb") as w:
                        w.setparams(params)
                        w.writeframes(data + bytes(int(params.framerate * PAUSE) * params.nchannels * params.sampwidth))
                    os.replace(tmp, path)
                    ok = True
            except (OSError, wave.Error, EOFError, subprocess.SubprocessError) as exc:
                log.warning("speech: %s", exc)
            self.post(lambda: done(path if ok else None))
        threading.Thread(target=work, daemon=True).start()

    # ── בחירת צלצול ──
    def choose(self, source, done, to=None):
        """מעתיק את הצליל לתוך התוכנה. done(הצליח?)"""
        to = to or self.copy
        new = to[:-4] + ".new"

        def work():
            ok = False
            try:
                if os.path.dirname(source).casefold() == MEDIA.casefold():
                    shutil.copyfile(source, new)
                    ok = True
                else:
                    ok = _voice("convert", os.path.abspath(source), new) == 0
                if ok:
                    with wave.open(new) as w:
                        ok = w.getnframes() > 0
            except (OSError, wave.Error, EOFError, subprocess.SubprocessError) as exc:
                log.warning("ringtone: %s", exc)
                ok = False

            def finish():
                good = ok
                try:
                    if ok:
                        os.replace(new, to)
                    elif os.path.exists(new):
                        os.remove(new)
                except OSError as exc:
                    log.warning("ringtone: %s", exc)
                    good = False
                done(good)
            self.post(finish)
        threading.Thread(target=work, daemon=True).start()
