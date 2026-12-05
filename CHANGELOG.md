# Changelog

All notable changes to Flick are documented here. The format follows [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/), and the project follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html). This file is written by hand. `scripts/release.ps1` requires a `## [version]` section for the release.

## [Unreleased]

### Added

- Translate after `?=`: type text and press Enter to get a Natural and a Literal translation from your AI provider, into Snip's target language. Nothing is sent while you type, secret-looking text is blocked, Enter again copies Natural and Ctrl+Shift+C copies Literal. Works with Ask off.
- Clear clipboard history: a button in Settings > Prefixes > Clipboard deletes every saved entry after a confirm step.
- Clipboard history after `<`, off by default: text you copy is kept on this PC only, Enter pastes, Ctrl+Shift+C copies, Delete forgets. Password-manager copies, ignored apps and secret-looking text are never saved. Options: pause, items kept, ignored apps. Clearing all history in Settings also clears it.
- Window switcher after `@`: list open windows, Enter to switch, Ctrl+W to close.
- Recent files in Open: the three newest files you opened whose name matches show first.
- Windows Settings in Commands: open any Settings page by name and switch dark mode on, off or back.
- Snippets after `;`: saved text with `{date}`, `{time}`, `{clipboard}` and `{cursor}`, kept in `snippets.toml` next to `config.toml`.
- Snippets editor in Settings > Prefixes: add, edit and delete snippets, save them, or open `snippets.toml` in Explorer.
- Emoji and symbols after `:`: search by name, paste with Enter, look up Alt codes.
- Developer utilities after `=`: UUID v4 and v7, ULID, passwords, base64, URL encoding, SHA-256 and SHA-512, timestamps and JSON formatting.

### Changed

- The Snip translation card shows the original text, the target language, and Natural and Literal sections with a Copy button each; the other actions sit in one row.
- Snip translation: the Original section shows the text in its own language even when Windows OCR cannot read the script (the model transcribes it and names the language), and a Copy button shows a check and "Copied" for a moment after it copies, including when Enter runs it.
- Settings is redesigned: a sidebar with an icon for each page, a header on every page, titled sections with one card of rows each, a description under every setting, real on/off switches and sentence-case buttons, in the sans face. Hotkeys show as keycaps. Appearance picks themes from a tile grid, and Light, Dark and System are one segmented control. First run and the tour match.

### Fixed

- Snip no longer flashes the previous snip's frame or card when a new snip starts. The overlay paints empty before it hides, including after Ask about this snip.

## [1.0.0] - 2026-12-04

Flick 1.0.0 is a remake. It replaces the earlier 1.0.0 release (2026-10-27) and folds the separate app Snipslate into Flick as Snip. The version number is the same, so installs of the earlier 1.0.0 do not update to this one. Install it fresh.

### Added

- Snip, a feature module in the new `crates/snip` crate. The hotkey captures the monitor under the cursor, and an overlay lets you select an area with the mouse or the keyboard.
  - Copy text (`Ctrl+Alt+C`) reads the text with the OCR built into Windows, offline, and copies it.
  - Translate (`Ctrl+Alt+T`) translates the text into your target language (48 languages, English by default) through your own provider.
  - Ask about this snip (`Ctrl+Alt+A`) opens the bar in Ask with the snip attached. You see its size and recognised text before anything is sent.
  - Pick colour (no default hotkey, `>` in the bar) shows a pixel loupe, copies the hex, and shows hex, rgb and oklch on the card.
  - Copy image and Save PNG on every result card. PNGs are saved to `Pictures\Flick`.
  - A result card with clear messages for no text, no OCR language, protected video, no provider, offline, provider errors and blocked capture.
