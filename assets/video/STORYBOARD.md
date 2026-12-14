---
format: demo 1920x1080 and 1080x1920; reel 1920x1080, 1080x1920 and 1080x1440
duration: demo ~110 s (245 words, 24 lines); reel ~42 s (89 words, 9 lines)
message: "Flick to anything."
arc: Cold hook → Meet → Open → Commands → Calc → Ask → Snip → Small things → Yours → Get it
mode: autonomous, timed by voice.py's word timings
---

# Storyboard

How to read a frame:

- **h** is the headline, one keyword between `*stars*`, `|` breaks a line. `h: keep` leaves the last headline up.
- **s** lists sub-lines, each `text@word`. A sub-line appears when the voice says that word.
- **keys** are the keycaps pressed on screen. `A+B` is a chord. Each press has a press tier (down 60 ms, up 90 ms).
- **bar** is exactly what is typed into the bar and which result rows show. Prefixes and row strings are the app's own
  (R = apps/desktop/src/launcher/reducer.ts; FACTS.md has the evidence). Result rows that carry a computed value take it
  from the real app output at build time, never from this file.
- **cam** names a camera preset: `bar` (push-in on the bar), `wide` (the whole desktop), `snip` (Snip overlay), `settings`
  (Settings window). `→` is a move, timed to a word.
- **sfx** names cues: `key`, `whoosh`, `land`, `tick`.
- **→ next** says how the frame hands off. Nothing cuts. Every change is a move, a morph or a cross-dissolve of at most
  400 ms.

The stage is a dark, near-black desktop (Dark Modern tokens from `packages/tokens`) with three plain windows behind the
bar. The bar is rebuilt in HTML and CSS at the app's real size. Example names are invented and ordinary. The film shows
Windows only (hotkey Alt+Space).

## demo (16:9, 24 lines)

### Chapter: Hook

**1.** "Two and a half kilos, in pounds? Typed. Answered."
- h: none. No logo, no name.
- keys: Alt+Space at 0.0 s
- bar: the bar drops in (6 px, 120 ms). Types `= 2.5 kg to lb`. One result row: the converted value, as the app renders it.
- cam: `bar`, slow push-in already moving at frame 0
- sfx: `key` ×2 (chord), `whoosh` on drop, `key` per character, `land` on the answer
- → next: the bar stays and its text morphs into the Flick wordmark.

### Chapter: Meet

**2.** "This is Flick. Flick to anything."
- h: `This is *Flick.*` then `Flick to *anything.*@anything`
- s: none
- keys: none
- bar: empty, placeholder "Search apps and commands, or type / > = ? ?= @ ; < :"
- cam: `bar → wide @anything`
- sfx: `land` on "Flick" (the four-note hook starts)
- → next: the headline slides up 24 px as the sub-lines enter.

**3.** "A free, open-source launcher for apps, files, maths and your own AI. Windows, Mac and Linux."
- h: keep
- s: `Free and *open source*@free`, `Apps · files · maths · *your own AI*@apps`, `Windows · Mac · *Linux*@windows`
- keys: none
- bar: the placeholder, cursor blinking. Three OS chips rise (dark cards with the name in text, no OS logos).
- cam: `wide`
- sfx: `tick` ×3, one per chip
- → next: the chips fall away, the bar pushes in.

### Chapter: Open

**4.** "Where did I save that file?"
- h: `Where did I *save* that?`
- keys: Alt+Space
- bar: drops in empty.
- cam: `bar`
- sfx: `whoosh`
- → next: cross-dissolve, 250 ms, same bar.

**5.** "Type a slash and a few letters. Apps, files, folders and recent files, in one list."
- h: `*/* and a few letters`
- s: `*Apps*@apps`, `*Files*@files`, `*Folders*@folders`, `*Recent*@recent`
- keys: `/`
- bar: types `/inv`. Mode chip "Open", placeholder "Open an app, file or folder". Rows: `invoice-march.pdf` (file), `Invoices` (folder), `Inventory.xlsx` (file), `Invoicer` (app). Enter highlights the first row.
- cam: `bar`
- sfx: `key` per character, `tick` per row landing, `land` on Enter
- → next: the list slides left, the bar clears.

### Chapter: Commands

**6.** "How do I flip dark mode without digging through Settings?"
- h: `Dark mode, *no digging.*`
- keys: Alt+Space
- bar: drops in empty.
- cam: `bar`
- sfx: `whoosh`
- → next: cross-dissolve, 250 ms.

**7.** "Greater-than, then what you want. Dark mode, a port, a lock."
- h: `*>* then what you want`
- s: `*Dark mode*@dark`, `*A port*@port`, `*A lock*@lock`
- keys: `>`
- bar: types `> dark mode on`; mode chip "Commands"; rows `Dark mode on`, `Dark mode off`, `Toggle dark mode`. Enter on the first: the desktop behind the bar flips to the dark scheme. Then `> port 3000` shows a ports row, then `> lock` shows the Lock row.
- cam: `bar → wide @dark → bar @port`
- sfx: `key`, `land` on Enter, `tick` on each swap
- → next: the bar morphs to the Calc mode chip.

