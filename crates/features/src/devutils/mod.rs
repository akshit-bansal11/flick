//! Developer utilities after `=`: UUID, ULID, passwords, base64, URL encoding, SHA hashes,
//! timestamps and JSON formatting.
//!
//! Contract: same as math. Each row's `payload.value` is the plain text to copy; `execute`
//! only answers `Outcome::Copied` and the shell copies `payload.value`. `query` is pure: it
//! reads the clock and the OS random source, never a file or the network.

// Public so the shared vectors (`tests/vectors.rs`) can pin the random and clock-driven parts
// through `ids::uuid_v7_from`, `ids::ulid_from` and `password::password` with fixed inputs.
pub mod encode;
pub mod hash;
pub mod ids;
pub mod json;
pub mod password;
pub mod time;

use crate::ctx::FeatureCtx;
use crate::error::FeatureError;
use crate::feature::Feature;
use crate::schema::SettingsSchema;
use async_trait::async_trait;
use chrono::Utc;
use launcher_core::{Action, ActionKind, Input, Item, ItemId, ItemKind, Mode, Outcome};

/// Why a conversion failed. The message is shown in the row subtitle.
#[derive(thiserror::Error, Debug, PartialEq, Eq)]
pub enum DevError {
    /// Input is not valid standard base64.
    #[error("not valid base64")]
    Base64,
    /// Decoded bytes are not UTF-8 text.
    #[error("result is not UTF-8 text")]
    NotText,
    /// Not a timestamp or date this tool reads.
    #[error("not a timestamp or date")]
    Time,
    /// Invalid JSON, with the parser's message.
    #[error("{0}")]
    Json(String),
}

/// One parsed request.
#[derive(Debug, PartialEq, Eq)]
pub enum Command {
    /// `uuid`, `uuid v4`.
    UuidV4,
    /// `uuid v7`.
    UuidV7,
    /// `ulid`.
    Ulid,
    /// `password`, `password 24`.
    Password(usize),
    /// `b64 enc x`, `base64 encode x`.
    Base64Encode(String),
    /// `b64 dec x`, `base64 decode x`.
    Base64Decode(String),
    /// `url enc x`.
    UrlEncode(String),
    /// `url dec x`.
    UrlDecode(String),
    /// `sha256 x`.
    Sha256(String),
    /// `sha512 x`.
    Sha512(String),
    /// `ts` (now), `ts 1700000000`, `ts 2026-12-05 10:00`.
    Timestamp(Option<String>),
    /// `json {..}`.
    Json(String),
}

/// Reads `text` as a command. Anything else, including a known word with a missing or
/// malformed argument, is `None`.
pub fn parse(text: &str) -> Option<Command> {
    let text = text.trim();
    let (word, rest) = match text.split_once(char::is_whitespace) {
        Some((w, r)) => (w, r.trim_start()),
        None => (text, ""),
    };
    let rest_nonempty = (!rest.is_empty()).then(|| rest.to_string());
    match word.to_ascii_lowercase().as_str() {
        "uuid" => match rest.to_ascii_lowercase().as_str() {
            "" | "v4" => Some(Command::UuidV4),
            "v7" => Some(Command::UuidV7),
            _ => None,
        },
        "ulid" if rest.is_empty() => Some(Command::Ulid),
        "password" | "pw" => {
            if rest.is_empty() {
                Some(Command::Password(password::DEFAULT_LEN))
            } else {
                rest.parse().ok().map(Command::Password)
            }
        }
        "b64" | "base64" | "url" => {
            let (op, arg) = match rest.split_once(char::is_whitespace) {
                Some((o, a)) => (o, a.trim_start()),
                None => return None,
            };
            if arg.is_empty() {
                return None;
            }
            let arg = arg.to_string();
            let url = word.eq_ignore_ascii_case("url");
            match (op.to_ascii_lowercase().as_str(), url) {
                ("enc" | "encode", false) => Some(Command::Base64Encode(arg)),
                ("dec" | "decode", false) => Some(Command::Base64Decode(arg)),
                ("enc" | "encode", true) => Some(Command::UrlEncode(arg)),
                ("dec" | "decode", true) => Some(Command::UrlDecode(arg)),
                _ => None,
            }
        }
        "sha256" => rest_nonempty.map(Command::Sha256),
        "sha512" => rest_nonempty.map(Command::Sha512),
        "ts" | "timestamp" => Some(Command::Timestamp(rest_nonempty)),
        "json" => rest_nonempty.map(Command::Json),
        _ => None,
    }
}

