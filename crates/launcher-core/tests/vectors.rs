//! The shared vectors under `vectors/`. The Rust crates are the reference: the Swift tests of the Mac app
//! and the tests of the Linux app read the same files, so the three apps cannot drift apart.

use std::collections::BTreeMap;
use std::fmt::Write;
use std::fs;
use std::path::PathBuf;

use launcher_core::config::{Config, validate_skip};
use launcher_core::hotkeys::{conflicts, normalize};
use launcher_core::matcher::{FuzzyMatcher, MatchIndex, keyword_score, one_edit};
use launcher_core::models::{ModelCaps, ModelIndex, ModelRecord, Role, resolve};
use launcher_core::ranking::{RankHook, rank};
use launcher_core::store::Store;
use launcher_core::theme::Registry;
use launcher_core::theme::color::{parse_colour, to_hex};
use launcher_core::types::{Item, ItemId, ItemKind};

fn vectors_dir() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../../vectors")
}

/// The rows of a vector file: comments and blank lines dropped, fields split on `|` and trimmed, `{+}`
/// removed and `\n` turned into a newline.
fn rows(name: &str) -> Vec<Vec<String>> {
    let text =
        fs::read_to_string(vectors_dir().join(name)).unwrap_or_else(|e| panic!("{name}: {e}"));
    text.lines()
        .map(str::trim)
        .filter(|l| !l.is_empty() && !l.starts_with('#'))
        .map(|l| {
            l.split('|')
                .map(|f| f.trim().replace("{+}", "").replace("\\n", "\n"))
                .collect()
        })
        .collect()
}

#[test]
fn hotkeys_vectors() {
    let rows = rows("hotkeys.txt");
    assert!(!rows.is_empty());
    for row in &rows {
        match row[0].as_str() {
            "N" => {
                let want = (row[2] != "-").then(|| row[2].clone());
                assert_eq!(normalize(&row[1]), want, "{row:?}");
            }
            "C" => {
                let pairs: Vec<(&str, &str)> = row[1]
                    .split(';')
                    .map(|b| b.trim().split_once('=').unwrap_or((b.trim(), "")))
                    .map(|(label, accel)| (label.trim(), accel.trim()))
                    .collect();
                let got: Vec<String> = conflicts(&pairs)
                    .iter()
                    .map(|(a, b, accel)| format!("{a}>{b}>{accel}"))
                    .collect();
                let got = if got.is_empty() {
                    "-".to_owned()
                } else {
                    got.join(" ; ")
                };
                assert_eq!(got, row[2], "{row:?}");
            }
            other => panic!("unknown hotkeys row kind {other}"),
        }
    }
}

#[test]
fn copied_data_is_byte_identical_to_its_source() {
    let rows = rows("data-hashes.txt");
    assert!(!rows.is_empty());
    let mac = vectors_dir().join("../apps/macos/Sources/FlickCore/Resources");
    for row in &rows {
        let (source, copy) = match row[0].as_str() {
            "H" => (
                vectors_dir()
                    .join("../crates/launcher-core/src/theme")
                    .join(&row[1]),
                mac.join(&row[1]),
            ),
            "F" => (vectors_dir().join("..").join(&row[1]), mac.join(&row[2])),
            other => panic!("unknown data-hashes row kind {other}"),
        };
        let (a, b) = (fs::read(&source).ok(), fs::read(&copy).ok());
        assert!(
            a.is_some() && a == b,
            "{} differs from its Mac copy",
            row[1]
        );
    }
}

/// Colour strings the vectors resolve: `-` stands for "not a colour".
const COLOURS: [&str; 13] = [
    "#fff",
    "#ABCDEF",
    "#abcd",
    "#12345g",
    "oklch(0.5 0.1 200)",
    "oklch(50% 0.1 200)",
    "oklch(0.195 0.006 75)",
    "oklch(1 0 0)",
    "oklch(0 0 0)",
    "oklch(0.7 0.4 30)",
    "oklch(1.5 0 0)",
    "oklch(0.5 0.1)",
    "rgb(1 2 3)",
];

