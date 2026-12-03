# ADR-017: Snip architecture

Status: Accepted (2026-12-03).

## Context

Snipslate was a separate egui tray app for Windows, macOS and Linux. It captured the screen after showing its own overlay, used `arboard` for the clipboard, its own hotkey parser, and its own HTTP client. Flick already has a Tauri shell, a clipboard plugin, a global-shortcut plugin and a provider stack. Screen pixels are sensitive: a WebView that receives them can leak them through any script it runs.

## Decision

- **Crate.** `crates/snip` holds capture (xcap), imaging (crop, resize, PNG with `image`), OCR, selection geometry, a protected-video check, and the translate prompt and reply parser. `unsafe` is allowed there under the existing rule, with a `// SAFETY:` comment on every block.
- **Feature.** `features::snip` implements the `Feature` trait. Off means no hotkeys registered and no buffers held. The shell, `apps/desktop/src-tauri/src/snip.rs`, owns the hotkeys, the overlay window and the clipboard.
- **Capture before the overlay.** The hotkey captures the monitor under the cursor in Rust, keeps the pixels in Rust, then shows a transparent overlay window. The overlay draws a scrim over the live desktop and sends back a rectangle. Cropping, OCR, colour reads and sending happen in Rust. The WebView never receives screen pixels. The loupe command returns 81 hex colours (a 9 by 9 grid), not an image.
- **OCR.** Windows uses the OCR built into Windows. macOS Vision is wired behind `cfg(target_os = "macos")` and is not shipped in 1.0.0.
- **Clipboard.** The existing clipboard plugin, with the retry loop moved into the shell's copy path. Snipslate's Linux clipboard holder process is dropped.
- **Hotkeys.** The existing global-shortcut plugin. A pure `launcher_core::hotkeys::conflicts()` checks every binding against the others, and Settings refuses to save a clash.
- **Window.** The `snip` window has its own capability file with snip commands only.
- **Session.** One capture at a time. A new capture drops the stored one.

## Alternatives

- Capture inside the overlay WebView with `getDisplayMedia`. Rejected: the pixels would live in the WebView, and the user would get a permission prompt each time.
- Send the cropped image to the WebView as a data URL. Rejected: same exposure, and the WebView does not need it.
- Keep Snipslate's egui overlay as a second process. Rejected: two UI stacks, two hotkey systems, two clipboard paths.

## Consequences

- The release is Windows-only. The crate compiles for macOS and Linux in CI (`cargo check -p snip`), but those builds are not shipped.
- Device checks that CI cannot make (overlay on a real monitor, DPI 150%, OCR language packs, clipboard) are listed as unverified in STATE.md.
