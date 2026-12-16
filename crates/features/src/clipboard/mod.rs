//! Clipboard history after `<`. Off by default. While on and not paused, a clipboard watcher
//! stores each copied text locally (SQLite, `clip_history`); Enter pastes a row, Ctrl+Shift+C
//! copies it, Delete forgets it.
//!
//! Privacy: nothing is stored when the copying app excludes the item from clipboard history
//! (password managers, and Flick's own copies), when the app is ignored, when paused, or when the
//! text looks like a secret. Row ids are `clip:<rowid>`, never text. Clipboard text and its length
//! are never logged. The feature is a private frecency source, so picks are not recorded.

pub mod filter;

use crate::ctx::FeatureCtx;
use crate::error::FeatureError;
use crate::feature::Feature;
use crate::schema::{Field, FieldKind, SettingsSchema};
use arc_swap::ArcSwap;
use async_trait::async_trait;
use filter::{Decision, decide};
use launcher_core::store::{CLIP_MAX_CHARS, ClipRow, Store, now_ms};
use launcher_core::{Action, ActionKind, Config, Input, Item, ItemId, ItemKind, Mode, Outcome};
use parking_lot::Mutex;
use std::sync::Arc;
use std::time::{Duration, Instant};
use win::clipboard_watch::ClipboardWatcher;

/// Feature id and `[features.clipboard]` key.
const ID: &str = "clipboard";
/// Action name for forgetting one row.
const DELETE: &str = "delete";
/// Rows shown at most.
const LIMIT: usize = 16;
/// The in-memory list is reloaded from the store when older than this (picks up a clear made
/// from Settings).
const FRESH: Duration = Duration::from_millis(750);
/// Longest row title in characters.
const TITLE_CHARS: usize = 120;
/// Stored rows by default, and the allowed range.
const DEFAULT_MAX: i64 = 100;
const MIN_MAX: i64 = 20;
const MAX_MAX: i64 = 500;

/// Options from `[features.clipboard]`.
struct Options {
    max_items: usize,
    paused: bool,
    ignored: Vec<String>,
}

fn options(t: &toml::Table) -> Options {
    let max = t
        .get("max_items")
        .and_then(|v| v.as_integer().or_else(|| v.as_float().map(|x| x as i64)))
        .unwrap_or(DEFAULT_MAX)
        .clamp(MIN_MAX, MAX_MAX);
    Options {
        max_items: usize::try_from(max).unwrap_or(100),
        paused: t
            .get("paused")
            .and_then(toml::Value::as_bool)
            .unwrap_or(false),
        ignored: t
            .get("ignored_apps")
            .and_then(toml::Value::as_array)
            .map(|a| {
                a.iter()
                    .filter_map(|v| v.as_str().map(str::to_owned))
                    .collect()
            })
            .unwrap_or_default(),
    }
}

/// Characters of each text that queries match against; keeps per-keystroke work bounded.
const MATCH_CHARS: usize = 500;

/// One stored row plus its lower-cased text (first `MATCH_CHARS` characters) for matching.
#[derive(Clone)]
struct Clip {
    row: ClipRow,
    lower: String,
}

impl From<ClipRow> for Clip {
    fn from(row: ClipRow) -> Self {
        let lower = row
            .text
            .chars()
            .take(MATCH_CHARS)
            .collect::<String>()
            .to_lowercase();
        Self { row, lower }
    }
}

#[derive(Default)]
struct State {
    /// Set while running.
    store: Option<Arc<Store>>,
    config: Option<Arc<ArcSwap<Config>>>,
    max_items: usize,
    /// Newest first.
    list: Arc<Vec<Clip>>,
    loaded: Option<Instant>,
    watcher: Option<ClipboardWatcher>,
    /// Text of the last `query()`, so the rows shown after a delete keep the user's filter.
    text: String,
}

/// Clipboard history.
#[derive(Default)]
pub struct Clipboard {
    state: Arc<Mutex<State>>,
}

