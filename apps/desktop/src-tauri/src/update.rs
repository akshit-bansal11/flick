//! App updates: one GitHub release lookup, a daily timer, and an install the user asks for.
//!
//! All of it is one [`Status`], changed only under a lock and sent to the windows as
//! `update://status`. The timer exists only while `check_updates` is on. Nothing is downloaded or
//! installed without a click, and nothing here runs on the keystroke path.
use crate::error::CommandError;
use crate::state::AppState;
use launcher_core::brand::{APP_DISPLAY_NAME, APP_NAME, REPO};
use launcher_core::config::local_data_dir;
use parking_lot::Mutex;
use serde::{Deserialize, Serialize};
use std::path::PathBuf;
use std::sync::Arc;
use std::time::{Duration, SystemTime, UNIX_EPOCH};
use tauri::async_runtime::JoinHandle;
use tauri::{AppHandle, Emitter, Manager};
use tauri_plugin_notification::NotificationExt;
use tauri_plugin_updater::UpdaterExt;

const STALE_SECS: i64 = 24 * 60 * 60;
const STARTUP_DELAY: Duration = Duration::from_secs(20);
/// How often the timer looks at the 24 h gate. Hourly, so a check is never much over a day late.
const TICK: Duration = Duration::from_secs(60 * 60);
const TIMEOUT: Duration = Duration::from_secs(10);
const DOWNLOAD_DEADLINE: Duration = Duration::from_secs(20 * 60);
const MIB: u64 = 1024 * 1024;
const EVENT: &str = "update://status";

/// Persisted in `update.json`.
#[derive(Serialize, Deserialize, Default, Debug, PartialEq, Eq)]
#[serde(default)]
struct Stored {
    /// Last attempt, successful or not: the 24 h gate.
    last_check_unix: i64,
    last_success_unix: Option<i64>,
    notified_version: Option<String>,
    found_version: Option<String>,
    found_url: Option<String>,
}

#[derive(Deserialize)]
struct Release {
    tag_name: String,
    html_url: String,
}

/// A newer release. The page URL stays in Rust.
#[derive(Serialize, Clone, PartialEq, Eq, Debug)]
pub struct Found {
    version: String,
    #[serde(skip)]
    url: String,
}

/// Download progress: a percentage, or MB so far when the total size is unknown.
#[derive(Serialize, Clone, Copy, PartialEq, Eq, Debug)]
#[serde(tag = "unit", content = "value", rename_all = "camelCase")]
pub enum Progress {
    /// 0 to 100.
    Percent(u64),
    /// Whole megabytes received.
    Mb(u64),
}

impl Progress {
    fn of(done: u64, total: Option<u64>) -> Self {
        match total {
            Some(t) if t > 0 => Self::Percent(done.saturating_mul(100).min(t * 100) / t),
            _ => Self::Mb(done / MIB),
        }
    }
}

/// Who asked for a check or an install. Later variants outrank earlier ones.
#[derive(Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Debug)]
pub enum Trigger {
    /// The timer: silent except for one notification per new version.
    Auto,
    /// The Settings window, which shows the outcome itself.
    Settings,
    /// The tray menu, which closes, so every outcome is a notification.
    Tray,
}

/// Where the updater stands.
#[derive(Serialize, Clone, PartialEq, Eq, Debug)]
#[serde(
    tag = "state",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
pub enum Status {
    /// Up to date as of `last_checked`, or never checked.
    Idle { last_checked: Option<i64> },
    /// Asking GitHub. `previous` comes back if nothing new is learnt.
    Checking {
        #[serde(skip)]
        previous: Box<Status>,
        #[serde(skip)]
        trigger: Trigger,
    },
    /// A newer release waits for a click.
    Available(Found),
    /// The signed installer is being fetched.
    Downloading {
        #[serde(flatten)]
        found: Found,
        progress: Progress,
    },
    /// The installer is taking over.
    Installing(Found),
    /// A check the user asked for failed.
    CheckFailed,
    /// Download, verification or installation failed.
    InstallFailed(Found),
}

