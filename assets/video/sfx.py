"""CI only: the sound effects of each cut, made by earshot and laid at the voice's word times.

Step 1 renders every request in SOUND.md's table once (`earshot make ... --seed 0`, cached in out/sfx/<id>.wav); the bar's
whoosh is synthesised here, tuned to the hook's first note. Step 2 reads out/<id>/timing.json (voice.py) and
scripts/<id>.cues.json and lays each cue into one stereo 44.1 kHz buffer, written to out/<id>/sfx.mp3 at the cut's exact
length. Needs numpy, ffmpeg and the `earshot` CLI on PATH.

scripts/<id>.cues.json is a list of cues, one per line, in film order:
  {"id": "row-tick", "line": 7, "word": "port", "n": 1, "off": 0.0, "gain": 0.0, "repeat": 1, "every": 0.0}
  id      a cue id from CUES or SYNTH below (the SOUND.md table)
  line    1-based line of the script; word  the nth (n, default 1) spoken word starting with these letters (letters and
          digits only, lowercased); no word means the line's start
  off     seconds added to that time; gain dB added to the cue; repeat/every  that many copies, `every` seconds apart
          (at most 12 per second)

Rules (SOUND.md): the finished stem never peaks above -6 dBFS (soft limit); no cue lands within 80 ms of a word's
start (it is moved later, at most 250 ms), except keys; every effect ducks 6 dB while the voice speaks, again except
keys. Nothing here is random: the same seed gives the same takes.
"""
import json
import pathlib
import re
import subprocess
import sys
import wave

import numpy as np

HERE = pathlib.Path(__file__).parent
SR = 44100
PIN = "7a7f7c5c70d4a763a1eca4b3666af7c77e313f97"  # the earshot commit the job installs (SOUND.md)

# SOUND.md's table, word for word: id -> (request, earshot options).
CUES = {
    "key-type": ("typing on a mechanical keyboard, single keystroke", ["--n", "6", "--lufs", "-30"]),
    "enter-click": ("a keyboard shortcut click", ["--lufs", "-24"]),
    "row-tick": ("a tiny dry click", ["--lufs", "-30", "--events", "1"]),
    "land": ("a soft thump when a card settles, small", ["--lufs", "-28"]),
    "shutter": ("a camera shutter", ["--sound", "camera/shutter", "--lufs", "-22"]),
    "theme-sweep": ("a light whoosh through the air", ["--sound", "whoosh/sweep", "--lufs", "-24"]),
    "switch-on": ("a toggle switching on", ["--sound", "toggle/key_down", "--lufs", "-24"]),
    "pop-open": ("a drawer opening softly", ["--lufs", "-24"]),
}
EXEMPT = {"key-type", "enter-click"}  # not ducked under the voice, not moved off a word
DUCK_DB, CLEAR, MOVE_MAX = -6.0, 0.08, 0.25
CEILING = 10 ** (-6 / 20)  # -6 dBFS


def say(msg):
    print(msg, flush=True)


def letters(s):
    return re.sub(r"[^a-z0-9]", "", s.lower())


def load(path):
    """A wav as float stereo at SR (ffmpeg converts rate and channels)."""
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", str(path), "-f", "f32le", "-ac", "2", "-ar", str(SR), "-"],
                         capture_output=True, check=True).stdout
    x = np.frombuffer(raw, "<f4").reshape(-1, 2).astype(float)
    return x if len(x) > 1 else silence()


def silence(dur=0.1):
    return np.zeros((int(dur * SR), 2))


def bar_open():
    """The bar's whoosh: air and a tone gliding from A3 up to A4 (440 Hz), the hook's first note, which then rings out."""
    rng, glide, dur = np.random.default_rng(0), 0.3, 0.7
    t = np.arange(int(dur * SR)) / SR
    up = np.minimum(t, glide)
    phase = 220 * up + 220 * up**2 / (2 * glide) + 440 * np.maximum(t - glide, 0)
    env = np.where(t < glide, (t / glide) ** 2, np.exp(-(t - glide) * 9))
    spec = np.fft.rfft(rng.standard_normal(len(t)))
    freq = np.fft.rfftfreq(len(t), 1 / SR)
    air = np.fft.irfft(spec / (1 + (freq / 3500) ** 4) / (1 + (400 / np.maximum(freq, 1)) ** 4), len(t))
    x = (np.sin(2 * np.pi * phase) * 0.5 + air / np.abs(air).max() * 0.35) * env
    x = x / np.abs(x).max() * 0.35
    return np.stack([x, x], 1)


SYNTH = {"bar-open": bar_open}


