//! Built-in model facts for what a provider's list endpoint does not report. The data is
//! `catalog.json`; every price comes from the vendor's docs (`source`, `checked`). A fact
//! that could not be verified is absent, never estimated. Merge order: API, catalog, default.

use crate::ModelInfo;
use launcher_core::models::ModelCaps;
use serde::Deserialize;
use std::sync::OnceLock;

/// How an entry's `match` text is compared with a model id.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum Kind {
    /// The id starts with the text and ends there or continues as a dated snapshot (`-2024-...`).
    Prefix,
    /// The id contains the text.
    Contains,
}

/// One catalog entry.
#[derive(Debug, Clone, Deserialize)]
pub struct Entry {
    /// Lower-case id text.
    #[serde(rename = "match")]
    pub pattern: String,
    /// Comparison kind.
    pub kind: Kind,
    /// Effort levels, low to max.
    #[serde(default)]
    pub efforts: Option<Vec<String>>,
    /// Accepts image input.
    #[serde(default)]
    pub image: Option<bool>,
    /// Accepts video input.
    #[serde(default)]
    pub video: Option<bool>,
    /// USD per 1M input tokens.
    #[serde(default)]
    pub price_in: Option<f64>,
    /// USD per 1M output tokens.
    #[serde(default)]
    pub price_out: Option<f64>,
    /// Docs URLs (space separated) the values came from.
    #[serde(default)]
    pub source: String,
    /// Date the docs were read, `YYYY-MM-DD`.
    #[serde(default)]
    pub checked: String,
}

fn entries() -> &'static [Entry] {
    static CATALOG: OnceLock<Vec<Entry>> = OnceLock::new();
    CATALOG.get_or_init(|| {
        serde_json::from_str(include_str!("catalog.json")).unwrap_or_else(|e| {
            tracing::error!(error = %e, "model catalog is malformed");
            Vec::new()
        })
    })
}

/// Lower-case id without a vendor prefix (`openai/gpt-4o`) or a `:free`-style suffix.
fn normalize(id: &str) -> String {
    let id = id.rsplit('/').next().unwrap_or(id);
    id.split(':').next().unwrap_or(id).to_lowercase()
}

fn matches(e: &Entry, id: &str) -> bool {
    match e.kind {
        Kind::Contains => id.contains(&e.pattern),
        Kind::Prefix => id.strip_prefix(&e.pattern).is_some_and(|rest| {
            rest.is_empty()
                || rest
                    .strip_prefix('-')
                    .is_some_and(|r| r.starts_with(|c: char| c.is_ascii_digit()))
        }),
    }
}

/// The longest-matching entry for `id`.
pub fn lookup(id: &str) -> Option<&'static Entry> {
    let id = normalize(id);
    entries()
        .iter()
        .filter(|e| matches(e, &id))
        .max_by_key(|e| e.pattern.len())
}

/// Combine API data, catalog and defaults for one model. API `Some` fields win, then the
/// catalog, then the defaults (no effort, text only, price unknown). `local` fills price 0.0
/// only when neither API nor catalog gives one for that side.
pub fn merge(api: &ModelInfo, local: bool) -> ModelCaps {
    let cat = lookup(&api.id);
    let pick = |a: Option<f64>, c: Option<f64>| a.or(c).or(local.then_some(0.0));
    ModelCaps {
        efforts: api
            .efforts
            .clone()
            .or_else(|| cat.and_then(|c| c.efforts.clone()))
            .unwrap_or_default(),
        image: api.image.or(cat.and_then(|c| c.image)).unwrap_or(false),
        video: api.video.or(cat.and_then(|c| c.video)).unwrap_or(false),
        price_in: pick(api.price_in, cat.and_then(|c| c.price_in)),
        price_out: pick(api.price_out, cat.and_then(|c| c.price_out)),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashSet;

    fn info(id: &str) -> ModelInfo {
        ModelInfo {
            id: id.into(),
            ..ModelInfo::default()
        }
    }

    #[test]
    fn entries_are_sourced_and_unique() {
        let mut seen = HashSet::new();
        assert!(!entries().is_empty());
        for e in entries() {
            assert!(
                seen.insert((&e.pattern, e.kind == Kind::Prefix)),
                "{}",
                e.pattern
            );
            assert_eq!(e.pattern, e.pattern.to_lowercase());
            let facts = e.price_in.is_some()
                || e.price_out.is_some()
                || e.efforts.is_some()
                || e.video.is_some();
            if facts {
                assert!(
                    e.source
                        .split_whitespace()
                        .all(|u| u.starts_with("https://")),
                    "{}",
                    e.pattern
                );
                assert!(!e.source.is_empty());
                let d: Vec<&str> = e.checked.split('-').collect();
                assert!(
                    d.len() == 3
                        && d[0].len() == 4
                        && d[1].len() == 2
                        && d[2].len() == 2
                        && d.iter().all(|p| p.bytes().all(|b| b.is_ascii_digit())),
                    "{}",
                    e.pattern
                );
            }
        }
    }

    #[test]
    fn longest_match_wins_and_vendor_prefix_is_stripped() {
        assert_eq!(lookup("gpt-4o-mini").unwrap().pattern, "gpt-4o-mini");
        assert_eq!(lookup("openai/gpt-4o").unwrap().pattern, "gpt-4o");
        assert_eq!(lookup("gpt-4o-2024-08-06").unwrap().pattern, "gpt-4o");
        assert_eq!(
            lookup("openai/gpt-oss-20b:free").unwrap().pattern,
            "gpt-oss-20b"
        );
    }

    #[test]
    fn prefix_stops_at_a_word_boundary() {
        assert!(lookup("gpt-4.1-nano").is_none());
        assert!(lookup("gemini-3.1-flash-lite-image").is_none());
        assert!(lookup("gpt-4").is_none());
    }

    #[test]
    fn api_beats_catalog_beats_default() {
        let from_cat = merge(&info("claude-opus-5-5"), false);
        assert_eq!(
            (from_cat.price_in, from_cat.price_out),
            (Some(4.0), Some(20.0))
        );
        assert!(from_cat.image);
        let api = ModelInfo {
            price_in: Some(1.0),
            image: Some(false),
            ..info("claude-opus-5-5")
        };
        let m = merge(&api, false);
        assert_eq!(
            (m.price_in, m.price_out, m.image),
            (Some(1.0), Some(20.0), false)
        );
    }

    #[test]
    fn unknown_model_is_text_only_unpriced() {
        let m = merge(&info("mystery-1"), false);
        assert_eq!(m, ModelCaps::default());
    }

    #[test]
    fn local_fills_zero_only_when_absent() {
        let m = merge(&info("mystery-1"), true);
        assert_eq!((m.price_in, m.price_out), (Some(0.0), Some(0.0)));
        let m = merge(&info("gpt-4o"), true);
        assert_eq!(m.price_in, Some(2.5));
    }
}
