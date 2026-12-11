# Flick 1.0 remake: Flick + Snipslate in one repo

Owner brief of 2026-12-03, plus two follow-ups the same day: one public repo (`akshit-bansal11/flick`) holds the
full source, `flick-root` retires, everything is public except environment files, and the remake ships as
**1.0.0** (the owner deletes the old v1.0.0 release and tag). Work happens on the `remake` branch.

## 0. Name, tagline, voice

You flick, and anything comes to you: apps, files, answers, the text on your screen.

| Option | Verdict |
| --- | --- |
| **Flick to anything.** | Chosen. Three words, verb first, says the gesture and the reach. Works as a page title and a tray tooltip. |
| Everything, one flick away. | Good, but "everything" overclaims (Flick does not reach the web or other machines). |
| Flick it. It comes to you. | Charming, but two sentences and vague about what "it" is. |

Subline everywhere: "Apps, files, answers and the text on your screen, one keystroke away."
Copy rules: UX-23 (no filler openers, no em dash in product copy), one label per concept (UX-12).

## 1. Decisions (also in DECISIONS.md)

1. **One repo.** `remake` is cut from flick-root `main`, then `git merge -s ours` joins the public history
   (tree unchanged, no force-push). The branch is pushed to `flick`; flick-root is archived by the owner.
   `scripts/publish.ps1` and the private-path split are deleted: CLAUDE.md, KICKOFF.md and docs/spec become public.
   Only `.env*`, `.agent/` and local Claude state stay out (gitignored). CI adds a gitleaks secret scan.
2. **Version 1.0.0.** The workspace is already 1.0.0. Old 1.0.0 installs will not auto-update to it (same
   number); the owner accepted that.
3. **Snip lives in `crates/snip`** (capture, imaging, OCR, translate prompt and parsing, selection geometry).
   `features::snip` gates it as a Feature with a toggle; the shell (`apps/desktop/src-tauri/src/snip.rs`)
   owns hotkeys, the overlay window and the clipboard. Off means no hotkeys registered and no buffers held.
4. **Capture before the overlay.** The hotkey captures the monitor under the cursor in Rust (xcap), keeps the
   pixels in Rust, then shows a transparent overlay window. The WebView never receives screen pixels: it draws a
   scrim over the live desktop and sends back a rectangle. Cropping, OCR and sending happen in Rust.
5. **Clipboard through the existing tauri clipboard plugin.** Snipslate's `arboard` retry loop and Linux holder
   process are dropped (Windows-only release); the retry moves into the shell's copy path.
6. **Hotkeys through the existing global-shortcut plugin.** Snipslate's egui-specific parser is not ported.
   New pure `launcher_core::hotkeys::conflicts()` checks every binding (launcher, Explain, Snip modes) against
   each other; Settings shows the clash and refuses to save it.
7. **One provider stack.** `providers::Message` gains image parts serialised per wire (Anthropic image blocks,
   OpenAI-compatible `image_url` data URLs). `ModelInfo` gains `vision`. Translate and Ask-about-snip go through
   `ProviderHub` (same order, same fallback, same Credential Manager vault). Snipslate's `ureq` client, its
   `Provider` enum and its keyring service are deleted; its prompt, schema and reply parser move to `snip::translate`.
8. **Vision fallback.** A model without vision gets the OCR text instead of the image, and the card says so.
9. **Ask about this snip reuses Explain's path.** The bar opens in Ask with the snip attached: thumbnail
   dimensions plus the OCR text in the preview, nothing sent until Enter. OCR text that `looks_secret()` blocks
   the send, same copy as Explain.
10. **Defaults kept from Snipslate:** Copy text `Ctrl+Alt+C`, Translate `Ctrl+Alt+T`, target language English,
    text-only off. New: Ask about this snip `Ctrl+Alt+A`, Pick colour (no default hotkey; bar command).
    Every hotkey is rebindable. Copy text is offline and on by default; Translate and Ask need a provider and say so.
11. **Extra features** (owner allowed additions): **Pick colour** (eyedropper with a loupe on the frozen capture,
    Enter copies hex; card shows hex, rgb, oklch) and **Copy image / Save PNG** on every snip card. No new
    dependency for either.
12. **Migration.** First run of the remake reads `%APPDATA%\Snipslate\settings.json` and Credential Manager
    entries (service `Snipslate`, user `Anthropic|OpenAI|OpenRouter|Custom`). Keys are copied into Flick's vault
    only when Flick has no key for that provider; the Snipslate entries are never deleted. A one-time notice
    names what moved. `general.snipslate_migrated = true` stops repeats.
13. **OKLCH in the theme engine.** `theme::color` parses `oklch(L C H)` seeds, so the palette below is authored in
    OKLCH and the engine's existing contrast lift and tests measure it. The site imports the same values from
    `packages/tokens`.
