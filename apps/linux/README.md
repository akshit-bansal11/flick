# Flick for Linux

The native Linux app: C# on .NET 10 with Avalonia 12 for the window and tray. It is built like Edgepad's Linux app and holds the same logic as the Windows app (Rust) and the Mac app (Swift), kept equal by the shared fixtures in `vectors/`.

**Untested on real desktops.** Nobody has run this app on a Linux machine. CI builds it and runs the unit tests on Ubuntu (x64 and arm64); it cannot show a window. Expect rough edges until someone runs it.

## What works in this milestone

- The bar window with Flick's look: 820 px wide, input row, mode tabs, foot, Dark Modern and Light Modern by default (Flick Dusk, Flick Day and the rest selectable) from the shared theme seeds, IBM Plex Mono. It follows the desktop's light or dark preference (the freedesktop portal).
- Global hotkey **Ctrl+Alt+Space** on X11. The default is not configurable yet: the config, store and matcher libraries are in, but the shell does not read them until a later milestone.
- `flick --toggle` shows or hides the bar of the running copy. On Wayland no app can grab a global key, so bind this command to a key in your desktop's keyboard settings.
- A tray icon (Open, Start at login, Quit). Stock GNOME needs the AppIndicator extension to show it.
- One copy per user: a second `flick` wakes the first.

## Snip

| Function | Default key | Needs |
| --- | --- | --- |
| Copy text | Alt+Shift+T | `tesseract` |
| Screenshot | Alt+Shift+S | `xclip` (X11) or `wl-copy` (Wayland) to put the image on the clipboard; the file is saved without them |
| Copy colour | Alt+Shift+C | nothing |
| Record | Alt+Shift+R | `ffmpeg` (X11) or GStreamer `gst-launch-1.0` and `gst-inspect-1.0` (Wayland); `pactl` for system sound |
| Text to AI | none | `tesseract` and a provider; off by default |
| Screenshot to AI | Alt+Shift+A | a provider with a model that reads images; off by default |
| Recording to AI | none | what Record needs, and a provider with a model that reads video; off by default |

The same Record key, Esc (X11) or Stop recording in the tray menu stops a recording. Recording to AI sends the file only when you stop it that way; switching it off or a recording error only saves the file. A function whose tool is missing says what to install in Settings > Snip.

What is not available where:

| | X11 | Wayland |
| --- | --- | --- |
| Global Snip keys | yes | no app can grab a key: bind `flick --snip <fn>` (`text`, `shot`, `colour`, `record`, `ai_text`, `ai_shot`, `ai_video`) in the desktop's keyboard settings |
| Window area | yes (a recording keeps the window's starting rectangle) | no window list, so rectangle and screen only |
| Screenshot | direct | through the screenshot portal, which may ask each time |
| Record | `ffmpeg` | the screen-cast portal: you pick the screen or window in its dialog |
| Esc stops a recording | yes | no (no global key); use the Record key binding or the tray |

Optional tools, from the distribution: `tesseract` (with the language data you read), `ffmpeg`, GStreamer (`gst-launch-1.0`, `gst-inspect-1.0` and the PipeWire plugin), `xclip` or `wl-copy`, `pactl`. None is bundled.

The capture folder is asked at first run, not by `install.sh`: the installer runs as root and never writes a user's files. Empty means `$XDG_PICTURES_DIR/Flick`; change it in Settings > Snip.

None of Snip has been run on a real Linux desktop yet. CI builds it and runs the unit tests only.

## Layout

```
Flick.Linux.slnx
src/Flick.Core/    no UI, no D-Bus; hotkeys, tokens, theme engine, config.toml, store, matcher (ports of crates/launcher-core)
src/Flick.Linux/   Avalonia shell, X11, D-Bus, tray
tests/             Flick.Core.Tests, Flick.Linux.Tests (xunit v3)
packaging/         pack.sh, install.sh, flick.desktop, notices.sh
```

Every type in `Flick.Core` is `internal`, shared with the tests through `InternalsVisibleTo`. Files live under `$XDG_CONFIG_HOME/flick`, `$XDG_DATA_HOME/flick`, `$XDG_STATE_HOME/flick` (the log) and `$XDG_CACHE_HOME/flick`; the single-instance socket is in `$XDG_RUNTIME_DIR`.

## Build and test

CI only (`.github/workflows/linux.yml`): `dotnet format --verify-no-changes`, `dotnet build -warnaserror`, `dotnet test`, then single-file publishes for `linux-x64` and `linux-arm64` and the archives. The SDK is pinned in `global.json`. `packages.lock.json` per project is made by the workflow's `lockfiles` job (download its artifact, commit the files).

## Credits

Avalonia (MIT), Tmds.DBus.Protocol (MIT), Tomlyn (BSD-2-Clause, config.toml), Microsoft.Data.Sqlite (MIT) with the SQLite it bundles through SQLitePCLRaw (Apache-2.0; SQLite itself is public domain), xunit v3 (Apache-2.0), IBM Plex Sans and Mono (SIL OFL 1.1, text in `src/Flick.Linux/Fonts/OFL.txt`). The release archive carries every package's licence in `licenses/`.
