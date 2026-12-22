# ADR-020: CI/CD and one quality gate

Status: Accepted (2026-12-03).

## Context

Checks were a list of commands in CONTRIBUTING.md and a CI file that did not match it. Releases needed manual steps. Nothing heavy runs on the maintainer's laptop, so CI is where every check runs.

## Decision

- **One gate.** `pnpm check` runs `check:js` (Biome, typecheck, Vitest), `check:rust` (rustfmt, clippy with `-D warnings`, tests, cargo deny, cargo audit) and `check:web` (site build, Playwright). CI runs exactly these scripts.
- **CI.** `ci.yml` splits jobs by path, runs every job on a change to `ci.yml` or a manual run, and ends in a `ci-ok` job that branch protection can require. A gitleaks scan runs on every push. `cargo check -p snip` also runs on Ubuntu and macOS.
- **Other workflows.** `lock.yml` regenerates lock files on manifest pushes. `site.yml` builds and tests the site and deploys it to Vercel on main when its secrets are set. `bench.yml` and `perf.yml` run benches on GitHub, never locally. `icons.yml` regenerates icons. The `claude-*.yml` review workflows were removed on 2026-12-10 (see DECISIONS.md).
- **Release.** `release.yml` runs on a `v*` tag. It builds the NSIS installer and a portable exe, writes `SHA256SUMS.txt`, signs it with minisign using the updater key, attests build provenance, prepares winget manifests (kept as a workflow artifact, not a release asset), and publishes the release. The body is a download table above the matching CHANGELOG section. The build holds no key: two signing jobs in the `release` environment wait for the owner's approval (amended 2026-12-04, see DECISIONS.md).
- **Version.** `scripts/release.ps1 <version>` refuses to run without a `## [<version>]` section in CHANGELOG.md, on a dirty tree, off `main`, or with an existing tag. It builds nothing. Amended 2026-12-10: `main` takes changes only through pull requests, so the script opens a release pull request, and `release.ps1 <version> -Tag` tags the merged commit (see DECISIONS.md).
- **Commits.** Conventional Commits. The changelog is hand-written Keep a Changelog. git-cliff is retired.
- **Site.** Screenshots on the site will be real renders: `site.yml` is to build the desktop front end in demo mode and drive it with Playwright. This step is not written yet (a TODO in `site.yml`). Captions will say so. No mock-ups.

## Alternatives

- Keep git-cliff and the custom prefixes. Rejected: Conventional Commits are understood by every tool and contributor, and a hand-written changelog reads better for users.
- Run builds locally. Rejected: the maintainer's laptop cannot take the load.

## Consequences

- A release needs the repo secrets for signing, which are not set yet (see STATE.md).
- Installers are unsigned for Windows code signing. The minisign signature, SHA-256 sums and attestation are the proof of origin.
