//! Snippet list for the Settings editor: read, save and show the file in Explorer.
use super::blocking;
use crate::error::CommandError;
use features::snippets::file::{self, Snippet};
use serde::Serialize;
use std::path::{Path, PathBuf};

/// The snippet file and its entries.
#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SnippetsView {
    /// Full path of `snippets.toml`.
    path: String,
    snippets: Vec<Snippet>,
}

fn path() -> Result<PathBuf, CommandError> {
    launcher_core::config::snippets_path()
        .map_err(|e| CommandError::new("snippets_path", e.to_string()))
}

/// A snippet error naming the file, so the Settings message says which file to fix.
fn failed(p: &Path, e: file::SnippetError) -> CommandError {
    CommandError::new("snippets_failed", format!("{}: {e}", p.display()))
}

/// Reads the snippet file (creating the examples on first use).
#[tauri::command]
pub async fn snippets_get() -> Result<SnippetsView, CommandError> {
    blocking(|| {
        let p = path()?;
        let snippets = file::load_or_create(&p).map_err(|e| failed(&p, e))?;
        Ok(SnippetsView {
            path: p.display().to_string(),
            snippets,
        })
    })
    .await
}

/// Replaces the snippet file with `list`. The feature reloads on its next query.
#[tauri::command]
pub async fn snippets_save(list: Vec<Snippet>) -> Result<(), CommandError> {
    blocking(move || {
        let p = path()?;
        file::write(&p, &list).map_err(|e| failed(&p, e))
    })
    .await
}

/// Shows the snippet file selected in Explorer, creating it first when missing. A file that does
/// not parse is still shown, so it can be fixed.
#[tauri::command]
pub async fn snippets_reveal() -> Result<(), CommandError> {
    blocking(|| {
        let p = path()?;
        if !p.exists() {
            file::load_or_create(&p).map_err(|e| failed(&p, e))?;
        }
        index_apps::launch::reveal_path(&p)
            .map_err(|e| CommandError::new("launch_failed", format!("{e:#}")))
    })
    .await
}
