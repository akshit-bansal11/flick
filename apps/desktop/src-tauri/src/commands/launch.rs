//! Launch, reveal, copy path and open link.
use crate::error::CommandError;
use crate::state::AppState;
use features::search::program_entry;
use index_apps::AppsError;
use index_apps::launch as ia;
use launcher_core::{Action, ActionKind, Input, Item, Mode, Outcome};
use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::time::{Duration, Instant};
use tauri::{AppHandle, State};
use tauri_plugin_clipboard_manager::ClipboardExt;

/// What an item id points at.
#[derive(Debug, PartialEq, Eq)]
enum IdRef<'a> {
    App(&'a str),
    File(&'a str),
    Other,
}

fn parse_id(id: &str) -> IdRef<'_> {
    if let Some(p) = id.strip_prefix("app:") {
        IdRef::App(p)
    } else if let Some(p) = id.strip_prefix("file:") {
        IdRef::File(p)
    } else {
        IdRef::Other
    }
}

/// Accepts only absolute http and https URLs.
fn check_link(url: &str) -> Result<url::Url, CommandError> {
    let u =
        url::Url::parse(url).map_err(|_| CommandError::new("invalid_url", "not a valid URL"))?;
    match u.scheme() {
        "http" | "https" => Ok(u),
        _ => Err(CommandError::new(
            "invalid_url",
            "only http and https links open",
        )),
    }
}

fn internal(e: impl std::fmt::Display) -> CommandError {
    CommandError::new("internal", e.to_string())
}

fn not_found() -> CommandError {
    CommandError::new("not_found", "that result is no longer available")
}

fn find_item(results: &HashMap<String, Item>, id: &str) -> Result<Item, CommandError> {
    results.get(id).cloned().ok_or_else(not_found)
}

fn item(state: &AppState, id: &str) -> Result<Item, CommandError> {
    find_item(&state.last_results.lock(), id)
}

/// How long a paste waits for the focus to leave the hidden launcher before it restores the
/// window that was in front when the bar opened.
const PASTE_FOCUS_WAIT: Duration = Duration::from_millis(300);

/// A paste the shell still has to type: the text and the Left presses after it.
type PasteJob = (String, usize);

/// `Outcome::Paste` never reaches the UI: it becomes `HideLauncher` plus a paste job for the shell.
fn split_paste(outcome: Outcome) -> (Outcome, Option<PasteJob>) {
    match outcome {
        Outcome::Paste { text, caret_back } => (Outcome::HideLauncher, Some((text, caret_back))),
        other => (other, None),
    }
}

/// True when the bar must close for this outcome.
fn hides_launcher(outcome: &Outcome) -> bool {
    *outcome == Outcome::HideLauncher
}

/// Rust alone closes the bar for a finished command: the page is suspended once hidden, so a page
/// that hid it on the answer would do so on the next show instead (DECISIONS.md). Every command
/// that returns an `Outcome` calls this before it answers, and before any paste.
pub(crate) fn hide_after(app: &AppHandle, outcome: &Outcome) {
    if hides_launcher(outcome) {
        crate::window::hide_now(app);
    }
}

/// Pastes into the window behind the launcher; call after the launcher is hidden. On a blocking
/// thread: waits up to [`PASTE_FOCUS_WAIT`] for the focus to leave the launcher, restores the
/// window recorded on show if it did not, then pastes. Errors are logged without the text.
fn paste_into_previous(app: &AppHandle, (text, caret_back): PasteJob) {
    let launcher = crate::window::launcher_hwnd(app);
    let previous = crate::window::previous_foreground();
    tauri::async_runtime::spawn_blocking(move || {
        if !win::paste::wait_for_foreground_change(launcher, PASTE_FOCUS_WAIT)
            && previous != 0
            && let Err(err) = win::paste::restore_foreground(previous)
        {
            tracing::warn!(%err, "restoring the previous window failed");
        }
        if let Err(err) = win::paste::paste_text(&text, caret_back) {
            tracing::warn!(%err, "paste failed");
        }
    });
}

