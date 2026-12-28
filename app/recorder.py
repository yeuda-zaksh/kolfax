"""הקלטת שיחה: מפעיל את Voice.exe record ושומר קובץ WAV בתיקיית המוזיקה."""
import logging
import os
import re
import subprocess
import threading
import time

import ringer

log = logging.getLogger("BTPhone")
FOLDER = os.path.join(os.path.expanduser("~"), "Music", "הקלטות שיחות")


class Recorder:
    """on_event מקבל, מ-thread אחר: ("started", נתיב) / ("saved", נתיב, נשמע הצד השני?) / ("failed", סיבה)."""

    def __init__(self, on_event):
        self.on_event = on_event
        self.proc = None
        self._lock = threading.Lock()

    @property
    def active(self):
        return self.proc is not None

    def start(self, who, muted=False):
        if self.active:
            return
        name = re.sub(r'[<>:"/\\|?*\x00-\x1f]', "", who).strip(". ")[:60] or "שיחה"
        path = os.path.join(FOLDER, f"{name} {time.strftime('%Y-%m-%d %H-%M-%S')}.wav")
        try:
            os.makedirs(FOLDER, exist_ok=True)
            proc = subprocess.Popen([ringer.VOICE, "record", path], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                    stderr=subprocess.PIPE, encoding="utf-8", errors="replace",
                                    creationflags=subprocess.CREATE_NO_WINDOW)
        except OSError as exc:
            log.error("record: %s", exc)
            self.on_event(("failed", str(exc)))
            return
        self.proc = proc
        if muted:
            self.mute(True)
        threading.Thread(target=self._watch, args=(proc, path), daemon=True).start()

    def _watch(self, proc, path):
        done = ""
        for line in proc.stdout:
            if line.startswith("started"):
                self.on_event(("started", path))
            elif line.startswith("done"):
                done = line.strip()
        err, code = proc.stderr.read().strip(), proc.wait()
        log.info("record: exit=%s %s %s", code, done, err[:500])
        if self.proc is proc:
            self.proc = None
        if done or os.path.exists(path) and os.path.getsize(path) > 44:
            m = re.search(r"far=([\d.]+)", done)
            self.on_event(("saved", path, bool(m) and float(m.group(1)) > .002))
        else:
            self.on_event(("failed", err or f"exit {code}"))

    def _say(self, proc, text):
        with self._lock:
            try:
                proc.stdin.write(text + "\n")
                proc.stdin.flush()
            except (OSError, ValueError):
                pass

    def mute(self, on):
        if self.proc:
            self._say(self.proc, "mute" if on else "unmute")

    def stop(self, wait=False):
        proc = self.proc
        if proc:
            self._say(proc, "stop")
            if wait:
                try:
                    proc.wait(3)
                except subprocess.TimeoutExpired:
                    proc.kill()
