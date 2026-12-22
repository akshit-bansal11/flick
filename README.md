<div align="center">

<img src="assets/logo/mark.svg" width="72" alt="">

# Flick

**Flick to anything.**

Apps, files, answers and the text on your screen, one keystroke away.

[![CI](https://img.shields.io/github/actions/workflow/status/akshit-bansal11/flick/ci.yml?branch=main&label=CI)](https://github.com/akshit-bansal11/flick/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/akshit-bansal11/flick)](https://github.com/akshit-bansal11/flick/releases/latest)
[![License: MIT](https://img.shields.io/github/license/akshit-bansal11/flick)](LICENSE)
[![Docs](https://img.shields.io/badge/docs-flicksearch.app-4daafc)](https://flicksearch.app/docs)
[![Star on GitHub](https://img.shields.io/badge/star-on%20GitHub-4daafc?logo=github)](https://github.com/akshit-bansal11/flick)

<a href="https://flicksearch.app/#demo"><img src="apps/web/public/media/flick-demo-1.jpg" width="880" alt="The Flick bar open over a desktop: typing 2.5 kg to lb shows 5.51 lb. Click to watch the two-minute demo."></a>

[Watch the two-minute demo](https://flicksearch.app/#demo) · [Download for Windows](https://github.com/akshit-bansal11/flick/releases/latest) · [Read the docs](https://flicksearch.app/docs)

</div>

Flick is a free, open-source, keyboard-first launcher for Windows 10 and 11. Press `Alt+Space`, type, press Enter. There is no account and no telemetry, and nothing AI-related is on until you turn it on.

## Why Flick

Windows has a separate place for each small job: Start for apps, Calculator for sums, Settings for dark mode, Snipping Tool for captures. Flick puts them behind one key, so your hands stay on the keyboard.

- **One bar, nine prefixes.** Type plainly, or start with a symbol to go straight to files, commands, maths, windows, snippets or emojis.
- **Copy text from anything on screen.** `Alt+Shift+T` reads the area you select and copies its text, offline.
- **Off means off.** Every feature has a switch, and one that is switched off runs nothing.
- **AI is your choice.** Flick ships no models and no keys. Add your own provider or a local model if you want Ask and Translate; until then their tabs stay hidden.

## The bar

| Prefix | Mode | What it does | Try |
| --- | --- | --- | --- |
| `/` | Open | Apps, programs, recent files, files and folders. Plain-language file requests work too. | `/the invoice i downloaded last week` |
| `>` | Commands | System commands, Windows Settings pages, dark mode, web shortcuts, media, ports and processes, quick capture, Snip. | `>port 3000` |
| `=` | Calc | Math, units, currency and time zones, plus IDs, passwords, encoding, hashes, timestamps and JSON. | `=250 usd in inr` |
| `?` | Ask | Streams an answer from the provider and model you pick. | `?what does chmod 755 mean` |
| `?=` | Translate | Translates the text you type, with the provider you pick. | `?=where is the station` |
| `@` | Windows | Lists open windows. Enter switches to one, `Ctrl+W` closes it. | `@notes` |
| `;` | Snippets | Pastes text you saved, with `{date}`, `{time}`, `{clipboard}` and `{cursor}`. | `;` |
| `<` | Clipboard | Pastes something you copied earlier. Off by default and kept on your PC. | `<` |
| `:` | Emoji | Finds emojis, symbols and Alt-code characters by name and pastes them. | `:arrow` |

Text with no prefix searches apps, programs and the features that answer plain search. `Ctrl+1` to `Ctrl+9` jump between the modes. The full key list is in the [user guide](docs/USER-GUIDE.md), and each feature has a page in [docs/features](docs/features/).

## Snip

Capture part of the screen. Copy its text, take a screenshot, copy a colour or record. Each function has its own switch and hotkey.

| Function | Default hotkey | Needs |
| --- | --- | --- |
| Copy text | `Alt+Shift+T` | Nothing. Works offline. |
| Screenshot | `Alt+Shift+S` | Nothing. Clipboard and capture folder. |
| Copy colour | `Alt+Shift+C` | Nothing. Hex, rgb or oklch. |
| Record | `Alt+Shift+R` | Nothing. Optional sound. Written as it records. |
| Screenshot to AI | `Alt+Shift+A` | An AI provider. Off by default. |
| Text to AI, Recording to AI | none | An AI provider. Off by default. |

Every hotkey can be rebound in Settings, Snip. The installer asks for the capture folder. The screen capture stays inside the Flick process. Details: [docs/features/snip.md](docs/features/snip.md).

## Privacy

- No telemetry, no sign-in, no network calls on the keystroke path.
- API keys live in Windows Credential Manager. On a Mac, the Keychain. On Linux, the desktop Secret Service; with no keyring, nothing is saved. The interface can write a key but never read one back.
- Ask shows what will be sent before it is sent. The Snip AI functions are off by default and send only when you run them.
- Clipboard history is off by default and never leaves your PC. Translate sends text only when you press Enter, to the provider you chose. Text that looks like a secret is blocked.
- The WebView makes no network calls. Rust does.

What each feature reads, stores and sends is in [docs/DATA-AND-PERMISSIONS.md](docs/DATA-AND-PERMISSIONS.md). To report a vulnerability, see [SECURITY.md](SECURITY.md).

## Install

Windows 10 and 11, 64-bit. Get the latest release from [GitHub Releases](https://github.com/akshit-bansal11/flick/releases/latest). Each release has:

- an installer, `Flick-<version>-windows-setup.exe`
- a portable build, `Flick-<version>-windows-portable.exe`
- `SHA256SUMS.txt`, its signature `SHA256SUMS.txt.sig`, and build provenance

Releases 1.0.1 and earlier name the Windows files `Flick_<version>_x64-setup.exe` and `Flick_<version>_x64-portable.exe`.

The installer is not code-signed, so Windows SmartScreen may warn on first run. Check the file first, then choose More info, then Run anyway.

Verify a download:

1. Hash the file in PowerShell: `Get-FileHash .\Flick-<version>-windows-setup.exe -Algorithm SHA256`
2. Compare the hash with the line for that file in `SHA256SUMS.txt`. They must match.
3. Check where it was built: `gh attestation verify .\Flick-<version>-windows-setup.exe --repo akshit-bansal11/flick`
4. Check the signature on the sums file with [minisign](https://jedisct1.github.io/minisign/): `minisign -Vm SHA256SUMS.txt -x SHA256SUMS.txt.sig -P RWStrE3tdOTuqudh2GR9u/mCOtAxsCNSzWagvxZhE9835J8PSMKdsaNy`

Or, once the package is accepted: `winget install AkshitBansal.Flick`.

### Mac and Linux

**The Mac and Linux apps are new and untested. Nobody has run them on a real Mac or Linux machine. They are compiled and unit-tested in CI only, so expect rough edges.** They are native apps (Swift on the Mac, C# on Linux) with the same bar and prefixes; a feature a platform cannot offer is hidden there.

Each release also has:

- `Flick-1.0.0-mac.zip`: Flick.app for macOS 13 or later, Intel and Apple Silicon
- `Flick-1.0.0-linux-x64.tar.gz` and `Flick-1.0.0-linux-arm64.tar.gz`: the Linux app with an install script

Both are listed in `SHA256SUMS.txt`. On a Mac or Linux, hash a file with `shasum -a 256 <file>` (Mac) or `sha256sum <file>` (Linux) and compare.

Mac:

1. Unzip `Flick-1.0.0-mac.zip` and move `Flick.app` to Applications.
2. The app is ad hoc signed, not notarised, so macOS refuses the first double-click. Right-click `Flick.app` and choose Open, then Open again. If macOS still blocks it, open System Settings > Privacy & Security and choose Open Anyway next to the Flick message.
3. Press Option+Space to open the bar.

macOS asks for permissions such as Accessibility and Screen Recording when a feature needs them. An ad hoc signature changes with every build, so macOS asks again after each update.

Linux:

1. Unpack: `tar xzf Flick-1.0.0-linux-x64.tar.gz` (or the `arm64` file).
2. Install: `cd flick-1.0.0 && sudo ./install.sh`. It copies files under `/usr/local` and downloads nothing. `sudo ./install.sh --uninstall` removes them.
3. Start Flick from your app launcher, or run `flick`.

The default hotkey is Ctrl+Alt+Space on X11. On Wayland, bind the command `flick --toggle` to a key in your desktop's keyboard settings. On GNOME, install the AppIndicator extension to see the tray icon.

## Quick start

1. Install Flick and start it. It lives in the system tray.
2. Press `Alt+Space`, type the start of an app's name and press Enter.
3. Type `/` and part of a file name, `=2.5 kg to lb`, or `>dark mode`.
4. Press `Alt+Shift+T` and drag over some text on the screen. It is now on your clipboard.
5. Press `Ctrl+,` in the bar for Settings: hotkeys, themes, and a switch for every feature.

More to try, and what to do when something does not work, is in the [quick start guide](docs/QUICK-START.md).

## Build from source

You need Windows with the WebView2 runtime, the Rust toolchain (stable, `x86_64-pc-windows-msvc`, MSVC Build Tools), Node.js and pnpm 10.

```
pnpm install
pnpm --filter desktop tauri dev
```

Other commands:

```
cargo check -p <crate>
cargo test -p <crate>
pnpm --filter desktop typecheck
pnpm --filter desktop test
pnpm --filter web dev
```

Installers are built by GitHub Actions. A test build: `gh workflow run release.yml -f label=test-build`, approve the signing jobs, then `gh release download test-build-<run number> --dir .` (a private draft).

## Quality gate

`pnpm check` is the one gate. It runs `check:js` (Biome, typecheck, tests), `check:rust` (rustfmt, clippy with warnings denied, tests, cargo deny, cargo audit) and `check:web` (site build and Playwright). CI runs the same scripts.

## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md). Be kind: [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md). Design decisions are in [docs/adr/](docs/adr/) and [DECISIONS.md](DECISIONS.md).

## Support

- **A bug, or something Flick should do:** [open an issue](https://github.com/akshit-bansal11/flick/issues/new/choose).
- **A question:** write to [support@flicksearch.app](mailto:support@flicksearch.app). The docs are at [flicksearch.app/docs](https://flicksearch.app/docs).
- **A security problem:** report it privately, as [SECURITY.md](SECURITY.md) says.

If Flick saves you time, a star helps other people find it. A bug report or telling someone about it helps as much.

## License

[MIT](LICENSE). Ported editor themes keep their own licences, listed in [THIRD-PARTY-THEMES.md](THIRD-PARTY-THEMES.md).

## Credits

Emoji names and keywords: [emojibase](https://github.com/milesj/emojibase), MIT. Symbol names and Alt-code tables: the [Unicode Character Database](https://www.unicode.org/ucd/), [Unicode License v3](https://www.unicode.org/license.txt). Licence texts: [crates/features/data/LICENSES.md](crates/features/data/LICENSES.md).
