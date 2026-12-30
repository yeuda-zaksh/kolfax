"""הקלטה מדומה: אותן שורות כמו Voice.exe record, וקובץ שקט באורך הזמן שעבר."""
import sys, time, wave
start = time.monotonic()
print("started", flush=True)
for line in sys.stdin:
    if line.strip() == "stop":
        break
with wave.open(sys.argv[1], "wb") as f:
    f.setparams((1, 2, 16000, 0, "NONE", ""))
    f.writeframes(bytes(2 * int(16000 * (time.monotonic() - start))))
print("done far=0.5000 mic=0.5000", flush=True)
