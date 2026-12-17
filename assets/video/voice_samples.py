"""CI only: the same three demo lines in each candidate narrator, so the owner can pick a voice by ear.

Writes out/samples/NN-engine-voice.mp3. Kokoro runs on the runner's CPU; edge-tts is the current engine.
"""

import asyncio
import pathlib
import subprocess

import edge_tts
import numpy as np
import soundfile as sf
from kokoro import KPipeline

TEXT = (
    "Press Alt Space, and the bar opens over whatever you're doing. "
    "Type a slash and a few letters, and there are your files, folders and apps. "
    "Want dark mode without digging through Settings? Type greater-than, dark mode, and it flips."
)
KOKORO = ["af_heart", "af_bella", "am_michael", "am_fenrir", "am_puck", "bf_emma", "bm_george", "bm_fable"]
EDGE = [
    "en-US-AndrewNeural", "en-US-BrianNeural", "en-US-AvaNeural", "en-US-EmmaNeural",
    "en-GB-RyanNeural", "en-GB-SoniaNeural", "en-IN-PrabhatNeural", "en-IN-NeerjaNeural",
]
OUT = pathlib.Path("out/samples")


def mp3(wav: pathlib.Path) -> None:
    subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-i", str(wav), "-b:a", "160k", str(wav.with_suffix(".mp3"))],
                   check=True)
    wav.unlink()


async def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    n = 0
    pipes = {}
    for voice in KOKORO:
        n += 1
        lang = voice[0]  # a = American, b = British
        pipe = pipes.setdefault(lang, KPipeline(lang_code=lang))
        audio = np.concatenate([np.asarray(a) for _, _, a in pipe(TEXT, voice=voice, speed=1.0)])
        wav = OUT / f"{n:02d}-kokoro-{voice}.wav"
        sf.write(wav, audio, 24000)
        mp3(wav)
    for voice in EDGE:
        n += 1
        await edge_tts.Communicate(TEXT, voice).save(str(OUT / f"{n:02d}-edge-{voice}.mp3"))
    print("\n".join(sorted(p.name for p in OUT.iterdir())))


asyncio.run(main())