fn themes_text() -> String {
    let registry = Registry::builtin().expect("bundled themes resolve");
    let mut out = String::from(
        "# Theme vectors, written by the Rust test themes_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # THEME | id | dark | bg | panel | surface | line | text | muted | accent | accent_text | on_accent | sel | ok | warn | err | ratios: text, muted, accent_text, on_accent, sel_text, muted_bg, muted_sel\n\
         # COLOUR | input | #rrggbb, or - when it is not a colour\n",
    );
    for theme in registry.list() {
        let (r, q) = (&theme.resolved.roles, &theme.resolved.ratios);
        writeln!(
            out,
            "THEME | {} | {} | {} | {} | {} | {} | {} | {} | {} | {} | {} | {} | {} | {} | {} | {:.3} | {:.3} | {:.3} | {:.3} | {:.3} | {:.3} | {:.3}",
            theme.seed.id,
            theme.resolved.dark,
            r.bg,
            r.panel,
            r.surface,
            r.line,
            r.text,
            r.muted,
            r.accent,
            r.accent_text,
            r.on_accent,
            r.sel,
            r.ok,
            r.warn,
            r.err,
            q.text,
            q.muted,
            q.accent_text,
            q.on_accent,
            q.sel_text,
            q.muted_bg,
            q.muted_sel,
        )
        .expect("write to a string");
    }
    for input in COLOURS {
        let hex = parse_colour(input).map_or_else(|| "-".to_owned(), to_hex);
        writeln!(out, "COLOUR | {input} | {hex}").expect("write to a string");
    }
    out
}

#[test]
fn themes_vectors() {
    let text = themes_text();
    let path = vectors_dir().join("themes.txt");
    if std::env::var_os("FLICK_WRITE_VECTORS").is_some() {
        fs::write(&path, &text).expect("write vectors/themes.txt");
        return;
    }
    // A missing file is the one case that passes: the file is born from this test (see vectors/README.md),
    // and the Swift test fails until it is committed.
    let Ok(stored) = fs::read_to_string(&path) else {
        eprintln!("vectors/themes.txt does not exist yet; run the vectors job of macos.yml");
        return;
    };
    assert!(
        stored.replace("\r\n", "\n") == text,
        "vectors/themes.txt is stale: regenerate it with the vectors job of macos.yml"
    );
}

/// One value of a config listing: `toml` syntax would need escaping, so strings are quoted raw. Vector inputs hold
/// no `"`, `|` or `\n`, which keeps the line format simple.
fn render(value: &toml::Value) -> String {
    match value {
        toml::Value::String(s) => format!("\"{s}\""),
        toml::Value::Integer(i) => i.to_string(),
        toml::Value::Float(f) => format!("{f:?}"),
        toml::Value::Boolean(b) => b.to_string(),
        toml::Value::Datetime(d) => d.to_string(),
        toml::Value::Array(items) => {
            let parts: Vec<String> = items.iter().map(render).collect();
            format!("[{}]", parts.join(", "))
        }
        toml::Value::Table(table) => {
            let parts: Vec<String> = table
                .iter()
                .map(|(k, v)| format!("{k} = {}", render(v)))
                .collect();
            format!("{{{}}}", parts.join(", "))
        }
    }
}

/// `a.b.c` to rendered value for every leaf; an empty table is a leaf.
fn flatten(path: &str, value: &toml::Value, out: &mut BTreeMap<String, String>) {
    match value {
        toml::Value::Table(table) if !table.is_empty() => {
            for (key, inner) in table {
                let next = if path.is_empty() {
                    key.clone()
                } else {
                    format!("{path}.{key}")
                };
                flatten(&next, inner, out);
            }
        }
        other => {
            out.insert(path.to_owned(), render(other));
        }
    }
}

fn listing(config: &Config) -> BTreeMap<String, String> {
    let value = toml::Value::try_from(config).expect("config serialises");
    let mut out = BTreeMap::new();
    flatten("", &value, &mut out);
    out
}