14. **One token scale for app and site.** New workspace package `packages/tokens` (CSS only, no build): type,
    space, radius, motion and the Flick Dusk/Day palette. A vitest asserts the CSS palette equals the Rust seeds
    (DES-17 without a generator).
15. **The flick motion respects frequency.** The bar opens many times a day (UX-28, UX-D23): 6 px drop plus opacity
    0.85 → 1 over 120 ms ease-out, first frame already readable, so the 50 ms hotkey budget and UX-29 hold.
    Expressive motion is kept for rare moments: the snip frame growing into its card (scene, 320 ms) and first run.
    No overshoot or bounce (DES-18).
16. **Changelog by hand.** CHANGELOG.md follows Keep a Changelog 1.1.0 from 1.0.0 on; git-cliff and the
    `feat/` prefix scheme retire with the move to Conventional Commits. Release notes come from the changelog
    section (Edgepad shape).
17. **Quality gate.** `pnpm check` = `check:js` (biome, tsc, vitest) + `check:rust` (fmt, clippy, test) +
    `check:web` (next build, Playwright). CI runs exactly these scripts, path-split, with a `ci-ok` aggregator.
18. **Site screenshots are real renders.** `site.yml` builds the desktop front end in demo mode (the tour's demo
    data), drives it with Playwright, and saves PNGs the site build uses. Captions say "Flick's interface, rendered
    in CI from the app's code with sample data." No mock-ups.
19. **New dependencies (merge needs them):** `xcap` (screen capture, cross-platform), `image` (crop, resize,
    PNG), `objc2*` (macOS Vision, cfg-gated), Playwright + `@axe-core/playwright` (site E2E). Each recorded in
    DECISIONS.md with the rejected alternative.

## 2. Milestones

Each milestone is one or more Conventional Commits on `remake`, pushed, CI read, fixed until green.

| # | Milestone | Main files | Tests added |
| --- | --- | --- | --- |
| M0 | Single repo: remote, gitignore, delete publish.ps1, CI on every branch, gitleaks | `.gitignore`, `scripts/publish.ps1`, `.github/workflows/ci.yml`, `biome.json` | - |
| M1 | `crates/snip`: capture, imaging, OCR (win + cfg mac/linux), geometry, DRM check, translate prompt/parse | `crates/snip/**`, `Cargo.toml`, `deny.toml`, `ci.yml` (ubuntu + macos `cargo check -p snip`) | OCR result handling (empty, whitespace, no language), geometry, DRM, translation parsing |
| M2 | Providers merge: image parts, vision flag, translate + snip-ask through the hub | `crates/providers/src/{types,anthropic,openai_compat,hub,presets}.rs` | image serialisation per wire, vision fallback, provider fallback on 5xx/429 |
| M3 | Shell wiring: `features::snip`, `src-tauri/src/snip.rs`, overlay window, commands, hotkey conflicts | `crates/features/src/snip.rs`, `crates/launcher-core/src/hotkeys.rs`, `apps/desktop/src-tauri/src/{snip,hotkey,lib,state}.rs`, `capabilities/snip.json`, `tauri.conf.json` | hotkey conflicts, secret block on snip text, feature off = no hotkeys |
| M4a | Tokens + OKLCH theme: `packages/tokens`, `theme/color.rs` oklch, Flick Dusk/Day seeds | `packages/tokens/**`, `crates/launcher-core/src/theme/**`, `apps/desktop/src/tokens.css` | oklch parse, contrast pairs both themes, CSS = seeds |
| M4b | Snip front end: `snip.html` overlay, selection (mouse + keyboard), result card, colour picker, all states | `apps/desktop/snip.html`, `apps/desktop/src/snip/**` | selection reducer, card state machine, a11y names |
| M4c | Bar redesign + Ask-about-snip attachment + flick motion | `apps/desktop/src/launcher/**`, `src/query/**` | reducer: snip attachment, blocked send |
| M4d | Settings Snip page + restyle, first-run welcome, tour Snip step | `apps/desktop/src/settings/**`, `src/firstrun/**`, `src/tour/**` | Snip settings, tour count, conflict message |
| M5 | Snipslate migration + one-time notice | `apps/desktop/src-tauri/src/migrate_snipslate.rs`, `crates/launcher-core/src/config.rs` | migration: no file, bad JSON, key present in both, custom URL, never deletes |
| M6 | Site: landing, Snip section, docs, download + SHA-256, metadata, OG, robots, sitemap, Playwright | `apps/web/**` | Playwright: pages, skip link, 320 px, axe |
| M7 | CI/CD: ci, release (nsis + portable + sums + sig + attestations + winget + draft), site, screenshots, claude-*.yml | `.github/workflows/**`, `package.json`, `scripts/winget.ps1` | workflow dry runs |
| M8 | Docs + hygiene: README, CHANGELOG 1.0.0, CONTRIBUTING, SECURITY, CODE_OF_CONDUCT, USER-GUIDE, DATA-AND-PERMISSIONS, docs/features/snip.md, ADR-016..019, STATE.md, DECISIONS.md, Snipslate notice | docs | - |
| M9 | reviewer-deep over keys, migration, screen pixels, clipboard; fixes; tag v1.0.0 after the owner frees the tag | - | - |

