# ADR-016: One public repository

Status: Accepted (2026-12-03). Supersedes the two-repo publishing split in ADR-008.

## Context

Flick was developed in a private repo, `flick-root`, and published to the public `flick` repo by `scripts/publish.ps1`, which copied a subset of files. CLAUDE.md, KICKOFF.md and `docs/spec` stayed private. Snipslate lived in a third repo. Keeping the split meant a publish step that could drift, docs that the public could not read, and two histories.

The old private history also contains fake test keys. GitHub push protection rejects pushes that contain strings shaped like real provider keys, even when they are fake.

## Decision

- One public repo, `akshit-bansal11/flick`, holds the full source. `flick-root` is archived by the owner.
- The `remake` branch is cut from a fresh base commit. The old history is not published, because it contains the fake test keys that tripped push protection. No force-push is used.
- `scripts/publish.ps1` and the private-path split are deleted. CLAUDE.md, KICKOFF.md and `docs/spec` are public.
- Only `.env*`, `.agent/` and local Claude state stay out of the repo, through `.gitignore`.
- CI runs a gitleaks secret scan on every push.

## Alternatives

- Keep the private repo and the publish script. Rejected: it keeps a copy step that can drift and hides the project's rules from contributors.
- Rewrite the old history to remove the fake keys. Rejected: it needs a force-push and a long audit, and the history has little value to readers.
- Make the old repo public as it is. Rejected: push protection blocks it.

## Consequences

- Contributors read the same rules the maintainer's agents read.
- The old history is not available publicly. The fresh base commit starts at the earlier 1.0.0 state.
- A leaked secret is now a public leak. The gitleaks scan and `.gitignore` rules are the guard, and they run on every push.
