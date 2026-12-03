# ADR-022: chrono and chrono-tz advisory ignores

Status: Accepted (owner decision, 2026-12-03).

## Context

`cargo audit` and `cargo deny` report two "unmaintained" notices, not vulnerabilities:

- RUSTSEC-2026-0543: `chrono` is unmaintained.
- RUSTSEC-2026-0555: `chrono-tz` is unmaintained.

Neither has a safe upgrade. `chrono` also arrives through Tauri, by way of `serde_with`, so removing it from Flick's own code would not clear the notice. `chrono-tz` is used for Calc time zones only.

## Decision

Both advisories are ignored in `deny.toml`, each with a reason. Any vulnerability advisory, in these crates or any other, still fails CI.

## Alternatives

- Replace `chrono-tz` in Calc. Rejected for now: it does not clear the `chrono` notice, and it adds risk to time-zone conversion.
- Do not ignore them. Rejected: the gate would stay red for something nobody can fix.

## Consequences

- Revisit when a maintained replacement or a safe upgrade appears, or if either crate gets a vulnerability advisory. The ignore for that advisory would not apply to a new id.