/// "just now", "5 min ago", "3 h ago", "2 d ago".
fn age(now: i64, ts: i64) -> String {
    let s = (now - ts).max(0) / 1000;
    match s {
        0..60 => "just now".to_owned(),
        60..3600 => format!("{} min ago", s / 60),
        3600..86_400 => format!("{} h ago", s / 3600),
        _ => format!("{} d ago", s / 86_400),
    }
}

fn item(c: &Clip, score: f32, now: i64) -> Item {
    let r = &c.row;
    let first = r.text.lines().find(|l| !l.trim().is_empty()).unwrap_or("");
    let when = age(now, r.ts);
    Item {
        id: ItemId(format!("clip:{}", r.id)),
        kind: ItemKind::Clip,
        title: first.trim().chars().take(TITLE_CHARS).collect(),
        subtitle: if r.app.is_empty() {
            when
        } else {
            format!("{} - {when}", r.app)
        },
        icon: None,
        score,
        source: ID.into(),
        actions: vec![
            ActionKind::Primary,
            ActionKind::CopyResult,
            ActionKind::Custom(DELETE.into()),
        ],
        payload: serde_json::json!({ "value": r.text }),
    }
}

/// Rows for `text`: pinned first, then newest; every query word must appear in the text.
// ponytail: substring scan over at most 500 stored texts, each cut to `MATCH_CHARS` characters;
// add an index if queries get slow.
fn rows_for(list: &[Clip], text: &str, now: i64) -> Vec<Item> {
    let q = text.to_lowercase();
    let words: Vec<&str> = q.split_whitespace().collect();
    let mut hits: Vec<&Clip> = list
        .iter()
        .filter(|c| words.iter().all(|w| c.lower.contains(w)))
        .collect();
    hits.sort_by_key(|c| !c.row.pinned);
    hits.into_iter()
        .take(LIMIT)
        .enumerate()
        .map(|(i, c)| item(c, 1000.0 - i as f32, now))
        .collect()
}

/// Replaces the list when still running.
fn install(state: &Mutex<State>, rows: Vec<ClipRow>) {
    let mut st = state.lock();
    if st.store.is_some() {
        st.list = Arc::new(rows.into_iter().map(Clip::from).collect());
        st.loaded = Some(Instant::now());
    }
}

/// Runs `read` between two clipboard sequence numbers taken by `seq` and keeps its answer only
/// when both are equal and known (non-zero). Something copied during the read (a password right
/// after the exclusion check passed for the previous item) is dropped: fail closed.
fn unchanged<T>(seq: impl Fn() -> u32, read: impl FnOnce() -> Option<T>) -> Option<T> {
    let before = seq();
    if before == 0 {
        return None;
    }
    let got = read()?;
    (seq() == before).then_some(got)
}

/// The current clipboard item: its text, owner program and whether it asked to stay out of
/// history. An excluded item (a password) is never read. Blocking.
fn read_item() -> Option<(String, String, bool)> {
    if win::clipboard::excluded_from_history() {
        return Some((String::new(), String::new(), true));
    }
    let text = match win::clipboard::read_text() {
        Ok(Some(t)) => t,
        Ok(None) => return None,
        Err(e) => {
            tracing::warn!(error = %e, "clipboard not read");
            return None;
        }
    };
    Some((text, win::clipboard::owner_exe().unwrap_or_default(), false))
}

/// Reads the current clipboard item and stores it when [`decide`] keeps it; returns the new list.
/// Blocking (clipboard and SQLite).
fn record_blocking(store: &Store, config: &ArcSwap<Config>, cap: usize) -> Option<Vec<ClipRow>> {
    let o = options(&config.load().features.get(ID).cloned().unwrap_or_default());
    let (text, app, excluded) = unchanged(win::clipboard::sequence_number, read_item)?;
    if decide(&text, &app, excluded, o.paused, &o.ignored, CLIP_MAX_CHARS) != Decision::Keep {
        return None;
    }
    store.clip_put(&text, &app, now_ms(), cap);
    store.flush();
    match store.clip_list(cap) {
        Ok(rows) => Some(rows),
        Err(e) => {
            tracing::warn!(error = %e, "clipboard history not reloaded");
            None
        }
    }
}

