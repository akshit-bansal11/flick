# State

Snapshot. Rewritten in place at the end of each task.

- **Version:** 1.0.0, the remake. Branch `remake`. Not tagged. The owner still has to delete the earlier v1.0.0 release and tag before this one can be tagged.
- **Date:** 2026-12-03.
- **Stack:** Tauri 2 shell, Rust crates for logic (`launcher-core`, `features`, `providers`, `snip`, `index-apps`, `index-files`, `win`, `decision`), React 19 and TypeScript UI in `apps/desktop`, Next.js site in `apps/web`, shared CSS tokens in `packages/tokens`.

## What works (by CI and tests)

- Bar with four prefixes (`/`, `>`, `=`, `?`), plain-text search, features and settings as before the remake.
- Snip: capture, overlay, keyboard and mouse selection, Copy text, Translate, Ask about this snip, Pick colour, Copy image, Save PNG, Settings page, hotkey clash check.
- Providers with image parts and a vision fallback.
- Flick Dusk and Flick Day themes in OKLCH, shared tokens, and the bar redesign.
- Snipslate migration (read-only, never deletes).
- Site with landing page, Snip docs, download and verify steps, SEO files, Playwright and axe tests.
- CI: `ci.yml` with path-split jobs and `ci-ok`, gitleaks, `cargo check -p snip` on Ubuntu and macOS. `release.yml`, `lock.yml`, `bench.yml`, `perf.yml`, `icons.yml`, `site.yml` and the `claude-*.yml` workflows exist.
- Docs: README, CHANGELOG (1.0.0), CONTRIBUTING, SECURITY, CODE_OF_CONDUCT, USER-GUIDE, DATA-AND-PERMISSIONS, ADR-016 to ADR-022, DECISIONS.

## Dark or not done

- Site screenshots: `site.yml` has a TODO for the CI render step. `apps/web/public/shots/` is empty, so the site shows none.
- Release secrets (`TAURI_SIGNING_PRIVATE_KEY`, `TAURI_SIGNING_PRIVATE_KEY_PASSWORD`) are not confirmed set, so no signed release can be built yet.
- Vercel deploy needs `VERCEL_TOKEN`, `VERCEL_ORG_ID` and `VERCEL_PROJECT_ID`. Without them `site.yml` skips the deploy. The site's public URL is UNKNOWN — needs confirmation.
- winget: the package is not submitted. The README says "once the package is accepted".
- macOS and Linux builds are not shipped. Snip's macOS OCR code compiles behind `cfg` and is not tested on a Mac.
- UNVERIFIED on a device (CI cannot check): overlay on a real monitor, DPI 150%, OCR language packs, clipboard, the first-run migration on a machine with Snipslate, hotkey clashes with other apps.
- M9 (deep review of keys, migration, screen pixels, clipboard) is not done.
- `KICKOFF.md` and `docs/spec/*` still describe git-cliff and the old commit prefixes. Not updated in M8.

## Next steps

1. Owner: delete the old v1.0.0 release and tag.
2. Owner: set the release secrets and the Vercel secrets.
3. Write the `site.yml` screenshot step and fill `apps/web/public/shots/`.
4. Run the device checks above and record the results.
5. M9 review, fixes, then `pwsh -File scripts/release.ps1 1.0.0` once HEAD is green in CI.
