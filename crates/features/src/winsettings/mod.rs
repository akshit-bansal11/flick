//! Windows Settings pages and the dark mode switch, in the `>` list and in plain search. A page
//! row opens its `ms-settings:` URI; a toggle row writes the personalisation registry values.
//! Nothing runs until a row is picked, so the feature holds no state beyond the last toggle result.

pub mod pages;

use crate::ctx::FeatureCtx;
use crate::error::FeatureError;
use crate::feature::Feature;
use crate::schema::SettingsSchema;
use async_trait::async_trait;
use launcher_core::matcher::keyword_score;
use launcher_core::{Action, ActionKind, Input, Item, ItemId, ItemKind, Mode, Outcome};
use pages::PAGES;
use parking_lot::Mutex;
use win::personalize::DarkMode;

/// Rows returned at most.
const LIMIT: usize = 5;
/// Page rows rank a little below exact app and command hits.
const SCORE_SCALE: f32 = 0.9;

/// A dark mode row: id, title, aliases, action.
struct Toggle {
    id: &'static str,
    title: &'static str,
    aliases: &'static [&'static str],
    mode: DarkMode,
}

static TOGGLES: &[Toggle] = &[
    Toggle {
        id: "dark_on",
        title: "Dark mode on",
        aliases: &["dark mode on", "dark on", "dark theme"],
        mode: DarkMode::On,
    },
    Toggle {
        id: "dark_off",
        title: "Dark mode off",
        aliases: &["dark mode off", "dark off", "light mode", "light theme"],
        mode: DarkMode::Off,
    },
    Toggle {
        id: "dark_toggle",
        title: "Toggle dark mode",
        aliases: &[
            "toggle dark mode",
            "toggle dark",
            "toggle theme",
            "dark mode",
        ],
        mode: DarkMode::Toggle,
    },
];

/// The dark mode action for a toggle id.
pub fn toggle_mode(id: &str) -> Option<DarkMode> {
    TOGGLES.iter().find(|t| t.id == id).map(|t| t.mode)
}

fn best(q: &str, title: &str, aliases: &[&str]) -> Option<f32> {
    std::iter::once(title)
        .chain(aliases.iter().copied())
        .filter_map(|k| keyword_score(q, k))
        .max_by(f32::total_cmp)
}

/// Rows for typed `text`: pages and toggles, best first, at most [`LIMIT`]. Empty text gives none.
/// `dark` is the result of the last toggle, shown in the toggle subtitles.
pub fn rows_for(text: &str, dark: Option<bool>) -> Vec<Item> {
    let q = text.trim();
    if q.is_empty() {
        return Vec::new();
    }
    let state = match dark {
        Some(true) => "Dark mode is on",
        Some(false) => "Dark mode is off",
        None => "Switch between dark and light",
    };
    let mut hits: Vec<Item> = Vec::new();
    for p in PAGES {
        if let Some(s) = best(q, p.title, p.aliases) {
            hits.push(Item {
                id: ItemId(format!("winset:{}", p.id)),
                kind: ItemKind::Command,
                title: p.title.into(),
                subtitle: "Windows Settings".into(),
                icon: None,
                score: s * SCORE_SCALE,
                source: "winsettings".into(),
                actions: vec![ActionKind::Primary],
                payload: serde_json::json!({ "uri": p.uri }),
            });
        }
    }
    for t in TOGGLES {
        if let Some(s) = best(q, t.title, t.aliases) {
            hits.push(Item {
                id: ItemId(format!("winset:{}", t.id)),
                kind: ItemKind::Command,
                title: t.title.into(),
                subtitle: state.into(),
                icon: None,
                score: s * SCORE_SCALE,
                source: "winsettings".into(),
                actions: vec![ActionKind::Primary],
                payload: serde_json::json!({ "toggle": t.id }),
            });
        }
    }
    hits.sort_by(|a, b| b.score.total_cmp(&a.score).then(a.id.0.cmp(&b.id.0)));
    hits.truncate(LIMIT);
    hits
}

/// Windows Settings jumps and dark mode.
#[derive(Default)]
pub struct WinSettings {
    /// Result of the last dark mode toggle, `Some(true)` for dark.
    dark: Mutex<Option<bool>>,
}

