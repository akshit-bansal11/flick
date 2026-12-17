"""CI only: an original music bed for each cut, written here, so no licence or credit applies.

Reads out/<id>/timing.json (voice.py) and the script's chapter "energy" (0 to 1), and writes out/<id>/music.mp3 at the
cut's exact length. F sharp minor, 120 bpm. Chapters start on the beat (voice.py snaps them), so a riser leads into each
one and a low hit lands on it, and the bed dips under every spoken line. The Flick hook (SOUND.md) is a four-note
motif: stated at the start of the second chapter, varied at the start of each later high-energy chapter, and resolved
on the last line. The same seed gives the same track. Needs numpy and ffmpeg.
"""
import json
import pathlib
import subprocess
import sys
import wave

import numpy as np

HERE = pathlib.Path(__file__).parent
SR = 44100
# Two bars each: i, VI, III, VII of F sharp minor. The first number is the sub-bass root; the rest are the pad voicing.
CHORDS = [(30, 54, 57, 61, 64), (26, 50, 54, 57, 64), (33, 57, 61, 64, 69), (28, 52, 56, 59, 64)]
ARP = (0, 1, 2, 3, 2, 3, 1, 2)  # which pad note each sixteenth plays
# The hook as (beat, MIDI note, length in beats). A4 C#5 E5, then B4: a question.
STATE = ((0, 69, 0.5), (0.5, 73, 0.5), (1, 76, 0.5), (2, 71, 1.5))
VARIATIONS = (
    tuple((b, n + 12, d) for b, n, d in STATE),  # an octave up
    ((0, 69, 0.5), (0.5, 73, 0.5), (1, 76, 0.5), (2, 74, 1.5)),  # the last note lifted to D5: still open
    STATE + ((4, 69, 0.5), (4.5, 73, 0.5), (5, 76, 0.5), (6, 78, 1.5)),  # stated twice, the second leaning home
)
RESOLVE = ((0, 69, 0.5), (0.5, 73, 0.5), (1, 76, 0.5), (2, 78, 6))  # A4 C#5 E5, then F#5: the tonic
DUCK = 0.5  # the bed's gain under speech
HOLD_DUCK = 10 ** (-4 / 20)  # a further 4 LU down through a held silence the script marks with "duck_hold"

rng = np.random.default_rng(11)


def hz(midi):
    return 440.0 * 2 ** ((midi - 69) / 12)


def seconds(dur):
    return np.arange(int(dur * SR)) / SR


def lowpass(x, cut):
    spec = np.fft.rfft(x)
    spec /= 1 + (np.fft.rfftfreq(len(x), 1 / SR) / cut) ** 4
    return np.fft.irfft(spec, len(x))


def tone(freq, t, harmonics, decay=1.0):
    return sum(np.sin(2 * np.pi * freq * n * t) * decay**n / n for n in harmonics)


