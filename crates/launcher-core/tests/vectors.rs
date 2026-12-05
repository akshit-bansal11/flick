//! The shared vectors under `vectors/`. The Rust crates are the reference: the Swift tests of the Mac app
//! and the tests of the Linux app read the same files, so the three apps cannot drift apart.

use std::collections::BTreeMap;
use std::fmt::Write;
use std::fs;
use std::path::PathBuf;

use launcher_core::config::{Config, validate_skip};
use launcher_core::hotkeys::{conflicts, normalize};
use launcher_core::theme::Registry;
use launcher_core::theme::color::{parse_colour, to_hex};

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
    for row in &rows {
        assert_eq!(row[0], "H", "{row:?}");
        let source = vectors_dir()
            .join("../crates/launcher-core/src/theme")
            .join(&row[1]);
        let copy = vectors_dir()
            .join("../apps/macos/Sources/FlickCore/Resources")
            .join(&row[1]);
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