- Images in provider requests: Anthropic image blocks and OpenAI-compatible data URLs. A model without vision gets the recognised text instead, and the card says so.
- Settings page for Snip: on or off, four hotkey fields, target language, and Send as text only.
- Hotkey clash check across the launcher, Explain this and every Snip hotkey. Settings shows the clash and refuses to save it.
- One-time migration from Snipslate on first run: settings and provider keys are copied, Snipslate's own keys are never deleted, and a notice lists what moved.
- Flick Dusk and Flick Day themes, authored in OKLCH. The theme engine parses `oklch(L C H)` seeds and lifts any role that misses its contrast target.
- `packages/tokens`, one CSS token scale shared by the app and the site. A test checks that its palette equals the Rust seeds.
- A redesigned bar with a short arrival motion (6 px drop and fade over 120 ms) and a frame-to-card morph for Snip results.
- A rebuilt site in `apps/web`: landing page, Snip docs, download page with hash checks, metadata, robots and sitemap, with Playwright and axe tests.
- One quality gate, `pnpm check`, run by CI with path-split jobs and a `ci-ok` aggregator. A secret scan runs on every push.
- Release workflow that builds the installer and a portable exe, writes `SHA256SUMS.txt`, signs it with minisign, attests build provenance, and prepares winget manifests. The signing jobs wait for the owner's approval; a tag publishes, a manual run makes a private draft.
- CONTRIBUTING, SECURITY, CODE_OF_CONDUCT, a user guide, a data and permissions guide, DECISIONS.md and STATE.md.

### Changed

- Flick is now one public repository with full source. The private split and `scripts/publish.ps1` are gone.
- Commits follow Conventional Commits. The changelog is written by hand.
- Providers: Translate and Ask about this snip go through the same provider hub, order, fallback and Credential Manager vault as Ask.
- Ask in the bar and Settings use one button system and the shared tokens. The first-run welcome and the tour include Snip.
- The tagline is "Flick to anything."
- Dependency security updates: next 16.5.0, url 2.5.9, rusqlite 0.43, cookie 0.18.3.

### Removed

- The Projects prefix (`@`) and its feature. The bar has four prefixes: `/`, `>`, `=` and `?`.
- git-cliff and the `feat/`, `fix/`, `up/` commit prefix scheme.
- Snipslate's own client, provider list and keyring service. Its prompt and reply parser moved into `crates/snip`.
- Unused dependencies, including `motion` on the site.

### Security

- Screen pixels never reach the WebView. Capture, cropping, OCR and sending happen in Rust.
- OCR text that looks like a secret blocks the send, with the same rule as Explain this.
- A stored snip is dropped when a new capture starts.
- The release signing key is scoped to the signing steps only.
- Secret scanning (gitleaks) runs in CI.
- The `chrono` and `chrono-tz` "unmaintained" notices (RUSTSEC-2026-0543 and RUSTSEC-2026-0555) are acknowledged in `deny.toml` by owner decision. Vulnerability advisories still fail CI. See ADR-022.

## [1.0.0-previous] - 2026-10-27

The earlier 1.0.0 release, replaced by the remake above: five prefixes including Projects, a flat look with ported editor themes, a detail pane, pins, and VS Code theme import.

## [0.0.1] - 2026-10-22

### Added

- Keyboard-first launcher for Windows with a global hotkey (Alt+Space, configurable) and a bar that shows results under it.
- Prefix-chosen modes: apps (`!`), commands (`>`), Find (`/`) and Ask (`?`).
- App index covering installed apps, including Store apps, with launch, run as admin and open location, plus programs found on your drives.
- Find mode: fuzzy search of files and folders under the indexed roots, with open, open file location and copy path.
- Inline math, unit conversion, time zones and currency conversion from ECB reference rates.
- Project launcher, web shortcuts, system commands with a double-Enter guard, and frecency ranking.
- AI providers you choose (OpenAI-compatible endpoints, Anthropic and local engines), with Fast and Think modes and provider fallback. Keys live only in Windows Credential Manager.
- Natural-language file finder that parses offline.
- Media controls for any Windows media player, with optional Spotify and YouTube links.
- Ports and processes: `port <n>` and `proc <name>`.
- Explain this: a second hotkey sends the selected text to your provider after showing it and blocking secret-looking text.
- Quick capture to Obsidian, a Markdown file, Notion or a webhook.
- Six themes, an acrylic launcher window, a Settings window, a first-run welcome screen and an interactive tour.
- Update notification in the tray, with a signed self-installing update.

[Unreleased]: https://github.com/akshit-bansal11/flick/compare/v1.0.0...HEAD
[1.0.0]: https://github.com/akshit-bansal11/flick/releases/tag/v1.0.0
