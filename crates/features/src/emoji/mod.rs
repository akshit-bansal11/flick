//! Emoji and symbols after `:`. Enter pastes the glyph into the window behind the launcher;
//! Ctrl+Shift+C copies it. The vendored data (see `crates/features/data/LICENSES.md`) is
//! parsed in `start` and dropped in `stop`.
//!
//! Privacy: row ids are the code points (`emoji:1F600`), never user text. Recently used
//! glyphs live in memory only.

mod index;

use crate::ctx::FeatureCtx;
use crate::error::FeatureError;
use crate::feature::Feature;
use crate::schema::SettingsSchema;
use arc_swap::ArcSwapOption;
use async_trait::async_trait;
use index::{Index, Row};
use launcher_core::{Action, ActionKind, Input, Item, ItemId, ItemKind, Mode, Outcome};
use parking_lot::Mutex;
use std::sync::Arc;

const EMOJI_TSV: &str = include_str!("../../data/emoji.tsv");
const SYMBOLS_TSV: &str = include_str!("../../data/symbols.tsv");
/// Rows shown at most.
const LIMIT: usize = 16;
/// Recently used glyphs kept.
const RECENTS: usize = 8;

/// Emoji and symbols.
#[derive(Default)]
pub struct Emoji {
    index: ArcSwapOption<Index>,
    /// Hex ids, newest first. Memory only.
    recents: Mutex<Vec<String>>,
}

/// Alt code typed as `alt 169`, `alt+0169` or a bare four-digit `0169`.
fn alt_query(text: &str) -> Option<String> {
    let t = text.trim().to_ascii_lowercase();
    let digits = match t.strip_prefix("alt") {
        Some(rest) => rest.trim_start_matches([' ', '+']).to_string(),
        None if t.len() == 4 && t.starts_with('0') => t,
        None => return None,
    };
    (!digits.is_empty() && digits.chars().all(|c| c.is_ascii_digit())).then_some(digits)
}

fn item(idx: &Index, r: &Row, score: f32) -> Item {
    let group = idx.group_label(r);
    Item {
        id: ItemId(format!("emoji:{}", r.hex)),
        kind: ItemKind::Symbol,
        title: format!("{} {}", r.glyph, r.name),
        subtitle: if r.alt.is_empty() {
            group
        } else {
            format!("{group}, {}", r.alt)
        },
        icon: None,
        score,
        source: "emoji".into(),
        actions: vec![ActionKind::Primary, ActionKind::CopyResult],
        payload: serde_json::json!({ "value": r.glyph }),
    }
}

impl Emoji {
    fn load(&self, sources: &[&str]) {
        let idx = Index::parse(sources);
        if idx.skipped > 0 {
            tracing::warn!(skipped = idx.skipped, "emoji data rows skipped");
        }
        self.index.store(Some(Arc::new(idx)));
    }

    fn rows(&self, text: &str) -> Vec<Item> {
        let Some(idx) = self.index.load_full() else {
            return Vec::new();
        };
        let ranked = |rows: Vec<&Row>| -> Vec<Item> {
            rows.into_iter()
                .enumerate()
                .map(|(i, r)| item(&idx, r, 1000.0 - i as f32))
                .collect()
        };
        if text.trim().is_empty() {
            let recent = self.recents.lock().clone();
            let mut rows: Vec<&Row> = recent.iter().filter_map(|h| idx.by_hex(h)).collect();
            for r in idx.smileys(LIMIT) {
                if rows.len() >= LIMIT {
                    break;
                }
                if !rows.iter().any(|x| x.hex == r.hex) {
                    rows.push(r);
                }
            }
            return ranked(rows);
        }
        match alt_query(text) {
            Some(code) => ranked(idx.by_alt(&code)),
            None => ranked(idx.search(text, LIMIT)),
        }
    }
}

