# Roadmap

Flick is a free, open-source, keyboard-first launcher for Windows, with native Mac and Linux apps. This page lists what ships today. It does not promise dates. The decisions behind each part are in [docs/adr/](adr/), and the [changelog](../CHANGELOG.md) records every release.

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

## Known gaps

Known limits are stated in the ADRs and in the feature pages under [docs/features/](features/).
