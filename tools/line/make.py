"""Records a text for the phone line with BlueV3 (MIT), on this computer. Run it through record.ps1.

make.py ipa <text.txt> <out.ipa>          Hebrew with niqqud -> how it is pronounced, one line per paragraph
make.py say <voice> <in.ipa> <out.wav>    the recording: 8000 Hz, mono, 16 bit
"""
import os
import sys
from pathlib import Path

import numpy as np
import soundfile as sf

ROOT = Path(os.environ.get("BLUETTS") or Path.home() / "bluetts")
# words that the model got wrong. Add here whatever you fix in news.ipa, so it stays fixed
FIXES = {
    "fˈaks־kol": "fˈaks kˈol",
    "ʃˈelaχ mismˈaχ": "ʃlˈaχ mismˈaχ",
    "laʃauʁˈa": "laʃuʁˈa",
    "wˈeoʁd": "wˈoʁd",
    "lediˈuuaχ": "ledivˈuaχ",
    "mekˈuta": "mekutˈa",
    "blutˈut": "blˈutut",
    "vˈindoz": "wˈindoz",
    "־": " ",
}


def lines(path):
    return [x.strip() for x in Path(path).read_text(encoding="utf-8-sig").splitlines() if x.strip()]


def pronounce(source, target):
    from renikud_onnx import G2P
    g = G2P(str(ROOT / "model" / "frontend" / "renikud" / "model.onnx"), niqqud="use")
    out = []
    for text in lines(source):
        ipa = g.phonemize(text, speaker=1)
        for wrong, right in FIXES.items():
            ipa = ipa.replace(wrong, right)
        print(text, "\n   ", ipa)
        out.append(ipa)
    Path(target).write_text("\n".join(out) + "\n", encoding="utf-8", newline="\n")


def phone(audio, sr):
    n = int(round(len(audio) * 8000 / sr))
    f = np.fft.rfftfreq(len(audio), 1 / sr)
    spec = np.fft.rfft(audio) * np.clip((3900 - f) / 300, 0, 1)      # fades out below 4000 Hz
    a = np.fft.irfft(spec[: n // 2 + 1], n) * (n / len(audio))
    return a * (0.89 / max(1e-6, float(np.abs(a).max())))


def say(voice, source, target):
    from blue_onnx import BlueTTS
    tts = BlueTTS(onnx_dir=str(ROOT / "model" / "onnx"), precision="fp32",
                  style_json=str(ROOT / "model" / "voices" / f"{voice}.json"))
    np.random.seed(7)
    parts = []
    for ipa in lines(source):
        a, sr = tts.synthesize(ipa, lang="he", text_is_phonemes=True, silence_duration=0.35)
        parts += [a, np.zeros(int(sr * 0.55), np.float32)]
    audio = np.concatenate(parts[:-1])
    sf.write(target, phone(audio, sr), 8000, subtype="PCM_16")
    print(f"{len(audio) / sr:.0f} seconds")


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    {"ipa": pronounce, "say": say}[sys.argv[1]](*sys.argv[2:])