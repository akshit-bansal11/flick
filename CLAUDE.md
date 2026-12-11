# Project rules

**Session start:** if .agent/HANDOFF.md exists, read it first and resume from its Next section (KICKOFF.md section 10). Keep it current after every commit. Decide for yourself; do not ask questions or wait for approval (KICKOFF.md section 9).

## Notion project log (owner rule, 2026-10-27)

The Notion page Claude Second Brain › Projects › Flick (https://app.notion.com/p/401c6445b19f81a3a192fc3db6328813) is the project's memory across sessions. Its child pages "Handbook: how Flick sessions are run" and "Flick 1.0 redesign" hold the execution method and the design record.

- At session start, read the Flick page and the Handbook before working.
- Copy the session's content onto the page actively, while working, not only at the end: add a dated Chat log entry at the top of `## Chat log` early in the session and extend it after each milestone or commit batch. Record the owner's asks (in their words), what was built and why (commit hashes), what was verified (CI runs), problems and their fixes, decisions and rejected alternatives, owner steps, and open questions.
- Keep the snapshot sections (Project facts, Current state, Open threads, Next actions) and the `Last touched` and `Next action` properties current; superseded snapshots move under a dated "superseded" heading instead of being deleted.
- When the method, rules or release procedure change, update the Handbook page; when design, themes or the plan change, update the design-record page.
- Never write secret values (keys, tokens, passwords) to Notion. Private methods and agent notes go to Notion, not the public repo.

Free, open-source, keyboard-first Windows launcher: four prefixes in one bar (Open, Commands, Calc, Ask) and Snip (screen text, translate, ask, colour). Tauri 2 shell, Rust crates for all logic, React 19 + TypeScript UI, Next.js site in apps/web, shared CSS tokens in packages/tokens. One public repo, akshit-bansal11/flick, holds the full source. KICKOFF.md is the spec; docs/adr/ holds the locked decisions; DECISIONS.md is the append-only log.

## FOSS-first

- Flick is a wrapper: no bundled models or keys, nothing AI-related on by default. The user picks every provider and engine. No feature may require a paid account.
- Every feature is a module behind the Feature trait with a toggle. Off means stopped: no tasks, watchers, timers or network clients left running.

## Commands

- Desktop dev: `pnpm --filter desktop tauri dev`
- Rust: `cargo check -p <crate>`, `cargo test -p <crate>`, `cargo clippy --all-targets -- -D warnings`, `cargo fmt --check`
- Benches, on GitHub only: `gh workflow run bench.yml`, then `gh run download <run-id> -n bench` (never run them locally)
- UI: `pnpm --filter desktop typecheck`, `pnpm --filter desktop test`, `pnpm lint`
- Web: `pnpm --filter web dev`, `pnpm --filter web build`
- Quality gate: `pnpm check` (check:js, check:rust, check:web). CI runs exactly these scripts; do not run them locally on the laptop.
- Release: `pwsh -File scripts/release.ps1 <version>` opens a release pull request; after it is merged, `pwsh -File scripts/release.ps1 <version> -Tag` tags main (both need HEAD pushed and green in CI; builds nothing locally)
- Test installer, built on GitHub: `gh workflow run release.yml -f label=test-build`, approve the two `release` environment jobs, then `gh release download test-build-<run number> --dir .` (a private draft). Never build installers locally.

## Rust

- Libraries use `thiserror` error enums. `anyhow` only in apps/desktop/src-tauri.
- No `unwrap()` or `expect()` outside tests. Errors carry context.
- `unsafe` only in crates/index-apps, crates/win and crates/snip, each block with a `// SAFETY:` comment stating the invariant.
- No blocking calls inside async code; use `spawn_blocking` for COM, disk scans and SQLite.
- Public items have doc comments. Clippy is clean with `-D warnings`.
- The brand name lives only in crates/launcher-core/src/brand.rs.

## TypeScript and UI

- Strict mode, no `any`, Biome formatting and lint clean, `tsc --noEmit` clean.
- One file, one purpose. Feature folders (launcher/, settings/, query/), not type folders.
- Colors, radius, row height and fonts only through the tokens in tokens.css. No literal colors in components.
- No business logic in components. Keyboard state is a pure reducer with tests.
- The brand name lives only in src/brand.ts.

## Performance budgets

Hotkey to visible p95 <= 50 ms. Command match <= 2 ms for 2,000 apps. Each feature's query() <= 0.5 ms. Find match p95 <= 25 ms over 300k paths. Launch call <= 30 ms. Idle RAM <= 120 MB. A change that breaks a budget is a bug.

## Privacy and security

- Secrets follow ADR-011 in KICKOFF.md: Windows Credential Manager only, write-only from the UI (no command returns a secret), SecretString in memory, bound to one HTTPS host, redacted from logs and panics. Never in config, SQLite, fixtures or snapshots.
- The WebView makes no network calls; Rust does. Keep the CSP and Tauri capabilities minimal. Model output is untrusted and can never trigger an action.
- Decision engines (Laya, Kev, Jev, the LLM picker) receive file names and parent folders only, never file contents, never keys.
- Explain this shows the captured text before sending and blocks text that looks like a secret.
- No telemetry. No network calls on the keystroke path.

## Git

- Commits follow Conventional Commits (feat, fix, ci, build, docs, chore, refactor, test), format `type(scope): summary`.
- One commit per task card. Only the controller commits. Never force-push.
- `main` is protected (ruleset "Protect main", since 2026-12-10): changes land only through a pull request, squash-merged when `ci-ok` passes. Work on a branch, `gh pr create`, wait for `ci-ok`, `gh pr merge --squash`.
- CHANGELOG.md is written by hand in Keep a Changelog format. Add each user-visible change under `## [Unreleased]`. `scripts/release.ps1` needs a `## [version]` section.

## Agents working in this repo

- Edit only the files your task card owns. Need a change elsewhere: stop and report it under NEEDS.
- Run only fast checks for your own package. Heavy builds belong to the tester, one at a time.
- Before using an external API, fetch its current docs instead of relying on memory.
