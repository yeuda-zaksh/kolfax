"""מסמכים כצלילים: מפעיל את Fax.exe ומדבר איתו בשורות, כמו עם הקלטת השיחות."""
import ctypes
import json
import logging
import os
import subprocess
import threading

import ringer

log = logging.getLogger("BTPhone")
EXE = os.path.join(os.path.dirname(ringer.VOICE), "Fax.exe")


def left_muted():
    """האם נשאר מיקרופון או רמקול מושתק, אחרי כיבוי או קריסה באמצע מסמך. Fax.exe רושם אותם בקבצים האלה."""
    d = os.path.join(os.environ.get("LOCALAPPDATA", ""), "KolFax")
    return any(os.path.exists(os.path.join(d, f)) for f in ("mic-muted.txt", "speakers-muted.txt"))


def restore():
    """מחזיר את מה שנשאר מושתק: Fax.exe עושה את זה כשהוא עולה, ואז נסגר. להסרת התוכנה."""
    if not left_muted():
        return
    try:
        subprocess.run([EXE], input="quit\n", encoding="utf-8", errors="replace", capture_output=True, timeout=15,
                       creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    except (OSError, subprocess.SubprocessError) as exc:
        log.warning("fax restore: %s", exc)


def received_folder():
    """איפה נשמרים המסמכים שהתקבלו. את תיקיית המסמכים שואלים את Windows: היא יכולה להיות ב-OneDrive."""
    documents = os.path.join(os.path.expanduser("~"), "Documents")
    try:
        buf = ctypes.create_unicode_buffer(260)
        if ctypes.windll.shell32.SHGetFolderPathW(None, 5, None, 0, buf) == 0 and buf.value:      # 5: המסמכים
            documents = buf.value
    except (AttributeError, OSError):
        pass
    return os.path.join(documents, "קול-פקס", "מסמכים שהתקבלו")


class Fax:
    """on_event מקבל, מ-thread אחר, את האירועים של Fax.exe כמילון."""

    def __init__(self, on_event, exe=None):
        self.on_event, self.exe = on_event, exe or [EXE]
        self.proc = None
        self._lock = threading.Lock()

    def say(self, text, start=True):
        with self._lock:
            if self.proc is None or self.proc.poll() is not None:
                if not start:
                    return False
                try:
                    self.proc = subprocess.Popen(self.exe, stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf-8", errors="replace",
                                                 bufsize=1, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
                except OSError as exc:
                    log.error("fax: %s", exc)
                    self.on_event({"event": "missing"})
                    return False
                threading.Thread(target=self._read, args=(self.proc,), daemon=True).start()
            try:
                self.proc.stdin.write(text + "\n")
                self.proc.stdin.flush()
            except (OSError, ValueError) as exc:
                log.error("fax write: %s", exc)
                return False
        log.info("fax >> %s", text.split(" ")[0])       # בלי שם המסמך
        return True

    def _read(self, proc):
        for raw in proc.stdout:
            try:
                m = json.loads(raw)
            except ValueError:
                log.warning("fax: bad line")
                continue
            if m.get("event") != "progress":
                log.info("fax << %s", {k: v for k, v in m.items() if k not in ("path", "folder")})
            if m.get("event") != "log":
                self.on_event(m)
        log.info("fax exited: %s", proc.wait())
        if self.proc is proc:
            self.on_event({"event": "exit"})

    def close(self):
        with self._lock:
            proc, self.proc = self.proc, None
        if proc and proc.poll() is None:
            try:
                proc.stdin.write("quit\n")
                proc.stdin.close()
                proc.wait(4)
            except (OSError, ValueError, subprocess.TimeoutExpired):
                proc.kill()
