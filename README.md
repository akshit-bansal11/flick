<div align="center">

# Flick

**Flick to anything.**

Apps, files, answers and the text on your screen, one keystroke away.

[![CI](https://img.shields.io/github/actions/workflow/status/akshit-bansal11/flick/ci.yml?branch=main&label=CI)](https://github.com/akshit-bansal11/flick/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/akshit-bansal11/flick)](https://github.com/akshit-bansal11/flick/releases/latest)
[![License: MIT](https://img.shields.io/github/license/akshit-bansal11/flick)](LICENSE)

</div>

Flick is a free, open-source, keyboard-first launcher for Windows. One bar opens apps and files, runs commands, calculates, switches windows, pastes snippets, clipboard history and emojis, translates and asks a model. Snip reads text, colours and images from your screen.

Flick is a wrapper. It ships no models, no API keys, no account and no default provider. Nothing AI-related is on until you turn it on, and you pick every provider. There is no telemetry.

Flick 1.0.0 is a remake. It replaces the earlier 1.0.0 and includes Snip, which was the separate app Snipslate. See the [changelog](CHANGELOG.md).

## The bar

Press `Alt+Space`. Type. A prefix typed first in the empty bar narrows the search.

| Prefix | Mode | What it does |
| --- | --- | --- |
| `/` | Open | Installed apps, programs on your drives, recent files, files and folders. Plain-language file requests work too. |
| `>` | Commands | System commands, Windows Settings pages and dark mode, web shortcuts, media, ports and processes, quick capture, Snip. |
| `=` | Calc | Math, units, currency and time zones, plus developer utilities: IDs, passwords, encoding, hashes, timestamps and JSON. |
| `?` | Ask | Streams an answer from the provider and model you pick. |
| `?=` | Translate | Translates the text you type, with the provider you pick. |
| `@` | Windows | Lists open windows. Enter switches to one, `Ctrl+W` closes it. |
| `;` | Snippets | Pastes text you saved, with `{date}`, `{time}`, `{clipboard}` and `{cursor}`. |
| `<` | Clipboard | Pastes something you copied earlier. Off by default and kept on your PC. |
| `:` | Emoji | Finds emojis, symbols and Alt-code characters by name and pastes them. |

`Ctrl+1` to `Ctrl+9` jump between the modes. Text with no prefix searches apps, programs and the features that answer plain search. The full key list is in the [user guide](docs/USER-GUIDE.md).

The tools: a window switcher, developer utilities, snippets, clipboard history, emojis and symbols, recent files in Open, Windows Settings pages with a dark mode toggle, and translate typed text. Each one is a module you can turn off in Settings, Prefixes, and an off module runs nothing. See [docs/features](docs/features/).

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

- an installer, `Flick_1.0.0_x64-setup.exe`
- a portable build, `Flick_1.0.0_x64-portable.exe`
- `SHA256SUMS.txt`, its signature `SHA256SUMS.txt.sig`, and build provenance

The installer is not code-signed, so Windows SmartScreen may warn on first run. Check the file first, then choose More info, then Run anyway.

Verify a download:

1. Hash the file in PowerShell: `Get-FileHash .\Flick_1.0.0_x64-setup.exe -Algorithm SHA256`
2. Compare the hash with the line for that file in `SHA256SUMS.txt`. They must match.
3. Check where it was built: `gh attestation verify .\Flick_1.0.0_x64-setup.exe --repo akshit-bansal11/flick`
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

## Support

Website and docs: [flicksearch.app](https://flicksearch.app). Questions and bug reports: [support@flicksearch.app](mailto:support@flicksearch.app) or a [GitHub issue](https://github.com/akshit-bansal11/flick/issues). Report security problems privately, as [SECURITY.md](SECURITY.md) says.

## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md). Be kind: [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md). Design decisions are in [docs/adr/](docs/adr/) and [DECISIONS.md](DECISIONS.md).

## Credits

Emoji names and keywords: [emojibase](https://github.com/milesj/emojibase), MIT. Symbol names and Alt-code tables: the [Unicode Character Database](https://www.unicode.org/ucd/), [Unicode License v3](https://www.unicode.org/license.txt). Licence texts: [crates/features/data/LICENSES.md](crates/features/data/LICENSES.md).

## License

[MIT](LICENSE). Ported editor themes keep their own licences, listed in [THIRD-PARTY-THEMES.md](THIRD-PARTY-THEMES.md).
