# Flick film: design

The film draws the app's own UI in HTML and CSS (no screenshots, no invented UI). Every value is a CSS variable declared
once in `ui/kit.js` (`FL.TOK`, written onto `:root` at load). `film.css` only reads them, except the three layout presets
(`.fl-stage[data-layout]`), which change with the cut. App values name their source (file:line) in `kit.js`.

## Colour: Dark Modern

As Rust resolves it, contrast lifts included (`apps/desktop/src/tokens.css:41-53`). The brief names the packages/tokens
palette, whose `--l-accent-text` (#4daafc) and `--l-muted` (#9d9d9d) are the site's; the app, and so the film, uses the values below.

| Token | Value | Use |
|---|---|---|
| `--l-bg` | #181818 | tab strip, status line |
| `--l-panel` | #1f1f1f | the bar, cards |
| `--l-surface` | #313131 | hover, inputs, pills |
| `--l-sel` | #04395e | selected row |
| `--l-line` | #2b2b2b | hairlines |
| `--l-text` / `--l-muted` | #cccccc / #a1a1a1 | text |
| `--l-accent` / `--l-accent-text` / `--l-on-accent` | #0078d4 / #5ca9e3 / #000000 | caret, fills, prefix glyphs, button text |
| `--l-ok`, `--l-err`, `--l-warn` | #4cc38a, #f6ada6, #eab85c | status colours |

Type, space, radius and sizes are `packages/tokens/scale.css` verbatim: row 34, input 56, tab 32, foot 32, group 28, panel
820 x 540, left column 360, radius key 4 / control 6 / card 10 / window 8, space 2..48, font sizes 11/12/13/18/20/32.

Film-only (`--f-*`): ground #0a0a0b, desk #111113, window #18181a, vignette rgba(0,0,0,.62), ink #f1f1f1, keycap body #26262a,
keycap edge #0b0b0c, keycap glow rgba(92,169,227,.55), mark tile #0c0e12, mark ink #eef3f7, mark accent #5cc8e8 (from
`assets/logo/mark.svg`), bar shadow, screen 1920 x 1080, keycap 76 px / 34 px / radius 14.

## Type

IBM Plex, the app's own faces. Copied from `apps/desktop/src/fonts/` to `assets/video/fonts/`: `plex-mono-400/500.woff2`,
`plex-sans-400/500/600.woff2`, with the licence `fonts/OFL.txt` (SIL OFL 1.1, from `apps/desktop/src/fonts/LICENSE/OFL.txt`).

- Chrome (bar, status line, snip hint, loupe): Plex Mono, `--l-ui`. Prose (Ask answer, Snip card, Settings, headline): Plex Sans, `--l-prose`.
- Headline: Plex Sans 600, line height 1.05, tracking -0.02em; one `*keyword*` in `--l-accent-text`. 110 px (16:9), 96 px (9:16), 84 px (3:4).
- Sub-line: Plex Sans 500, 56 / 50 / 42 px. Ident tagline 84 / 72 / 64 px, keyword in the mark accent.

## Stage

A near-black desktop (`--f-ground`) with a radial lift (`--f-desk`) behind the bar and a soft vignette over the edges. The
bar is centred and keeps its real 820 x 540 size, scaled as one unit (`transform: scale(var(--f-bar-scale))`, origin top
centre), so the director can animate the wrapper's position without touching the scale. Three plain windows may sit behind it (`.fl-win`).

| Cut | Stage | Bar scale (width) | Bar top | Keys from bottom | Cap top | Monitor scale | Settings scale |
|---|---|---|---|---|---|---|---|
| 16:9 (default) | 1920 x 1080 | 1.5 (1230 x 810) | 90 | 40 | 72 | 1 | 1.4 |
| 9:16 `data-layout="916"` | 1080 x 1920 | 1.12 (918 x 605) | 700 | 360 | 250 | 0.5625 | 0.95 |
| 3:4 `data-layout="34"` | 1080 x 1440 | 1.2 (984 x 648) | 520 | 130 | 84 | 0.5625 | 0.95 |

9:16 keeps text out of the top 250 px and the bottom 340 px (Instagram UI); every cut keeps 72 px margins. The Snip monitor is
1920 x 1080 in every cut; the vertical cuts show it at 0.5625 and the director crops with the camera.

## Keycaps

Film-only: the app draws a chord as plain mono text (`keycaps.css:1-5`). A cap is `--f-key-h` (76 px) tall, Plex Mono 500
34 px, radius 14, body `--f-key-bg`, a 1 px top highlight, a hard bottom edge and a soft drop. `press` 0..1 sinks it by
`--l-sp-3` (6 px), shortens the edge and lights the glow. A chord is caps joined by a muted `+`. The director holds the press tiers (down 60 ms, up 90 ms).

## Modules

| File | API |
|---|---|
| `ui/kit.js` | `FL.TOK`, `FL.applyTokens`, `FL.num`, `FL.h`, `FL.svg`, `FL.sync`, `FL.headline`, `FL.highlight`, `FL.icon`, easing and `FL.spring` |
| `ui/bar.js` | `FL.bar.mount(root) -> {el, set(state)}` |
| `ui/keys.js` | `FL.keys.mount(root) -> {el, set({keys, press, show})}` |
| `ui/snip.js` | `FL.snip.mount(root) -> {el, set(state)}`, `FL.snip.REGION`, `FL.snip.PICK` |
| `ui/settings.js` | `FL.settings.mount(root) -> {el, set(state)}` |
| `ui/ident.js` | `FL.ident.draw(el, t)`, `FL.ident.DURATION` (3.2 s) |

Every `set` is idempotent (same state, same DOM), keeps no timers and no randomness, and rebuilds markup only when its signature changes.

## Where the film differs from the app

- Row icons are drawn SVGs in the app's leading-glyph slot (the app shows text glyphs for windows, snippets and clips only).
- The Snip mode strip (`.fl-snip-modes`) is film-only: the app shows the mode through its hint, not by name.
- Settings theme tiles use Rust seed values; line, surface and accent-text for ported themes are derived (`color-mix`), not the resolved values.
  The picker omits the chip counts and the preview pane under the grid. The Providers page is not ported.
- Translate card text (French) and the Ask provider name ("Local model") are fixtures.
