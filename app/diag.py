"""אבחון ליומן כשהקול לא עובר למחשב. רק קורא מידע, ולא משנה כלום."""
import ctypes
import logging
import re
import subprocess

log = logging.getLogger("BTPhone")
EVENTS = "*[System[Provider[@Name='BTHUSB' or @Name='BTHPORT' or @Name='BthEnum' or @Name='BthMini' or @Name='BthHFEnum' or @Name='BthHFAud' or @Name='Microsoft-Windows-Kernel-Boot'] and TimeCreated[timediff(@SystemTime) <= 86400000]]]"


def uptime():
    """דקות מאז שהמחשב הופעל."""
    f = ctypes.windll.kernel32.GetTickCount64
    f.restype = ctypes.c_ulonglong
    return f() // 60000


def _run(*cmd):
    try:
        r = subprocess.run(cmd, capture_output=True, timeout=20, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        return r.stdout.decode("oem", "replace")
    except (OSError, subprocess.SubprocessError) as exc:
        return f"failed: {exc}"


def report():
    log.info("diag: pc up %d minutes", uptime())
    for line in _run("tasklist", "/fo", "csv", "/nh").splitlines():     # תוכנות אחרות שיכולות להחזיק את הטלפון
        name = line.split('","')[0].strip('"')
        if re.search(r"phone|dialer|bluetooth|bthudtask|kosher|[א-ת]", name, re.I):
            log.info("diag process: %s", name)
    for kind in ("Bluetooth", "MEDIA", "AudioEndpoint"):
        text = _run("pnputil", "/enum-devices", "/connected", "/class", kind)
        for block in re.split(r"\r?\n\r?\n", text)[1:]:
            rows = [x.split(":", 1)[1].strip() for x in block.splitlines() if ":" in x]
            if len(rows) > 5:                                           # שם, מצב ומספר תקלה, בלי תלות בשפת Windows
                log.info("diag %s: %s | %s", kind, rows[1], " | ".join(rows[5:]))
    for source in ("System", "Microsoft-Windows-Bluetooth-Bthmini/Operational", "Microsoft-Windows-Bluetooth-Policy/Operational"):
        text = _run("wevtutil", "qe", source, "/q:" + (EVENTS if source == "System" else "*"), "/c:15", "/rd:true", "/f:xml")
        for ev in re.findall(r"<Event .*?</Event>", text, re.S):
            get = lambda p: (re.search(p, ev) or ["", ""])[1]
            log.info("diag event: %s %s id=%s level=%s %s", get(r"SystemTime=['\"]([^'\"]+)"), get(r"Provider Name=['\"]([^'\"]+)"), get(r"<EventID[^>]*>(\d+)"),
                     get(r"<Level>(\d+)"), " ".join(re.findall(r"<Data[^>]*>([^<]*)</Data>", ev))[:200])
    log.info("diag: done")
