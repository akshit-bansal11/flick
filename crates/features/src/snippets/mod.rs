//! Saved text snippets after `;`. Enter pastes the expanded text into the window behind the
//! launcher and moves the caret to `{cursor}`. The list lives in `snippets.toml` beside
//! `config.toml`; edits made outside the app are picked up on the next query (mtime check).
//!
//! Privacy: row ids are list positions (`snip:3`), never snippet text. The clipboard is read
//! only when a chosen snippet contains `{clipboard}`.

pub mod expand;
pub mod file;

use crate::ctx::FeatureCtx;
use crate::error::FeatureError;
use crate::feature::Feature;
use crate::schema::SettingsSchema;
use async_trait::async_trait;
use file::Snippet;
use launcher_core::matcher::keyword_score;
use launcher_core::{Action, ActionKind, Input, Item, ItemId, ItemKind, Mode, Outcome};
use parking_lot::Mutex;
use std::path::PathBuf;
use std::time::SystemTime;

/// Rows shown at most.
const LIMIT: usize = 16;
/// Longest subtitle, in characters.
const SUBTITLE_CHARS: usize = 80;

#[derive(Default)]
struct State {
    path: Option<PathBuf>,
    list: Vec<Snippet>,
    mtime: Option<SystemTime>,
}

/// Saved text snippets.
#[derive(Default)]
pub struct Snippets {
    /// Fixed path for tests; the real one is `launcher_core::config::snippets_path`.
    path_override: Option<PathBuf>,
    state: Mutex<State>,
}

fn mtime(path: &std::path::Path) -> Option<SystemTime> {
    std::fs::metadata(path).and_then(|m| m.modified()).ok()
}

fn subtitle(text: &str) -> String {
    text.lines()
        .next()
        .unwrap_or("")
        .chars()
        .take(SUBTITLE_CHARS)
        .collect()
}

fn item(index: usize, s: &Snippet, score: f32) -> Item {
    Item {
        id: ItemId(format!("snip:{index}")),
        kind: ItemKind::Snippet,
        title: s.name.clone(),
        subtitle: subtitle(&s.text),
        icon: None,
        score,
        source: "snippets".into(),
        actions: vec![ActionKind::Primary],
        payload: serde_json::json!({ "text": s.text }),
    }
}

impl Snippets {
    /// Feature reading and writing `path` instead of the default location.
    #[cfg(test)]
    fn with_path(path: PathBuf) -> Self {
        Self {
            path_override: Some(path),
            state: Mutex::new(State::default()),
        }
    }

    fn reload(&self, path: &std::path::Path) {
        let stamp = mtime(path);
        match file::load_or_create(path) {
            Ok(list) => {
                let mut st = self.state.lock();
                st.list = list;
                st.mtime = stamp;
            }
            Err(e) => {
                // Keep the previous list; remember the stamp so a broken file is not
                // re-read on every keystroke.
                tracing::warn!(error = %e, "snippets file not loaded");
                self.state.lock().mtime = stamp;
            }
        }
    }

    fn rows(&self, text: &str) -> Vec<Item> {
        let st = self.state.lock();
        let q = text.trim();
        if q.is_empty() {
            return st
                .list
                .iter()
                .enumerate()
                .take(LIMIT)
                .map(|(i, s)| item(i, s, 1000.0 - i as f32))
                .collect();
        }
        let mut hits: Vec<(usize, f32)> = st
            .list
            .iter()
            .enumerate()
            .filter_map(|(i, s)| {
                std::iter::once(s.name.as_str())
                    .chain(s.keywords.iter().map(String::as_str))
                    .filter_map(|k| keyword_score(q, k))
                    .max_by(f32::total_cmp)
                    .map(|score| (i, score))
            })
            .collect();
        hits.sort_by(|a, b| b.1.total_cmp(&a.1).then(a.0.cmp(&b.0)));
        hits.into_iter()
            .take(LIMIT)
            .map(|(i, score)| item(i, &st.list[i], score))
            .collect()
    }
}

