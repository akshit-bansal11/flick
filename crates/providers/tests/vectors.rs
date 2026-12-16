//! The shared vectors of this crate under `vectors/`: `sse.txt`, `wire.txt` and `presets.txt`, written by these tests with
//! `FLICK_WRITE_VECTORS=1` and checked otherwise; `catalog.txt` is hand-written and only checked.
//! The Linux and Mac apps read the same files, so their provider clients cannot drift from these.

use std::fmt::Write;
use std::fs;
use std::path::PathBuf;

use launcher_core::models::ModelCaps;
use providers::catalog;
use providers::presets::PRESETS;
use providers::sse::{SseEvent, SseParser};
use providers::{
    Message, ModelInfo, PngImage, ProviderConfig, Request, Role, VideoClip, Wire, parse_effort,
};
use url::Url;

fn vectors_dir() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../../vectors")
}

/// Writes `text` to `vectors/<name>` in write mode, else asserts the stored file equals it.
fn write_or_check(name: &str, text: &str) {
    let path = vectors_dir().join(name);
    if std::env::var_os("FLICK_WRITE_VECTORS").is_some() {
        fs::write(&path, text).unwrap_or_else(|e| panic!("write vectors/{name}: {e}"));
        return;
    }
    // As in launcher-core: a missing file passes here, and the app tests fail until it is committed.
    let Ok(stored) = fs::read_to_string(&path) else {
        eprintln!("vectors/{name} does not exist yet; run the vectors job of macos.yml");
        return;
    };
    assert!(
        stored.replace("\r\n", "\n") == text,
        "vectors/{name} is stale: regenerate it with the vectors job of macos.yml"
    );
}

/// A field as the readers get it back: newlines become `\n`. Panics on text the row format
/// cannot carry (a `|`, a literal `\n`, `{+}`, `;;`, a CR or outer spaces).
fn field(text: &str) -> String {
    assert!(
        !text.contains('|')
            && !text.contains("\\n")
            && !text.contains("{+}")
            && !text.contains(";;")
            && !text.contains('\r'),
        "vector text the row format cannot carry: {text:?}"
    );
    let escaped = text.replace('\n', "\\n");
    assert!(
        escaped.trim() == escaped,
        "vector text has outer spaces: {text:?}"
    );
    escaped
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().fold(String::new(), |mut s, b| {
        write!(s, "{b:02x}").expect("write to a string");
        s
    })
}

/// SSE inputs, each as the chunks it arrives in.
fn sse_cases() -> Vec<Vec<Vec<u8>>> {
    let sample: &[u8] = b"\xEF\xBB\xBF: hi\r\nevent: x\r\ndata: a\r\ndata:b\r\n\r\ndata: c\n\ndata:d\r\r:c\nevent:y\ndata\n\n";
    let one = |b: &[u8]| vec![b.to_vec()];
    let at = |b: &[u8], cuts: &[usize]| {
        let mut out = Vec::new();
        let mut from = 0;
        for &c in cuts {
            out.push(b[from..c].to_vec());
            from = c;
        }
        out.push(b[from..].to_vec());
        out
    };
    let crlf = b"data: one\r\n\r\ndata: two\r\n\r\n";
    vec![
        one(sample),
        at(sample, &[1, 2, 10, 11]),
        sample.iter().map(|b| vec![*b]).collect(),
        at(crlf, &[10, 12]),
        one(b"data: {\"type\":\"message_start\"}\n\n"),
        one(b"event: ping\ndata: {}\n\nevent: content_block_delta\ndata: {\"t\":1}\n\n"),
        one(b"data: first\ndata: second\ndata:\n\n"),
        one(b"data:  two spaces\n\n"),
        one(b"id: 7\nretry: 100\nunknown: x\ndata: kept\n\n"),
        one(b"event: lonely\n\ndata: after\n\n"),
        one(b"data: unfinished"),
        one(b"data: [DONE]\n\n"),
        one(b"data: caf\xc3\xa9 \xff ok\n\n"),
        at(b"data: x\r\n\r\n", &[8]),
        one(b"\xEF\xBB\xBFdata: bom\n\n"),
        one(b"data: mid \xEF\xBB\xBF bom\n\n"),
        one(b":comment only\n\n"),
        one(b"data:a:b:c\n\n"),
    ]
}

fn event_text(e: &SseEvent) -> String {
    let event = e.event.as_deref().unwrap_or("-");
    assert!(!event.contains('>'), "event name holds `>`: {event:?}");
    format!("{event}>{}", e.data)
}