/// The app entry for a parsing name and whether it is a scanned program (not a real app).
fn app_entry(
    state: &AppState,
    parsing: &str,
) -> Result<(index_apps::AppEntry, bool), CommandError> {
    let find = |l: &[index_apps::AppEntry]| l.iter().find(|a| a.parsing_name == parsing).cloned();
    if let Some(e) = find(&state.app_match.load().entries) {
        return Ok((e, false));
    }
    let set = state.programs.load();
    set.paths
        .iter()
        .any(|p| &**p == parsing)
        .then(|| (program_entry(parsing), true))
        .ok_or_else(not_found)
}

/// True when `parsing` is a scanned program on a removable drive, or is no longer in the current
/// program list (the set can be swapped between lookups). Fails closed: checked here, not only in
/// the UI, so a removable or vanished program never runs elevated, even if the IPC call asks.
fn is_removable_program(state: &AppState, parsing: &str) -> bool {
    let set = state.programs.load();
    set.paths
        .iter()
        .position(|p| &**p == parsing)
        .and_then(|i| set.removable.get(i).copied())
        .unwrap_or(true)
}

/// Ok when `path` still exists; else the `not_found` error shown to the user. Blocking: an
/// index entry can sit on a detached or sleeping drive, so call it from a blocking thread.
fn check_exists(path: &Path) -> Result<(), CommandError> {
    if path.exists() {
        Ok(())
    } else {
        Err(CommandError::new(
            "not_found",
            "That file no longer exists (moved, deleted or on a detached drive).",
        ))
    }
}

/// [`check_exists`] on the blocking pool.
async fn ensure_exists(path: PathBuf) -> Result<(), CommandError> {
    tauri::async_runtime::spawn_blocking(move || check_exists(&path))
        .await
        .map_err(internal)?
}

/// Runs `f` on a blocking thread with COM initialised. A dismissed UAC prompt maps to `Ok(false)`.
async fn blocking_com<F>(f: F) -> Result<bool, CommandError>
where
    F: FnOnce() -> Result<(), AppsError> + Send + 'static,
{
    let r = tauri::async_runtime::spawn_blocking(move || {
        let _com = index_apps::com::ComGuard::new().map_err(AppsError::Enumerate)?;
        f()
    })
    .await
    .map_err(internal)?;
    match r {
        Ok(()) => Ok(true),
        Err(AppsError::Cancelled) => Ok(false),
        Err(e) => Err(CommandError::new("launch_failed", format!("{e:#}"))),
    }
}

fn path_of(it: &Item) -> Option<PathBuf> {
    match parse_id(&it.id.0) {
        IdRef::File(p) => Some(PathBuf::from(p)),
        _ => None,
    }
}

/// The text to copy when the item's action is `CopyResult` (`payload.value`).
fn copy_value(it: &Item) -> Option<String> {
    if !it.actions.contains(&ActionKind::CopyResult) {
        return None;
    }
    it.payload.get("value")?.as_str().map(str::to_owned)
}

