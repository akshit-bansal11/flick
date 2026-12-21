# Roadmap

Flick is a free, open-source, keyboard-first launcher for Windows, with native Mac and Linux apps. This page lists what ships today and what is planned next. It does not promise dates. The decisions behind each part are in [docs/adr/](adr/), and the [changelog](../CHANGELOG.md) records every release.

## 1.0.0

- A global hotkey (Alt+Space, configurable) that shows and hides the bar.
- Open (`/`): installed apps, programs, recent files, files and folders.
- Commands (`>`): system commands, Windows Settings pages and dark mode, web shortcuts, media, ports and processes, quick capture.
- Calc (`=`): math, units, currency, time zones and developer utilities.
- Ask (`?`): streams an answer from the provider and model you pick. Translate (`?=`) translates text you type.
- Windows (`@`), Snippets (`;`), Clipboard history (`<`, off by default) and Emoji and symbols (`:`).
- Snip: screen text, translate, ask about a snip and colour picker.
- Mac and Linux apps, new and untested on real machines.
- A Settings window, a first-run flow, themes, and a signed release with checksums.

Integrations that need an account are optional. No feature may require a paid account.

## After 1.0.0

Planned for the next releases. Nothing here has a date.

### Bugs and checks

- Check by hand on Windows: sleep, hibernate, media info, the folder picker and Copy text. The Windows API crate moved from 0.62 to 0.101 after 1.0.0, and these paths have passed CI only.
- Run the Mac and Linux apps on real machines. Both are built and unit-tested only.
- Hotkey to visible: p95 measured 51.5 to 57.0 ms on GitHub's shared machines, against a 50 ms budget (median about 45 ms). On the owner's PC, builds before 1.0.1 logged a median of 53 ms and a p95 of about 123 ms over 71 openings (October to December 2026). Measure the 1.0.1 build there.

### Features

- Listings on winget and AlternativeTo.

## Known gaps

Known limits are stated in the ADRs and in the feature pages under [docs/features/](features/).