fn sse_text() -> String {
    let mut out = String::from(
        "# SSE vectors, written by the Rust test sse_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # Pins providers sse.rs SseParser: bytes fed in the given chunks give these events.\n\
         # S | chunks as lowercase hex, separated by one space | events separated by ` ;; `, each `event>data` (event - when none), or - for none\n",
    );
    for chunks in sse_cases() {
        let mut parser = SseParser::default();
        let mut events = Vec::new();
        for chunk in &chunks {
            events.extend(parser.push(chunk).expect("sse vectors stay under the caps"));
        }
        let shown = if events.is_empty() {
            "-".to_owned()
        } else {
            events
                .iter()
                .map(|e| field(&event_text(e)))
                .collect::<Vec<_>>()
                .join(" ;; ")
        };
        let hexes: Vec<String> = chunks.iter().map(|c| hex(c.as_slice())).collect();
        writeln!(out, "S | {} | {}", hexes.join(" "), shown).expect("write to a string");
    }
    out
}

#[test]
fn sse_vectors() {
    write_or_check("sse.txt", &sse_text());
}

/// One request-body case: wire, model, supports_effort, effort, max_tokens, system, messages.
struct WireCase {
    wire: Wire,
    model: &'static str,
    supports_effort: bool,
    effort: Option<&'static str>,
    max_tokens: u32,
    system: Option<&'static str>,
    messages: Vec<Message>,
}

fn msg(role: Role, content: &str, images: &[&str]) -> Message {
    Message {
        role,
        content: content.to_owned(),
        images: images.iter().map(|i| PngImage((*i).to_owned())).collect(),
        videos: Vec::new(),
    }
}

/// A user turn with images and video clips (base64 as given).
fn clip_msg(content: &str, images: &[&str], clips: &[&str]) -> Message {
    Message {
        videos: clips.iter().map(|c| VideoClip((*c).to_owned())).collect(),
        ..msg(Role::User, content, images)
    }
}

fn wire_cases() -> Vec<WireCase> {
    // The first twelve bytes of an MP4 (`ftypisom`), base64.
    let clip = "AAAAIGZ0eXBpc29t";
    let png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGD4DwABBAEAwS2OUAAAAABJRU5ErkJggg==";
    let case = |wire, supports_effort, effort, messages| WireCase {
        wire,
        model: "model-a",
        supports_effort,
        effort,
        max_tokens: 1024,
        system: None,
        messages,
    };
    let turns = || {
        vec![
            msg(Role::System, "ignored on one wire", &[]),
            msg(Role::User, "first question", &[]),
            msg(Role::Assistant, "first answer", &[]),
            msg(Role::User, "second question", &[]),
        ]
    };
    let mut cases = Vec::new();
    for wire in [Wire::Anthropic, Wire::OpenAi] {
        cases.push(case(wire, true, None, vec![msg(Role::User, "hello", &[])]));
        cases.push(case(
            wire,
            true,
            Some("high"),
            vec![msg(Role::User, "What does this say?", &[png])],
        ));
        cases.push(case(
            wire,
            false,
            Some("high"),
            vec![msg(Role::User, "two pictures", &[png, png])],
        ));
        cases.push(WireCase {
            max_tokens: 300,
            system: Some("Translate to French. Reply with JSON only."),
            ..case(wire, true, Some("low"), turns())
        });
        cases.push(case(
            wire,
            true,
            None,
            vec![
                msg(Role::User, "question", &[]),
                msg(Role::Assistant, "prefill", &[]),
            ],
        ));
        cases.push(case(
            wire,
            true,
            Some("max"),
            vec![msg(Role::User, "quotes \" and \\ and é", &[])],
        ));
        // Video: the OpenAI wire sends a `video_url` part after the text and the images; the Anthropic wire refuses.
        cases.push(case(
            wire,
            true,
            None,
            vec![clip_msg("Describe this video.", &[], &[clip])],
        ));
        cases.push(case(
            wire,
            true,
            Some("low"),
            vec![clip_msg("Image and two clips", &[png], &[clip, clip])],
        ));
    }
    cases
}

fn wire_name(wire: Wire) -> &'static str {
    match wire {
        Wire::Anthropic => "anthropic",
        Wire::OpenAi => "openai",
    }
}

fn wire_text() -> String {
    let mut out = String::from(
        "# Wire vectors, written by the Rust test wire_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # Pins the request bodies of providers anthropic.rs and openai_compat.rs build_body. JSON is compact with sorted keys;\n\
         # compare it parsed, not as text.\n\
         # W | wire (anthropic, openai) | model | supports_effort | effort, or - | max_tokens | system prompt, or - for the default | messages as JSON | body as JSON, or - when the request is refused\n",
    );
    for c in wire_cases() {
        let cfg = ProviderConfig {
            id: "vector".to_owned(),
            wire: c.wire,
            base_url: Url::parse("https://example.test/v1").expect("valid url"),
            model: c.model.to_owned(),
            key_host: None,
            supports_effort: c.supports_effort,
        };
        let req = Request {
            messages: c.messages.clone(),
            effort: c.effort.map(str::to_owned),
            max_tokens: c.max_tokens,
            system: c.system.map(str::to_owned),
        };
        let body = match c.wire {
            Wire::Anthropic => providers::anthropic::build_body(&cfg, &req).ok(),
            Wire::OpenAi => Some(providers::openai_compat::build_body(&cfg, &req)),
        };
        let messages = serde_json::to_string(&c.messages).expect("messages serialize");
        let body = body.map_or_else(
            || "-".to_owned(),
            |b| serde_json::to_string(&b).expect("body serializes"),
        );
        writeln!(
            out,
            "W | {} | {} | {} | {} | {} | {} | {} | {}",
            wire_name(c.wire),
            c.model,
            c.supports_effort,
            c.effort.unwrap_or("-"),
            c.max_tokens,
            field(c.system.unwrap_or("-")),
            field(&messages),
            field(&body)
        )
        .expect("write to a string");
    }
    out
}

