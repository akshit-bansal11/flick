//! Changeable mode prefixes (`[prefixes]` in config). The rules live in `launcher_core::prefixes`.
use super::blocking;
use crate::error::CommandError;
use crate::state::AppState;
use launcher_core::prefixes::validate;
use std::collections::BTreeMap;
use std::sync::Arc;
use tauri::State;

/// The saved prefix changes (mode id to prefix). Settings only.
#[tauri::command]
pub async fn get_prefixes(
    state: State<'_, Arc<AppState>>,
) -> Result<BTreeMap<String, String>, CommandError> {
    Ok(state.config.load().prefixes.clone())
}

/// Replaces the prefix changes; a blank value (or an absent id) restores that default. Settings only.
#[tauri::command]
pub async fn set_prefixes(
    state: State<'_, Arc<AppState>>,
    map: BTreeMap<String, String>,
) -> Result<BTreeMap<String, String>, CommandError> {
    let prefixes = validate(map).map_err(|e| CommandError::new("invalid_prefix", e.to_string()))?;
    let s = Arc::clone(&state);
    let saved = prefixes.clone();
    blocking(move || {
        s.update_config(|cfg| {
            cfg.prefixes = prefixes;
            Ok(())
        })
    })
    .await?;
    state.ctx.events.emit(
        "settings://changed",
        serde_json::json!({ "section": "prefixes" }),
    );
    Ok(saved)
}

#[cfg(test)]
mod tests {
    use launcher_core::prefixes::DEFAULTS;

    /// The UI's mode table holds the same defaults in the same order, so the clash rule here
    /// judges the symbols the bar really uses.
    #[test]
    fn defaults_match_the_ui_mode_table() {
        let ui = include_str!("../../../src/launcher/reducer.ts");
        let table = ui.split("export const MODES").nth(1).unwrap();
        let found: Vec<&str> = table
            .lines()
            .filter_map(|l| l.trim().strip_prefix("prefix: \"")?.strip_suffix("\","))
            .take(DEFAULTS.len())
            .collect();
        assert_eq!(found, DEFAULTS.map(|(_, prefix)| prefix));
        for (mode, _) in DEFAULTS {
            assert!(table.contains(&format!("\n  {mode}: {{")), "{mode}");
        }
    }
}