impl Status {
    fn found(&self) -> Option<&Found> {
        match self {
            Self::Available(f) | Self::Installing(f) | Self::InstallFailed(f) => Some(f),
            Self::Downloading { found, .. } => Some(found),
            Self::Checking { previous, .. } => previous.found(),
            Self::Idle { .. } | Self::CheckFailed => None,
        }
    }

    /// Starts a check; false while one runs or an install is under way. A request that arrives
    /// during a check raises its trigger, so the asker still hears the outcome.
    fn begin_check(&mut self, by: Trigger) -> bool {
        match self {
            Self::Downloading { .. } | Self::Installing(_) => false,
            Self::Checking { trigger, .. } => {
                *trigger = (*trigger).max(by);
                false
            }
            _ => {
                *self = Self::Checking {
                    previous: Box::new(self.clone()),
                    trigger: by,
                };
                true
            }
        }
    }

    /// Ends the running check and returns who it was for. A failure never drops a found update.
    fn finish_check(&mut self, result: Result<Option<Found>, ()>, now: i64) -> Option<Trigger> {
        let Self::Checking { previous, trigger } = self else {
            return None;
        };
        let by = *trigger;
        let previous = (**previous).clone();
        *self = match result {
            Ok(Some(f)) => match previous {
                Self::InstallFailed(old) if by == Trigger::Auto && old.version == f.version => {
                    Self::InstallFailed(f)
                }
                _ => Self::Available(f),
            },
            Ok(None) => Self::Idle {
                last_checked: Some(now),
            },
            Err(()) if by == Trigger::Auto || previous.found().is_some() => previous,
            Err(()) => Self::CheckFailed,
        };
        Some(by)
    }

    /// Starts an install of the offered update; `None` when there is none to start.
    fn begin_install(&mut self) -> Option<Found> {
        let (Self::Available(f) | Self::InstallFailed(f)) = self else {
            return None;
        };
        let found = f.clone();
        *self = Self::Downloading {
            found: found.clone(),
            progress: Progress::Percent(0),
        };
        Some(found)
    }
}

/// Managed state: the status, and the daily timer while `check_updates` is on.
pub struct UpdateState {
    status: Mutex<Status>,
    timer: Mutex<Option<JoinHandle<()>>>,
}

impl UpdateState {
    /// Changes the status and tells the windows. Emits under the lock so events keep their order.
    fn change<R>(&self, app: &AppHandle, f: impl FnOnce(&mut Status) -> R) -> R {
        let mut status = self.status.lock();
        let before = status.clone();
        let out = f(&mut status);
        if *status != before {
            if let Err(err) = app.emit(EVENT, &*status) {
                tracing::warn!(%err, "update status emit failed");
            }
        }
        out
    }
}

/// The status at start: a stored update that is still newer is offered again.
fn restore(stored: &Stored, current: &str) -> Status {
    match &stored.found_version {
        Some(v) if is_newer(v, current) => Status::Available(Found {
            version: v.clone(),
            url: safe_url(stored.found_url.as_deref().unwrap_or_default()),
        }),
        _ => Status::Idle {
            last_checked: stored.last_success_unix,
        },
    }
}

/// Registers the update state.
pub fn init(app: &tauri::App) {
    let status = restore(&read(path()), env!("CARGO_PKG_VERSION"));
    app.manage(UpdateState {
        status: Mutex::new(status),
        timer: Mutex::new(None),
    });
}

/// The current status, for the tray menu.
pub fn status(app: &AppHandle) -> Option<Status> {
    Some(app.try_state::<UpdateState>()?.status.lock().clone())
}

/// Starts the timer after a short delay, off the setup path.
pub fn start(app: &AppHandle) {
    let app = app.clone();
    tauri::async_runtime::spawn(async move {
        tokio::time::sleep(STARTUP_DELAY).await;
        sync_timer(&app);
    });
}

fn checks_on(app: &AppHandle) -> bool {
    app.try_state::<Arc<AppState>>()
        .is_some_and(|s| s.config.load().general.check_updates)
}