/// Skip lists the vectors run through `validate_skip`; `;` separates entries.
const SKIP_INPUTS: [&str; 22] = [
    "",
    "   ",
    "a?b",
    "C:foo",
    "*",
    "**",
    "a:b",
    r"..\x",
    r"C:\a\..\b",
    r"\?\C:\x",
    r"\server\share",
    r"\rooted",
    r"a\b",
    r"C:\*",
    r"D:\x*",
    " e: ;d:/Games/;Node_Modules;node_modules;target/*/deps;.*;*cache*",
    "node_modules;target/*/deps",
    "Good;good;GOOD",
    "a;b;..",
    "E:\\",
    "e:/x/y/",
    "x/*/y",
];

fn config_text() -> String {
    let mut out = String::from(
        "# Config vectors, written by the Rust test config_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # C | file | key | value : the key is set to this value (default.toml lists every key; the others list only what differs from it)\n\
         # X | file | key : the key is absent here, though the default config has it\n\
         # E | file : Config::load fails on the file\n\
         # S | entries separated by ; | ok:<normalised entries separated by ;> or err:<SkipError>\n",
    );
    let default = listing(&Config::default());
    let mut files: Vec<PathBuf> = fs::read_dir(vectors_dir().join("config"))
        .expect("vectors/config exists")
        .map(|e| e.expect("directory entry").path())
        .filter(|p| p.extension().is_some_and(|e| e == "toml"))
        .collect();
    files.sort();
    for path in files {
        let name = path.file_name().expect("file name").to_string_lossy();
        let Ok(config) = Config::load(&path) else {
            writeln!(out, "E | {name}").expect("write to a string");
            continue;
        };
        let got = listing(&config);
        let all = name == "default.toml";
        for (key, value) in &got {
            if all || default.get(key) != Some(value) {
                writeln!(out, "C | {name} | {key} | {value}").expect("write to a string");
            }
        }
        for key in default.keys().filter(|k| !got.contains_key(*k)) {
            writeln!(out, "X | {name} | {key}").expect("write to a string");
        }
    }
    for input in SKIP_INPUTS {
        let entries: Vec<String> = input.split(';').map(str::to_owned).collect();
        let outcome = match validate_skip(entries) {
            Ok(list) => format!("ok:{}", list.join(";")),
            Err(e) => format!("err:{e:?}"),
        };
        writeln!(out, "S | {input} | {outcome}").expect("write to a string");
    }
    out
}

#[test]
fn config_vectors() {
    let text = config_text();
    let path = vectors_dir().join("config.txt");
    if std::env::var_os("FLICK_WRITE_VECTORS").is_some() {
        fs::write(&path, &text).expect("write vectors/config.txt");
        return;
    }
    // Same rule as themes.txt: a missing file passes, and the Swift test fails until it is committed.
    let Ok(stored) = fs::read_to_string(&path) else {
        eprintln!("vectors/config.txt does not exist yet; run the vectors job of macos.yml");
        return;
    };
    assert!(
        stored.replace("\r\n", "\n") == text,
        "vectors/config.txt is stale: regenerate it with the vectors job of macos.yml"
    );
}

const DAY_MS: i64 = 86_400_000;

/// `FRECENCY_MAX`, `SOFT` and `PREFIX_BOOST` of `crates/features/src/frecency/mod.rs`, which keeps two of them
/// private; the squash and boost rows are computed from this copy of the documented formula. Move the test next to
/// that module to read the originals.
const FRECENCY_MAX: f32 = 0.6;
const FRECENCY_SOFT: f64 = 3.0;
const PREFIX_BOOST: f32 = 2.0;

fn now_ms() -> i64 {
    let since = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .expect("clock is after 1970");
    i64::try_from(since.as_millis()).expect("fits in i64")
}

/// `launches` launches at `last`, decayed to `now` with the given half-life, read back from the store: the
/// aggregate after one more launch at `now` is the decayed value plus one.
fn decayed_via_store(launches: u32, last: i64, now: i64, half_life_days: u32) -> f64 {
    let store = Store::open_in_memory().expect("in-memory store");
    store.set_half_life_days(half_life_days);
    for _ in 0..launches {
        store.record_launch("k", "app", None, last);
    }
    store.record_launch("k", "app", None, now);
    store.flush();
    let rows = store.load_frecency().expect("rows");
    store.shutdown();
    rows[0].score - 1.0
}

