//! Recently opened files on top of the Open (`/`) list. Windows keeps one `.lnk` per recent file
//! in the Recent folder; this feature caches the newest 300 and shows the three newest whose name
//! contains every typed word. The folder is checked, and shortcut targets are resolved, in
//! `prepare()` on a blocking thread; `query()` only reads the cache. Off holds no cache.

use crate::ctx::FeatureCtx;
use crate::error::FeatureError;
use crate::feature::Feature;
use crate::schema::SettingsSchema;
use async_trait::async_trait;
use launcher_core::{Action, ActionKind, Input, Item, ItemId, ItemKind, Mode, Outcome};
use parking_lot::Mutex;
use std::path::{Path, PathBuf};
use std::time::SystemTime;

/// Shortcuts kept in the cache.
const KEEP: usize = 300;
/// Rows shown at most.
const SHOWN: usize = 3;
/// Score of the newest row; each rank costs 0.01, so recent rows sort ahead of files.
const TOP_SCORE: f32 = 2.0;

/// The file a shortcut points at.
#[derive(Debug, Clone, PartialEq, Eq)]
struct Target {
    path: PathBuf,
    is_dir: bool,
}

/// Whether the shortcut's target has been looked up.
#[derive(Debug, Clone, PartialEq, Eq)]
enum Resolved {
    Unknown,
    /// Looked up and not usable (no target, or the file is gone).
    Missing,
    Found(Target),
}

#[derive(Debug, Clone)]
struct Entry {
    name: String,
    name_lc: String,
    lnk: PathBuf,
    mtime: SystemTime,
    target: Resolved,
}

#[derive(Default)]
struct State {
    active: bool,
    dir: Option<PathBuf>,
    mtime: Option<SystemTime>,
    /// Newest first.
    entries: Vec<Entry>,
}

/// Recent files in Open.
#[derive(Default)]
pub struct Recent {
    state: Mutex<State>,
    /// Fixed folder for tests; the real one comes from `win::known_folders::recent_dir`.
    dir_override: Option<PathBuf>,
}

fn mtime(path: &Path) -> Option<SystemTime> {
    std::fs::metadata(path).and_then(|m| m.modified()).ok()
}

/// Newest [`KEEP`] `.lnk` files of `dir`, newest first.
fn list_entries(dir: &Path) -> Vec<Entry> {
    let Ok(rd) = std::fs::read_dir(dir) else {
        return Vec::new();
    };
    let mut out: Vec<Entry> = rd
        .filter_map(Result::ok)
        .filter_map(|e| {
            let lnk = e.path();
            let is_lnk = lnk
                .extension()
                .is_some_and(|x| x.eq_ignore_ascii_case("lnk"));
            if !is_lnk {
                return None;
            }
            let name = lnk.file_stem()?.to_string_lossy().into_owned();
            let mtime = e.metadata().ok()?.modified().ok()?;
            Some(Entry {
                name_lc: name.to_lowercase(),
                name,
                lnk,
                mtime,
                target: Resolved::Unknown,
            })
        })
        .collect();
    out.sort_by_key(|a| std::cmp::Reverse(a.mtime));
    out.truncate(KEEP);
    out
}

/// Indexes of the (at most [`SHOWN`]) newest entries whose name contains every word of `text`,
/// ignoring case. `entries` is newest first. Empty text matches nothing.
fn select(entries: &[Entry], text: &str) -> Vec<usize> {
    let words: Vec<String> = text.split_whitespace().map(str::to_lowercase).collect();
    if words.is_empty() {
        return Vec::new();
    }
    entries
        .iter()
        .enumerate()
        .filter(|(_, e)| {
            !matches!(e.target, Resolved::Missing) && words.iter().all(|w| e.name_lc.contains(w))
        })
        .map(|(i, _)| i)
        .take(SHOWN)
        .collect()
}

fn item(rank: usize, e: &Entry) -> Item {
    let score = TOP_SCORE - 0.01 * rank as f32;
    match &e.target {
        Resolved::Found(t) => {
            let path = t.path.to_string_lossy().into_owned();
            Item {
                id: ItemId(format!("file:{path}")),
                kind: if t.is_dir {
                    ItemKind::Folder
                } else {
                    ItemKind::File
                },
                title: e.name.clone(),
                subtitle: t
                    .path
                    .parent()
                    .map(|p| p.to_string_lossy().into_owned())
                    .unwrap_or_default(),
                icon: None,
                score,
                source: "recent".into(),
                actions: vec![
                    ActionKind::Primary,
                    ActionKind::Location,
                    ActionKind::CopyPath,
                ],
                payload: serde_json::json!({ "path": path }),
            }
        }
        _ => Item {
            id: ItemId(format!("recent:{rank}")),
            kind: ItemKind::File,
            title: e.name.clone(),
            subtitle: "Recent".into(),
            icon: None,
            score,
            source: "recent".into(),
            actions: vec![ActionKind::Primary],
            payload: serde_json::json!({ "lnk": e.lnk.to_string_lossy() }),
        },
    }
}

