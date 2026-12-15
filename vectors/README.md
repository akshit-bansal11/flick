# vectors

Shared test fixtures as plain text. The Rust crates are the reference: the Rust tests, the Swift tests of the Mac app (`apps/macos`) and the tests of the Linux app all read these files, so the three apps cannot drift apart without a test failing. A vector the Rust code fails is a bug in the vector or the crate, fixed first.

| File | What it pins |
| --- | --- |
| `hotkeys.txt` | `normalize` and `conflicts` of `launcher-core/src/hotkeys.rs`. |
| `modes.txt` | Which mode a typed prefix enters, longest prefix first (`?=` before `?`). |
| `data-hashes.txt` | SHA-256 of every data file copied into an app, so a stale copy fails. |
| `snippets.txt` | Snippet expansion (`E`, caret moves in UTF-16 units and in grapheme clusters) and the tolerant `snippets.toml` parse (`P`, `X`). Hand-written from the Rust unit tests of `features/src/snippets`. |
| `themes.txt` | Every bundled theme resolved to its roles and contrast ratios, and oklch strings to hex. Written by the Rust test `themes_vectors`; never edit it by hand. |
| `config/*.toml`, `config.txt` | Each `config/*.toml` is loaded the way `Config::load` loads it; `config.txt` lists what that gives (rows below). Also `validate_skip` cases. Written by the Rust test `config_vectors`; never edit `config.txt` by hand. |
| `frecency.txt` | The frecency numbers of `launcher-core/src/store.rs` and `features/src/frecency/mod.rs`: decay (`D`), squash (`S`), boost (`B`), tolerance 1e-6. Written by the Rust test `frecency_vectors`. |
| `store.txt` | Store behaviour: which rows the prune at open removes (`P`) and which item a typed prefix learned (`Q`). Written by the Rust test `store_vectors`. |
| `rank.txt` | Matcher and rank: `keyword_score` tiers (`K`), `one_edit` (`E`), match constraints (`N`, `B`, `W`, `T`) and exact rank order (`R`). Hand-written; the Rust test `rank_vectors` asserts it against nucleo, so a Swift matcher need only satisfy constraints, never nucleo scores. |
| `calc.txt`, `calc-reject.txt` | Calc: input to the row fend shows (`C`) and inputs that give no row (`R`). Written by the Rust test `calc_vectors` of `crates/features/tests/vectors.rs`. |
| `zones.txt` | Calc time zones (`features/src/math/zones.rs`, places from `crates/features/data/zones.tsv`): the computer's zone every row assumes (`LOCAL`), each row of a question at a fixed instant with its number, text and subtitle note (`Z`, one line per row), and questions that give no row (`ZR`). Written by the Rust test `zones_vectors`. |
| `rates.txt` | ECB rates parsed from `crates/features/tests/fixtures/eurofxref-daily.xml`, currency questions and their result rows, the age subtitle, `format_amount`, parse failures. Written by the Rust test `rates_vectors`. |
| `devutils.txt` | Developer utilities: `parse` of every command form, the rows of the clock- and random-free commands, UUID v4/v7 and ULID from fixed bytes and time, passwords from a fixed number source, unix time to date and back. Written by the Rust test `devutils_vectors`. |
| `nlparse.txt` | The offline phrase parser of ADR-005 (`decision/src/parser.rs`): `parse` against fixed days (`P`), `is_natural` (`N`), `may_auto_open` (`A`). Written by the Rust test `nlparse_vectors` of `crates/decision/tests/vectors.rs`. |
| `links.txt` | Typed links and paths (`features/src/links/mod.rs`): kind, normalised target and row verb (`L`), with an `os` column. The Rust classifier is the Windows one, so rows are `windows` or `any` (every platform agrees: links, and text that is neither); the Mac and Linux path rules are pinned by their apps' own tests. Written by the Rust test `links_vectors`. |
| `models.txt` | The model index and pick rule of `launcher-core/src/models.rs`: index records (`I`, after a clear `N`), what a role resolves to and whether the pick is pinned (`Q`), role names (`R`), index file parse (`J`). Hand-written; the Rust test `models_vectors` asserts it. |
| `snip.txt` | Snip 2: every `[features.snip]` default (`D`) and select (`L`), how a table is read (`O`), which hotkeys bind (`K`), prompts (`P`), Copy colour text (`C`), capture file names (`F`), folder rule (`U`, Windows spelling), value parsing (`A`, `E`, `S`). Hand-written; asserted by `crates/features/tests/snip_vectors.rs`, `crates/snip/tests/vectors.rs` and `apps/desktop/src/snip/colour.vectors.test.ts`. |
| `record.txt` | Recording: the audio timeline (`T`), `mix` (`X`) and the MP4 box scanner (`B`). Hand-written; asserted by `crates/snip/tests/vectors.rs`. |
| `catalog.txt` | The built-in model catalog (`providers/src/catalog.rs`, `catalog.json`): which entry an id matches (`L`) and the merge of API fields, entry and local default (`M`). Hand-written; the Rust test `catalog_vectors` asserts it. |

## Format

- One row per line. Blank lines and lines starting with `#` are ignored.
- Fields are separated by `|`. Spaces around a field are dropped.
- The first field is the row kind (`N`, `C`, `M`, `H`, `THEME`, `COLOUR`, `X`, `E`, `S`); each file's header comment says what the other fields are.
- `\n` inside a field is a newline.
- `{+}` inside a field is removed by every reader. Fake keys are written `AKIA{+}EXAMPLE` so the secret scanner never sees one literal.

## Regenerating the generated files

`themes.txt`, `config.txt`, `frecency.txt`, `store.txt` and `nlparse.txt` are written by Rust tests (`nlparse.txt` by the decision crate, which builds on Linux). Change the theme engine, a config file or the phrase parser, then run the workflow `macos.yml` by hand (`gh workflow run macos.yml`). Its `vectors` job runs the Rust tests in write mode and uploads the files as the artifact `vectors`; download them with `gh run download <run-id> -n vectors -D vectors` and commit them. Without the write mode the test fails when a file differs.

`calc.txt`, `calc-reject.txt`, `zones.txt`, `rates.txt`, `devutils.txt` and `links.txt` come from the features crate, which builds only on Windows: the same manual run's `vectors-features` job writes them on a Windows runner and uploads the artifact `vectors-features`; download it with `gh run download <run-id> -n vectors-features -D vectors` and commit the files. Change fend, the time zones or `zones.tsv`, the ECB parser, the developer utilities, the link classifier or an input list in `crates/features/tests/vectors.rs`, and regenerate them the same way.

## Config rows

`config.txt` rows: `C | file | key | value` (the key has this value; `default.toml` lists every key, the other files only what differs from it), `X | file | key` (the key is absent although the default config has it, as with `[features]` that names only some features), `E | file` (loading fails), `S | entries | ok:...` or `err:...` (`validate_skip`, entries separated by `;`). Keys are dotted paths. Values: strings in double quotes with no escaping, numbers and booleans plain, floats as Rust `{:?}` and Swift `String(Double)` print them, arrays as `[a, b]`, tables inside arrays as `{k = v}` with sorted keys. The input files hold no `|`, `"` or backslash-n.

## Readers

- Rust: `crates/launcher-core/tests/vectors.rs`, `crates/decision/tests/vectors.rs` and `crates/features/tests/vectors.rs`, through `CARGO_MANIFEST_DIR`.
- Swift: `apps/macos/Tests/FlickCoreTests/Vectors.swift`, found by walking up from the test file.