/// Launches or opens a result and hides the launcher when appropriate.
#[tauri::command]
pub async fn launch(
    app: AppHandle,
    state: State<'_, Arc<AppState>>,
    item_id: String,
    admin: bool,
) -> Result<Outcome, CommandError> {
    let it = item(&state, &item_id)?;
    let t0 = Instant::now();
    let outcome = match parse_id(&item_id) {
        IdRef::App(parsing) => {
            let (entry, program) = app_entry(&state, parsing)?;
            if program {
                ensure_exists(PathBuf::from(parsing)).await?;
            }
            if admin && !features::search::can_run_as_admin(&entry, program) {
                return Err(CommandError::new(
                    "unsupported",
                    "only .exe and .msi files can run as administrator",
                ));
            }
            if admin && program && is_removable_program(&state, parsing) {
                return Err(CommandError::new(
                    "unsupported",
                    "programs on removable drives cannot run as administrator",
                ));
            }
            let how = if admin {
                ia::LaunchKind::Admin
            } else {
                ia::LaunchKind::Normal
            };
            if blocking_com(move || ia::launch(&entry, how)).await? {
                Outcome::HideLauncher
            } else {
                Outcome::Done // UAC dismissed: stay open
            }
        }
        IdRef::File(p) => {
            let p = PathBuf::from(p);
            ensure_exists(p.clone()).await?;
            blocking_com(move || ia::open_path(&p)).await?;
            Outcome::HideLauncher
        }
        IdRef::Other if it.source == "snip" => {
            let kind = it
                .actions
                .first()
                .and_then(features::snip::SnipFn::from_action)
                .ok_or_else(not_found)?;
            // Hidden before the capture so the bar is not in the snip.
            crate::window::hide_now(&app);
            crate::snip::start(&app, kind);
            Outcome::HideLauncher
        }
        IdRef::Other if it.payload.get("open_settings").is_some() => {
            // A feature row that points at a Settings section (for example "Set up quick capture").
            let section = it.payload["open_settings"].as_str();
            crate::tray::open_settings_window(&app, section).map_err(internal)?;
            Outcome::HideLauncher
        }
        IdRef::Other if copy_value(&it).is_some() => {
            let value = copy_value(&it).unwrap_or_default();
            app.clipboard().write_text(value).map_err(internal)?;
            Outcome::Copied
        }
        IdRef::Other => {
            let f = state.registry.get(&it.source).await.ok_or_else(not_found)?;
            let kind = if admin {
                ActionKind::Admin
            } else {
                ActionKind::Primary
            };
            let action = Action {
                kind,
                confirm_token: None,
            };
            f.execute(&it, action)
                .await
                .map_err(|e| CommandError::new("feature_failed", e.to_string()))?
        }
    };
    let (outcome, paste) = split_paste(outcome);
    if let Outcome::ShowItems { items } = &outcome {
        // The list replaces the results; later Enter/reveal/copy look items up here.
        *state.last_results.lock() = items.iter().map(|i| (i.id.0.clone(), i.clone())).collect();
    }
    tracing::debug!(ms = t0.elapsed().as_millis() as u64, "launch call");
    if hides_launcher(&outcome) {
        record(&state, &it);
    }
    hide_after(&app, &outcome);
    if let Some(job) = paste {
        paste_into_previous(&app, job);
    }
    Ok(outcome)
}

/// Runs a feature-defined action (for example close a window) on an item from the last search.
#[tauri::command]
pub async fn item_action(
    app: AppHandle,
    state: State<'_, Arc<AppState>>,
    item_id: String,
    action: String,
) -> Result<Outcome, CommandError> {
    let it = item(&state, &item_id)?;
    let f = state.registry.get(&it.source).await.ok_or_else(not_found)?;
    let action = Action {
        kind: ActionKind::Custom(action),
        confirm_token: None,
    };
    let outcome = f
        .execute(&it, action)
        .await
        .map_err(|e| CommandError::new("feature_failed", e.to_string()))?;
    let (outcome, paste) = split_paste(outcome);
    if let Outcome::ShowItems { items } = &outcome {
        *state.last_results.lock() = items.iter().map(|i| (i.id.0.clone(), i.clone())).collect();
    }
    hide_after(&app, &outcome);
    if let Some(job) = paste {
        paste_into_previous(&app, job);
    }
    Ok(outcome)
}

/// The input a pick is recorded under. A home row (recent list, nothing typed) gets an empty one so
/// no stale prefix is learned from the last search.
fn record_input(last: Option<Input>, it: &Item) -> Option<Input> {
    if it.payload.get("home").is_some() {
        return Some(Input {
            raw: String::new(),
            text: String::new(),
            mode: Mode::Command,
            seq: 0,
        });
    }
    last
}

