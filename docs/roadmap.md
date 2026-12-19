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

- `>` does not run a typed command the way Win+R does. Typing `> pwsh` and pressing Enter did not start PowerShell. Today `>` only matches its built-in list (system commands, Settings pages, web shortcuts and the rest), so a run-anything fallback is needed.
- Check by hand on Windows: sleep, hibernate, media info, the folder picker and Copy text. The Windows API crate moved from 0.62 to 0.101 after 1.0.0, and these paths have passed CI only.
- Measure hotkey-to-visible time reliably. The current measuring script misses some toggles, so there is no trusted number for the 50 ms budget yet.
- Run the Mac and Linux apps on real machines. Both are built and unit-tested only.
- Fix a flaky timing test in the Linux app's search tests. Its 2 ms limit is too tight for shared CI machines: it failed once at 2.12 ms and passed on a re-run.

### Features

- Show words next to the prefix symbols in the empty bar's placeholder, such as "/ files · = math · @ windows". Today it lists the bare symbols, which tells you nothing if you skipped the tour. From launch feedback on Reddit.
- Show a one-time hint the first time you type a prefix, such as "@ searches open windows". `@` reads like a mention to some people. From launch feedback on Reddit.
- Let you change the prefixes in Settings. The defaults stay as they are, and two modes can never share the same symbol.
- Listings on winget and AlternativeTo.

## Known gaps

Known limits are stated in the ADRs and in the feature pages under [docs/features/](features/).