### Chapter: Calc

**8.** "What's five p.m. in India, over in California?"
- h: `Five p.m. *there.*`
- keys: Alt+Space
- bar: drops in empty.
- cam: `bar`
- sfx: `whoosh`
- → next: cross-dissolve, 250 ms.

**9.** "Equals, then the sum. Time zones, units, currency."
- h: `*=* then the sum`
- s: `*Time zones*@time`, `*Units*@units`, `*Currency*@currency`
- keys: `=`
- bar: types `= 5pm ist in pst`; chip "Calc", placeholder "Math, units, currency or time zones"; one row with the converted time as the app renders it. Then `= 250 usd in inr` types over it: a currency row as rendered, no figure written here.
- cam: `bar`
- sfx: `key` per character, `land` on each answer
- → next: the answer row lifts into the Ask chip.

### Chapter: Ask

**10.** "Want an answer from an AI, without leaving the keyboard?"
- h: `Ask *without* leaving the keys`
- keys: Alt+Space
- bar: drops in empty.
- cam: `bar`
- sfx: `whoosh`
- → next: cross-dissolve, 250 ms.

**11.** "Question mark, then your question. A local model, or your own key."
- h: `*?* then your question`
- s: `A *local model*@local`, `Or *your own key*@key`
- keys: `?`
- bar: types `? what does chmod 755 mean`; chip "Ask", placeholder "Ask anything"; the answer streams in below as plain text. Provider name in the row is a generic fixture ("Local model"), never a real brand.
- cam: `bar`
- sfx: `key` per character, `tick` softly while text streams
- → next: the Settings window slides up beneath the bar.

**12.** "AI is off until you turn it on. Flick ships no models and no keys."
- h: `AI is *off* until you say`
- s: `*No models*@models`, `*No keys*@keys`
- keys: Ctrl+,
- bar: closes. Settings opens on Providers: an empty provider list, nothing enabled.
- cam: `settings`
- sfx: `whoosh`, `land` on the empty list
- → next: Settings slides down; the desktop returns.

### Chapter: Snip

**13.** "Text on your screen you can't copy?"
- h: `Can't *copy* it?`
- keys: none
- bar: closed. A plain window on the desktop shows a screenshot-style image with a line of text, "Order 4417 ships Friday".
- cam: `wide`
- sfx: `tick`
- → next: the screen dims into the Snip overlay.

**14.** "Snip it. Drag a box, and Flick reads the words. Copy them, translate them, ask about them, or pick a colour."
- h: `*Snip* it`
- s: `*Copy*@copy`, `*Translate*@translate`, `*Ask*@ask`, `*Pick a colour*@colour`
- keys: Ctrl+Alt+C
- bar: closed. The overlay dims the monitor; a drag box draws around the text; the result card says the text was copied and how many lines. A second beat flips through the Translate card, the Ask card and the colour loupe with hex, rgb and oklch.
- cam: `snip`
- sfx: `key` chord, `land` on the card, `tick` per mode flip
- → next: the overlay fades, the desktop returns.

### Chapter: Small things

**15.** "What else is in there?"
- h: `What *else?*`
- keys: Alt+Space
- bar: drops in empty; the placeholder shows the prefixes.
- cam: `bar`
- sfx: `whoosh`
- → next: cross-dissolve, 250 ms.

**16.** "Semicolon pastes a snippet. Colon finds an emoji. At-sign jumps to a window. Question-equals translates."
- h: `Four more *prefixes.*`
- s: `*;* snippets@semicolon`, `*:* emoji@colon`, `*@* windows@at-sign`, `*?=* translate@question-equals`
- keys: `;` then `:` then `@` then `?` `=`
- bar: four quick beats, each 1.4 s. `; sign` shows a snippet row "Sign-off" and pastes. `: rocket` shows a rocket emoji row. `@ notes` lists a window "Meeting notes". `?= bonjour` shows the Translate placeholder "Text to translate".
- cam: `bar`
- sfx: `key`, `land` on each Enter
- → next: the bar clears and shows the Clipboard chip.

**17.** "Less-than pastes something you copied earlier. It's off until you switch it on."
- h: `*<* clipboard, off by default`
- keys: `<`
- bar: chip "Clipboard", placeholder "Paste from clipboard history". Rows are three invented copies ("hello@example.com", "Meeting notes", "https://example.com"). A switch labelled for the Clipboard prefix appears at the corner, off, then on.
- cam: `bar → settings @switch`
- sfx: `tick`, `land` on the switch
- → next: cross-dissolve to Settings, Appearance.

### Chapter: Yours

**18.** "Want it your way?"
- h: `*Your* way`
- keys: Ctrl+,
- bar: closed. Settings opens on Appearance.
- cam: `settings`
- sfx: `whoosh`
- → next: the tile grid moves into frame 19.