fn resolve(lnk: &Path) -> Resolved {
    match win::known_folders::lnk_target(lnk) {
        Some(p) if p.exists() => {
            let is_dir = p.is_dir();
            Resolved::Found(Target { path: p, is_dir })
        }
        _ => Resolved::Missing,
    }
}

impl Recent {
    /// Feature reading `dir` instead of the Windows Recent folder.
    #[cfg(test)]
    fn with_dir(dir: PathBuf) -> Self {
        Self {
            state: Mutex::new(State::default()),
            dir_override: Some(dir),
        }
    }

    /// Reloads the shortcut list when the folder changed.
    async fn refresh(&self) {
        let (dir, known) = {
            let st = self.state.lock();
            if !st.active {
                return;
            }
            (st.dir.clone(), st.mtime)
        };
        let fixed = self.dir_override.clone();
        let job = tokio::task::spawn_blocking(move || {
            let dir = match dir.or(fixed) {
                Some(d) => d,
                None => win::known_folders::recent_dir().ok()?,
            };
            let now = mtime(&dir);
            let list = (now != known || now.is_none()).then(|| list_entries(&dir));
            Some((dir, now, list))
        })
        .await;
        let Ok(Some((dir, now, list))) = job else {
            return;
        };
        let mut st = self.state.lock();
        // `stop` may have run while the folder was read.
        if !st.active {
            return;
        }
        st.dir = Some(dir);
        if let Some(list) = list {
            st.mtime = now;
            st.entries = list;
        }
    }

    /// Looks up the targets of the entries `text` would show.
    async fn resolve_shown(&self, text: &str) {
        let todo: Vec<PathBuf> = {
            let st = self.state.lock();
            select(&st.entries, text)
                .into_iter()
                .filter(|&i| st.entries[i].target == Resolved::Unknown)
                .map(|i| st.entries[i].lnk.clone())
                .collect()
        };
        if todo.is_empty() {
            return;
        }
        let done = tokio::task::spawn_blocking(move || {
            todo.into_iter()
                .map(|l| {
                    let r = resolve(&l);
                    (l, r)
                })
                .collect::<Vec<_>>()
        })
        .await;
        let Ok(done) = done else {
            return;
        };
        let mut st = self.state.lock();
        for (lnk, r) in done {
            if let Some(e) = st.entries.iter_mut().find(|e| e.lnk == lnk) {
                e.target = r;
            }
        }
    }
}

