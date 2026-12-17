# Flick film: sound

Three layers, mixed in the `video` job: the voice (track 0), the music bed (track 1) and the sound effects (track 2).
None of it is made on the laptop.

## Voice

- Kokoro (open source, runs on the CI runner's CPU), voice `af_bella`, `SPEED = 1.0`, one take per script; chosen by the owner by ear on 2026-12-17 over the edge-tts voices
  (`demo`, `reel`) from `voice.py`.
- `SPOKEN` is empty: "flicksearch dot app" is written the way it is said, so the captions and the voice agree.
- Pauses are widened only in silence (voice.py's cut-and-lay-out). Chapters start on a beat of the bed (120 bpm).
- Target -16 LUFS integrated for the voice stem.

## Music: the Flick hook

`music.py`, original, no licence or credit. F sharp minor, 120 bpm, i - VI - III - VII (F#m, D, A, E), two bars each.
It is meant not to sound like the Edgepad bed (A minor, 108 bpm, soft pad and sparse kit): this one is plucky 16th
arpeggios, a tight kick, a clap on 2 and 4, a sub bass and a riser into every chapter.

The hook is four notes, A4 - C#5 - E5, then a fourth that decides how it feels. The first three always climb the F#
minor triad; only the last changes.

| where | fourth note | feel |
|---|---|---|
| intro (start of chapter 2, "This is Flick") | B4 | open, a question |
| a high-energy chapter (energy 0.75 or more, in turn) | B4 an octave up; D5; or the whole hook twice, the second leaning to F#5 | the same tune, brighter |
| the last line ("Flick to anything.") | F#5, held 6 beats | the tonic: resolved |

- The chord progression restarts on F#m at the intro and at the resolution, so the hook always sits on its home chord
  there.
- The bar-open whoosh (`bar-open`, synthesised in sfx.py) glides from A3 up to A4 (440 Hz), the hook's first note, and
  rings out on it. Every bar drop-in therefore teases the hook. The riser into each chapter ends on the same pitch.
- Energy gates the kit: arpeggio from 0.3 (eighths; sixteenths from 0.7), sub and hats from 0.5, kick from 0.6, clap
  from 0.7, extra hats from 0.85. After the last word the kit stops and the chord rings out.
- Mixed about 15 LU under the voice (the job's ebur128 reading checks it). Keep the composition's `data-volume` near
  0.2. Under demo line 26's 2 s hold the bed ducks a further 4 LU.

## Sound effects (earshot)

Tool: https://github.com/Leonxlnx/earshot (MIT). Base install only. Do not install the listening extra, which downloads
a model. In the job: `pip install "earshot @ git+https://github.com/Leonxlnx/earshot@<sha>"` into the venv (PyPI's
`earshot` is a different project).

Pinned commit: `7a7f7c5c70d4a763a1eca4b3666af7c77e313f97` (also `PIN` in sfx.py and the workflow).

`sfx.py` runs each request below with `--seed 0` into `out/sfx/<id>.wav`, then lays every cue at its time from
`timing.json` (cues in `scripts/<id>.cues.json`, keyed to words; the format is at the top of sfx.py) into
`out/<script>/sfx.mp3`. Each composition carries it as `<audio id="sfx">` on track 2.

Read earshot's first output line for every cue. If it says `makes no ...` or `not followed`, sfx.py tries the first
`also` alternative; if none fits it uses silence and prints a warning.

| id | request (earshot make "...") | options | used on |
|---|---|---|---|
| key-type | typing on a mechanical keyboard, single keystroke | --n 6 --lufs -30 | every keycap press, takes alternated |
| enter-click | a keyboard shortcut click | --lufs -24 | Enter |
| row-tick | a tiny dry click | --lufs -30 --events 1 | a result row landing, a chip, a streamed word |
| land | a soft thump when a card settles, small | --lufs -28 | an answer or card landing |
| shutter | a camera shutter | --sound camera/shutter --lufs -22 | the Snip capture |
| theme-sweep | a light whoosh through the air | --sound whoosh/sweep --lufs -24 | a theme or scheme switch |
| switch-on | a toggle switching on | --sound toggle/key_down --lufs -24 | a feature switch |
| pop-open | a drawer opening softly | --lufs -24 | Settings opening |
| bar-open | synthesised in sfx.py, not earshot | tone 220 to 440 Hz plus air | the bar dropping in |

Mixing rules:
- No effect peaks above -6 dBFS on the stem (soft limit).
- Effects never land within 80 ms of a word's start, so the voice stays clear; they move later, at most 250 ms. Keys
  (`key-type`, `enter-click`) are exempt.
- Duck all effects by 6 dB while the voice speaks, except keys.
- The finished mix must not clip: keep the true peak at or below -1 dBTP (the job prints it).