/// Starts or stops the daily timer to match `check_updates`. A new timer checks at once if stale.
pub fn sync_timer(app: &AppHandle) {
    let Some(st) = app.try_state::<UpdateState>() else {
        return;
    };
    let mut timer = st.timer.lock();
    if !checks_on(app) {
        if let Some(t) = timer.take() {
            t.abort();
        }
    } else if timer.is_none() {
        let app = app.clone();
        *timer = Some(tauri::async_runtime::spawn(async move {
            loop {
                // Its own task: stopping the timer must not cancel a check half way.
                tauri::async_runtime::spawn(check_if_due(app.clone()));
                tokio::time::sleep(TICK).await;
            }
        }));
    }
}

async fn check_if_due(app: AppHandle) {
    if checks_on(&app) && is_stale(now_unix(), load(path()).await.last_check_unix) {
        check(&app, Trigger::Auto);
    }
}

/// Starts a check unless one is running or an install is under way; returns at once.
fn check(app: &AppHandle, by: Trigger) {
    let Some(st) = app.try_state::<UpdateState>() else {
        return;
    };
    if !st.change(app, |s| s.begin_check(by)) {
        return;
    }
    let app = app.clone();
    tauri::async_runtime::spawn(async move {
        if let Err(err) = tauri::async_runtime::spawn(perform_check(app.clone())).await {
            tracing::warn!(%err, "update check task failed");
            if let Some(st) = app.try_state::<UpdateState>() {
                st.change(&app, |s| s.finish_check(Err(()), now_unix()));
            }
        }
    });
}

async fn perform_check(app: AppHandle) {
    let Some(st) = app.try_state::<UpdateState>() else {
        return;
    };
    let p = path();
    let mut stored = load(p.clone()).await;
    let now = now_unix();
    stored.last_check_unix = now;
    let result = fetch_latest().await;
    match &result {
        Ok(found) => {
            stored.last_success_unix = Some(now);
            stored.found_version = found.as_ref().map(|f| f.version.clone());
            stored.found_url = found.as_ref().map(|f| f.url.clone());
        }
        Err(err) => tracing::warn!(%err, "update check failed"),
    }
    let outcome = result.map_err(|_| ());
    let Some(by) = st.change(&app, |s| s.finish_check(outcome.clone(), now)) else {
        return;
    };
    match outcome {
        Ok(Some(f)) => {
            let new = stored.notified_version.as_deref() != Some(f.version.as_str());
            if by == Trigger::Tray || (by == Trigger::Auto && new) {
                toast(
                    &app,
                    format!("{APP_DISPLAY_NAME} {} is available", f.version),
                    "Install it from Settings > General or the tray menu.",
                );
            }
            stored.notified_version = Some(f.version);
        }
        Ok(None) if by == Trigger::Tray => toast(
            &app,
            APP_DISPLAY_NAME.to_string(),
            "You're on the latest version",
        ),
        Err(()) if by == Trigger::Tray => toast(
            &app,
            APP_DISPLAY_NAME.to_string(),
            "Couldn't check for updates",
        ),
        _ => {}
    }
    save(p, stored).await;
}

/// Tray menu's update item: installs the offered update, otherwise checks now.
pub fn on_tray(app: &AppHandle) {
    if matches!(
        status(app),
        Some(Status::Available(_) | Status::InstallFailed(_))
    ) {
        start_install(app, Trigger::Tray);
    } else {
        check(app, Trigger::Tray);
    }
}

/// Single flight: does nothing unless an update is waiting. Every way out of the install task,
/// a panic included, ends in [`Status::InstallFailed`].
fn start_install(app: &AppHandle, by: Trigger) {
    let Some(st) = app.try_state::<UpdateState>() else {
        return;
    };
    let Some(found) = st.change(app, Status::begin_install) else {
        return;
    };
    if by == Trigger::Tray {
        toast(
            app,
            format!("Downloading {APP_DISPLAY_NAME} {}…", found.version),
            "It restarts by itself when the update is installed.",
        );
    }
    let app = app.clone();
    tauri::async_runtime::spawn(async move {
        let task = tauri::async_runtime::spawn(install(app.clone(), found.clone()));
        match task.await {
            Ok(Ok(())) => return,
            Ok(Err(err)) => tracing::warn!(?err, "update install failed"),
            Err(err) => tracing::warn!(%err, "update install task failed"),
        }
        let url = found.url.clone();
        if let Some(st) = app.try_state::<UpdateState>() {
            st.change(&app, |s| *s = Status::InstallFailed(found));
        }
        if by == Trigger::Tray {
            toast(
                &app,
                APP_DISPLAY_NAME.to_string(),
                "Couldn't install the update. Opening the download page.",
            );
            if let Err(err) = crate::commands::launch::open_link(url).await {
                tracing::warn!(?err, "opening release page failed");
            }
        }
    });
}