## 3. Design tokens

Authored in OKLCH. Low-chroma warm neutrals (hue 70 to 85), one accent: **ember coral** (hue 40). No marker colour.
Contrast targets (DES-06/07/08): text 4.5:1, muted text 4.5:1, accent text 4.5:1, focus ring and control
borders 3:1, accent fill against its label 4.5:1. The theme engine lifts any role that misses; the contrast test
records the measured ratios.

| Role | Flick Dusk (dark, default) | Flick Day (light) | Used for |
| --- | --- | --- | --- |
| bg | `oklch(0.195 0.006 75)` | `oklch(0.972 0.006 85)` | window ground, scrim tint |
| panel | `oklch(0.228 0.007 75)` | `oklch(0.99 0.004 85)` | bar, cards |
| surface | `oklch(0.268 0.008 75)` | `oklch(0.944 0.008 82)` | rows on hover, inputs, popovers |
| sel | `oklch(0.31 0.02 50)` | `oklch(0.905 0.03 55)` | selected row |
| line | `oklch(0.36 0.008 75)` | `oklch(0.84 0.01 80)` | hairlines, dividers |
| text | `oklch(0.93 0.01 80)` | `oklch(0.25 0.01 70)` | body and labels |
| muted | `oklch(0.75 0.012 75)` | `oklch(0.47 0.012 70)` | secondary text, hints |
| accent | `oklch(0.76 0.12 42)` | `oklch(0.55 0.15 38)` | focus ring, selection frame, primary action |

Status roles (ok, warn, error) stay derived by the engine and always pair with an icon or a word (DES-11).

Scales (shared by app and site, `packages/tokens/scale.css`, values in px for the app and rem on the site):

- Type: micro 11/14, caption 12/16, body 13/20, input 18/24, title 20/26, display 32/38, hero clamp(40, 6vw, 72)/1.05 (site only). IBM Plex Sans 400/500/600 for prose and the site, Plex Mono for keys, paths and the bar chrome. No new font files.
- Space: 2, 4, 6, 8, 10, 12, 14, 16, 20, 24, 32, 48, 64, 96 (the last two site only).
- Radius: control 6, card 10, window 12 (DWM round corner stays 8 on Windows 11; card inside it is concentric), pill.
- Elevation: raised (1px line + 0 1px 2px ink 8%), overlay (1px line + 0 8px 24px ink 18%), modal (1px line + 0 16px 48px ink 28%).
- Motion: `--dur-press: 120ms`, `--dur-reveal: 220ms`, `--dur-scene: 320ms`; `--ease-out: cubic-bezier(0.16, 1, 0.3, 1)`,
  `--ease-in: cubic-bezier(0.7, 0, 0.84, 0)`, `--ease-in-out: cubic-bezier(0.65, 0, 0.35, 1)`. All durations become
  `0ms` under `prefers-reduced-motion: reduce` (carry becomes a 120 ms cross-fade, UX-31).
- Scrim: `oklch(from var(--bg) l c h / 0.42)` while selecting, `/ 0.22` while a card is open. Never black.

## 4. Mockups

### 4.1 The bar (launcher window)

```
LauncherView
├─ <header class="bar">            (arrives: translateY(-6px)→0, opacity .85→1, 120 ms)
│  ├─ ModeTabs  role=tablist        All · Open / · Commands > · Calc = · Ask ?
│  └─ InputBar  <input aria-label="Search apps, files, commands, or ask">
├─ Results role=listbox             rows 34 px, kind glyph, title, path in muted mono
│  └─ ResultRow role=option         Snip rows under ">": Copy text · Translate · Ask about this snip · Pick colour
├─ DetailPane                       right column (≥ 820 px)
└─ StatusLine role=status           provider · model · effort · hints
```

```html
<header class="bar">
  <div role="tablist" aria-label="Prefix">…</div>
  <input class="bar-input" aria-label="Search apps, files, commands, or ask" placeholder="Try “> copy text” or “? what is OKLCH”" />
</header>
<ul role="listbox" aria-label="Results">
  <li role="option" tabindex="-1" aria-selected="true" class="row row--snip">
    <svg aria-hidden="true" focusable="false">…</svg><span class="row-title">Copy text from the screen</span>
    <kbd>Ctrl Alt C</kbd>
  </li>
</ul>
```

Ask with a snip attached (preview before send):