fn squash(s: f64) -> f32 {
    FRECENCY_MAX * (s / (s + FRECENCY_SOFT)) as f32
}

fn frecency_text() -> String {
    let mut out = String::from(
        "# Frecency vectors, written by the Rust test frecency_vectors (FLICK_WRITE_VECTORS=1); never edit by hand. Tolerance 1e-6.\n\
         # D | score as of last_ms | last_ms | now_ms | half-life, days | decayed score (read back from the store)\n\
         # S | decayed aggregate | squashed boost\n\
         # B | score as of last_ms, or - for an item never picked | last_ms | now_ms | half-life, days | typed prefix was learned for this item (1 or 0) | boost\n",
    );
    let last = 1_000_000_i64;
    let decays: [(u32, i64, u32); 11] = [
        (1, last, 7),
        (1, last + DAY_MS, 7),
        (1, last + 7 * DAY_MS, 7),
        (2, last + 14 * DAY_MS, 7),
        (5, last + 3 * DAY_MS + 1_234_567, 7),
        (1, last + 30 * DAY_MS, 14),
        (40, last + 90 * DAY_MS, 90),
        (3, last + 10 * DAY_MS, 1),
        (1, last + DAY_MS, 30),
        (5, last + 365 * DAY_MS, 7),
        (2, last - DAY_MS, 7),
    ];
    for (score, now, half) in decays {
        let decayed = decayed_via_store(score, last, now, half);
        writeln!(out, "D | {score} | {last} | {now} | {half} | {decayed:.9}")
            .expect("write to a string");
    }
    for s in [0.0_f64, 0.5, 1.0, 3.0, 6.0, 12.0, 100.0] {
        writeln!(out, "S | {s} | {:.6}", squash(s)).expect("write to a string");
    }
    let boosts: [(Option<u32>, i64, u32); 5] = [
        (None, last, 7),
        (Some(1), last, 7),
        (Some(1), last + 14 * DAY_MS, 7),
        (Some(5), last, 7),
        (Some(5), last + 30 * DAY_MS, 14),
    ];
    for (score, now, half) in boosts {
        for learned in [false, true] {
            let nudge = score.map_or(0.0, |n| squash(decayed_via_store(n, last, now, half)));
            let boost = nudge + if learned { PREFIX_BOOST } else { 0.0 };
            let shown = score.map_or_else(|| "-".to_owned(), |n| n.to_string());
            writeln!(
                out,
                "B | {shown} | {last} | {now} | {half} | {} | {boost:.6}",
                u8::from(learned)
            )
            .expect("write to a string");
        }
    }
    out
}

/// Whether a row of `launches` launches `age_days` old survives the prune at open.
fn survives_prune(age_days: i64, launches: u32) -> bool {
    let dir = tempfile::tempdir().expect("temp dir");
    let path = dir.path().join("store.db");
    let then = now_ms() - age_days * DAY_MS;
    let (store, _) = Store::open(&path).expect("open");
    for _ in 0..launches {
        store.record_launch("k", "app", None, then);
    }
    store.shutdown();
    let (store, _) = Store::open(&path).expect("reopen");
    let kept = !store.load_frecency().expect("rows").is_empty();
    store.shutdown();
    kept
}

/// The item chosen for `query` after `picks` (`prefix>item`, in order, one millisecond apart).
fn learned_choice(picks: &str, query: &str) -> String {
    let store = Store::open_in_memory().expect("in-memory store");
    for (i, pick) in picks.split(';').enumerate() {
        let (prefix, item) = pick.split_once('>').expect("prefix>item");
        let ts = i64::try_from(i).expect("small") + 1;
        store.record_launch(item, "app", Some(prefix), ts);
    }
    store.flush();
    let choice = store.prefix_choice(query).expect("query");
    store.shutdown();
    choice.unwrap_or_else(|| "-".to_owned())
}