/// A result row before it becomes an `Item`.
struct Row {
    title: String,
    subtitle: String,
    value: String,
}

fn row(title: impl Into<String>, subtitle: &str, value: impl Into<String>) -> Row {
    Row {
        title: title.into(),
        subtitle: subtitle.into(),
        value: value.into(),
    }
}

/// Text on one line, cut to `max` characters.
fn preview(s: &str, max: usize) -> String {
    let one: String = s.split_whitespace().collect::<Vec<_>>().join(" ");
    if one.chars().count() <= max {
        one
    } else {
        let cut: String = one.chars().take(max).collect();
        format!("{cut}...")
    }
}

/// Failure row: shows the reason, copies it.
fn failure(what: &str, e: &DevError) -> Vec<Row> {
    vec![row(e.to_string(), what, e.to_string())]
}

fn timestamp_rows(arg: Option<&str>, now_ms: i64) -> Vec<Row> {
    let Some(arg) = arg else {
        let secs = now_ms.div_euclid(1000);
        let iso = chrono::DateTime::from_timestamp_millis(now_ms)
            .map(|d| d.format("%Y-%m-%dT%H:%M:%SZ").to_string())
            .unwrap_or_default();
        return vec![
            row(secs.to_string(), "Unix seconds, now", secs.to_string()),
            row(
                now_ms.to_string(),
                "Unix milliseconds, now",
                now_ms.to_string(),
            ),
            row(iso.clone(), "ISO 8601, UTC, now", iso),
        ];
    };
    if let Ok(n) = arg.parse::<i64>() {
        return match time::unix_to_date(n) {
            Ok(d) => vec![
                row(d.utc.clone(), "UTC", d.utc),
                row(d.local.clone(), "Local time", d.local),
            ],
            Err(_) => Vec::new(),
        };
    }
    match time::date_to_unix(arg) {
        Ok(s) => vec![
            row(s.to_string(), "Unix seconds, read as UTC", s.to_string()),
            row(
                (s * 1000).to_string(),
                "Unix milliseconds, read as UTC",
                (s * 1000).to_string(),
            ),
        ],
        Err(_) => Vec::new(),
    }
}

/// Rows for a parsed command at `now_ms` (Unix milliseconds).
fn rows(cmd: &Command, now_ms: i64) -> Vec<Row> {
    let ms = u64::try_from(now_ms).unwrap_or(0);
    match cmd {
        Command::UuidV4 => {
            let u = ids::uuid_v4();
            vec![row(u.clone(), "UUID v4", u)]
        }
        Command::UuidV7 => {
            let u = ids::uuid_v7(ms);
            vec![row(u.clone(), "UUID v7", u)]
        }
        Command::Ulid => {
            let u = ids::ulid(ms);
            vec![row(u.clone(), "ULID", u)]
        }
        Command::Password(n) => {
            let p = password::password(*n, &mut password::random_below);
            let len = p.len();
            vec![row(p.clone(), &format!("Password, {len} characters"), p)]
        }
        Command::Base64Encode(s) => {
            let v = encode::base64_encode(s);
            vec![row(v.clone(), "Base64", v)]
        }
        Command::Base64Decode(s) => match encode::base64_decode(s) {
            Ok(v) => vec![row(v.clone(), "Base64 decoded", v)],
            Err(e) => failure("Base64 decode failed", &e),
        },
        Command::UrlEncode(s) => {
            let v = encode::url_encode(s);
            vec![row(v.clone(), "URL encoded", v)]
        }
        Command::UrlDecode(s) => match encode::url_decode(s) {
            Ok(v) => vec![row(v.clone(), "URL decoded", v)],
            Err(e) => failure("URL decode failed", &e),
        },
        Command::Sha256(s) => {
            let v = hash::sha256(s);
            vec![row(v.clone(), "SHA-256", v)]
        }
        Command::Sha512(s) => {
            let v = hash::sha512(s);
            vec![row(v.clone(), "SHA-512", v)]
        }
        Command::Timestamp(a) => timestamp_rows(a.as_deref(), now_ms),
        Command::Json(s) => match json::json_format(s) {
            Ok(pretty) => vec![row("Formatted JSON", &preview(&pretty, 80), pretty)],
            Err(e) => failure("Invalid JSON", &e),
        },
    }
}