/// Frecency (via `on_chosen`) owns history writes; the shell only notifies features.
fn record(state: &AppState, it: &Item) {
    if let Some(input) = record_input(state.last_input.lock().clone(), it) {
        state.registry.on_chosen_all(&input, it);
    }
}

/// Shows a result in Explorer.
#[tauri::command]
pub async fn reveal(state: State<'_, Arc<AppState>>, item_id: String) -> Result<(), CommandError> {
    let it = item(&state, &item_id)?;
    match parse_id(&item_id) {
        IdRef::App(parsing) => {
            let (entry, program) = app_entry(&state, parsing)?;
            // Program entries carry no target; their parsing name is the file path.
            blocking_com(move || {
                if program {
                    ia::reveal_path(Path::new(&entry.parsing_name))
                } else {
                    ia::reveal(&entry)
                }
            })
            .await?;
        }
        IdRef::File(_) => {
            let p = path_of(&it).ok_or_else(not_found)?;
            blocking_com(move || ia::reveal_path(&p)).await?;
        }
        IdRef::Other => return Err(CommandError::new("unsupported", "nothing to reveal")),
    }
    Ok(())
}

/// Copies the path of a Find result to the clipboard.
#[tauri::command]
pub async fn copy_path(
    app: AppHandle,
    state: State<'_, Arc<AppState>>,
    item_id: String,
) -> Result<(), CommandError> {
    let it = item(&state, &item_id)?;
    let p = path_of(&it).ok_or_else(|| CommandError::new("unsupported", "no path to copy"))?;
    app.clipboard()
        .write_text(p.to_string_lossy().into_owned())
        .map_err(internal)
}

/// Copies text the user already sees (an answer or result value). Written with the history-exclusion
/// formats, so Windows clipboard history and cloud sync skip it.
#[tauri::command]
pub async fn copy_text(text: String) -> Result<(), CommandError> {
    tauri::async_runtime::spawn_blocking(move || win::clipboard::write_text(&text))
        .await
        .map_err(internal)?
        .map_err(internal)
}

/// Opens an http(s) link in the default browser. Only called on user click.
#[tauri::command]
pub async fn open_link(url: String) -> Result<(), CommandError> {
    let u = check_link(&url)?;
    blocking_com(move || ia::open_path(Path::new(u.as_str()))).await?;
    Ok(())
}

/// Longest text the web fallback accepts.
const MAX_FALLBACK_TEXT: usize = 500;

/// Trimmed fallback text; `invalid_text` when blank or over [`MAX_FALLBACK_TEXT`] characters.
fn check_fallback_text(text: &str) -> Result<&str, CommandError> {
    let t = text.trim();
    if t.is_empty() || t.chars().count() > MAX_FALLBACK_TEXT {
        return Err(CommandError::new(
            "invalid_text",
            "search text must be 1 to 500 characters",
        ));
    }
    Ok(t)
}

