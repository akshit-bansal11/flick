//! Window switcher after `@`. Enter brings a window to the front, Ctrl+W closes it. The window
//! list is refreshed in `prepare()` on a blocking thread (at most every 750 ms); `query()` only
//! reads that snapshot.
//!
//! Privacy: row ids are window handles (`win:<hwnd>`), never titles. The feature is a private
//! frecency source, so picks are not recorded.

use crate::ctx::FeatureCtx;
use crate::error::FeatureError;
use crate::feature::Feature;
use crate::schema::SettingsSchema;
use async_trait::async_trait;
use launcher_core::matcher::keyword_score;
use launcher_core::{Action, ActionKind, Input, Item, ItemId, ItemKind, Mode, Outcome};
use parking_lot::Mutex;
use std::time::{Duration, Instant};
use win::error::WinError;
use win::windows::WinInfo;

/// Rows shown at most.
const LIMIT: usize = 16;
/// A snapshot younger than this is reused.
const FRESH: Duration = Duration::from_millis(750);
/// Action name for closing a window.
const CLOSE: &str = "close";

#[derive(Default)]
struct State {
    active: bool,
    /// Windows in z-order, front first.
    list: Vec<WinInfo>,
    taken: Option<Instant>,
    /// Text of the last `query()`, so the rows shown after a close keep the user's filter.
    text: String,
}

/// Open windows.
#[derive(Default)]
pub struct Windows {
    state: Mutex<State>,
}

/// The executable name without a trailing `.exe`.
fn exe_stem(exe: &str) -> &str {
    let n = exe.len();
    if n > 4 && exe.is_char_boundary(n - 4) && exe[n - 4..].eq_ignore_ascii_case(".exe") {
        &exe[..n - 4]
    } else {
        exe
    }
}

fn item(w: &WinInfo, score: f32) -> Item {
    let exe = exe_stem(&w.exe);
    let subtitle = match (exe.is_empty(), w.minimised) {
        (_, false) => exe.to_owned(),
        (true, true) => "Minimised".to_owned(),
        (false, true) => format!("{exe} - Minimised"),
    };
    Item {
        id: ItemId(format!("win:{}", w.hwnd)),
        kind: ItemKind::Window,
        title: w.title.clone(),
        subtitle,
        icon: None,
        score,
        source: "windows".into(),
        actions: vec![ActionKind::Primary, ActionKind::Custom(CLOSE.into())],
        payload: serde_json::json!({ "hwnd": w.hwnd }),
    }
}

/// Rows for `text`: all windows in z-order when empty, else ranked by title and program name.
fn rows_for(list: &[WinInfo], text: &str) -> Vec<Item> {
    let q = text.trim();
    if q.is_empty() {
        return list
            .iter()
            .take(LIMIT)
            .enumerate()
            .map(|(i, w)| item(w, 1000.0 - i as f32))
            .collect();
    }
    let mut hits: Vec<(usize, f32)> = list
        .iter()
        .enumerate()
        .filter_map(|(i, w)| {
            [w.title.as_str(), exe_stem(&w.exe)]
                .into_iter()
                .filter_map(|k| keyword_score(q, k))
                .max_by(f32::total_cmp)
                .map(|s| (i, s))
        })
        .collect();
    hits.sort_by(|a, b| b.1.total_cmp(&a.1).then(a.0.cmp(&b.0)));
    hits.into_iter()
        .take(LIMIT)
        .map(|(i, s)| item(&list[i], s))
        .collect()
}

fn message(e: &WinError) -> String {
    match e {
        WinError::Failed(t) => t.clone(),
        WinError::Denied(_) => "Windows would not bring that window to the front.".into(),
        other => format!("The window action failed: {other}"),
    }
}

impl Windows {
    /// Feature with a fixed window list, for tests.
    #[cfg(test)]
    fn with(list: Vec<WinInfo>) -> Self {
        Self {
            state: Mutex::new(State {
                active: true,
                list,
                taken: Some(Instant::now()),
                text: String::new(),
            }),
        }
    }

    /// Drops `hwnd` from the snapshot and returns the remaining rows for the last query text.
    fn forget(&self, hwnd: isize) -> Vec<Item> {
        let mut st = self.state.lock();
        st.list.retain(|w| w.hwnd != hwnd);
        rows_for(&st.list, &st.text)
    }
}

