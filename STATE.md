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
- CI: `ci.yml` with path-split jobs and `ci-ok`, gitleaks, `cargo check -p snip` on Ubuntu and macOS. `release.yml`, `lock.yml`, `bench.yml`, `perf.yml`, `icons.yml` and `site.yml` exist. No Claude workflows (removed 2026-12-10).
- Docs: README, CHANGELOG (1.0.0), CONTRIBUTING, SECURITY, CODE_OF_CONDUCT, USER-GUIDE, DATA-AND-PERMISSIONS, ADR-016 to ADR-022, DECISIONS.

## Dark or not done

- The release signs in the `release` environment (owner approval), like Edgepad. The repo-level copy of `TAURI_SIGNING_PRIVATE_KEY` is removed once a release has signed from the environment.
- The site deploys from `site.yml` to Vercel, at https://flicksearch.app (owner bought the domain 2026-12-06; the Vercel project URL is https://flick-nine-sepia.vercel.app). Support email: support@flicksearch.app.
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
