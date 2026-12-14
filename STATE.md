# State

Snapshot. Rewritten in place at the end of each task.

- **Version:** 1.0.0 in the manifests. `CHANGELOG.md` has a `## [1.0.0] - 2026-12-06` section and an `## [Unreleased]` section with later changes. The recreated repo has no releases and no tags yet.
- **Date:** 2026-12-14.
- **Repo:** https://github.com/akshit-bansal11/flick, public. Recreated on 2026-12-11 from one commit (`3a2768a`) with no older history. Only `main` exists. Rulesets: "Protect main" (pull request with squash only, required check `ci-ok`, no deletion, no force push) and "Protect release tags".
- **Apps:** Windows in `apps/desktop` (Tauri 2 shell, Rust crates in `crates/`, React 19 and TypeScript UI). Mac in `apps/macos` (Swift). Linux in `apps/linux` (.NET and Avalonia). Site in `apps/web` (Next.js). Shared CSS tokens in `packages/tokens`.

## What works (by CI and tests)

- Windows: the bar with its prefixes, plain-text search, Snip, the eight tools (ADR-023), Settings, themes with Dark Modern and Light Modern as defaults, Calc time zones.
- Mac and Linux: the same features, with their own workflows (`macos.yml`, `linux.yml`). `ci-ok` does not wait for them.
- End-to-end tests of the real app on all three systems (`e2e.yml`, `e2e-linux.yml`, `e2e-macos.yml`), run by hand.
- CI: `ci.yml` with path-split jobs and `ci-ok`. Other workflows: `release.yml`, `lock.yml`, `site.yml`, `bench.yml`, `perf.yml`, `icons.yml`, `gen-data.yml`. CodeQL default setup. Dependabot version updates.
- Dependencies current as of 2026-12-14. All 16 Dependabot pull requests are merged, including Biome 2.6.10 (Markdown and YAML handling off in `biome.json`), sysinfo 0.40.5 and install-action 2.90.19.
- The site deploys from `site.yml` to Vercel at https://flicksearch.app. The deploy passed on `412c910`.

## Dark or not done

- No release in the recreated repo. A release signs in the `release` environment (owner approval). Signing key id AAEEE474ED4DACAD, rotated 2026-12-10.
- Nine CodeQL alerts are open: seven cleartext-logging alerts in test code, plus `crates/features/src/media/spotify.rs:364` and `apps/macos/Sources/FlickCore/Features/Capture/CaptureNet.swift:132`. All were reviewed on 2026-12-14 as false positives. They are not dismissed yet; that waits on the owner.
- Dependabot security updates fail on `glib` (pulled in by Tauri's GTK on Linux). The advisory lists no fixed version.
- winget: not submitted.
- UNVERIFIED on a device (CI cannot check): the overlay on a real monitor, DPI 150%, OCR language packs, the clipboard, hotkey clashes with other apps.
- `KICKOFF.md` and `docs/spec/*` still describe git-cliff and the old commit prefixes.

## Next steps

1. Owner: decide whether to dismiss the nine CodeQL alerts.
2. Owner: install a test build and try it by hand (`gh workflow run release.yml -f label=<name>`, then approve the two `release` jobs).
3. Release: `pwsh -File scripts/release.ps1 <version>` opens the release pull request; after it merges, `pwsh -File scripts/release.ps1 <version> -Tag`.
