# vectors

Shared test fixtures as plain text. The Rust crates are the reference: the Rust tests, the Swift tests of the Mac app (`apps/macos`) and the tests of the Linux app all read these files, so the three apps cannot drift apart without a test failing. A vector the Rust code fails is a bug in the vector or the crate, fixed first.

| File | What it pins |
| --- | --- |
| `hotkeys.txt` | `normalize` and `conflicts` of `launcher-core/src/hotkeys.rs`. |
| `modes.txt` | Which mode a typed prefix enters, longest prefix first (`?=` before `?`). |
| `data-hashes.txt` | SHA-256 of every data file copied into an app, so a stale copy fails. |
| `themes.txt` | Every bundled theme resolved to its roles and contrast ratios, and oklch strings to hex. Written by the Rust test `themes_vectors`; never edit it by hand. |
| `config/*.toml`, `config.txt` | Each `config/*.toml` is loaded the way `Config::load` loads it; `config.txt` lists what that gives (rows below). Also `validate_skip` cases. Written by the Rust test `config_vectors`; never edit `config.txt` by hand. |
| `frecency.txt` | The frecency numbers of `launcher-core/src/store.rs` and `features/src/frecency/mod.rs`: decay (`D`), squash (`S`), boost (`B`), tolerance 1e-6. Written by the Rust test `frecency_vectors`. |
| `store.txt` | Store behaviour: which rows the prune at open removes (`P`) and which item a typed prefix learned (`Q`). Written by the Rust test `store_vectors`. |
| `rank.txt` | Matcher and rank: `keyword_score` tiers (`K`), `one_edit` (`E`), match constraints (`N`, `B`, `W`, `T`) and exact rank order (`R`). Hand-written; the Rust test `rank_vectors` asserts it against nucleo, so a Swift matcher need only satisfy constraints, never nucleo scores. |

## Format

- One row per line. Blank lines and lines starting with `#` are ignored.
- Fields are separated by `|`. Spaces around a field are dropped.
- The first field is the row kind (`N`, `C`, `M`, `H`, `THEME`, `COLOUR`, `X`, `E`, `S`); each file's header comment says what the other fields are.
- `\n` inside a field is a newline.
- `{+}` inside a field is removed by every reader. Fake keys are written `AKIA{+}EXAMPLE` so the secret scanner never sees one literal.

## Regenerating the generated files

`themes.txt`, `config.txt`, `frecency.txt` and `store.txt` are written by Rust tests. Change the theme engine or a config file, then run the workflow `macos.yml` by hand (`gh workflow run macos.yml`). Its `vectors` job runs the Rust tests in write mode and uploads the files as the artifact `vectors`; download them with `gh run download <run-id> -n vectors -D vectors` and commit them. Without the write mode the test fails when a file differs.

## Config rows

`config.txt` rows: `C | file | key | value` (the key has this value; `default.toml` lists every key, the other files only what differs from it), `X | file | key` (the key is absent although the default config has it, as with `[features]` that names only some features), `E | file` (loading fails), `S | entries | ok:...` or `err:...` (`validate_skip`, entries separated by `;`). Keys are dotted paths. Values: strings in double quotes with no escaping, numbers and booleans plain, floats as Rust `{:?}` and Swift `String(Double)` print them, arrays as `[a, b]`, tables inside arrays as `{k = v}` with sorted keys. The input files hold no `|`, `"` or backslash-n.

## Readers

- Rust: `crates/launcher-core/tests/vectors.rs`, through `CARGO_MANIFEST_DIR`.
- Swift: `apps/macos/Tests/FlickCoreTests/Vectors.swift`, found by walking up from the test file.