async fn record(state: Arc<Mutex<State>>) {
    let (store, config, cap) = {
        let st = state.lock();
        match (&st.store, &st.config) {
            (Some(s), Some(c)) => (s.clone(), c.clone(), st.max_items),
            _ => return,
        }
    };
    match tokio::task::spawn_blocking(move || record_blocking(&store, &config, cap)).await {
        Ok(Some(rows)) => install(&state, rows),
        Ok(None) => {}
        Err(e) => tracing::warn!(error = %e, "clipboard record task failed"),
    }
}

impl Clipboard {
    /// Feature with a fixed list, for tests.
    #[cfg(test)]
    fn with(store: Arc<Store>, rows: Vec<ClipRow>) -> Self {
        let f = Self::default();
        {
            let mut st = f.state.lock();
            st.store = Some(store);
            st.max_items = 100;
        }
        install(&f.state, rows);
        f
    }

    /// Forgets row `id` (store and list) and returns the remaining rows for the last query text.
    /// The delete is committed before returning, so the next keystroke's reload cannot bring the
    /// row back from the store's write-behind batch.
    async fn forget(&self, id: i64) -> Result<Vec<Item>, FeatureError> {
        let store = self
            .state
            .lock()
            .store
            .clone()
            .ok_or_else(|| FeatureError::Other("clipboard history is off".into()))?;
        tokio::task::spawn_blocking(move || {
            store.clip_delete(id);
            store.flush();
        })
        .await
        .map_err(|e| FeatureError::Other(format!("clipboard delete failed: {e}")))?;
        let mut st = self.state.lock();
        let list: Vec<Clip> = st.list.iter().filter(|c| c.row.id != id).cloned().collect();
        st.list = Arc::new(list);
        Ok(rows_for(&st.list, &st.text, now_ms()))
    }
}