def render(cid, sfx):
    """The takes of one cue, from cache or earshot. A request earshot cannot answer becomes silence, with a warning."""
    request, opts = CUES[cid]
    found = lambda: [sfx / f"{cid}.wav"] if (sfx / f"{cid}.wav").exists() else sorted(sfx.glob(f"{cid}_*.wav"))
    if found():
        return [load(p) for p in found()]

    def run(extra):
        for p in found():
            p.unlink()
        try:
            res = subprocess.run(["earshot", "make", request, *extra, "--seed", "0", "-o", str(sfx / f"{cid}.wav")],
                                 capture_output=True, text=True)
        except OSError as err:
            return f"earshot did not start: {err}"
        return res.stdout + res.stderr

    out = run(opts)
    say(f"sfx {cid}: {out.strip().splitlines()[0] if out.strip() else '(no output)'}")
    if "makes no" in out or "not followed" in out or not found():
        also = next((ln for ln in out.splitlines() if ln.startswith("also")), "")
        rest = also.split(":", 1)[1] if also.startswith("also:") else also.split("): ", 1)[-1]
        alt = re.search(r"[a-z0-9]+/[a-z0-9_]+", rest)
        out = ""
        if alt:
            dropped = [o for i, o in enumerate(opts) if o != "--sound" and (i == 0 or opts[i - 1] != "--sound")]
            out = run([*dropped, "--sound", alt.group(0)])
            say(f"sfx {cid} (also {alt.group(0)}): {out.strip().splitlines()[0] if out.strip() else '(no output)'}")
        if not found() or "makes no" in out or "not followed" in out:
            say(f"::warning::sfx {cid}: earshot has no fitting sound, silence used")
            for p in found():
                p.unlink()
            return [silence()]
    return [load(p) for p in found()]


def put(buf, x, t, db=0.0):
    a = int(round(t * SR))
    lo, hi = max(a, 0), min(a + len(x), len(buf))
    if hi > lo:
        buf[lo:hi] += x[lo - a : hi - a] * 10 ** (db / 20)


def build(sid, takes):
    timing = json.loads((HERE / "out" / sid / "timing.json").read_text(encoding="utf-8"))
    cues = json.loads((HERE / "scripts" / f"{sid}.cues.json").read_text(encoding="utf-8"))
    lines, dur = timing["lines"], timing["duration"]
    n = int(round(dur * SR))
    main, free = np.zeros((n, 2)), np.zeros((n, 2))
    starts = np.array([w[1] for ln in lines for w in ln["words"]])

    def when(line, word=None, k=1, off=0.0):
        if not 1 <= line <= len(lines):
            say(f"::warning::sfx {sid}: no line {line}")
            return None
        ln = lines[line - 1]
        if word:
            hits = [w for w in ln["words"] if letters(w[0]).startswith(letters(word))]
            if len(hits) >= k:
                return hits[k - 1][1] + off
            say(f"::warning::sfx {sid}: line {line} has no word {k} of '{word}'")
        return ln["start"] + off

    def clear(t):
        moved = t
        while moved - t < MOVE_MAX and np.any(np.abs(starts - moved) < CLEAR):
            moved = starts[np.abs(starts - moved) < CLEAR].max() + CLEAR + 1e-6
        return moved

    used, count = {}, 0
    for cue in cues:
        cid = cue["id"]
        t = when(cue["line"], cue.get("word"), cue.get("n", 1), cue.get("off", 0.0))
        if t is None:
            continue
        if cid not in takes:
            say(f"::warning::sfx {sid}: unknown cue {cid}")
            continue
        target = free if cid in EXEMPT else main
        for r in range(int(cue.get("repeat", 1))):
            at = t + r * max(cue.get("every", 0.0), 1 / 12 if cue.get("repeat", 1) > 1 else 0.0)
            at = at if cid in EXEMPT else clear(at)
            take = takes[cid][used.get(cid, 0) % len(takes[cid])]
            used[cid] = used.get(cid, 0) + 1
            put(target, take, at, cue.get("gain", 0.0))
        count += 1

    # Every effect but keys sits 6 dB down while the voice speaks, with 80 ms ramps.
    ctl = np.zeros(int(dur * 1000) + 2)
    for ln in lines:
        ctl[int(max(ln["start"] - 0.05, 0) * 1000) : int((ln["end"] + 0.1) * 1000)] = 1
    ctl = np.convolve(ctl, np.ones(80) / 80, "same")
    duck = np.interp(np.arange(n) / SR, np.arange(len(ctl)) / 1000, 10 ** (DUCK_DB * ctl / 20))
    mix = main * duck[:, None] + free
    mix = CEILING * np.tanh(mix / CEILING)  # a soft ceiling at -6 dBFS
    out = HERE / "out" / sid
    with wave.open(str(out / "sfx.wav"), "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((mix * 32767).astype("<i2").tobytes())
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", str(out / "sfx.wav"), "-b:a", "192k", str(out / "sfx.mp3")],
                   check=True)
    (out / "sfx.wav").unlink()
    say(f"sfx {sid}: {dur:.1f}s, {count} cues, peak {20 * np.log10(max(np.abs(mix).max(), 1e-9)):.1f} dBFS")


def main():
    ids = sys.argv[1:] or sorted(p.name[: -len(".cues.json")] for p in (HERE / "scripts").glob("*.cues.json"))
    sfx = HERE / "out" / "sfx"
    sfx.mkdir(parents=True, exist_ok=True)
    say(f"earshot pinned at {PIN}")
    takes = {cid: render(cid, sfx) for cid in CUES}
    takes.update({cid: [make()] for cid, make in SYNTH.items()})
    for sid in ids:
        build(sid, takes)


main()
