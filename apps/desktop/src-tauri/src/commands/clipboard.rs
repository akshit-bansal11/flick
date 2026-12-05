//! Clipboard history for the Settings window: clear it.
use super::blocking;
use crate::error::CommandError;
use crate::state::AppState;
use std::sync::Arc;
use tauri::State;

/// Deletes all clipboard history (pinned rows included). The launcher list follows within a
/// second, on its next search. Settings window only.
#[tauri::command]
pub async fn clipboard_clear(state: State<'_, Arc<AppState>>) -> Result<(), CommandError> {
    let s = Arc::clone(&state);
    blocking(move || {
        s.store.clip_clear();
        Ok(())
    })
    .await
}