fn store_text() -> String {
    let mut out = String::from(
        "# Store vectors, written by the Rust test store_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # P | age of the last launch, days | launches | kept or pruned when the store opens (older than 90 days and decayed below 0.05 goes)\n\
         # Q | picks as prefix>item;... in order | typed text | learned item, or - when none\n",
    );
    let ages: [(i64, u32); 7] = [
        (100, 1),
        (91, 1),
        (89, 1),
        (30, 1),
        (200, 5),
        (100, 2000),
        (91, 800),
    ];
    for (age, launches) in ages {
        let outcome = if survives_prune(age, launches) {
            "kept"
        } else {
            "pruned"
        };
        writeln!(out, "P | {age} | {launches} | {outcome}").expect("write to a string");
    }
    let picks: [(&str, &str); 6] = [
        ("a>x;a>y", "a"),
        ("a>x;a>y;a>x", "a"),
        ("Ab>x", "aB"),
        ("a>x", "b"),
        ("ab>x;a>y;ab>x", "a"),
        ("ab>x;a>y;ab>x", "AB"),
    ];
    for (sequence, query) in picks {
        let choice = learned_choice(sequence, query);
        writeln!(out, "Q | {sequence} | {query} | {choice}").expect("write to a string");
    }
    out
}

/// Writes `text` to `vectors/<name>` in write mode, else asserts the stored file equals it.
fn write_or_check(name: &str, text: &str) {
    let path = vectors_dir().join(name);
    if std::env::var_os("FLICK_WRITE_VECTORS").is_some() {
        fs::write(&path, text).unwrap_or_else(|e| panic!("write vectors/{name}: {e}"));
        return;
    }
    // Same rule as themes.txt: a missing file passes, and the Swift test fails until it is committed.
    let Ok(stored) = fs::read_to_string(&path) else {
        eprintln!("vectors/{name} does not exist yet; run the vectors job of macos.yml");
        return;
    };
    assert!(
        stored.replace("\r\n", "\n") == text,
        "vectors/{name} is stale: regenerate it with the vectors job of macos.yml"
    );
}

#[test]
fn frecency_vectors() {
    write_or_check("frecency.txt", &frecency_text());
}

#[test]
fn store_vectors() {
    write_or_check("store.txt", &store_text());
}

fn matches_of(query: &str, haystacks: &[&str]) -> Vec<usize> {
    let idx = MatchIndex::new(haystacks);
    FuzzyMatcher::new()
        .top_k(query, &idx, haystacks.len())
        .into_iter()
        .map(|hit| hit.idx)
        .collect()
}

struct VectorBoost(Vec<(String, f32)>);

impl RankHook for VectorBoost {
    fn boost(&self, _query: &str, item_id: &str) -> f32 {
        self.0
            .iter()
            .find(|(id, _)| id == item_id)
            .map_or(0.0, |(_, boost)| *boost)
    }
}

fn vector_item(spec: &str) -> Item {
    let mut parts = spec.splitn(3, ':');
    let id = parts.next().expect("id");
    let title = parts.next().expect("title");
    let score: f32 = parts
        .next()
        .expect("score")
        .parse()
        .expect("score is a number");
    Item {
        id: ItemId(id.into()),
        kind: ItemKind::App,
        title: title.into(),
        subtitle: String::new(),
        icon: None,
        score,
        source: "apps".into(),
        actions: vec![],
        payload: serde_json::Value::Null,
    }
}