#[async_trait]
impl Feature for Snippets {
    fn id(&self) -> &'static str {
        "snippets"
    }
    fn title(&self) -> &'static str {
        "Snippets"
    }
    fn version_tag(&self) -> &'static str {
        "v0.0.1"
    }
    fn description(&self) -> &'static str {
        "After `;`: paste saved text with the date, time, clipboard or a caret position filled in."
    }
    fn default_enabled(&self) -> bool {
        true
    }
    fn modes(&self) -> &'static [Mode] {
        &[Mode::Snippets]
    }
    fn settings_schema(&self) -> SettingsSchema {
        SettingsSchema::default()
    }
    fn start(&self, _ctx: FeatureCtx) -> Result<(), FeatureError> {
        let path = match &self.path_override {
            Some(p) => p.clone(),
            None => launcher_core::config::snippets_path().map_err(|e| FeatureError::Start {
                id: "snippets",
                reason: e.to_string(),
            })?,
        };
        self.state.lock().path = Some(path.clone());
        self.reload(&path);
        Ok(())
    }
    fn stop(&self) {
        *self.state.lock() = State::default();
    }
    async fn prepare(&self, _input: &Input) {
        let Some(path) = self.state.lock().path.clone() else {
            return;
        };
        let (known, now) = {
            let known = self.state.lock().mtime;
            let p = path.clone();
            let now = tokio::task::spawn_blocking(move || mtime(&p)).await.ok();
            (known, now.flatten())
        };
        if now.is_some() && now != known {
            let reload = {
                let p = path.clone();
                tokio::task::spawn_blocking(move || (mtime(&p), file::load_or_create(&p))).await
            };
            if let Ok((stamp, result)) = reload {
                match result {
                    Ok(list) => {
                        let mut st = self.state.lock();
                        // `stop` may have run while the file was read.
                        if st.path.is_some() {
                            st.list = list;
                            st.mtime = stamp;
                        }
                    }
                    Err(e) => {
                        tracing::warn!(error = %e, "snippets file not loaded");
                        self.state.lock().mtime = stamp;
                    }
                }
            }
        }
    }
    fn query(&self, input: &Input) -> Vec<Item> {
        self.rows(&input.text)
    }
    async fn execute(&self, item: &Item, action: Action) -> Result<Outcome, FeatureError> {
        if action.kind != ActionKind::Primary {
            return Err(FeatureError::Other("unsupported action".into()));
        }
        let template = item.payload["text"]
            .as_str()
            .ok_or_else(|| FeatureError::Other("no snippet text".into()))?
            .to_string();
        let clip = if expand::needs_clipboard(&template) {
            tokio::task::spawn_blocking(win::clipboard::read_text)
                .await
                .map_err(|e| FeatureError::Other(format!("clipboard read failed: {e}")))?
                .map_err(|e| FeatureError::Other(format!("clipboard read failed: {e}")))?
        } else {
            None
        };
        let e = expand::expand(&template, chrono::Local::now(), clip.as_deref());
        Ok(Outcome::Paste {
            text: e.text,
            caret_back: e.caret_back,
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn input(t: &str) -> Input {
        Input {
            raw: t.into(),
            text: t.into(),
            mode: Mode::Snippets,
            seq: 1,
        }
    }

    fn started(dir: &tempfile::TempDir) -> (Snippets, PathBuf) {
        let path = dir.path().join("snippets.toml");
        let list = vec![
            Snippet {
                name: "Email sign-off".into(),
                text: "Best,\n{cursor}".into(),
                keywords: vec!["regards".into()],
            },
            Snippet {
                name: "Sign here".into(),
                text: "x".into(),
                keywords: vec![],
            },
            Snippet {
                name: "Address".into(),
                text: "1 Road".into(),
                keywords: vec!["sign".into()],
            },
        ];
        file::write(&path, &list).expect("write");
        let s = Snippets::with_path(path.clone());
        s.reload(&path);
        s.state.lock().path = Some(path.clone());
        (s, path)
    }

    #[test]
    fn empty_query_lists_all_with_position_ids() {
        let dir = tempfile::tempdir().expect("tempdir");
        let (s, _) = started(&dir);
        let rows = s.query(&input(""));
        let ids: Vec<_> = rows.iter().map(|r| r.id.0.as_str()).collect();
        assert_eq!(ids, ["snip:0", "snip:1", "snip:2"]);
        assert_eq!(rows[0].subtitle, "Best,");
        assert_eq!(rows[0].kind, ItemKind::Snippet);
    }

    #[test]
    fn ranks_name_prefix_above_keyword_and_matches_keywords() {
        let dir = tempfile::tempdir().expect("tempdir");
        let (s, _) = started(&dir);
        let rows = s.query(&input("sign"));
        let titles: Vec<_> = rows.iter().map(|r| r.title.as_str()).collect();
        // Exact keyword (1.0), then name prefix (0.95), then a later word of the name (0.6).
        assert_eq!(titles, ["Address", "Sign here", "Email sign-off"]);
        assert_eq!(s.query(&input("regards")).len(), 1);
        assert!(s.query(&input("zzzz")).is_empty());
    }

    #[test]
    fn subtitle_is_first_line_cut_to_80() {
        assert_eq!(subtitle(&"a".repeat(200)).chars().count(), 80);
        assert_eq!(subtitle("one\ntwo"), "one");
    }

    #[test]
    fn stop_clears_the_list() {
        let dir = tempfile::tempdir().expect("tempdir");
        let (s, _) = started(&dir);
        s.stop();
        assert!(s.query(&input("")).is_empty());
    }

    #[test]
    fn bad_file_keeps_the_previous_list() {
        let dir = tempfile::tempdir().expect("tempdir");
        let (s, path) = started(&dir);
        std::fs::write(&path, "[[snippet\nbroken").expect("write");
        s.reload(&path);
        assert_eq!(s.query(&input("")).len(), 3);
    }

    #[tokio::test]
    async fn prepare_reloads_when_the_file_changes() {
        let dir = tempfile::tempdir().expect("tempdir");
        let (s, path) = started(&dir);
        file::write(
            &path,
            &[Snippet {
                name: "Only".into(),
                text: "o".into(),
                keywords: vec![],
            }],
        )
        .expect("write");
        // Make sure the stamp differs even on a coarse-grained clock.
        s.state.lock().mtime = None;
        s.prepare(&input("")).await;
        let rows = s.query(&input(""));
        assert_eq!(rows.len(), 1);
        assert_eq!(rows[0].title, "Only");
    }

    #[tokio::test]
    async fn execute_expands_without_reading_the_clipboard() {
        let dir = tempfile::tempdir().expect("tempdir");
        let (s, _) = started(&dir);
        let row = s.query(&input("sign-off")).remove(0);
        let out = s
            .execute(
                &row,
                Action {
                    kind: ActionKind::Primary,
                    confirm_token: None,
                },
            )
            .await
            .expect("execute");
        assert_eq!(
            out,
            Outcome::Paste {
                text: "Best,\n".into(),
                caret_back: 0
            }
        );
    }
}