#[async_trait]
impl Feature for Emoji {
    fn id(&self) -> &'static str {
        "emoji"
    }
    fn title(&self) -> &'static str {
        "Emoji and symbols"
    }
    fn version_tag(&self) -> &'static str {
        "v0.0.1"
    }
    fn description(&self) -> &'static str {
        "After `:`: find emojis and symbols by name, paste them, or look up Alt codes."
    }
    fn default_enabled(&self) -> bool {
        true
    }
    fn modes(&self) -> &'static [Mode] {
        &[Mode::Emoji]
    }
    fn settings_schema(&self) -> SettingsSchema {
        SettingsSchema::default()
    }
    fn start(&self, _ctx: FeatureCtx) -> Result<(), FeatureError> {
        self.load(&[EMOJI_TSV, SYMBOLS_TSV]);
        Ok(())
    }
    fn stop(&self) {
        self.index.store(None);
        self.recents.lock().clear();
    }
    fn query(&self, input: &Input) -> Vec<Item> {
        self.rows(&input.text)
    }
    fn on_chosen(&self, _input: &Input, item: &Item) {
        if let Some(hex) = item.id.0.strip_prefix("emoji:") {
            let mut r = self.recents.lock();
            r.retain(|h| h != hex);
            r.insert(0, hex.to_string());
            r.truncate(RECENTS);
        }
    }
    async fn execute(&self, item: &Item, action: Action) -> Result<Outcome, FeatureError> {
        match action.kind {
            ActionKind::Primary => match item.payload["value"].as_str() {
                Some(text) => Ok(Outcome::Paste {
                    text: text.to_string(),
                    caret_back: 0,
                }),
                None => Err(FeatureError::Other("no glyph".into())),
            },
            ActionKind::CopyResult => Ok(Outcome::Copied),
            _ => Err(FeatureError::Other("unsupported action".into())),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const FIXTURE: &str = "\
1F600\tgrinning face\tcheerful grin happy smile\tsmileys & emotion\t\t
1F604\tgrinning face with smiling eyes\tgrin happy smile\tsmileys & emotion\t\t
1F642\tslightly smiling face\tsmile\tsmileys & emotion\t\t
1F468-200D-1F4BB\tman technologist\tcoder developer\tpeople & body\t\t
110000\tbad\tinvalid scalar\tsymbols\t\t
short\tline
";
    const SYMBOLS: &str = "\
00A9\tcopyright sign\tcopy\tlatin-1 supplement\tAlt+0169
2310\treversed not sign\t\tmisc technical\tAlt+169
2192\trightwards arrow\tarrow right\tarrows\t
";

    fn loaded() -> Emoji {
        let e = Emoji::default();
        e.load(&[FIXTURE, SYMBOLS]);
        e
    }

    fn input(t: &str) -> Input {
        Input {
            raw: t.into(),
            text: t.into(),
            mode: Mode::Emoji,
            seq: 1,
        }
    }

    #[test]
    fn parses_fixture_and_counts_skipped() {
        let idx = Index::parse(&[FIXTURE, SYMBOLS]);
        assert_eq!(idx.rows.len(), 7);
        assert_eq!(idx.skipped, 2);
    }

    #[test]
    fn ranks_exact_then_prefix_then_keyword() {
        let e = loaded();
        let names: Vec<String> = e
            .query(&input("grinning face"))
            .iter()
            .map(|i| i.title.clone())
            .collect();
        assert_eq!(names[0], "\u{1F600} grinning face");
        assert_eq!(names[1], "\u{1F604} grinning face with smiling eyes");
        let grin = e.query(&input("grin"));
        assert_eq!(grin.len(), 2);
        assert_eq!(grin[0].title, "\u{1F600} grinning face");
        assert_eq!(e.query(&input("happy")).len(), 2);
        assert_eq!(e.query(&input("smile")).len(), 3);
    }

    #[test]
    fn alt_code_lookup() {
        let e = loaded();
        for q in ["alt 169", "alt+0169"] {
            let rows = e.query(&input(q));
            assert_eq!(rows[0].title, "\u{A9} copyright sign", "{q}");
            assert!(rows[0].subtitle.ends_with("Alt+0169"));
        }
        let bare = e.query(&input("0169"));
        assert_eq!(bare.len(), 1);
        assert_eq!(bare[0].id.0, "emoji:00A9");
        assert!(e.query(&input("alt 9999")).is_empty());
    }

    #[test]
    fn zwj_sequence_stays_whole() {
        let e = loaded();
        let rows = e.query(&input("technologist"));
        assert_eq!(rows[0].payload["value"], "\u{1F468}\u{200D}\u{1F4BB}");
        assert_eq!(rows[0].id.0, "emoji:1F468-200D-1F4BB");
    }

    #[test]
    fn empty_query_shows_smileys_then_recents_first() {
        let e = loaded();
        assert_eq!(e.query(&input("")).len(), 3);
        let pick = e.query(&input("smile")).pop().unwrap();
        e.on_chosen(&input("smile"), &pick);
        assert_eq!(e.query(&input(""))[0].id, pick.id);
        assert_eq!(e.query(&input("")).len(), 3);
    }

    #[test]
    fn unknown_input_has_no_rows() {
        let e = loaded();
        assert!(e.query(&input("qqqzzz")).is_empty());
        assert!(e.query(&input("alt x")).is_empty());
    }

    #[test]
    fn stop_frees_the_index() {
        let e = loaded();
        assert!(!e.query(&input("arrow")).is_empty());
        e.stop();
        assert!(e.index.load().is_none());
        assert!(e.query(&input("arrow")).is_empty());
        assert!(e.query(&input("")).is_empty());
    }

    #[test]
    fn real_data_parses_without_skips() {
        let idx = Index::parse(&[EMOJI_TSV, SYMBOLS_TSV]);
        assert_eq!(idx.skipped, 0);
        assert!(idx.rows.len() > 3000);
    }

    #[tokio::test]
    async fn enter_pastes_and_ctrl_shift_c_copies() {
        let e = loaded();
        let it = e.query(&input("copyright")).remove(0);
        let act = |kind| Action {
            kind,
            confirm_token: None,
        };
        assert_eq!(
            e.execute(&it, act(ActionKind::Primary)).await.ok(),
            Some(Outcome::Paste {
                text: "\u{A9}".into(),
                caret_back: 0
            })
        );
        assert_eq!(
            e.execute(&it, act(ActionKind::CopyResult)).await.ok(),
            Some(Outcome::Copied)
        );
    }

    #[test]
    fn metadata() {
        let e = Emoji::default();
        assert_eq!(e.id(), "emoji");
        assert_eq!(e.modes(), &[Mode::Emoji]);
        assert!(e.default_enabled());
        assert!(e.title().starts_with(char::is_uppercase));
        assert!(e.description().starts_with(char::is_uppercase));
    }
}
