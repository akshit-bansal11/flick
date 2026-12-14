---
workflow: general-video
flow: automation
storyboard: yes (STORYBOARD.md)
message: "Flick to anything. One keystroke opens one bar for your apps, files, commands, maths and your own AI. Free and open source, for Windows, Mac and Linux."
destination: website (flicksearch.app), README, YouTube (demo); Instagram, LinkedIn and X (reel)
cuts: demo 1920x1080 and 1080x1920 (~100 s); reel 1920x1080, 1080x1920 and 1080x1440 (~40 s); covers 1280x720 and 1080x1920
language: en
angle: premium product film, keynote style, dark, fast and keyboard-first
voice: en-US-AndrewMultilingualNeural (edge-tts), one take per script
recipe: Edgepad 5 film (F:/projects/edgepad/assets/video), same machinery and rules
---

# Flick film: brief

## Intent

The Flick 1.0.0 launch film and its social cut, built the way the Edgepad 5 film was built: a HyperFrames project in
`assets/video/`, narrated by one edge-tts take, an original music bed, sound effects on every keystroke, and every
render on GitHub Actions.

The owner's words (2026-12-14): "start makin a demovideo offlick liek we do with edgepad. unique, catchy music, dark
mode, proper hooks, etc."

What the film must feel like:

1. **A hook in the first two seconds.** No logo first. A keystroke, the bar drops in, an answer appears. The viewer
   sees the product working before hearing its name.
2. **The keyboard is the hero.** Keys are pressed on screen (keycaps with a press tier), text types itself into the
   bar, results land. Every feature shown is one short typed query and one Enter.
3. **Dark Modern.** Flick's default dark theme, its own tokens from `packages/tokens`, on a near-black desktop.
4. **Catchy, unique music.** An original bed with a short, hummable four-note hook that also becomes the Flick sound
   (the bar-open whoosh is tuned to it). Faster and brighter than Edgepad's bed, so the two films do not sound alike.
5. **Hooks between chapters.** Each chapter opens on a question a viewer has had ("Where did I save that file?",
   "What is 18 % of 2,450?") and answers it with one typed line.

## Audience

People who live on a keyboard: developers, students, writers, power users on Windows, Mac or Linux. They know the
Start menu, Spotlight or a launcher such as Alfred or PowerToys Run. They have not heard of Flick. They should leave
knowing it is free, open source, works on all three systems, keeps AI off until they pick a provider, and is on
GitHub.

## Files

- `scripts/demo.json`, `scripts/reel.json`: the narration, used as written.
- `STORYBOARD.md`: one frame per line, both scripts.
- `FACTS.md`: the proof in the repository for every claim the scripts make.
- Later milestones add DESIGN.md, MOTION.md, SOUND.md, the machinery (voice.py, music.py, sfx.py, ui/) and the
  `video` workflow.

## Rules

- The bar, Snip and Settings are rebuilt in HTML and CSS from `apps/desktop/src` and `packages/tokens`, at the app's
  real sizes, with the app's own strings. Never screenshots, never invented UI.
- Nothing renders locally. Voice, music, sound effects and every render run in GitHub Actions.
- No speed, latency or memory figure anywhere. The budgets in CLAUDE.md are targets, not measurements on a device.
- No real person's name, file, project or chat. Example files, folders and snippets are invented and look ordinary.
- Brand and product names of other apps appear only where the film says Flick works with them (an AI provider the
  user picks), never as a comparison.
- Mac and Linux are new and untested on real machines (CHANGELOG 1.0.0). The film says Flick runs on them; it does
  not claim anything about them that only CI has seen.
- AI is off by default and uses the user's own provider and key. The film never shows a bundled model or a sign-in.
