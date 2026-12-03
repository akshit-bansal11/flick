# How Claude reviews a Flick pull request

Read by `.github/workflows/claude-review.yml`, `claude-issue.yml`, `claude-tldr.yml` and `claude-audit.yml`.
Nothing compiles in this job; CI builds and tests everything. Catch what CI cannot, and what would make CI fail.

## What the repo is

- `crates/`: Rust libraries. `launcher-core` (config, matching, themes, hotkeys, secret detection), `providers`
  (AI providers, fallback hub, Credential Manager vault), `features` (one module per feature, each behind a toggle),
  `snip` (screen capture, OCR, translation parsing), `index-apps`, `index-files`, `decision`, `win` (Win32).
- `apps/desktop/src-tauri/`: the Tauri 2 shell. `apps/desktop/src/`: the React 19 UI (launcher, settings, snip overlay).
- `apps/web/`: the website (Next.js). `packages/tokens/`: the type, space, radius, motion scale and site palette.

## How to hunt

For each changed function or type: find every caller and every reader of what it writes; name the implicit state
machine (shown/hidden, capturing/selecting/working, attachment stored or not, feature running or stopped) and ask
which transition the change adds or breaks; walk every early return, error and cancel path for anything left bound,
held or running; feed it the boundaries (empty, huge, multi-monitor, DPI 150%, offline, no provider). For each
finding name the line that proves it and the input that triggers it, or drop it.

## Look for, in order

1. **Bugs**: wrong logic, races, a hotkey or task left registered after a feature is turned off, blocking calls in
   async code (COM, disk, clipboard, OCR must use `spawn_blocking`).
2. **Security and privacy**: a secret outside Credential Manager, a command that returns a secret, screen pixels or
   OCR text logged or sent without the preview-before-send, model output that triggers an action, a new network
   destination, a WebView network call (Rust makes them all).
3. **Things that fail CI**: Biome sorts imported names case-insensitively but UPPERCASE wins a same-letter tie; a line
   of exactly 100 chars breaks; Biome fills JSX text up to 100 columns; `role=option` needs `tabIndex={-1}`;
   `unwrap()`/`expect()` outside tests; clippy `-D warnings`; fake test keys must be split with `concat!`.
4. **Missing tests**: new logic, a new branch or a bug fix without a test.
5. **Promises**: no invented numbers, testimonials or claims the code does not keep.

Skip style opinions no linter enforces. Don't hand-check formatting; CI does.
