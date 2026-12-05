# vectors

Shared test fixtures as plain text. The Rust crates are the reference: the Rust tests, the Swift tests of the Mac app (`apps/macos`) and the tests of the Linux app all read these files, so the three apps cannot drift apart without a test failing. A vector the Rust code fails is a bug in the vector or the crate, fixed first.

| File | What it pins |
| --- | --- |
| `hotkeys.txt` | `normalize` and `conflicts` of `launcher-core/src/hotkeys.rs`. |
| `modes.txt` | Which mode a typed prefix enters, longest prefix first (`?=` before `?`). |
| `data-hashes.txt` | SHA-256 of every data file copied into an app, so a stale copy fails. |
| `themes.txt` | Every bundled theme resolved to its roles and contrast ratios, and oklch strings to hex. Written by the Rust test `themes_vectors`; never edit it by hand. |

## Format

- One row per line. Blank lines and lines starting with `#` are ignored.
- Fields are separated by `|`. Spaces around a field are dropped.
- The first field is the row kind (`N`, `C`, `M`, `H`, `THEME`, `COLOUR`); each file's header comment says what the other fields are.
- `\n` inside a field is a newline.
- `{+}` inside a field is removed by every reader. Fake keys are written `AKIA{+}EXAMPLE` so the secret scanner never sees one literal.

## Regenerating `themes.txt`

Change the theme engine, then run the workflow `macos.yml` by hand (`gh workflow run macos.yml`). Its `vectors` job runs the Rust test in write mode and uploads the file as the artifact `vectors`; download it with `gh run download <run-id> -n vectors` and commit it. Without the write mode the test fails when the file differs.

## Readers

- Rust: `crates/launcher-core/tests/vectors.rs`, through `CARGO_MANIFEST_DIR`.
- Swift: `apps/macos/Tests/FlickCoreTests/Vectors.swift`, found by walking up from the test file.