#[async_trait]
impl Feature for Windows {
    fn id(&self) -> &'static str {
        "windows"
    }
    fn title(&self) -> &'static str {
        "Window switcher"
    }
    fn version_tag(&self) -> &'static str {
        "v0.0.1"
    }
    fn description(&self) -> &'static str {
        "After `@`: switch to an open window, or close it with Ctrl+W."
    }
    fn default_enabled(&self) -> bool {
        true
    }
    fn modes(&self) -> &'static [Mode] {
        &[Mode::Windows]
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
    async fn prepare(&self, _input: &Input) {
        {
            let st = self.state.lock();
            if !st.active || st.taken.is_some_and(|t| t.elapsed() < FRESH) {
                return;
            }
        }
        match tokio::task::spawn_blocking(win::windows::list_windows).await {
            Ok(Ok(list)) => {
                let mut st = self.state.lock();
                // `stop` may have run while the windows were listed.
                if st.active {
                    st.list = list;
                    st.taken = Some(Instant::now());
                }
            }
            Ok(Err(e)) => tracing::warn!(error = %e, "window list not refreshed"),
            Err(e) => tracing::warn!(error = %e, "window list task failed"),
        }
    }
    fn query(&self, input: &Input) -> Vec<Item> {
        let mut st = self.state.lock();
        st.text.clone_from(&input.text);
        rows_for(&st.list, &input.text)
    }
    async fn execute(&self, item: &Item, action: Action) -> Result<Outcome, FeatureError> {
        let hwnd = item.payload["hwnd"]
            .as_i64()
            .ok_or_else(|| FeatureError::Other("no window".into()))? as isize;
        match action.kind {
            ActionKind::Primary => {
                tokio::task::spawn_blocking(move || win::windows::focus(hwnd))
                    .await
                    .map_err(|e| FeatureError::Other(format!("window action failed: {e}")))?
                    .map_err(|e| FeatureError::Other(message(&e)))?;
                Ok(Outcome::HideLauncher)
            }
            ActionKind::Custom(name) if name == CLOSE => {
                tokio::task::spawn_blocking(move || win::windows::close(hwnd))
                    .await
                    .map_err(|e| FeatureError::Other(format!("window action failed: {e}")))?
                    .map_err(|e| FeatureError::Other(message(&e)))?;
                Ok(Outcome::ShowItems {
                    items: self.forget(hwnd),
                })
            }
            _ => Err(FeatureError::Other("unsupported action".into())),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn w(hwnd: isize, title: &str, exe: &str, minimised: bool) -> WinInfo {
        WinInfo {
            hwnd,
            title: title.into(),
            exe: exe.into(),
            minimised,
        }
    }

    fn sample() -> Vec<WinInfo> {
        vec![
            w(1, "main.rs - Visual Studio Code", "Code.exe", false),
            w(2, "Inbox - Mail", "olk.exe", true),
            w(3, "Untitled - Notepad", "notepad.exe", false),
        ]
    }

    fn input(t: &str) -> Input {
        Input {
            raw: t.into(),
            text: t.into(),
            mode: Mode::Windows,
            seq: 1,
        }
    }

    #[test]
    fn empty_text_lists_in_z_order_with_handle_ids() {
        let f = Windows::with(sample());
        let rows = f.query(&input(""));
        let ids: Vec<_> = rows.iter().map(|r| r.id.0.as_str()).collect();
        assert_eq!(ids, ["win:1", "win:2", "win:3"]);
        assert_eq!(rows[0].subtitle, "Code");
        assert_eq!(rows[1].subtitle, "olk - Minimised");
        assert_eq!(rows[0].kind, ItemKind::Window);
        assert_eq!(
            rows[0].actions,
            [ActionKind::Primary, ActionKind::Custom("close".into())]
        );
    }

    #[test]
    fn filters_by_title_or_program_and_ranks() {
        let f = Windows::with(sample());
        let rows = f.query(&input("notepad"));
        assert_eq!(rows.len(), 1);
        assert_eq!(rows[0].id.0, "win:3");
        // Program name matches too.
        assert_eq!(f.query(&input("code"))[0].id.0, "win:1");
        assert!(f.query(&input("zzzz")).is_empty());
        assert_eq!(f.query(&input("mail"))[0].id.0, "win:2");
    }

    #[test]
    fn caps_at_sixteen_rows() {
        let list: Vec<WinInfo> = (0..40).map(|i| w(i, "App", "a.exe", false)).collect();
        assert_eq!(rows_for(&list, "").len(), 16);
        assert_eq!(rows_for(&list, "app").len(), 16);
    }

    #[test]
    fn exe_stem_strips_only_a_trailing_exe() {
        assert_eq!(exe_stem("Code.exe"), "Code");
        assert_eq!(exe_stem("CODE.EXE"), "CODE");
        assert_eq!(exe_stem("exe"), "exe");
        assert_eq!(exe_stem(""), "");
    }

    #[test]
    fn stop_clears_the_snapshot() {
        let f = Windows::with(sample());
        f.stop();
        assert!(f.query(&input("")).is_empty());
    }

    #[tokio::test]
    async fn prepare_keeps_a_fresh_snapshot() {
        let f = Windows::with(sample());
        f.prepare(&input("")).await;
        assert_eq!(f.query(&input("")).len(), 3);
    }

    #[test]
    fn closing_removes_the_row_from_the_list() {
        let f = Windows::with(sample());
        let ids: Vec<_> = f.forget(2).into_iter().map(|r| r.id.0).collect();
        assert_eq!(ids, ["win:1", "win:3"]);
        assert_eq!(f.query(&input("inbox")).len(), 0);
    }

    #[test]
    fn closing_keeps_the_typed_filter() {
        let f = Windows::with(vec![
            w(1, "Docs - Chrome", "chrome.exe", false),
            w(2, "Untitled - Notepad", "notepad.exe", false),
            w(3, "Mail - Chrome", "chrome.exe", false),
        ]);
        assert_eq!(f.query(&input("chrome")).len(), 2);
        let ids: Vec<_> = f.forget(1).into_iter().map(|r| r.id.0).collect();
        assert_eq!(ids, ["win:3"]);
    }
}
