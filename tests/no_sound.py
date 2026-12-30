"""מחשב בלי רמקול ומיקרופון (כמו מכונות הבדיקה בענן) לא יכול להקליט.
רק שם, ההקלטה מוחלפת ב-fake_record.py. במחשב עם קול נבדקת ההקלטה האמיתית."""
import ctypes, os, subprocess, sys, types

SILENT = not (ctypes.windll.winmm.waveOutGetNumDevs() or ctypes.windll.winmm.waveInGetNumDevs())


def patch(main):
    if not SILENT:
        return
    fake = os.path.join(os.path.dirname(os.path.abspath(__file__)), "fake_record.py")

    def popen(cmd, *a, **k):
        if cmd[1:2] == ["record"] and os.path.basename(cmd[0]) == "Voice.exe":
            cmd = [sys.executable, fake, cmd[2]]
        return subprocess.Popen(cmd, *a, **k)
    main.recorder.subprocess = types.SimpleNamespace(Popen=popen, PIPE=subprocess.PIPE, CREATE_NO_WINDOW=subprocess.CREATE_NO_WINDOW,
                                                     TimeoutExpired=subprocess.TimeoutExpired)