#[async_trait]
impl Feature for Clipboard {
    fn id(&self) -> &'static str {
        ID
    }
    fn title(&self) -> &'static str {
        "Clipboard history"
    }
    fn version_tag(&self) -> &'static str {
        "v0.0.1"
    }
    fn description(&self) -> &'static str {
        "After `<`: paste something you copied earlier. Stored on this PC only; off by default."
    }
    fn default_enabled(&self) -> bool {
        false
    }
    fn modes(&self) -> &'static [Mode] {
        &[Mode::Clipboard]
    }
    fn settings_schema(&self) -> SettingsSchema {
        SettingsSchema {
            fields: vec![
                Field {
                    key: "max_items".into(),
                    label: "Items kept".into(),
                    help: "Older unpinned items are deleted beyond this number.".into(),
                    kind: FieldKind::Number {
                        min: MIN_MAX as f64,
                        max: MAX_MAX as f64,
                        step: 10.0,
                    },
                    default: serde_json::json!(DEFAULT_MAX),
                    restart: true,
                },
                Field {
                    key: "paused".into(),
                    label: "Pause".into(),
                    help: "Stop recording copies; saved items stay until cleared.".into(),
                    kind: FieldKind::Bool,
                    default: serde_json::json!(false),
                    // Restart so the clipboard watcher stops while paused.
                    restart: true,
                },
                Field {
                    key: "ignored_apps".into(),
                    label: "Ignored apps".into(),
                    help: "Program names whose copies are never saved, such as keepassxc.exe."
                        .into(),
                    kind: FieldKind::StringList,
                    default: serde_json::json!([]),
                    restart: false,
                },
            ],
        }
    }
    fn start(&self, ctx: FeatureCtx) -> Result<(), FeatureError> {
        let o = options(&ctx.options(ID));
        {
            let mut st = self.state.lock();
            *st = State {
                store: Some(ctx.store.clone()),
                config: Some(ctx.config.clone()),
                max_items: o.max_items,
                ..State::default()
            };
        }
        if o.paused {
            return Ok(());
        }
        // Coalesces bursts: one pending change is enough, the handler reads the latest item.
        let (tx, mut rx) = tokio::sync::mpsc::channel::<()>(1);
        let watcher = ClipboardWatcher::start(Box::new(move || {
            let _ = tx.try_send(());
        }))
        .map_err(|e| FeatureError::Start {
            id: ID,
            reason: e.to_string(),
        })?;
        self.state.lock().watcher = Some(watcher);
        let (state, token) = (self.state.clone(), ctx.tasks.token());
        ctx.tasks.spawn(async move {
            loop {
                tokio::select! {
                    () = token.cancelled() => break,
                    got = rx.recv() => match got {
                        Some(()) => record(state.clone()).await,
                        None => break,
                    },
                }
            }
        });
        Ok(())
    }
    fn stop(&self) {
        let watcher = {
            let mut st = self.state.lock();
            std::mem::take(&mut *st).watcher
        };
        // Joins the watcher thread; dropping its callback closes the channel.
        if let Some(w) = watcher {
            w.stop();
        }
    }
    async fn prepare(&self, _input: &Input) {
        let (store, cap) = {
            let st = self.state.lock();
            match &st.store {
                Some(s) if st.loaded.is_none_or(|t| t.elapsed() >= FRESH) => {
                    (s.clone(), st.max_items)
                }
                _ => return,
            }
        };
        match tokio::task::spawn_blocking(move || store.clip_list(cap)).await {
            Ok(Ok(rows)) => install(&self.state, rows),
            Ok(Err(e)) => tracing::warn!(error = %e, "clipboard history not loaded"),
            Err(e) => tracing::warn!(error = %e, "clipboard history task failed"),
        }
    }
    fn query(&self, input: &Input) -> Vec<Item> {
        let list = {
            let mut st = self.state.lock();
            st.text.clone_from(&input.text);
            st.list.clone()
        };
        rows_for(&list, &input.text, now_ms())
    }
    async fn execute(&self, item: &Item, action: Action) -> Result<Outcome, FeatureError> {
        match action.kind {
            ActionKind::Primary => match item.payload["value"].as_str() {
                Some(text) => Ok(Outcome::Paste {
                    text: text.to_owned(),
                    caret_back: 0,
                }),
                None => Err(FeatureError::Other("no clipboard text".into())),
            },
            ActionKind::CopyResult => Ok(Outcome::Copied),
            ActionKind::Custom(name) if name == DELETE => {
                let id = item
                    .id
                    .0
                    .strip_prefix("clip:")
                    .and_then(|n| n.parse::<i64>().ok())
                    .ok_or_else(|| FeatureError::Other("not a clipboard row".into()))?;
                Ok(Outcome::ShowItems {
                    items: self.forget(id).await?,
                })
            }
            _ => Err(FeatureError::Other("unsupported action".into())),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::ctx::{EventSink, TaskScope};
    use providers::hub::ProviderHub;

    struct Sink;
    impl EventSink for Sink {
        fn emit(&self, _: &str, _: serde_json::Value) {}
    }

    fn ctx(paused: bool) -> FeatureCtx {
        let mut cfg = Config::default();
        let mut t = toml::Table::new();
        t.insert("paused".into(), toml::Value::Boolean(paused));
        cfg.features.insert(ID.into(), t);
        FeatureCtx {
            config: Arc::new(ArcSwap::from_pointee(cfg)),
            store: Arc::new(Store::open_in_memory().unwrap()),
            providers: Arc::new(ArcSwap::from_pointee(ProviderHub::new(vec![]))),
            http: reqwest::Client::new(),
            events: Arc::new(Sink),
            tasks: TaskScope::new(),
        }
    }

    fn row(id: i64, text: &str, ts: i64, pinned: bool) -> ClipRow {
        ClipRow {
            id,
            text: text.into(),
            app: "notepad.exe".into(),
            ts,
            pinned,
        }
    }

    fn act(kind: ActionKind) -> Action {
        Action {
            kind,
            confirm_token: None,
        }
    }

    fn input(t: &str) -> Input {
        Input {
            raw: format!("<{t}"),
            text: t.into(),
            mode: Mode::Clipboard,
            seq: 1,
        }
    }

    fn sample() -> Clipboard {
        let now = now_ms();
        Clipboard::with(
            Arc::new(Store::open_in_memory().unwrap()),
            vec![
                row(3, "Meeting at noon\nroom 4", now, false),
                row(2, "cargo test -p features", now - 120_000, false),
                row(1, "pinned address", now - 90_000_000, true),
            ],
        )
    }

    #[test]
    fn pinned_first_then_newest_with_rowid_ids() {
        let rows = sample().query(&input(""));
        let ids: Vec<_> = rows.iter().map(|r| r.id.0.as_str()).collect();
        assert_eq!(ids, ["clip:1", "clip:3", "clip:2"]);
        assert_eq!(rows[1].title, "Meeting at noon");
        assert_eq!(rows[1].subtitle, "notepad.exe - just now");
        assert_eq!(rows[2].subtitle, "notepad.exe - 2 min ago");
        assert_eq!(rows[0].subtitle, "notepad.exe - 1 d ago");
        assert_eq!(rows[0].kind, ItemKind::Clip);
        assert_eq!(rows[0].source, "clipboard");
        assert_eq!(
            rows[0].actions,
            [
                ActionKind::Primary,
                ActionKind::CopyResult,
                ActionKind::Custom("delete".into())
            ]
        );
    }

    #[test]
    fn every_word_must_match_case_insensitive() {
        let f = sample();
        let ids =
            |q: &str| -> Vec<String> { f.query(&input(q)).into_iter().map(|r| r.id.0).collect() };
        assert_eq!(ids("ROOM noon"), ["clip:3"]);
        assert_eq!(ids("cargo"), ["clip:2"]);
        assert!(ids("cargo noon").is_empty());
    }

    #[test]
    fn title_is_first_line_capped() {
        let long = format!("\n  {}\nsecond", "x".repeat(200));
        let f = Clipboard::with(
            Arc::new(Store::open_in_memory().unwrap()),
            vec![row(1, &long, now_ms(), false)],
        );
        assert_eq!(f.query(&input(""))[0].title, "x".repeat(TITLE_CHARS));
    }

    #[test]
    fn age_buckets() {
        assert_eq!(age(59_000, 0), "just now");
        assert_eq!(age(60_000, 0), "1 min ago");
        assert_eq!(age(7_200_000, 0), "2 h ago");
        assert_eq!(age(3 * 86_400_000, 0), "3 d ago");
        assert_eq!(age(0, 5_000), "just now");
    }

    #[tokio::test]
    async fn enter_pastes_and_delete_forgets() {
        let store = Arc::new(Store::open_in_memory().unwrap());
        store.clip_put("one", "a.exe", 1, 100);
        store.clip_put("two", "a.exe", 2, 100);
        store.flush();
        let f = Clipboard::with(store.clone(), store.clip_list(100).unwrap());
        let rows = f.query(&input(""));
        let out = f.execute(&rows[0], act(ActionKind::Primary)).await;
        assert_eq!(
            out.unwrap(),
            Outcome::Paste {
                text: "two".into(),
                caret_back: 0
            }
        );
        let out = f
            .execute(&rows[0], act(ActionKind::Custom("delete".into())))
            .await
            .unwrap();
        let Outcome::ShowItems { items } = out else {
            panic!("expected rows");
        };
        assert_eq!(items.len(), 1);
        assert_eq!(items[0].title, "one");
        store.flush();
        let left: Vec<_> = store
            .clip_list(10)
            .unwrap()
            .into_iter()
            .map(|r| r.text)
            .collect();
        assert_eq!(left, ["one"]);
    }

    #[tokio::test]
    async fn delete_is_committed_before_the_rows_return() {
        let store = Arc::new(Store::open_in_memory().unwrap());
        store.clip_put("one", "a.exe", 1, 100);
        store.clip_put("two", "a.exe", 2, 100);
        store.flush();
        let f = Clipboard::with(store.clone(), store.clip_list(100).unwrap());
        let rows = f.query(&input(""));
        f.execute(&rows[0], act(ActionKind::Custom("delete".into())))
            .await
            .unwrap();
        // No flush here: the reload on the next keystroke must not bring the row back.
        let left: Vec<_> = store
            .clip_list(10)
            .unwrap()
            .into_iter()
            .map(|r| r.text)
            .collect();
        assert_eq!(left, ["one"]);
    }

    #[tokio::test]
    async fn delete_keeps_the_typed_filter() {
        let now = now_ms();
        let f = Clipboard::with(
            Arc::new(Store::open_in_memory().unwrap()),
            vec![
                row(3, "alpha one", now, false),
                row(2, "beta", now - 1, false),
                row(1, "alpha two", now - 2, false),
            ],
        );
        let rows = f.query(&input("alpha"));
        assert_eq!(rows.len(), 2);
        let out = f
            .execute(&rows[0], act(ActionKind::Custom("delete".into())))
            .await
            .unwrap();
        let Outcome::ShowItems { items } = out else {
            panic!("expected rows");
        };
        let ids: Vec<_> = items.into_iter().map(|r| r.id.0).collect();
        assert_eq!(ids, ["clip:1"]);
    }

    #[test]
    fn a_copy_during_the_read_is_dropped() {
        let n = std::cell::Cell::new(7);
        assert_eq!(unchanged(|| n.get(), || Some("text")), Some("text"));
        let racing = || {
            n.set(8);
            Some("password")
        };
        assert_eq!(unchanged(|| n.get(), racing), None);
        // An unknown sequence number (0) is never trusted.
        assert_eq!(unchanged(|| 0, || Some("text")), None);
    }

    #[tokio::test]
    async fn paused_start_runs_nothing_and_stop_clears() {
        let c = ctx(true);
        c.store.clip_put("kept", "a.exe", 1, 100);
        c.store.flush();
        let f = Clipboard::default();
        f.start(c.clone()).unwrap();
        assert!(f.state.lock().watcher.is_none());
        assert_eq!(c.tasks.active(), 0);
        f.prepare(&input("")).await;
        assert_eq!(f.query(&input("")).len(), 1);
        f.stop();
        assert!(f.query(&input("")).is_empty());
        f.prepare(&input("")).await;
        assert!(f.query(&input("")).is_empty());
    }

    #[tokio::test]
    #[ignore = "needs a Windows desktop session for the clipboard watcher"]
    async fn running_start_stop_joins_watcher_and_tasks() {
        let c = ctx(false);
        let f = Clipboard::default();
        f.start(c.clone()).unwrap();
        assert!(f.state.lock().watcher.is_some());
        assert_eq!(c.tasks.active(), 1);
        f.stop();
        c.tasks.shutdown().await;
        assert!(f.state.lock().watcher.is_none());
        assert_eq!(c.tasks.active(), 0);
    }

    #[test]
    fn options_clamp_and_defaults() {
        let o = options(&toml::Table::new());
        assert_eq!((o.max_items, o.paused, o.ignored.len()), (100, false, 0));
        let t: toml::Table = "max_items = 5000\npaused = true\nignored_apps = [\"a.exe\"]"
            .parse()
            .unwrap();
        let o = options(&t);
        assert_eq!((o.max_items, o.paused), (500, true));
        assert_eq!(o.ignored, ["a.exe"]);
    }

    #[test]
    fn off_by_default_and_restart_fields() {
        let f = Clipboard::default();
        assert!(!f.default_enabled());
        assert!(f.needs_restart_for(&["max_items".into()]));
        assert!(f.needs_restart_for(&["paused".into()]));
        assert!(!f.needs_restart_for(&["ignored_apps".into()]));
    }
}