/// vectors/rank.txt is hand-written: every row is asserted against nucleo and the Rust ranking here.
#[test]
fn rank_vectors() {
    let rows = rows("rank.txt");
    assert!(!rows.is_empty());
    for row in rows {
        let text = row.join(" | ");
        match row[0].as_str() {
            "K" => {
                let want = (row[3] != "-").then(|| row[3].parse::<f32>().expect("number"));
                assert_eq!(keyword_score(&row[1], &row[2]), want, "{text}");
            }
            "E" => assert_eq!(one_edit(&row[1], &row[2]), row[3] == "true", "{text}"),
            "N" => assert!(matches_of(&row[1], &[&row[2]]).is_empty(), "{text}"),
            "B" => {
                let idx = MatchIndex::new(&[row[2].as_str(), row[3].as_str()]);
                let hits = FuzzyMatcher::new().top_k(&row[1], &idx, 2);
                assert_eq!(hits.len(), 2, "{text}");
                assert_eq!(hits[0].idx, 0, "{text}");
                assert!(hits[0].score > hits[1].score, "{text}");
            }
            "W" => {
                let names: Vec<&str> = row[2].split(';').collect();
                let hits = matches_of(&row[1], &names);
                assert_eq!(names[hits[0]], row[3], "{text}");
            }
            "T" => {
                let names: Vec<&str> = row[2].split(';').collect();
                let mut got: Vec<&str> = matches_of(&row[1], &names)
                    .into_iter()
                    .map(|i| names[i])
                    .collect();
                got.sort_unstable();
                let mut want: Vec<&str> = row[3].split(';').collect();
                want.sort_unstable();
                assert_eq!(got, want, "{text}");
            }
            "R" => {
                let mut items: Vec<Item> = row[1].split(';').map(vector_item).collect();
                let boosts = if row[2] == "-" {
                    Vec::new()
                } else {
                    row[2]
                        .split(';')
                        .map(|pair| {
                            let (id, boost) = pair.split_once('=').expect("id=boost");
                            (id.to_owned(), boost.parse().expect("boost is a number"))
                        })
                        .collect()
                };
                let hook = VectorBoost(boosts);
                rank(&mut items, "q", &[&hook]);
                let ids: Vec<&str> = items.iter().map(|i| i.id.0.as_str()).collect();
                assert_eq!(ids.join(","), row[3], "{text}");
            }
            other => panic!("vectors/rank.txt: unknown row kind {other} in `{text}`"),
        }
    }
}

/// A vector field for text that may hold a fake key: newlines become `\n`, and `{+}` is put inside
/// every long run of key characters so the secret scanner never sees one literal key. Readers
/// drop `{+}` again. Panics on text the row format cannot carry.
fn key_field(text: &str) -> String {
    assert!(
        !text.contains('|') && !text.contains("\\n") && !text.contains("{+}"),
        "vector text holds a reserved sequence: {text:?}"
    );
    assert!(
        !text.contains('\r') && text.trim() == text,
        "vector text must have no CR and no outer space: {text:?}"
    );
    let mut out = String::with_capacity(text.len() * 2);
    let mut run = 0;
    for c in text.chars() {
        if c.is_ascii_alphanumeric() || c == '_' || c == '-' {
            run += 1;
            if run > 1 && run % 6 == 1 {
                out.push_str("{+}");
            }
        } else {
            run = 0;
        }
        out.push(c);
    }
    out.replace('\n', "\\n")
}

