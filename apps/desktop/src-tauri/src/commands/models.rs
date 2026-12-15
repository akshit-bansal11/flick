//! Model index commands for the settings window. No key data is ever returned.
use super::providers::{entry_of, preset_of};
use crate::error::CommandError;
use crate::state::AppState;
use providers::presets::{Group, PRESETS};
use serde::Serialize;
use std::sync::Arc;
use tauri::State;

/// One model and what is known about it.
#[derive(Debug, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct ModelView {
    /// Model id.
    pub id: String,
    /// Effort levels, low to max; empty when none.
    pub efforts: Vec<String>,
    /// Accepts image input.
    pub image: bool,
    /// Accepts video input.
    pub video: bool,
    /// USD per 1M input tokens, `None` when unknown.
    pub price_in: Option<f64>,
    /// USD per 1M output tokens, `None` when unknown.
    pub price_out: Option<f64>,
}

/// One provider's indexed models.
#[derive(Debug, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct ProviderModels {
    /// Provider id.
    pub id: String,
    /// Display title.
    pub title: String,
    /// Runs on this machine.
    pub local: bool,
    /// When the list was fetched (RFC 3339), if ever.
    pub fetched_at: Option<String>,
    /// Indexed models.
    pub models: Vec<ModelView>,
}

/// Reply of [`list_models`].
#[derive(Debug, Serialize, PartialEq)]
pub struct ModelList {
    /// Providers in fallback order, enabled or not, that have an index entry.
    pub providers: Vec<ProviderModels>,
}

/// Builds the reply from the index and the config. Pure.
pub(crate) fn build(
    cfg: &launcher_core::Config,
    index: &launcher_core::models::ModelIndex,
) -> ModelList {
    let mut ids: Vec<String> = cfg.providers.order.clone();
    ids.extend(PRESETS.iter().map(|p| p.id.to_owned()));
    let mut seen = std::collections::HashSet::new();
    let providers = ids
        .into_iter()
        .filter(|id| seen.insert(id.clone()) && entry_of(cfg, id).is_some())
        .filter_map(|id| {
            let records = index.providers.get(&id)?;
            let pr = preset_of(&id);
            Some(ProviderModels {
                title: pr.title.to_owned(),
                local: pr.group == Group::Local,
                fetched_at: index.fetched.get(&id).cloned(),
                models: records
                    .iter()
                    .map(|r| ModelView {
                        id: r.id.clone(),
                        efforts: r.caps.efforts.clone(),
                        image: r.caps.image,
                        video: r.caps.video,
                        price_in: r.caps.price_in,
                        price_out: r.caps.price_out,
                    })
                    .collect(),
                id,
            })
        })
        .collect();
    ModelList { providers }
}

/// Lists the model index for the Models and Providers pages.
#[tauri::command]
pub async fn list_models(state: State<'_, Arc<AppState>>) -> Result<ModelList, CommandError> {
    Ok(build(&state.config.load(), &state.models.load()))
}

#[cfg(test)]
mod tests {
    use super::*;
    use launcher_core::models::{ModelCaps, ModelIndex, ModelRecord};

    #[test]
    fn lists_indexed_providers_without_secrets() {
        let mut index = ModelIndex::default();
        index.replace(
            "ollama",
            vec![ModelRecord {
                id: "llava".into(),
                caps: ModelCaps {
                    image: true,
                    price_in: Some(0.0),
                    price_out: Some(0.0),
                    ..ModelCaps::default()
                },
            }],
            "2026-12-15T00:00:00Z",
        );
        let list = build(&launcher_core::Config::default(), &index);
        assert_eq!(list.providers.len(), 1);
        let p = &list.providers[0];
        assert_eq!((p.id.as_str(), p.local), ("ollama", true));
        assert_eq!(p.fetched_at.as_deref(), Some("2026-12-15T00:00:00Z"));
        assert!(p.models[0].image);
        let json = serde_json::to_string(&list).unwrap();
        assert!(!json.contains("key") && json.contains("fetchedAt") && json.contains("priceIn"));
    }
}