/// Downloads, verifies and installs the signed update. On Windows the app exits (after the same
/// shutdown as a normal quit) and the passive installer relaunches it, so success never returns.
async fn install(app: AppHandle, found: Found) -> anyhow::Result<()> {
    let handle = app.clone();
    let updater = app
        .updater_builder()
        .on_before_exit(move || {
            // This hook runs inside the tokio task that called `install`, and `shutdown` uses
            // `block_on`, which panics when called from a runtime thread. A plain OS thread has
            // no runtime, so run it there and wait. The other callers (the `RunEvent::Exit`
            // handler for a normal or tray quit) run on the main thread already.
            let handle = handle.clone();
            if std::thread::spawn(move || crate::state::shutdown(&handle))
                .join()
                .is_err()
            {
                tracing::warn!("shutdown before update panicked");
            }
        })
        .build()?;
    let (update, bytes) = tokio::time::timeout(DOWNLOAD_DEADLINE, async {
        let Some(update) = updater.check().await? else {
            anyhow::bail!("no signed update published yet");
        };
        let mut done = 0u64;
        // `download` verifies the signature before returning the bytes.
        let bytes = update
            .download(
                |chunk, total| {
                    done = done.saturating_add(chunk as u64);
                    let next = Progress::of(done, total);
                    if let Some(st) = app.try_state::<UpdateState>() {
                        // Emits only when the whole percent or megabyte changes.
                        st.change(&app, |s| {
                            if let Status::Downloading { progress, .. } = s {
                                *progress = next;
                            }
                        });
                    }
                },
                || {},
            )
            .await?;
        Ok::<_, anyhow::Error>((update, bytes))
    })
    .await??;
    if let Some(st) = app.try_state::<UpdateState>() {
        st.change(&app, |s| *s = Status::Installing(found));
    }
    update.install(bytes)?;
    app.restart()
}

/// The status for the Settings window.
#[tauri::command]
pub async fn get_update_status(app: AppHandle) -> Result<Status, CommandError> {
    status(&app).ok_or_else(|| CommandError::new("not_available", "updates are not ready"))
}

/// "Check now": ignores the setting and the 24 h gate. The outcome arrives as an event.
#[tauri::command]
pub async fn check_for_updates(app: AppHandle) -> Result<(), CommandError> {
    check(&app, Trigger::Settings);
    Ok(())
}

/// "Install": only ever on a click, and only the update Rust already holds.
#[tauri::command]
pub async fn install_update(app: AppHandle) -> Result<(), CommandError> {
    start_install(&app, Trigger::Settings);
    Ok(())
}

/// Opens the offered release's page. The URL comes from Rust, never from the WebView.
#[tauri::command]
pub async fn open_update_page(app: AppHandle) -> Result<(), CommandError> {
    let url = status(&app)
        .and_then(|s| s.found().map(|f| f.url.clone()))
        .ok_or_else(|| CommandError::new("not_available", "no update is waiting"))?;
    crate::commands::launch::open_link(url).await
}

fn path() -> Option<PathBuf> {
    local_data_dir().ok().map(|d| d.join("update.json"))
}

fn now_unix() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map_or(0, |d| i64::try_from(d.as_secs()).unwrap_or(0))
}

/// True when the last check is over 24 h old (or the clock went backwards).
fn is_stale(now: i64, last: i64) -> bool {
    last > now || now - last >= STALE_SECS
}

/// `MAJOR.MINOR.PATCH` of a plain release tag; `None` for garbage or a pre-release.
fn parse_version(tag: &str) -> Option<(u64, u64, u64)> {
    let t = tag.trim().trim_start_matches('v');
    if t.contains('-') {
        return None;
    }
    let core = t.split('+').next()?;
    let mut it = core.split('.');
    let v = (
        it.next()?.parse().ok()?,
        it.next()?.parse().ok()?,
        it.next()?.parse().ok()?,
    );
    it.next().is_none().then_some(v)
}