```
┌ ? Ask ───────────────────────────────────────────────────────────┐
│ ▣ Snip 1240 × 380 · 6 lines of text read          [Remove ⌫]    │
│ “Invoice INV-1042 · Due 14 Dec · Total 1 240,00 EUR …”           │
│ What do you want to know?▌                                        │
│ Enter sends the image to Anthropic · Esc cancels                  │
└───────────────────────────────────────────────────────────────────┘
```

Blocked: "This snip contains text that looks like a secret or API key, so it was not attached. Snip a smaller area."

### 4.2 Snip overlay (`snip.html`, one window per capture, sized to the monitor)

```
SnipApp
├─ Scrim                (4 rects around the selection; fades in over reveal 220 ms)
├─ Hint  role=status    "Drag to select · Arrows move · Shift+Arrows resize · Enter snips · Esc cancels"
├─ SelectionFrame       1.5px accent outline, 8 handles, size label "640 × 220"
└─ Loupe                (Pick colour only) 9×9 pixel grid, hex under it
```

```html
<main class="snip" aria-label="Snip: Copy text">
  <p role="status" class="snip-hint">Drag to select · Arrows move · Shift+Arrows resize · Enter snips · Esc cancels</p>
  <div class="snip-frame" role="img" aria-label="Selection 640 by 220 pixels at 312, 188"></div>
</main>
```

Keyboard: Enter with no drag snips a centred 50% rectangle (shown before Enter); arrows move 8 px (Ctrl 1 px),
Shift+arrows resize, Tab cycles modes, Esc cancels and closes.

### 4.3 Result card (the frame becomes the card)

On release the frame morphs (scene, 320 ms, ease-in-out, transform-origin at the frame) into the card, placed below
the selection when it fits, else above, clamped to the monitor (Snipslate's `result_position`).

```
ResultCard  <section role="dialog" aria-modal="false" aria-labelledby="card-title">
├─ header: mode icon · title ("Translated to English") · Close (Esc)
├─ body:   loading skeleton (3 lines, real line heights) → streamed text / two translations (Strict, Natural)
├─ notices: "Sent as text: this model does not read images." · "AI generated by Anthropic claude-opus-5-5"
└─ footer: [Copy ⏎] [Copy image] [Save PNG] [Ask about this ⇥]
```

```html
<section class="card" role="dialog" aria-labelledby="card-title">
  <header class="card-head"><h2 id="card-title">Translated to English</h2>
    <button type="button" class="icon-btn" aria-label="Close">…</button></header>
  <div class="card-body" aria-live="polite">…</div>
  <p class="card-note">AI generated · Anthropic · claude-opus-5-5</p>
  <footer class="card-foot"><button type="button" class="btn btn--primary">Copy</button>…</footer>
</section>
```

States and copy (UX-01, UX-03):

| State | Copy |
| --- | --- |
| Copy text done | "Copied 6 lines." (toast card, closes after 1.5 s unless hovered or focused) |
| OCR found no text | "No text found in this area. Try a larger area or higher zoom." · [Snip again] |
| No OCR language | "Windows has no text-recognition language. Add one in Settings > Time & language > Language & region." · [Open language settings] |
| Protected video | "This area captured as black, which protected video does. Pause it or use a screenshot." · [Send anyway] |
| No provider | "Translate needs an AI provider. Flick sends nothing until you add one." · [Set up a provider] |
| Loading | skeleton, "Reading the snip…" / "Translating with Anthropic…" |
| Streaming | text grows, Copy enabled when done, Esc stops |
| Offline | "You're offline. The snip was not sent. Copy text still works offline." · [Try again] |
| Provider error | "Anthropic rejected the key (401). Replace it in Settings > Providers." / "Rate limited (429). Try again in 30 s." |
| Permission denied | "Windows blocked the screen capture. Check Settings > Privacy & security > Screen capture for Flick." |

### 4.4 Settings: Snip page

```
SettingsApp > Nav (… General · Prefixes · Snip · Providers · Appearance · Integrations · About)
Snip
├─ Row  Snip               OnOff "On"
├─ fieldset Hotkeys        HotkeyField ×4 (Copy text, Translate, Ask about this snip, Pick colour)
│                          inline clash: "Ctrl+Alt+T is already Explain this. Pick another."
├─ Row  Translate into     <select> (48 languages, from Snipslate)
├─ Row  Send as text only  OnOff, help: "OCR text is sent instead of the image. Faster, cheaper, loses layout."
└─ Row  Save PNGs to       path + [Change]
```

## 5. Verification per milestone

Push, read `gh run view --log-failed`, fix until green (max 2 fix rounds per step, then escalate). Device-only
checks (overlay on a real monitor, DPI 150%, OCR language packs, clipboard) are listed as UNVERIFIED in STATE.md
and become the owner's numbered test steps.
