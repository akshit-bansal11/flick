# State

Snapshot. Rewritten in place at the end of each task.

- **Version:** 1.0.0, published on 2026-12-17 from `bebdf15`: https://github.com/akshit-bansal11/flick/releases/tag/v1.0.0. `CHANGELOG.md` has an empty `## [Unreleased]`.
- **Date:** 2026-12-17.
- **Repo:** https://github.com/akshit-bansal11/flick, public. Recreated on 2026-12-11 from one commit (`3a2768a`) with no older history. Only `main` exists. Rulesets: "Protect main" (pull request with squash only, required check `ci-ok`, no deletion, no force push) and "Protect release tags".
- **Apps:** Windows in `apps/desktop` (Tauri 2 shell, Rust crates in `crates/`, React 19 and TypeScript UI). Mac in `apps/macos` (Swift). Linux in `apps/linux` (.NET and Avalonia). Site in `apps/web` (Next.js). Shared CSS tokens in `packages/tokens`.

## What works (by CI and tests)

- Windows: the bar with its prefixes, plain-text search, the eight tools (ADR-023), Settings, themes with Dark Modern and Light Modern as defaults, Calc time zones.
- Windows, Snip 2 (milestones M1 to M10 merged): Copy text, Screenshot, Copy colour and Record, each with a switch and hotkey; crash-safe recording; capture folder set in the installer; the AI functions (Screenshot to AI, Text to AI, Recording to AI), off by default; model detection, catalog and per-role pickers on the Models page; rebindable Ask keys; Gemini and Groq presets. Mac and Linux do not have Snip 2 yet.
- Mac and Linux: the same features, with their own workflows (`macos.yml`, `linux.yml`). `ci.yml` calls them when their files change, and `ci-ok` waits for them.
- End-to-end tests of the real app on all three systems (`e2e.yml`, `e2e-linux.yml`, `e2e-macos.yml`), run by hand.
- CI: `ci.yml` with path-split jobs and `ci-ok`. Other workflows: `release.yml`, `lock.yml`, `site.yml`, `bench.yml`, `perf.yml`, `icons.yml`, `gen-data.yml`. CodeQL default setup. Dependabot version updates.
- Dependencies current as of 2026-12-14. All 16 Dependabot pull requests are merged, including Biome 2.6.10 (Markdown and YAML handling off in `biome.json`), sysinfo 0.40.5 and install-action 2.90.19.
- The site deploys from `site.yml` to Vercel at https://flicksearch.app. The home page carries the demo film (`apps/web/public/media`), and /docs renders the quick start, user guide, data page, every feature page and every ADR from the repo's Markdown.
- The launch film is `assets/video`, rendered by `video.yml`. The social image is `assets/social/social-preview.png`, with a copy at `apps/web/src/app/opengraph-image.png`.

## Dark or not done

- A release signs in the `release` environment (owner approval). Signing key id AAEEE474ED4DACAD, rotated 2026-12-10.
- CodeQL: 0 open alerts. On 2026-12-14 the owner dismissed nine false positives: seven in test code ("used in tests"), plus `crates/features/src/media/spotify.rs:364` and `apps/macos/Sources/FlickCore/Features/Capture/CaptureNet.swift:132` ("false positive").
- Dependabot security updates fail on `glib` (pulled in by Tauri's GTK on Linux). The advisory lists no fixed version.
- winget: not submitted.
- UNVERIFIED on a device (CI cannot check): the overlay on a real monitor, DPI 150%, OCR language packs, the clipboard, hotkey clashes with other apps, recording with the real Media Foundation encoders (HEVC, WMV, sound), the installer page.
- `KICKOFF.md` and `docs/spec/*` still describe git-cliff and the old commit prefixes.

## Next steps

1. Fix the small Windows bugs the owner found while testing (not listed yet).
2. Run the Mac and Linux apps on real machines.
3. Submit the winget manifests (`winget-manifests.zip` in the release).
4. Dependabot #54 (`windows` 0.101) waits for Tauri's WebView2 crate to move to the same version.
5. Never tag without the owner.