fn is_newer(tag: &str, current: &str) -> bool {
    match (parse_version(tag), parse_version(current)) {
        (Some(a), Some(b)) => a > b,
        _ => false,
    }
}

fn releases_prefix() -> String {
    format!("https://github.com/{REPO}/releases/")
}

/// The release page from GitHub when it is on our repo, else the latest-release page.
fn safe_url(html_url: &str) -> String {
    let prefix = releases_prefix();
    if html_url.starts_with(&prefix) {
        html_url.to_string()
    } else {
        format!("{prefix}latest")
    }
}

async fn fetch_latest() -> anyhow::Result<Option<Found>> {
    let client = reqwest::Client::builder()
        .timeout(TIMEOUT)
        .user_agent(format!("{APP_NAME}/{}", env!("CARGO_PKG_VERSION")))
        .build()?;
    let resp = client
        .get(format!(
            "https://api.github.com/repos/{REPO}/releases/latest"
        ))
        .header(reqwest::header::ACCEPT, "application/vnd.github+json")
        .send()
        .await?;
    if resp.status() == reqwest::StatusCode::NOT_FOUND {
        return Ok(None);
    }
    let rel: Release = resp.error_for_status()?.json().await?;
    if !is_newer(&rel.tag_name, env!("CARGO_PKG_VERSION")) {
        return Ok(None);
    }
    Ok(Some(Found {
        version: rel.tag_name.trim_start_matches('v').to_string(),
        url: safe_url(&rel.html_url),
    }))
}

fn toast(app: &AppHandle, title: String, body: &str) {
    if let Err(err) = app.notification().builder().title(title).body(body).show() {
        tracing::warn!(%err, "update notification failed");
    }
}

fn read(p: Option<PathBuf>) -> Stored {
    p.and_then(|p| std::fs::read(p).ok())
        .and_then(|b| serde_json::from_slice(&b).ok())
        .unwrap_or_default()
}

async fn load(p: Option<PathBuf>) -> Stored {
    tauri::async_runtime::spawn_blocking(move || read(p))
        .await
        .unwrap_or_default()
}