/// Developer utilities.
pub struct DevUtils;

#[async_trait]
impl Feature for DevUtils {
    fn id(&self) -> &'static str {
        "devutils"
    }
    fn title(&self) -> &'static str {
        "Developer utilities"
    }
    fn version_tag(&self) -> &'static str {
        "v0.0.1"
    }
    fn description(&self) -> &'static str {
        "After `=`: UUID, ULID, passwords, base64, URL encoding, SHA hashes, timestamps and JSON."
    }
    fn default_enabled(&self) -> bool {
        true
    }
    fn modes(&self) -> &'static [Mode] {
        &[Mode::Calc]
    }
    fn settings_schema(&self) -> SettingsSchema {
        SettingsSchema::default()
    }
    fn start(&self, _ctx: FeatureCtx) -> Result<(), FeatureError> {
        Ok(())
    }
    fn stop(&self) {}
    fn query(&self, input: &Input) -> Vec<Item> {
        let Some(cmd) = parse(&input.text) else {
            return Vec::new();
        };
        rows(&cmd, Utc::now().timestamp_millis())
            .into_iter()
            .enumerate()
            .map(|(i, r)| Item {
                // The id never holds user text.
                id: ItemId(format!("devutils:{i}")),
                kind: ItemKind::Result,
                title: r.title,
                subtitle: r.subtitle,
                icon: None,
                score: 1000.0 - i as f32,
                source: "devutils".into(),
                actions: vec![ActionKind::CopyResult],
                payload: serde_json::json!({ "value": r.value }),
            })
            .collect()
    }
    async fn execute(&self, _item: &Item, action: Action) -> Result<Outcome, FeatureError> {
        match action.kind {
            ActionKind::CopyResult => Ok(Outcome::Copied),
            _ => Err(FeatureError::Other("unsupported action".into())),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::ctx::{EventSink, TaskScope};
    use crate::registry::Registry;
    use arc_swap::ArcSwap;
    use launcher_core::Config;
    use launcher_core::store::Store;
    use std::sync::Arc;

    fn input(t: &str, mode: Mode) -> Input {
        Input {
            raw: t.into(),
            text: t.into(),
            mode,
            seq: 1,
        }
    }

    #[test]
    fn parses_every_command() {
        assert_eq!(parse("uuid"), Some(Command::UuidV4));
        assert_eq!(parse("UUID v4"), Some(Command::UuidV4));
        assert_eq!(parse("uuid v7"), Some(Command::UuidV7));
        assert_eq!(parse("ulid"), Some(Command::Ulid));
        assert_eq!(parse("password"), Some(Command::Password(20)));
        assert_eq!(parse("password 32"), Some(Command::Password(32)));
        assert_eq!(
            parse("b64 enc hi there"),
            Some(Command::Base64Encode("hi there".into()))
        );
        assert_eq!(
            parse("base64 dec aGk="),
            Some(Command::Base64Decode("aGk=".into()))
        );
        assert_eq!(parse("url enc a b"), Some(Command::UrlEncode("a b".into())));
        assert_eq!(
            parse("url dec a%20b"),
            Some(Command::UrlDecode("a%20b".into()))
        );
        assert_eq!(parse("sha256 abc"), Some(Command::Sha256("abc".into())));
        assert_eq!(parse("sha512 abc"), Some(Command::Sha512("abc".into())));
        assert_eq!(parse("ts"), Some(Command::Timestamp(None)));
        assert_eq!(
            parse("ts 1700000000"),
            Some(Command::Timestamp(Some("1700000000".into())))
        );
        assert_eq!(
            parse("ts 2026-12-05 10:00"),
            Some(Command::Timestamp(Some("2026-12-05 10:00".into())))
        );
        assert_eq!(
            parse(r#"json {"a":1}"#),
            Some(Command::Json(r#"{"a":1}"#.into()))
        );
    }

    #[test]
    fn unknown_or_incomplete_input_is_none() {
        for t in [
            "",
            "   ",
            "2+2",
            "hello",
            "notepad",
            "uuid v9",
            "ulid x",
            "password abc",
            "password -1",
            "b64",
            "b64 enc",
            "b64 foo x",
            "url enc",
            "sha256",
            "json",
            "sha1 abc",
            "md5 abc",
        ] {
            assert_eq!(parse(t), None, "{t:?}");
            assert!(DevUtils.query(&input(t, Mode::Calc)).is_empty(), "{t:?}");
        }
    }

    #[test]
    fn rows_copy_through_payload_value() {
        let items = DevUtils.query(&input("sha256 abc", Mode::Calc));
        assert_eq!(items.len(), 1);
        assert_eq!(items[0].kind, ItemKind::Result);
        assert_eq!(items[0].source, "devutils");
        assert_eq!(items[0].actions, vec![ActionKind::CopyResult]);
        assert_eq!(items[0].payload["value"], items[0].title.as_str());
        assert!(!items[0].id.0.contains("abc"));
        let ts = DevUtils.query(&input("ts 1700000000", Mode::Calc));
        assert_eq!(ts.len(), 2);
        assert_eq!(ts[0].title, "2023-11-14 22:13:20 UTC");
    }

    #[test]
    fn invalid_json_is_a_row() {
        let items = DevUtils.query(&input("json {", Mode::Calc));
        assert_eq!(items.len(), 1);
        assert_eq!(items[0].subtitle, "Invalid JSON");
        let ok = DevUtils.query(&input(r#"json {"a":[1,2]}"#, Mode::Calc));
        assert_eq!(ok[0].title, "Formatted JSON");
        assert!(
            ok[0].payload["value"]
                .as_str()
                .is_some_and(|v| v.contains("\n  \"a\""))
        );
    }

    #[test]
    fn bad_timestamp_gives_no_rows() {
        assert!(
            DevUtils
                .query(&input("ts yesterday", Mode::Calc))
                .is_empty()
        );
        assert!(
            DevUtils
                .query(&input("ts 99999999999999999", Mode::Calc))
                .is_empty()
        );
    }

    #[test]
    fn metadata_and_modes() {
        assert_eq!(DevUtils.modes(), &[Mode::Calc]);
        assert_eq!(DevUtils.id(), "devutils");
        assert!(DevUtils.default_enabled());
        assert!(DevUtils.title().starts_with(char::is_uppercase));
        assert!(DevUtils.description().starts_with(char::is_uppercase));
        assert_eq!(crate::math::Math.modes(), &[Mode::Command, Mode::Calc]);
    }

    /// Plain search and `>` (`Mode::Command`) never show these rows; `=` does.
    #[tokio::test]
    async fn command_mode_returns_no_devutils_rows() {
        struct Sink;
        impl EventSink for Sink {
            fn emit(&self, _: &str, _: serde_json::Value) {}
        }
        let ctx = FeatureCtx {
            config: Arc::new(ArcSwap::from_pointee(Config::default())),
            store: Arc::new(Store::open_in_memory().unwrap()),
            providers: Arc::new(ArcSwap::from_pointee(providers::hub::ProviderHub::new(
                vec![],
            ))),
            http: reqwest::Client::new(),
            events: Arc::new(Sink),
            tasks: TaskScope::new(),
        };
        let r = Registry::new();
        r.register(Arc::new(DevUtils)).await;
        r.apply_config(&ctx.config.load(), &ctx).await;
        assert_eq!(r.running_ids(), ["devutils"]);
        assert!(r.query_all(&input("uuid", Mode::Command)).is_empty());
        assert_eq!(r.query_all(&input("uuid", Mode::Calc)).len(), 1);
    }
}