def pad(notes, dur, detune):
    t = seconds(dur)
    x = sum(tone(hz(n) * (1 + d), t, range(1, 7), 0.8) for n in notes for d in (-detune, detune))
    fade = min(int(0.3 * SR), len(t) // 2)
    env = np.ones(len(t))
    env[:fade] = np.linspace(0, 1, fade)
    env[-fade:] = np.linspace(1, 0, fade)
    return lowpass(x, 1800) * env / len(notes)


def pluck(note, dur=0.3):
    t = seconds(dur)
    return tone(hz(note), t, (1, 2, 3, 4), 0.65) * np.exp(-t * 16)


def lead(note, dur):
    """The hook's voice: two slightly detuned bright tones with a soft attack and a plucky decay."""
    t = seconds(dur + 0.15)
    x = tone(hz(note), t, range(1, 7), 0.8) + tone(hz(note) * 1.004, t, range(1, 7), 0.8)
    env = np.minimum(t / 0.008, 1) * (0.5 + 0.5 * np.exp(-t * 7)) * np.clip((dur + 0.15 - t) / 0.15, 0, 1)
    return lowpass(x, 5500) * env * 0.3


def sub(note, dur):
    t = seconds(dur)
    env = np.minimum(t / 0.01, 1) * np.clip((dur - t) / 0.05, 0, 1)
    return (np.sin(2 * np.pi * hz(note) * t) + 0.3 * np.sin(4 * np.pi * hz(note) * t)) * env


def kick():
    """Tight: a short fast drop and a click, no tail."""
    t = seconds(0.2)
    body = np.sin(2 * np.pi * (52 * t + (140 - 52) / 38 * (1 - np.exp(-38 * t)))) * np.exp(-t * 17)
    return body + noise_hit(0.2, 400, 6000, True) * 0.25


def noise_hit(dur, decay, cut, high=False):
    t = seconds(dur)
    x = rng.standard_normal(len(t))
    low = lowpass(x, cut)
    return (x - low if high else low) * np.exp(-t * decay)


def clap():
    c = noise_hit(0.2, 26, 3000, True)
    lag = int(0.011 * SR)
    return c + np.concatenate([np.zeros(lag), c[:-lag]]) * 0.7


def riser(dur):
    """Air and a rising tone that ends on A4, the hook's first note, as the chapter lands."""
    t = seconds(dur)
    ramp = (t / dur) ** 2.5
    air = lowpass(rng.standard_normal(len(t)), 6000) * ramp
    return air + np.sin(2 * np.pi * (220 * t + 220 * t**3 / (3 * dur**2))) * ramp * 0.3


def impact():
    t = seconds(1.4)
    return np.sin(2 * np.pi * (36 * t + 9 / 3.4 * (1 - np.exp(-3.4 * t)))) * np.exp(-t * 3.4)


def reverb(x, seconds_long=1.6):
    n = int(seconds_long * SR)
    ir = rng.standard_normal(n) * np.exp(-np.arange(n) / SR * 4.5)
    size = len(x) + n
    wet = np.fft.irfft(np.fft.rfft(x, size) * np.fft.rfft(ir, size), size)[: len(x)]
    return wet / (np.abs(wet).max() + 1e-9) * np.abs(x).max()


def put(buf, sig, at, gain=1.0):
    i = int(at * SR)
    if 0 <= i < len(buf):
        n = min(len(sig), len(buf) - i)
        buf[i : i + n] += sig[:n] * gain


def compose(sid):
    timing = json.loads((HERE / "out" / sid / "timing.json").read_text(encoding="utf-8"))
    script = json.loads((HERE / "scripts" / f"{sid}.json").read_text(encoding="utf-8"))
    energies = [c["energy"] for c in script["chapters"]]
    starts = [c["start"] for c in timing["chapters"]]
    dur, beat = timing["duration"], 60.0 / timing["bpm"]
    bar = beat * 4
    size = int(dur * SR) + 1
    # Stems: left and right pads, the pumped plucks and sub, the steady top, and the hits that go through the reverb.
    pad_l, pad_r, arp_l, arp_r, low, subs, top, fx = (np.zeros(size) for _ in range(8))
    last = timing["lines"][-1]
    tail = last["end"]  # after the last word the kit stops and the chord rings out

    # The hook's places. The progression restarts on F sharp minor at the intro and at the resolution.
    intro = starts[1] if len(starts) > 1 else starts[0]
    resolve = np.ceil(last["start"] / beat) * beat
    anchors = sorted({0.0, intro, resolve})
    chord_dur = bar * 2

    def chord_at(at):
        a = max(x for x in anchors if x <= at + 1e-9)
        return CHORDS[int((at - a) // chord_dur) % 4]

    def energy(at):
        i = max(0, int(np.searchsorted(starts, at, side="right")) - 1)
        return 0.0 if at >= tail else energies[i]

    cache = {}
    for k, a in enumerate(anchors):
        end = anchors[k + 1] if k + 1 < len(anchors) else dur
        for c in range(int((end - a) // chord_dur) + 1):
            at = a + c * chord_dur
            if at >= end:
                break
            length = round(min(chord_dur, end - at) + 0.3, 2)
            key = (c % 4, length)
            if key not in cache:
                cache[key] = (pad(CHORDS[c % 4][1:], length, 0.0016), pad(CHORDS[c % 4][1:], length, 0.0023))
            put(pad_l, cache[key][0], at, 0.4)
            put(pad_r, cache[key][1], at, 0.4)

    kick_s, hat_s, clap_s = kick(), noise_hit(0.06, 110, 7000, True), clap()
    plucks = {n: pluck(n + 12) for c in CHORDS for n in c[1:]}
    for b in range(int(dur / beat) + 1):
        at = b * beat
        e = energy(at)
        chord = chord_at(at)
        steps = 4 if e >= 0.7 else 2 if e >= 0.3 else 0
        for s in range(steps):
            t_s = at + s * beat / steps
            side = arp_l if (b * steps + s) % 2 == 0 else arp_r
            put(side, plucks[chord[1 + ARP[(b * steps + s) % 8]]], t_s, 0.15)
        if e >= 0.5 and b % 4 in (0, 2):
            put(subs, sub(chord[0], beat * (1.5 if b % 4 == 0 else 1.0)), at, 0.55)
        if e >= 0.6:
            put(low, kick_s, at, 0.9)
        if e >= 0.5:
            put(top, hat_s, at + beat / 2, 0.15)
        if e >= 0.85:
            put(top, hat_s, at + beat / 4, 0.06)
            put(top, hat_s, at + beat * 3 / 4, 0.06)
        if e >= 0.7 and b % 2 == 1:
            put(top, clap_s, at, 0.28)
    for i, start in enumerate(starts):
        if i:
            lead_in = min(bar, start)
            put(fx, riser(lead_in), start - lead_in, 0.05)
            put(fx, impact(), start, 0.5)

    def state(at, notes, gain=1.0):
        for off, midi, length in notes:
            sig = lead(midi, length * beat)
            put(top, sig, at + off * beat, 0.45 * gain)
            put(fx, sig, at + off * beat, 0.2 * gain)

    state(intro, STATE)
    n = 0
    for i, start in enumerate(starts):
        if 2 <= i < len(starts) - 1 and start < resolve and energies[i] >= 0.75:
            state(start, VARIATIONS[n % len(VARIATIONS)], 0.9)
            n += 1
    state(resolve, RESOLVE)

    # The kit's pump on what sits under it, only where the kick plays.
    t = np.arange(size) / SR
    pump = 1 - 0.55 * np.exp(-((t % beat) / beat) * 6)
    gate = np.array([energy(x) >= 0.6 for x in t[:: SR // 20]], float)
    pump = 1 + (pump - 1) * np.repeat(gate, SR // 20)[:size]
    wet_l = reverb(pad_l + arp_l + fx) * 0.2
    wet_r = reverb(pad_r + arp_r + fx) * 0.2
    left = (pad_l + arp_l + subs) * pump + low + top + fx + wet_l
    right = (pad_r + arp_r + subs) * pump + low + top + fx + wet_r

    # Down under each line, back up in the gaps.
    speech = np.zeros(size)
    for line in timing["lines"]:
        speech[int((line["start"] - 0.1) * SR) : int((line["end"] + 0.15) * SR)] = 1
    # The script's "duck_hold" line (from 1): through the silence held after it the bed sits HOLD_DUCK under its
    # level under speech, so what the picture is doing there leads.
    if "duck_hold" in script:
        held = timing["lines"][script["duck_hold"] - 1]
        speech[int(held["end"] * SR) : int((held["end"] + held["hold"] + 0.3) * SR)] = (1 - DUCK * HOLD_DUCK) / (1 - DUCK)
    win = int(0.15 * SR)
    speech = np.convolve(speech, np.ones(win) / win, "same")
    duck = 1 - (1 - DUCK) * speech
    fade = np.clip((dur - t) / 2.5, 0, 1) ** 2
    mix = np.stack([left, right], 1) * (duck * fade)[:, None]
    mix = np.tanh(mix / np.abs(mix).max() * 1.2) * 0.7

    out = HERE / "out" / sid
    with wave.open(str(out / "music.wav"), "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((mix * 32767).astype("<i2").tobytes())
    subprocess.run(
        ["ffmpeg", "-y", "-loglevel", "error", "-i", str(out / "music.wav"), "-b:a", "192k", str(out / "music.mp3")],
        check=True,
    )
    (out / "music.wav").unlink()
    print(f"music {sid}: {dur:.1f}s at {timing['bpm']} bpm, {len(starts)} sections, hook x{n + 2}")


for sid in sys.argv[1:] or sorted(p.stem for p in (HERE / "scripts").glob("*.json") if not p.stem.endswith(".cues")):
    compose(sid)