#[test]
fn wire_vectors() {
    write_or_check("wire.txt", &wire_text());
}

fn presets_text() -> String {
    let mut out = String::from(
        "# Provider preset vectors, written by the Rust test presets_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # P | id | title | group (Local, FreeGateway, OwnKey) | wire (anthropic, openai) | default base URL, or - for none | key_required | supports_effort\n\
         #   in display and default fallback order (providers presets.rs PRESETS)\n\
         # E | stored effort value | effort level sent, or - when the parameter is omitted (types.rs parse_effort)\n",
    );
    for p in PRESETS {
        let base = if p.default_base_url.is_empty() {
            "-"
        } else {
            p.default_base_url
        };
        writeln!(
            out,
            "P | {} | {} | {:?} | {} | {base} | {} | {}",
            p.id,
            p.title,
            p.group,
            wire_name(p.wire),
            p.key_required,
            p.supports_effort
        )
        .expect("write to a string");
    }
    for raw in [
        "think", "fast", "auto", "", "low", "medium", "high", "xhigh", "max", "bogus", "HIGH",
    ] {
        writeln!(out, "E | {raw} | {}", parse_effort(raw).unwrap_or("-"))
            .expect("write to a string");
    }
    out
}

#[test]
fn presets_vectors() {
    write_or_check("presets.txt", &presets_text());
}

/// The rows of a hand-written vector file: comments and blank lines dropped, fields split on `|` and trimmed.
fn hand_rows(name: &str) -> Vec<Vec<String>> {
    let text =
        fs::read_to_string(vectors_dir().join(name)).unwrap_or_else(|e| panic!("{name}: {e}"));
    text.lines()
        .map(str::trim)
        .filter(|l| !l.is_empty() && !l.starts_with('#'))
        .map(|l| l.split('|').map(|f| f.trim().to_owned()).collect())
        .collect()
}

/// `k=v` pairs separated by `,`; `-` is none.
fn pairs(field: &str) -> Vec<(&str, &str)> {
    if field == "-" {
        return Vec::new();
    }
    field
        .split(',')
        .map(|p| p.split_once('=').expect("k=v"))
        .collect()
}

fn efforts_of(v: &str) -> Vec<String> {
    v.split(';')
        .filter(|s| !s.is_empty())
        .map(str::to_owned)
        .collect()
}

fn number(v: &str) -> Option<f64> {
    (v != "-").then(|| v.parse().expect("a number"))
}

/// vectors/catalog.txt is hand-written: every row is asserted against `catalog.rs` here.
#[test]
fn catalog_vectors() {
    let rows = hand_rows("catalog.txt");
    assert!(!rows.is_empty());
    for row in rows {
        let text = row.join(" | ");
        match row[0].as_str() {
            "L" => {
                let got = catalog::lookup(&row[1]).map_or("none", |e| e.pattern.as_str());
                assert_eq!(got, row[2], "{text}");
            }
            "M" => {
                let mut api = ModelInfo {
                    id: row[1].clone(),
                    ..ModelInfo::default()
                };
                for (k, v) in pairs(&row[2]) {
                    match k {
                        "efforts" => api.efforts = Some(efforts_of(v)),
                        "image" => api.image = Some(v == "true"),
                        "video" => api.video = Some(v == "true"),
                        "price_in" => api.price_in = number(v),
                        "price_out" => api.price_out = number(v),
                        other => {
                            panic!("vectors/catalog.txt: unknown API field {other} in `{text}`")
                        }
                    }
                }
                let mut want = ModelCaps::default();
                for (k, v) in pairs(&row[4]) {
                    match k {
                        "efforts" => want.efforts = efforts_of(v),
                        "image" => want.image = v == "true",
                        "video" => want.video = v == "true",
                        "price_in" => want.price_in = number(v),
                        "price_out" => want.price_out = number(v),
                        other => {
                            panic!("vectors/catalog.txt: unknown caps field {other} in `{text}`")
                        }
                    }
                }
                assert_eq!(catalog::merge(&api, row[3] == "true"), want, "{text}");
            }
            other => panic!("vectors/catalog.txt: unknown row kind {other} in `{text}`"),
        }
    }
}
