//! The capture folder: where screenshots are saved, its checks and the Settings commands.
use super::blocking;
use crate::error::CommandError;
use crate::state::AppState;
use features::snip::SnipOptions;
use launcher_core::Config;
use launcher_core::brand::APP_DISPLAY_NAME;
use serde::Serialize;
use std::path::{Path, PathBuf};
use std::sync::Arc;
use tauri::{AppHandle, Manager};

/// What Settings shows about the capture folder.
#[derive(Debug, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct CaptureFolderInfo {
    /// The folder captures are saved to.
    pub path: String,
    /// It exists.
    pub exists: bool,
    /// A file can be created in it.
    pub writable: bool,
    /// It is inside the install folder, which the uninstaller deletes.
    pub inside_install: bool,
}

/// The user's Pictures folder.
pub(crate) fn pictures(app: &AppHandle) -> Result<PathBuf, CommandError> {
    app.path().picture_dir().map_err(|e| {
        CommandError::new(
            "invalid_folder",
            format!("Could not find your Pictures folder: {e}"),
        )
    })
}

/// The capture folder: `[features.snip] folder`, or `Pictures\<App>` when empty.
pub fn resolve_folder(cfg: &Config, pictures: &Path) -> PathBuf {
    let folder = SnipOptions::from_config(cfg).folder;
    match folder.trim() {
        "" => ::snip::files::default_dir(pictures, APP_DISPLAY_NAME),
        f => PathBuf::from(f),
    }
}

/// The saved capture folder, resolved.
pub(crate) fn current_folder(app: &AppHandle) -> Result<PathBuf, CommandError> {
    let state = app.state::<Arc<AppState>>();
    Ok(resolve_folder(&state.config.load(), &pictures(app)?))
}

/// The folder the app runs from.
fn install_dir() -> Option<PathBuf> {
    std::env::current_exe()
        .ok()
        .and_then(|p| p.parent().map(Path::to_path_buf))
}

/// True when a file can be created in `dir` (the probe file is removed again). Blocking.
fn writable(dir: &Path) -> bool {
    match ::snip::files::unique_file(dir, ".write-check", "tmp") {
        Ok((path, file)) => {
            drop(file);
            if let Err(err) = std::fs::remove_file(&path) {
                tracing::warn!(%err, "removing the write probe failed");
            }
            true
        }
        Err(_) => false,
    }
}

/// The checks on `path`; `install` is the install folder when known. Blocking.
fn folder_info(path: &Path, install: Option<&Path>) -> CaptureFolderInfo {
    let exists = path.is_dir();
    CaptureFolderInfo {
        path: path.to_string_lossy().into_owned(),
        exists,
        writable: exists && writable(path),
        inside_install: install.is_some_and(|i| ::snip::files::is_inside(path, i)),
    }
}

/// Checks a `folder` option before it is saved: empty (the default) or an absolute folder that
/// exists or can be created (it is created). A folder inside the install folder is allowed;
/// Settings shows the warning from [`capture_folder_info`]. Blocking.
pub(crate) fn check_folder(folder: &str) -> Result<(), CommandError> {
    let folder = folder.trim();
    if folder.is_empty() {
        return Ok(());
    }
    let path = Path::new(folder);
    if !path.is_absolute() {
        return Err(CommandError::new(
            "invalid_folder",
            "Pick a full folder path, for example D:\\Captures.",
        ));
    }
    std::fs::create_dir_all(path).map_err(|e| {
        CommandError::new(
            "invalid_folder",
            format!("Could not use {folder} as the capture folder: {e}"),
        )
    })?;
    if install_dir().is_some_and(|i| ::snip::files::is_inside(path, &i)) {
        tracing::warn!("capture folder is inside the install folder");
    }
    Ok(())
}

/// The capture folder and its checks.
#[tauri::command]
pub async fn capture_folder_info(app: AppHandle) -> Result<CaptureFolderInfo, CommandError> {
    let path = current_folder(&app)?;
    blocking(move || Ok(folder_info(&path, install_dir().as_deref()))).await
}

/// Shows the folder picker over Settings, opened at the current capture folder. Returns the chosen
/// folder, or `null` when cancelled; saving it is the page's job (`set_feature_options`).
#[tauri::command]
pub async fn pick_capture_folder(app: AppHandle) -> Result<Option<String>, CommandError> {
    let start = current_folder(&app)?;
    let owner = app
        .get_webview_window(crate::tray::SETTINGS_LABEL)
        .and_then(|w| w.hwnd().ok())
        .map(|h| h.0 as isize);
    blocking(move || {
        win::dialog::pick_folder(owner, Some(&start))
            .map(|p| p.map(|p| p.to_string_lossy().into_owned()))
            .map_err(|e| CommandError::new("dialog", format!("The folder picker failed: {e}")))
    })
    .await
}

/// Opens the capture folder in Explorer, creating it first.
#[tauri::command]
pub async fn open_capture_folder(app: AppHandle) -> Result<(), CommandError> {
    let dir = current_folder(&app)?;
    blocking(move || {
        let fail = |e: std::io::Error| {
            CommandError::new(
                "open_folder",
                format!("Could not open {}: {e}", dir.display()),
            )
        };
        std::fs::create_dir_all(&dir).map_err(fail)?;
        std::process::Command::new("explorer.exe")
            .arg(&dir)
            .spawn()
            .map(drop)
            .map_err(fail)
    })
    .await
}

#[cfg(test)]
mod tests {
    use super::*;

    fn cfg(folder: &str) -> Config {
        let mut c = Config::default();
        let mut t = toml::Table::new();
        t.insert("folder".into(), folder.into());
        c.features.insert("snip".into(), t);
        c
    }

    #[test]
    fn default_folder_is_pictures_app() {
        let pics = Path::new(r"C:\Users\a\Pictures");
        assert_eq!(
            resolve_folder(&Config::default(), pics),
            pics.join(APP_DISPLAY_NAME)
        );
        assert_eq!(
            resolve_folder(&cfg("  "), pics),
            pics.join(APP_DISPLAY_NAME)
        );
        assert_eq!(
            resolve_folder(&cfg(r"D:\Shots"), pics),
            PathBuf::from(r"D:\Shots")
        );
    }

    #[test]
    fn relative_folder_is_refused() {
        assert!(check_folder("").is_ok());
        assert_eq!(
            check_folder(r"shots\here").unwrap_err().code,
            "invalid_folder"
        );
    }

    #[test]
    fn inside_install_is_detected() {
        let install = Path::new(r"C:\Program Files\App");
        let inside = folder_info(&install.join("captures"), Some(install));
        assert!(inside.inside_install);
        assert!(!inside.exists && !inside.writable);
        let sibling = folder_info(Path::new(r"C:\Program Files\App2"), Some(install));
        assert!(!sibling.inside_install);
        assert!(!folder_info(install, None).inside_install);
    }

    #[test]
    fn temp_folder_is_writable() {
        let dir = std::env::temp_dir();
        let info = folder_info(&dir, None);
        assert!(info.exists && info.writable);
        let json = serde_json::to_value(&info).unwrap();
        assert_eq!(json["insideInstall"], false);
    }
}