**19.** "Dark Modern is the default. Pick another theme, or import a VS Code one. Every feature is a switch."
- h: `Dark Modern, *or yours*`
- s: `*Dark Modern*@dark`, `*Another theme*@another`, `*Import*@import`, `*Every feature a switch*@switch`
- keys: none
- bar: closed. Appearance shows the theme tile grid with Dark Modern selected. The selection steps to another theme and the whole window re-colours. The view then moves to the Prefixes page: a column of switches flicks off and on.
- cam: `settings`
- sfx: `tick` per theme, `land` per switch
- → next: Settings slides away.

**20.** "No telemetry. No account."
- h: `No *telemetry.* No *account.*`
- keys: none
- bar: closed.
- cam: `wide`, desktop only
- sfx: `land` ×2
- → next: the desktop fades to a clean dark field.

### Chapter: Get it

**21.** "So, where do you get it?"
- h: `*Get* it`
- keys: none
- cam: `wide`
- sfx: `tick`
- → next: cross-dissolve, 250 ms.

**22.** "Flick. Free and open source. GitHub, and flicksearch dot app."
- h: `*Flick.*`
- s: `Free and *open source*@free`, `*github.com/akshit-bansal11/flick*@GitHub`, `*flicksearch.app*@flicksearch`
- keys: none
- cam: `wide`
- sfx: `land` on each link
- → next: the links hold; the footnote rises.

**23.** "Mac and Linux are new, so tell us when something's off."
- h: keep
- s: `Windows · Mac · Linux@Mac`, `*Mac and Linux* are new@new`
- keys: none
- cam: `wide`
- sfx: `tick`
- → next: the footnote falls away; the wordmark centres.

**24.** "Flick to anything."
- h: `Flick to *anything.*`
- keys: Alt+Space (a last drop-in on the empty bar, then it fades)
- bar: the bar drops in with the placeholder, holds 2.0 s.
- cam: `bar`
- sfx: `whoosh`, the four-note hook resolves, `land`
- → next: end. Poster frame.

## reel (9 lines)

**1.** "Two and a half kilos, in pounds? Typed. Answered."
- h: none
- keys: Alt+Space
- bar: drops in. Types `= 2.5 kg to lb`. One row: the converted value as the app renders it.
- cam: `bar`
- sfx: `key` chord, `whoosh`, `key` per character, `land`
- → next: the text morphs into the wordmark.

**2.** "This is Flick. Free and open source, for Windows, Mac and Linux."
- h: `This is *Flick.*`
- s: `Free and *open source*@free`, `Windows · Mac · *Linux*@Windows`
- keys: none
- bar: empty, placeholder visible.
- cam: `bar → wide @Windows`
- sfx: `land`, `tick` ×3
- → next: chips fall; the bar pushes in.

**3.** "Apps, files and folders, after a slash."
- h: `*/* apps and files`
- keys: `/`
- bar: types `/inv`; same rows as demo frame 5.
- cam: `bar`
- sfx: `key`, `tick`
- → next: the rows morph into the next query.

**4.** "Dark mode, a port, a lock, after greater-than."
- h: `*>* run things`
- keys: `>`
- bar: `> dark mode on`, then `> port 3000`, then `> lock`, 0.9 s each.
- cam: `bar`
- sfx: `key`, `land` per swap
- → next: morph.

**5.** "Time zones, units and currency, after equals."
- h: `*=* answers`
- keys: `=`
- bar: `= 5pm ist in pst`, then `= 250 usd in inr`; rows as rendered.
- cam: `bar`
- sfx: `key`, `land`
- → next: morph.

**6.** "Your own AI, after a question mark. It's off until you turn it on."
- h: `*?* your own AI`
- s: `*Off* until you turn it on@off`
- keys: `?`
- bar: `? what does chmod 755 mean`, chip "Ask", the answer streams. The "off" sub-line lands as the Providers list shows empty for 0.8 s.
- cam: `bar → settings @off`
- sfx: `key`, `tick`, `land`
- → next: cross-dissolve, 250 ms, to the desktop.

**7.** "Snip text off your screen: copy it, translate it, or ask about it."
- h: `*Snip* the screen`
- s: `*Copy*@copy`, `*Translate*@translate`, `*Ask*@ask`
- keys: Ctrl+Alt+C
- bar: closed. Overlay, drag box, result card; then the Translate and Ask cards in quick flips.
- cam: `snip`
- sfx: `key`, `land`, `tick` ×2
- → next: the overlay fades.

**8.** "Every feature's a switch. No telemetry. No account."
- h: `*Switches.* No *telemetry.*`
- s: `No *account*@account`
- keys: none
- bar: closed. Prefixes page, switches flicking off and on.
- cam: `settings`
- sfx: `land` per switch
- → next: Settings slides away.

**9.** "Flick to anything. Free, on GitHub and at flicksearch dot app."
- h: `Flick to *anything.*`
- s: `*github.com/akshit-bansal11/flick*@GitHub`, `*flicksearch.app*@flicksearch`
- keys: Alt+Space (last drop-in, then fades)
- bar: the empty bar holds 2.5 s (4.0 s when the reel is short).
- cam: `bar`
- sfx: `whoosh`, the four-note hook, `land`
- → next: end. Poster frame.
