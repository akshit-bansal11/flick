//! Ask key bindings (`[keys]` in config). Rust checks the shape of a chord only; reserved-chord
//! and clash rules live in the UI's `shortcuts.ts`, one place.
use super::blocking;
use crate::error::CommandError;
use crate::state::AppState;
use std::collections::BTreeMap;
use std::sync::Arc;
use tauri::State;

/// Ids the user may rebind.
const IDS: [&str; 3] = ["model", "effort", "tabPrev"];
/// Modifier names a chord may carry.
const MODIFIERS: [&str; 4] = ["Ctrl", "Alt", "Shift", "Win"];
/// Longest key name.
const MAX_KEY: usize = 20;

/// True for `+`-joined modifiers (`Ctrl Alt Shift Win`, each at most once) then one non-empty key
/// name of at most 20 characters.
fn valid_chord(chord: &str) -> bool {
    let mut parts: Vec<&str> = chord.split('+').collect();
    let Some(key) = parts.pop() else {
        return false;
    };
    let key_ok = !key.is_empty()
        && key.chars().count() <= MAX_KEY
        && !key.chars().any(|c| c.is_control() || c.is_whitespace());
    let mut seen: Vec<&str> = Vec::new();
    for m in &parts {
        if !MODIFIERS.contains(m) || seen.contains(m) {
            return false;
        }
        seen.push(m);
    }
    key_ok
}

/// Checks a binding map: known ids only; an empty value resets and is dropped.
fn validate(map: BTreeMap<String, String>) -> Result<BTreeMap<String, String>, CommandError> {
    let mut out = BTreeMap::new();
    for (id, chord) in map {
        if !IDS.contains(&id.as_str()) {
            return Err(CommandError::new(
                "invalid_key",
                "that key cannot be rebound",
            ));
        }
        let chord = chord.trim();
        if chord.is_empty() {
            continue;
        }
        if !valid_chord(chord) {
            return Err(CommandError::new("invalid_key", "that is not a key chord"));
        }
        out.insert(id, chord.to_owned());
    }
    Ok(out)
}

/// The saved Ask key overrides (id to chord). Settings only.
#[tauri::command]
pub async fn get_key_bindings(
    state: State<'_, Arc<AppState>>,
) -> Result<BTreeMap<String, String>, CommandError> {
    Ok(state.config.load().keys.clone())
}

/// Replaces the Ask key overrides; an empty value (or an absent id) resets that key. Settings only.
#[tauri::command]
pub async fn set_key_bindings(
    state: State<'_, Arc<AppState>>,
    map: BTreeMap<String, String>,
) -> Result<BTreeMap<String, String>, CommandError> {
    let keys = validate(map)?;
    let s = Arc::clone(&state);
    let saved = keys.clone();
    blocking(move || {
        s.update_config(|cfg| {
            cfg.keys = keys;
            Ok(())
        })
    })
    .await?;
    state.ctx.events.emit(
        "settings://changed",
        serde_json::json!({ "section": "keys" }),
    );
    Ok(saved)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn map(pairs: &[(&str, &str)]) -> BTreeMap<String, String> {
        pairs
            .iter()
            .map(|(k, v)| ((*k).to_owned(), (*v).to_owned()))
            .collect()
    }

    #[test]
    fn good_chords_pass() {
        let ok = validate(map(&[
            ("model", "Ctrl+M"),
            ("effort", "Tab"),
            ("tabPrev", "Alt+Shift+Left"),
        ]))
        .unwrap();
        assert_eq!(ok.len(), 3);
        assert_eq!(ok["effort"], "Tab");
    }

    #[test]
    fn empty_resets() {
        assert!(validate(map(&[("model", "  ")])).unwrap().is_empty());
    }

    #[test]
    fn bad_input_is_refused() {
        for bad in [
            map(&[("tabNext", "Ctrl+Tab")]),
            map(&[("model", "Hyper+K")]),
            map(&[("model", "Ctrl+")]),
            map(&[("model", "Ctrl+Ctrl+K")]),
            map(&[("model", &"K".repeat(200))]),
        ] {
            assert_eq!(validate(bad).unwrap_err().code, "invalid_key");
        }
    }

    #[test]
    fn config_round_trips_keys_and_omits_them_when_empty() {
        let mut cfg = launcher_core::Config::default();
        assert!(serde_json::to_value(&cfg).unwrap().get("keys").is_none());
        cfg.keys = validate(map(&[("model", "Ctrl+M")])).unwrap();
        let back: launcher_core::Config =
            serde_json::from_value(serde_json::to_value(&cfg).unwrap()).unwrap();
        assert_eq!(back.keys["model"], "Ctrl+M");
    }
}
