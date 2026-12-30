"""מכונות הבדיקה בענן: בלי רמקול ומיקרופון, ובלי קול עברי להקראה.
רק מה שחסר מוחלף בדמה. במחשב שיש בו, נבדק הדבר האמיתי."""
import ctypes, os, subprocess, sys, tempfile, types, wave

SILENT = not (ctypes.windll.winmm.waveOutGetNumDevs() or ctypes.windll.winmm.waveInGetNumDevs())


def patch_speech(main):
    """בלי קול עברי Voice.exe say מחזיר 2. אז ההקראה היא קובץ שקט."""
    real = main.ringer._voice
    with tempfile.TemporaryDirectory() as d:
        if real("say", os.path.join(d, "x.wav"), "א") != 2:
            return
    print("no Hebrew voice: the spoken announcement is replaced by a silent file")

    def voice(*args):
        if args[0] != "say" or os.path.basename(main.ringer.VOICE) != "Voice.exe":
            return real(*args)
        with wave.open(args[1], "wb") as f:
            f.setparams((1, 2, 16000, 0, "NONE", ""))
            f.writeframes(bytes(16000))
        return 0
    main.ringer._voice = voice


def patch(main):
    patch_speech(main)
    if not SILENT:
        return
    print("no sound device: the recording is replaced by fake_record.py")
    fake = os.path.join(os.path.dirname(os.path.abspath(__file__)), "fake_record.py")

    def popen(cmd, *a, **k):
        if cmd[1:2] == ["record"] and os.path.basename(cmd[0]) == "Voice.exe":
            cmd = [sys.executable, fake, cmd[2]]
        return subprocess.Popen(cmd, *a, **k)
    main.recorder.subprocess = types.SimpleNamespace(Popen=popen, PIPE=subprocess.PIPE, CREATE_NO_WINDOW=subprocess.CREATE_NO_WINDOW,
                                                     TimeoutExpired=subprocess.TimeoutExpired)