#[async_trait]
impl Feature for Recent {
    fn id(&self) -> &'static str {
        "recent"
    }
    fn title(&self) -> &'static str {
        "Recent files"
    }
    fn version_tag(&self) -> &'static str {
        "v0.0.1"
    }
    fn description(&self) -> &'static str {
        "Show the files you opened lately at the top of Open when their name matches."
    }
    fn default_enabled(&self) -> bool {
        true
    }
    fn modes(&self) -> &'static [Mode] {
        &[Mode::Find]
    }
    fn settings_schema(&self) -> SettingsSchema {
        SettingsSchema::default()
    }
    fn start(&self, _ctx: FeatureCtx) -> Result<(), FeatureError> {
        self.state.lock().active = true;
        Ok(())
    }
    fn stop(&self) {
        *self.state.lock() = State::default();
    }
    async fn prepare(&self, input: &Input) {
        if input.text.trim().is_empty() {
            return;
        }
        self.refresh().await;
        self.resolve_shown(&input.text).await;
    }
    fn query(&self, input: &Input) -> Vec<Item> {
        let st = self.state.lock();
        select(&st.entries, &input.text)
            .into_iter()
            .enumerate()
            .map(|(rank, i)| item(rank, &st.entries[i]))
            .collect()
    }
    async fn execute(&self, item: &Item, action: Action) -> Result<Outcome, FeatureError> {
        if action.kind != ActionKind::Primary {
            return Err(FeatureError::Other("unsupported action".into()));
        }
        let path = item.payload["lnk"]
            .as_str()
            .or_else(|| item.payload["path"].as_str())
            .map(PathBuf::from)
            .ok_or_else(|| FeatureError::Other("no recent file".into()))?;
        tokio::task::spawn_blocking(move || index_apps::launch::open_path(&path))
            .await
            .map_err(|e| FeatureError::Other(format!("Could not open the file: {e}")))?
            .map_err(|e| FeatureError::Other(format!("Could not open the file: {e}")))?;
        Ok(Outcome::HideLauncher)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::Duration;

    fn entry(name: &str, age_s: u64) -> Entry {
        Entry {
            name: name.into(),
            name_lc: name.to_lowercase(),
            lnk: PathBuf::from(format!("{name}.lnk")),
            mtime: SystemTime::UNIX_EPOCH + Duration::from_secs(1_000_000 - age_s),
            target: Resolved::Unknown,
        }
    }

    fn input(t: &str) -> Input {
        Input {
            raw: t.into(),
            text: t.into(),
            mode: Mode::Find,
            seq: 1,
        }
    }

    fn loaded(entries: Vec<Entry>) -> Recent {
        let r = Recent::default();
        let mut st = r.state.lock();
        st.active = true;
        st.entries = entries;
        drop(st);
        r
    }

    #[test]
    fn empty_text_matches_nothing() {
        assert!(select(&[entry("a", 0)], "  ").is_empty());
    }

    #[test]
    fn matches_every_word_ignoring_case_and_keeps_newest_first() {
        let list = [
            entry("Budget 2026.xlsx", 1),
            entry("budget notes.txt", 2),
            entry("Holiday.pdf", 3),
        ];
        assert_eq!(select(&list, "BUDGET"), [0, 1]);
        assert_eq!(select(&list, "budget notes"), [1]);
        assert!(select(&list, "budget zzz").is_empty());
    }

    #[test]
    fn caps_at_three_rows() {
        let list: Vec<Entry> = (0..6).map(|i| entry(&format!("doc{i}"), i)).collect();
        assert_eq!(select(&list, "doc"), [0, 1, 2]);
    }

    #[test]
    fn rows_sort_ahead_of_files_by_rank() {
        let r = loaded((0..4).map(|i| entry(&format!("doc{i}"), i)).collect());
        let rows = r.query(&input("doc"));
        assert_eq!(rows.len(), 3);
        assert!(rows.windows(2).all(|w| w[0].score > w[1].score));
        assert!(rows[2].score > 1.0);
        assert_eq!(rows[0].id.0, "recent:0");
        assert_eq!(rows[0].subtitle, "Recent");
    }

    #[test]
    fn resolved_target_gives_a_file_id() {
        let mut e = entry("report", 0);
        e.target = Resolved::Found(Target {
            path: PathBuf::from(r"C:\docs\report.docx"),
            is_dir: false,
        });
        let it = item(0, &e);
        assert_eq!(it.id.0, r"file:C:\docs\report.docx");
        assert_eq!(it.subtitle, r"C:\docs");
        assert_eq!(it.kind, ItemKind::File);
    }

    #[test]
    fn missing_targets_are_skipped() {
        let mut gone = entry("gone", 0);
        gone.target = Resolved::Missing;
        assert_eq!(select(&[gone, entry("gone2", 1)], "gone"), [1]);
    }

    #[test]
    fn stop_empties_the_cache() {
        let r = loaded(vec![entry("doc", 0)]);
        r.stop();
        assert!(r.query(&input("doc")).is_empty());
        assert!(r.state.lock().entries.is_empty());
    }

    #[tokio::test]
    async fn refresh_orders_shortcuts_by_mtime() {
        let dir = tempfile::tempdir().expect("tempdir");
        let old = dir.path().join("old note.lnk");
        let new = dir.path().join("new note.lnk");
        std::fs::write(&old, b"x").expect("write");
        std::fs::write(dir.path().join("skip.txt"), b"x").expect("write");
        std::fs::File::options()
            .write(true)
            .open(&old)
            .expect("open")
            .set_modified(SystemTime::now() - Duration::from_secs(100))
            .expect("mtime");
        std::fs::write(&new, b"x").expect("write");
        let r = Recent::with_dir(dir.path().to_path_buf());
        r.state.lock().active = true;
        r.refresh().await;
        let names: Vec<String> = r
            .state
            .lock()
            .entries
            .iter()
            .map(|e| e.name.clone())
            .collect();
        assert_eq!(names, ["new note", "old note"]);
    }
}