/// Searches the typed text on the first web shortcut. Takes only text, never a URL: the URL is
/// built and opened by the web feature, so its http(s) check applies. Only called on user action.
#[tauri::command]
pub async fn web_search(
    app: AppHandle,
    state: State<'_, Arc<AppState>>,
    text: String,
) -> Result<Outcome, CommandError> {
    let text = check_fallback_text(&text)?;
    let f = state
        .registry
        .get("web")
        .await
        .ok_or_else(|| CommandError::new("unknown_feature", "web shortcuts are off"))?;
    let it = features::web::fallback_item(text)
        .ok_or_else(|| CommandError::new("unsupported", "no web shortcut to search with"))?;
    let action = Action {
        kind: ActionKind::Primary,
        confirm_token: None,
    };
    let outcome = f
        .execute(&it, action)
        .await
        .map_err(|e| CommandError::new("feature_failed", e.to_string()))?;
    hide_after(&app, &outcome);
    Ok(outcome)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn unknown_item_is_not_found() {
        let err = find_item(&HashMap::new(), "win:1").unwrap_err();
        assert_eq!(err.code, "not_found");
    }

    #[test]
    fn paste_hides_the_launcher_and_queues_a_paste_job() {
        let paste = Outcome::Paste {
            text: "x".into(),
            caret_back: 2,
        };
        assert_eq!(
            split_paste(paste),
            (Outcome::HideLauncher, Some(("x".to_owned(), 2)))
        );
    }

    #[test]
    fn only_hide_launcher_hides_the_bar() {
        assert!(hides_launcher(&Outcome::HideLauncher));
        assert!(!hides_launcher(&Outcome::Done));
        assert!(!hides_launcher(&Outcome::Copied));
    }

    #[test]
    fn other_outcomes_pass_through_without_a_paste() {
        for o in [Outcome::Done, Outcome::HideLauncher, Outcome::Copied] {
            assert_eq!(split_paste(o.clone()), (o, None));
        }
    }

    #[test]
    fn fallback_text_bounds() {
        assert!(check_fallback_text("").is_err());
        assert!(check_fallback_text("   ").is_err());
        assert!(check_fallback_text(&"a".repeat(501)).is_err());
        assert_eq!(
            check_fallback_text(&"a".repeat(500)).map(str::len).ok(),
            Some(500)
        );
        assert_eq!(check_fallback_text("  cats ").ok(), Some("cats"));
    }

    #[test]
    fn link_schemes() {
        assert!(check_link("https://example.com/a").is_ok());
        assert!(check_link("http://example.com").is_ok());
        for bad in [
            "file:///c:/x",
            "javascript:alert(1)",
            "ms-settings:",
            "nope",
            "calc.exe",
        ] {
            assert_eq!(check_link(bad).unwrap_err().code, "invalid_url", "{bad}");
        }
    }

    #[test]
    fn missing_file_is_not_found() {
        let dir = std::env::temp_dir().join("flick-launch-test-exists");
        std::fs::create_dir_all(&dir).unwrap();
        assert!(check_exists(&dir).is_ok());
        let err = check_exists(&dir.join("gone.exe")).unwrap_err();
        assert_eq!(err.code, "not_found");
        assert!(err.message.contains("no longer exists"));
    }

    #[test]
    fn id_parsing() {
        assert_eq!(parse_id("app:p.X"), IdRef::App("p.X"));
        assert_eq!(parse_id("file:C:\\a b"), IdRef::File("C:\\a b"));
        assert_eq!(parse_id("calc:1"), IdRef::Other);
    }

    fn item_with(payload: serde_json::Value) -> Item {
        use launcher_core::{ItemId, ItemKind};
        Item {
            id: ItemId("app:x".into()),
            kind: ItemKind::App,
            title: "X".into(),
            subtitle: String::new(),
            icon: None,
            score: 0.0,
            source: "apps".into(),
            actions: vec![],
            payload,
        }
    }

    fn typed() -> Input {
        Input {
            raw: "f code".into(),
            text: "code".into(),
            mode: Mode::Find,
            seq: 7,
        }
    }

    #[test]
    fn record_input_home_row_is_empty_command() {
        let it = item_with(serde_json::json!({ "home": "recent" }));
        let got = record_input(Some(typed()), &it).expect("home row always records");
        assert_eq!(got.raw, "");
        assert_eq!(got.text, "");
        assert_eq!(got.mode, Mode::Command);
        assert!(record_input(None, &it).is_some());
    }

    #[test]
    fn record_input_normal_row_passes_last_through() {
        let it = item_with(serde_json::json!({ "path": "C:\\a" }));
        assert_eq!(record_input(Some(typed()), &it), Some(typed()));
        assert_eq!(record_input(None, &it), None);
    }
}