/// Texts `looks_secret` is pinned on: one of each kind (also after separators), and harmless text.
fn secret_cases() -> Vec<String> {
    let mut cases: Vec<String> = [
        concat!("sk-a", "nt-api03-abcdefghijkl"),
        concat!("key sk-p", "roj-abcdefghijklmnopqrstuvwx"),
        concat!("sk-a", "bcdefghijklmnopqrstuvwx"),
        concat!("ghp_", "abcdefghijklmnopqrstuvwxyz0123"),
        concat!("gith", "ub_pat_abcdefghijklmnopqrstuv"),
        concat!("AKIA", "ABCDEFGHIJKLMNOP"),
        concat!("xoxb", "-1234567890-abcdef"),
        concat!("AIza", "SyA1234567890abcdefghijklmnopqrstuvw"),
        "Authorization: Bearer abcdefghijklmnop1234",
        "bearer abcdefghijklmnop1234",
        "Authorization: bEaReR abcdefghijklmnop1234",
        concat!("eyJh", "bGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.c2lnbmF0dXJl"),
        concat!("-----BEGIN RSA PRIV", "ATE KEY-----"),
        concat!(
            "-----BEGIN PRIV",
            "ATE KEY-----\nMIIB\n-----END PRIV",
            "ATE KEY-----"
        ),
        "aB3xK9mQ2vL7nP4wR8tY6uI1oE5zC0dF",
        concat!("key=sk-p", "roj-abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMN"),
        concat!(
            r#""api_"#,
            r#"key": "aB3xK9mQ"#,
            r#"2vL7nP4wR8tY6uI1oE5zC0dF","#
        ),
        concat!("=sk-a", "nt-api03-abcdefghijkl"),
        concat!("\"ghp_", "abcdefghijklmnopqrstuvwxyz0123"),
        concat!(": \"xoxb", "-1234567890-abcdef"),
        concat!("AKIA", "ABCDEFGHIJKLMNOPQ"),
        concat!("xAKIA", "ABCDEFGHIJKLMNOP"),
        concat!("risk-a", "ssessment-template-final.docx"),
        "the quick brown fox jumps over the lazy dog, twice",
        r"C:\Users\someone\Documents\report-final-version-2.docx",
        "/home/user/projects/launcher/src/main.rs",
        "https://example.com/some/path?q=hello",
        "thisisalongwordwithoutanydigitsatallokay",
        "da39a3ee5e6b4b0d3255bfef95601890afd80709",
        "aB3xK9mQ2vL7nP4wR8tY6uI1oE5zC0d",
        "Bearer short",
        "The quick brown fox.\nJumps over the lazy dog.",
    ]
    .into_iter()
    .map(str::to_owned)
    .collect();
    cases.push(format!("here: sk-{}", "aB3xK9mQ".repeat(5)));
    cases
}

fn secrets_text() -> String {
    let mut out = String::from(
        "# Secret detection vectors, written by the Rust test secrets_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # Pins launcher-core detect.rs looks_secret, which Explain this (features explain.rs analyze) and Quick capture block on.\n\
         # S | text | kind (Anthropic, OpenAi, GitHub, Aws, Slack, Google, Bearer, Jwt, PrivateKey, Generic), or - when the text passes\n",
    );
    for text in secret_cases() {
        let kind = launcher_core::detect::looks_secret(&text)
            .map_or_else(|| "-".to_owned(), |k| format!("{k:?}"));
        writeln!(out, "S | {} | {kind}", key_field(&text)).expect("write to a string");
    }
    out
}

#[test]
fn secrets_vectors() {
    write_or_check("secrets.txt", &secrets_text());
}

/// Log lines the redactor is pinned on, with the literal secrets registered first.
fn redact_cases() -> Vec<(Vec<&'static str>, String)> {
    let none = Vec::new;
    vec![
        (none(), "plain log line with nothing secret".to_owned()),
        (
            none(),
            concat!("calling with key=sk-p", "roj-abcdefghijklmnopqrstuvwx now").to_owned(),
        ),
        (
            none(),
            concat!("anthropic sk-a", "nt-api03-abcdefghijklmnopqrstuvwxyz done").to_owned(),
        ),
        (
            none(),
            "header Authorization: Bearer abcdefghijklmnop1234 sent".to_owned(),
        ),
        (
            none(),
            concat!(
                "two keys ghp_",
                "abcdefghijklmnopqrstuvwxyz0123 and AKIA",
                "ABCDEFGHIJKLMNOP"
            )
            .to_owned(),
        ),
        (
            none(),
            concat!(
                "tok",
                "en eyJh",
                "bGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.c2lnbmF0dXJl end"
            )
            .to_owned(),
        ),
        (
            none(),
            concat!(
                "before -----BEGIN RSA PRIV",
                "ATE KEY-----\nMIIBOgIBAAJBAK\n-----END RSA PRIV",
                "ATE KEY----- after"
            )
            .to_owned(),
        ),
        (
            none(),
            concat!(
                "cut -----BEGIN PRIV",
                "ATE KEY-----\nMIIBOgIBAAJBAK\nno end line"
            )
            .to_owned(),
        ),
        (
            none(),
            "é ü sk-p".to_owned() + concat!("roj-abcdefghijklmnopqrstuvwx", " ö"),
        ),
        (
            vec!["my-stored-value-1234"],
            "posting to https://hooks.example.com/my-stored-value-1234/x".to_owned(),
        ),
        (
            vec!["my-stored-value-1234"],
            "my-stored-value-1234 twice my-stored-value-1234".to_owned(),
        ),
        (vec!["abc"], "short literal abc stays".to_owned()),
        (
            vec!["aaaaaaaa", "bbbbbbbb"],
            "joined xaaaaaaaabbbbbbbby here".to_owned(),
        ),
        (
            vec!["stored-secret-9"],
            concat!(
                "both stored-secret-9 and sk-p",
                "roj-abcdefghijklmnopqrstuvwx"
            )
            .to_owned(),
        ),
        (
            none(),
            "harmless da39a3ee5e6b4b0d3255bfef95601890afd80709 sha".to_owned(),
        ),
    ]
}