#[async_trait]
impl Feature for WinSettings {
    fn id(&self) -> &'static str {
        "winsettings"
    }
    fn title(&self) -> &'static str {
        "Windows Settings"
    }
    fn version_tag(&self) -> &'static str {
        "v0.0.1"
    }
    fn description(&self) -> &'static str {
        "Jump to any Windows Settings page and switch dark mode on, off or back."
    }
    fn default_enabled(&self) -> bool {
        true
    }
    fn modes(&self) -> &'static [Mode] {
        &[Mode::Command]
    }
    fn settings_schema(&self) -> SettingsSchema {
        SettingsSchema::default()
    }
    fn start(&self, _ctx: FeatureCtx) -> Result<(), FeatureError> {
        Ok(())
    }
    fn stop(&self) {
        *self.dark.lock() = None;
    }
    fn query(&self, input: &Input) -> Vec<Item> {
        rows_for(&input.text, *self.dark.lock())
    }
    async fn execute(&self, item: &Item, action: Action) -> Result<Outcome, FeatureError> {
        if action.kind != ActionKind::Primary {
            return Err(FeatureError::Other("unsupported action".into()));
        }
        if let Some(uri) = item.payload["uri"].as_str() {
            let uri = uri.to_owned();
            tokio::task::spawn_blocking(move || {
                index_apps::launch::open_path(std::path::Path::new(&uri))
            })
            .await
            .map_err(|e| FeatureError::Other(format!("Could not open Settings: {e}")))?
            .map_err(|e| FeatureError::Other(format!("Could not open Settings: {e}")))?;
            return Ok(Outcome::HideLauncher);
        }
        let mode = item.payload["toggle"]
            .as_str()
            .and_then(toggle_mode)
            .ok_or_else(|| FeatureError::Other("unknown settings row".into()))?;
        let dark = tokio::task::spawn_blocking(move || win::personalize::set_dark_mode(mode))
            .await
            .map_err(|e| FeatureError::Other(format!("Could not change dark mode: {e}")))?
            .map_err(|e| FeatureError::Other(format!("Could not change dark mode: {e}")))?;
        *self.dark.lock() = Some(dark);
        Ok(Outcome::Done)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_uri_is_ms_settings_and_ids_are_unique() {
        let mut ids = std::collections::HashSet::new();
        for p in PAGES {
            assert!(p.uri.starts_with("ms-settings:"), "{}", p.id);
            assert!(ids.insert(p.id), "duplicate id {}", p.id);
        }
        assert!(PAGES.len() >= 80);
        for t in TOGGLES {
            assert!(ids.insert(t.id), "duplicate id {}", t.id);
        }
    }

    #[test]
    fn empty_text_gives_no_rows() {
        assert!(rows_for("  ", None).is_empty());
    }

    #[test]
    fn ranks_exact_and_prefix_matches_first_and_caps_rows() {
        let rows = rows_for("bluetooth", None);
        assert_eq!(rows[0].id.0, "winset:bluetooth");
        assert!(rows.len() <= LIMIT);
        assert!(rows.windows(2).all(|w| w[0].score >= w[1].score));
        assert_eq!(rows_for("wifi", None)[0].id.0, "winset:wifi");
    }

    #[test]
    fn dark_mode_rows_carry_the_last_state() {
        let rows = rows_for("toggle dark mode", Some(true));
        assert_eq!(rows[0].id.0, "winset:dark_toggle");
        assert_eq!(rows[0].subtitle, "Dark mode is on");
        assert_eq!(rows_for("light mode", None)[0].id.0, "winset:dark_off");
    }

    #[test]
    fn toggle_ids_map_to_modes() {
        assert_eq!(toggle_mode("dark_on"), Some(DarkMode::On));
        assert_eq!(toggle_mode("dark_off"), Some(DarkMode::Off));
        assert_eq!(toggle_mode("dark_toggle"), Some(DarkMode::Toggle));
        assert_eq!(toggle_mode("wifi"), None);
    }

    #[test]
    fn stop_forgets_the_last_toggle() {
        let w = WinSettings::default();
        *w.dark.lock() = Some(true);
        w.stop();
        assert_eq!(*w.dark.lock(), None);
    }
}