async fn save(p: Option<PathBuf>, stored: Stored) {
    let Some(p) = p else { return };
    let res = tauri::async_runtime::spawn_blocking(move || -> anyhow::Result<()> {
        std::fs::write(p, serde_json::to_vec(&stored)?)?;
        Ok(())
    })
    .await;
    match res {
        Ok(Ok(())) => {}
        Ok(Err(err)) => tracing::warn!(%err, "saving update state failed"),
        Err(err) => tracing::warn!(%err, "update state task failed"),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn versions() {
        assert!(is_newer("v1.2.4", "1.2.3"));
        assert!(is_newer("2.0.0", "1.9.9"));
        assert!(is_newer("0.10.0", "0.9.0"));
        assert!(!is_newer("1.2.3", "1.2.3"));
        assert!(!is_newer("1.2.2", "1.2.3"));
        assert!(!is_newer("v1.3.0-beta.1", "1.2.3"));
        assert!(is_newer("1.3.0+build5", "1.2.3"));
        for bad in ["", "v", "latest", "1.2", "1.2.3.4", "a.b.c", "1.2.x"] {
            assert!(!is_newer(bad, "0.0.1"), "{bad}");
        }
    }

    #[test]
    fn url_validation() {
        let ok = "https://github.com/akshit-bansal11/flick/releases/tag/v1.0.0";
        assert_eq!(safe_url(ok), ok);
        let fallback = "https://github.com/akshit-bansal11/flick/releases/latest";
        assert_eq!(safe_url("https://evil.example/releases/"), fallback);
        assert_eq!(
            safe_url("https://github.com/akshit-bansal11/flick-evil/releases/x"),
            fallback
        );
        assert_eq!(safe_url(""), fallback);
    }

    #[test]
    fn staleness() {
        let day = STALE_SECS;
        assert!(is_stale(day, 0));
        assert!(is_stale(day + 5, 0));
        assert!(!is_stale(day - 1, 0));
        assert!(!is_stale(100, 100));
        assert!(is_stale(100, 200));
    }

    fn found(v: &str) -> Found {
        Found {
            version: v.into(),
            url: safe_url(""),
        }
    }

    fn idle() -> Status {
        Status::Idle { last_checked: None }
    }

    fn checked(mut s: Status, by: Trigger, result: Result<Option<Found>, ()>) -> Status {
        assert!(s.begin_check(by));
        assert_eq!(s.finish_check(result, 7), Some(by));
        s
    }

    #[test]
    fn check_outcomes() {
        use Trigger::{Auto, Settings};
        let offered = Status::Available(found("9.0.0"));
        assert_eq!(checked(idle(), Auto, Ok(Some(found("9.0.0")))), offered);
        assert_eq!(
            checked(offered.clone(), Auto, Ok(None)),
            Status::Idle {
                last_checked: Some(7)
            }
        );
        assert_eq!(checked(idle(), Auto, Err(())), idle());
        assert_eq!(checked(idle(), Settings, Err(())), Status::CheckFailed);
        assert_eq!(checked(offered.clone(), Auto, Err(())), offered);
        assert_eq!(checked(offered.clone(), Settings, Err(())), offered);
        let failed = Status::InstallFailed(found("9.0.0"));
        assert_eq!(
            checked(failed.clone(), Auto, Ok(Some(found("9.0.0")))),
            failed
        );
        assert_eq!(checked(failed, Settings, Ok(Some(found("9.0.0")))), offered);
    }

    #[test]
    fn a_second_check_only_raises_the_trigger() {
        let mut s = idle();
        assert!(s.begin_check(Trigger::Auto));
        assert!(!s.begin_check(Trigger::Tray));
        assert!(!s.begin_check(Trigger::Settings));
        assert_eq!(s.finish_check(Ok(None), 7), Some(Trigger::Tray));
        assert_eq!(s.finish_check(Ok(None), 8), None);
    }

    #[test]
    fn install_is_single_flight_and_blocks_checks() {
        assert_eq!(idle().begin_install(), None);
        let mut s = Status::Available(found("9.0.0"));
        assert_eq!(s.begin_install(), Some(found("9.0.0")));
        let downloading = s.clone();
        assert_eq!(s.begin_install(), None);
        assert!(!s.begin_check(Trigger::Tray));
        assert_eq!(s.finish_check(Ok(None), 7), None);
        assert_eq!(s, downloading);
        let mut failed = Status::InstallFailed(found("9.0.0"));
        assert!(failed.begin_install().is_some());
    }

    #[test]
    fn stored_update_is_offered_only_while_newer() {
        let stored: Stored = serde_json::from_str(
            r#"{"last_check_unix":5,"found_version":"1.2.0","found_url":"https://evil.example"}"#,
        )
        .unwrap_or_default();
        assert_eq!(restore(&stored, "1.1.0"), Status::Available(found("1.2.0")));
        assert_eq!(restore(&stored, "1.2.0"), idle());
        assert_eq!(restore(&read(None), "1.0.0"), idle());
    }

    #[test]
    fn progress() {
        assert_eq!(Progress::of(50, Some(200)), Progress::Percent(25));
        assert_eq!(Progress::of(300, Some(200)), Progress::Percent(100));
        assert_eq!(Progress::of(3 * MIB, None), Progress::Mb(3));
        assert_eq!(Progress::of(MIB, Some(0)), Progress::Mb(1));
    }

    #[test]
    fn status_shape_hides_the_url() {
        let downloading = Status::Downloading {
            found: found("9.0.0"),
            progress: Progress::Percent(3),
        };
        assert_eq!(
            serde_json::to_value(downloading).unwrap_or_default(),
            serde_json::json!({
                "state": "downloading",
                "version": "9.0.0",
                "progress": { "unit": "percent", "value": 3 },
            })
        );
        assert_eq!(
            serde_json::to_value(idle()).unwrap_or_default(),
            serde_json::json!({ "state": "idle", "lastChecked": null })
        );
    }
}