fn redact_text() -> String {
    let mut out = String::from(
        "# Redaction vectors, written by the Rust test redact_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # Pins launcher-core redact.rs: key patterns and registered literal secrets (8 or more bytes) become [REDACTED].\n\
         # R | literals registered first, separated by ` ; `, or - for none | log line | redacted line\n",
    );
    for (literals, line) in redact_cases() {
        let redactor = launcher_core::redact::Redactor::new();
        for literal in &literals {
            redactor.register(literal.as_bytes());
        }
        let shown = if literals.is_empty() {
            "-".to_owned()
        } else {
            literals
                .iter()
                .map(|l| key_field(l))
                .collect::<Vec<_>>()
                .join(" ; ")
        };
        writeln!(
            out,
            "R | {shown} | {} | {}",
            key_field(&line),
            key_field(&redactor.redact(&line))
        )
        .expect("write to a string");
    }
    out
}

#[test]
fn redact_vectors() {
    write_or_check("redact.txt", &redact_text());
}

/// A price field of models.txt: a number, or `-` for unknown.
fn price(field: &str) -> Option<f64> {
    (field != "-").then(|| field.parse().expect("price is a number"))
}

/// vectors/models.txt is hand-written: every row is asserted against `models.rs` here.
#[test]
fn models_vectors() {
    let mut index = ModelIndex::default();
    let rows = rows("models.txt");
    assert!(!rows.is_empty());
    for row in rows {
        let text = row.join(" | ");
        match row[0].as_str() {
            "N" => index = ModelIndex::default(),
            "I" => {
                let caps = ModelCaps {
                    efforts: if row[7] == "-" {
                        Vec::new()
                    } else {
                        row[7].split(';').map(str::to_owned).collect()
                    },
                    image: row[3] == "true",
                    video: row[4] == "true",
                    price_in: price(&row[5]),
                    price_out: price(&row[6]),
                };
                let mut records = index.providers.get(&row[1]).cloned().unwrap_or_default();
                records.push(ModelRecord {
                    id: row[2].clone(),
                    caps,
                });
                index.replace(&row[1], records, "t");
            }
            "Q" => {
                let enabled: Vec<&str> = if row[1] == "-" {
                    Vec::new()
                } else {
                    row[1].split(';').collect()
                };
                let role = Role::parse(&row[2]).expect("a role name");
                let pick = (row[3] != "-").then_some(row[3].as_str());
                let got = resolve(&index, &enabled, role, pick).map_or_else(
                    || "none".to_owned(),
                    |r| {
                        let how = if r.auto { "auto" } else { "pinned" };
                        format!("{}/{}/{how}", r.provider, r.model)
                    },
                );
                assert_eq!(got, row[4], "{text}");
            }
            "R" => {
                let got = Role::parse(&row[1]).map_or("-", Role::as_str);
                assert_eq!(got, row[2], "{text}");
            }
            "J" => {
                let want: usize = row[2].parse().expect("a count");
                assert_eq!(
                    ModelIndex::from_json(&row[1]).providers.len(),
                    want,
                    "{text}"
                );
            }
            other => panic!("vectors/models.txt: unknown row kind {other} in `{text}`"),
        }
    }
}
