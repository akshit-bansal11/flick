# Flick for Mac

The Mac app: Swift and AppKit, built as a Swift package with no Xcode project and one third-party package (TOMLDecoder, below); SQLite is the system library. It is a port of Flick's behaviour, not of its code: the Rust crates are the reference, and the plain-text fixtures in [`vectors/`](../../vectors/README.md) are what keep the Windows, Mac and Linux apps equal. The plan is [`.agent/PLAN-macos.md`](../../.agent/PLAN-macos.md).

**Nobody has run this app on a Mac yet.** There is no Mac to test on; the checks below run on a GitHub runner with no display. Report what you see.

| Path | What is in it |
| --- | --- |
| `Sources/FlickCore/` | The logic, with no AppKit: brand, design tokens, hotkey parsing, the mode table, the theme engine (a port of `crates/launcher-core/src/theme`), the TOML reader and writer, `config.toml` (same keys and defaults as Windows, unknown keys kept). Reaches the OS only through protocols, so it is unit-tested with fakes. |
| `Sources/Flick/` | The AppKit shell: `main.swift`, `AppDelegate` (menu bar item, hidden launcher bar, hotkey), `Bar/` (custom-drawn views), `Hotkey/` (Carbon), `Platform/` (fonts, login item, gallery). |
| `Tests/FlickCoreTests/` | XCTest suites, including the shared vectors. |
| `bundle.sh` | Builds `Flick.app` (universal, ad hoc signed) and `Flick-mac.zip`. |

## Checks

CI (`.github/workflows/macos.yml`) runs, from this folder:

```
swift format lint --strict -r Sources Tests Package.swift
swift build -Xswiftc -warnings-as-errors
swift test
```

When the format step fails, the job uploads `macos-format.patch`: apply it with `git apply`.

`bash bundle.sh 1.0.0 out` builds the app. `swift run Flick --gallery out` draws the bar and the tray menu in the default themes, Dark Modern and Light Modern, to PNG files (named `dusk` and `day`).

## What the build does and does not give you

- **Not tested on a real Mac:** nobody has run this app on macOS yet; CI checks formatting, build and unit tests on a headless runner.
- Ad hoc signed, not notarised: the first launch needs Gatekeeper told to open it (right-click, Open). macOS 13 or later.
- Screen Recording is needed for Snip (screenshots, Copy text, Copy colour, recording) and Microphone is asked only when a recording sound option uses it. An ad hoc signature is a new identity on every build, so macOS asks for permissions (Accessibility, Screen Recording, Microphone) again after an update.
- While recording, macOS shows its own recording indicator and it cannot be hidden.
- The launcher hotkey is Option+Space. It is registered with Carbon `RegisterEventHotKey`, which needs no permission.
- In Ask, Next model defaults to **Cmd+T** (effort is Shift+Tab, previous mode tab is Ctrl+Shift+Tab; rebindable in Settings > Models).
- **Formats:** screenshots offer only the formats among `png`, `jpg`, `webp` and `bmp` that ImageIO reports it can write (`CGImageDestinationCopyTypeIdentifiers()`); an unavailable saved value falls back to `png`. Recording writes fragmented MP4 (`mp4`, H.264 + AAC) and offers `mp4-hevc` only when `AVAssetWriter` reports HEVC support; `wmv` and WebM are not offered, and Recording to AI always records `mp4`.
- **Capture folder:** because the app ships as a zip rather than an installer, the capture folder is asked at first run (defaults to `~/Pictures/Flick`) and can be changed in Settings > Snip.

## Credits

Config parsing: [TOMLDecoder](https://github.com/dduan/TOMLDecoder) 0.4.5 by Daniel Duan, MIT licence. SQLite is the system library of macOS.

Fonts: IBM Plex Sans and IBM Plex Mono, SIL Open Font License 1.1, from the official [IBM/plex](https://github.com/IBM/plex) repository. The licence text is `Sources/Flick/Resources/fonts/OFL.txt`.
