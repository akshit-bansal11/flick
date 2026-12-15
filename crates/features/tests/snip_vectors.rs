//! `vectors/snip.txt` rows that belong to the features crate: option defaults (`D`), select options (`L`),
//! how a table is read (`O`), which hotkeys bind (`K`), prompts (`P`) and the area names (`A area`). The file is
//! hand-written; the rows of `crates/snip/tests/vectors.rs` and the colour rows of
//! `apps/desktop/src/snip/colour.vectors.test.ts` are skipped here.

use std::fs;
use std::path::PathBuf;

use features::Feature;
use features::schema::FieldKind;
use features::snip::{Area, Snip, SnipFn, SnipOptions, render_prompt};

/// The rows of `vectors/snip.txt`: comments and blank lines dropped, fields split on `|` and trimmed, `{+}`
/// removed and `\n` turned into a newline.
fn rows() -> Vec<Vec<String>> {
    let path = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../../vectors/snip.txt");
    let text = fs::read_to_string(&path).unwrap_or_else(|e| panic!("snip.txt: {e}"));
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

/// `-` is an empty value in this file.
fn shown(s: &str) -> String {
    if s.is_empty() {
        "-".to_owned()
    } else {
        s.to_owned()
    }
}

fn area_name(a: Area) -> String {
    serde_json::to_value(a)
        .expect("area serialises")
        .as_str()
        .expect("area is a string")
        .to_owned()
}

/// The value of option `key`, as `snip.txt` writes it.
fn option(o: &SnipOptions, key: &str) -> String {
    let flag = |b: bool| b.to_string();
    match key {
        "text_enabled" => flag(o.text_enabled),
        "text_hotkey" => shown(&o.text_hotkey),
        "shot_enabled" => flag(o.shot_enabled),
        "shot_hotkey" => shown(&o.shot_hotkey),
        "shot_area" => area_name(o.shot_area),
        "shot_format" => o.shot_format.clone(),
        "shot_quality" => o.shot_quality.to_string(),
        "colour_enabled" => flag(o.colour_enabled),
        "colour_hotkey" => shown(&o.colour_hotkey),
        "colour_format" => o.colour_format.clone(),
        "record_enabled" => flag(o.record_enabled),
        "record_hotkey" => shown(&o.record_hotkey),
        "record_area" => area_name(o.record_area),
        "record_sound" => o.record_sound.clone(),
        "record_format" => o.record_format.clone(),
        "ai_text_enabled" => flag(o.ai_text_enabled),
        "ai_text_hotkey" => shown(&o.ai_text_hotkey),
        "ai_text_prompt" => shown(&o.ai_text_prompt),
        "ai_shot_enabled" => flag(o.ai_shot_enabled),
        "ai_shot_hotkey" => shown(&o.ai_shot_hotkey),
        "ai_shot_prompt" => shown(&o.ai_shot_prompt),
        "ai_shot_area" => area_name(o.ai_shot_area),
        "ai_video_enabled" => flag(o.ai_video_enabled),
        "ai_video_hotkey" => shown(&o.ai_video_hotkey),
        "ai_video_prompt" => shown(&o.ai_video_prompt),
        "ai_video_area" => area_name(o.ai_video_area),
        "folder" => shown(&o.folder),
        "target_language" => o.target_language.clone(),
        other => panic!("vectors/snip.txt: unknown option {other}"),
    }
}

fn function(id: &str) -> SnipFn {
    [
        SnipFn::Text,
        SnipFn::Shot,
        SnipFn::Colour,
        SnipFn::Record,
        SnipFn::AiText,
        SnipFn::AiShot,
        SnipFn::AiVideo,
    ]
    .into_iter()
    .find(|f| f.id() == id)
    .unwrap_or_else(|| panic!("vectors/snip.txt: unknown function {id}"))
}

fn table(text: &str) -> SnipOptions {
    let wrapped: toml::Table = format!("t = {text}").parse().expect("an inline table");
    let inner = wrapped
        .get("t")
        .and_then(toml::Value::as_table)
        .expect("a table");
    SnipOptions::from_table(inner)
}

#[test]
fn snip_vectors() {
    let schema = Snip.settings_schema().fields;
    let mut default_keys = Vec::new();
    let all = rows();
    assert!(!all.is_empty());
    for row in all {
        let text = row.join(" | ");
        match row[0].as_str() {
            "D" => {
                assert_eq!(option(&SnipOptions::default(), &row[1]), row[2], "{text}");
                let field = schema
                    .iter()
                    .find(|f| f.key == row[1])
                    .unwrap_or_else(|| panic!("{text}: not in the Settings schema"));
                let default = match &field.default {
                    serde_json::Value::String(s) => shown(s),
                    other => other.to_string(),
                };
                assert_eq!(default, row[2], "{text}: schema default");
                default_keys.push(row[1].clone());
            }
            "L" => {
                let field = schema
                    .iter()
                    .find(|f| f.key == row[1])
                    .unwrap_or_else(|| panic!("{text}: not in the Settings schema"));
                let FieldKind::Select { options } = &field.kind else {
                    panic!("{text}: not a select");
                };
                assert_eq!(options.join(";"), row[2], "{text}");
            }
            "O" => assert_eq!(option(&table(&row[1]), &row[2]), row[3], "{text}"),
            "K" => {
                let bound: Vec<String> = table(&row[1])
                    .hotkeys()
                    .iter()
                    .map(|(f, h)| format!("{}={h}", f.id()))
                    .collect();
                let got = if bound.is_empty() {
                    "-".to_owned()
                } else {
                    bound.join(";")
                };
                assert_eq!(got, row[2], "{text}");
            }
            "P" => {
                let prompt = if row[2] == "-" { "" } else { &row[2] };
                let got = render_prompt(function(&row[1]), prompt, &row[3]);
                assert_eq!(shown(&got), row[4], "{text}");
            }
            "A" if row[1] == "area" => {
                assert_eq!(Area::parse(&row[2]).is_some(), row[3] == "ok", "{text}");
            }
            // Rows of crates/snip/tests/vectors.rs and of the colour test.
            "A" | "C" | "E" | "F" | "S" | "U" => {}
            other => panic!("vectors/snip.txt: unknown row kind {other} in `{text}`"),
        }
    }
    let schema_keys: Vec<&str> = schema.iter().map(|f| f.key.as_str()).collect();
    assert_eq!(
        default_keys, schema_keys,
        "D rows list every schema key, in order"
    );
}
