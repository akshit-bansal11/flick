//! Model index commands for the settings window. No key data is ever returned.
use super::blocking;
use super::providers::{enabled_ids, entry_of, parse_mode_id, preset_of};
use crate::error::CommandError;
use crate::state::AppState;
use launcher_core::models::{ModelIndex, Role, resolve};
use providers::presets::{Group, PRESETS};
use serde::Serialize;
use std::sync::Arc;
use tauri::{AppHandle, Emitter, State};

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

/// What a role resolves to right now.
#[derive(Debug, Serialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct ResolvedView {
    /// Provider id.
    pub provider_id: String,
    /// Model id.
    pub model: String,
    /// True when picked by the cheapest rule, false for the user's pick.
    pub auto: bool,
}

/// One role's pick.
#[derive(Debug, Serialize, PartialEq)]
pub struct PickView {
    /// `ask`, `translate`, `snip_text`, `snip_image` or `snip_video`.
    pub role: &'static str,
    /// The stored `<provider>/<model>`, if the user picked one.
    pub id: Option<String>,
    /// The model the role would use now; `None` when nothing qualifies.
    pub resolved: Option<ResolvedView>,
}

const ROLES: [Role; 5] = [
    Role::Ask,
    Role::Translate,
    Role::SnipText,
    Role::SnipImage,
    Role::SnipVideo,
];

/// Reply of [`list_models`].
#[derive(Debug, Serialize, PartialEq)]
pub struct ModelList {
    /// Providers in fallback order, enabled or not, that have an index entry.
    pub providers: Vec<ProviderModels>,
    /// The pick and resolved model of every role.
    pub picks: Vec<PickView>,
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
    let enabled = enabled_ids(cfg);
    let picks = ROLES
        .iter()
        .map(|&role| PickView {
            role: role.as_str(),
            id: cfg.pick(role).map(str::to_owned),
            resolved: resolve(index, &enabled, role, cfg.pick(role)).map(|r| ResolvedView {
                provider_id: r.provider,
                model: r.model,
                auto: r.auto,
            }),
        })
        .collect();
    ModelList { providers, picks }
}

/// Lists the model index for the Models and Providers pages.
#[tauri::command]
pub async fn list_models(state: State<'_, Arc<AppState>>) -> Result<ModelList, CommandError> {
    Ok(build(&state.config.load(), &state.models.load()))
}

/// Validates and writes one role's pick. `None` clears it. A pick must name an enabled
/// provider and a model that is in the index.
pub(crate) fn apply_pick(
    cfg: &mut launcher_core::Config,
    index: &ModelIndex,
    role: Role,
    id: Option<String>,
) -> Result<(), CommandError> {
    if let Some(id) = &id {
        let (p, m) = parse_mode_id(id)
            .ok_or_else(|| CommandError::new("unknown_model", "pick is <provider>/<model>"))?;
        if !enabled_ids(cfg).contains(&p) {
            return Err(CommandError::new(
                "unknown_provider",
                "that provider is not enabled",
            ));
        }
        if index.get(p, m).is_none() {
            return Err(CommandError::new(
                "unknown_model",
                "that model is not in the list",
            ));
        }
    }
    cfg.set_pick(role, id);
    Ok(())
}

/// Picks (or, with `None`, clears) the model for `role`. Settings only.
#[tauri::command]
pub async fn set_model_pick(
    app: AppHandle,
    state: State<'_, Arc<AppState>>,
    role: String,
    id: Option<String>,
) -> Result<(), CommandError> {
    let role = Role::parse(&role)
        .ok_or_else(|| CommandError::new("unknown_role", "no such model role"))?;
    let s = Arc::clone(&state);
    blocking(move || {
        let index = s.models.load_full();
        s.update_config(|cfg| apply_pick(cfg, &index, role, id))
    })
    .await?;
    if let Err(err) = app.emit(
        "settings://changed",
        serde_json::json!({ "section": "models" }),
    ) {
        tracing::warn!(%err, "emit failed");
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use launcher_core::models::{ModelCaps, ModelIndex, ModelRecord};

    fn indexed() -> ModelIndex {
        let mut i = ModelIndex::default();
        i.replace(
            "openai",
            vec![ModelRecord {
                id: "m".into(),
                caps: ModelCaps::default(),
            }],
            "t",
        );
        i
    }

    #[test]
    fn picks_validate_set_and_clear() {
        let mut cfg = launcher_core::Config::default();
        let i = indexed();
        let err = |cfg: &mut launcher_core::Config, id: &str| {
            apply_pick(cfg, &i, Role::Translate, Some(id.into()))
                .unwrap_err()
                .code
        };
        assert_eq!(err(&mut cfg, "openai/m"), "unknown_provider");
        cfg.providers.entries.get_mut("openai").unwrap().enabled = true;
        assert_eq!(err(&mut cfg, "openai/gone"), "unknown_model");
        assert_eq!(err(&mut cfg, "nonsense"), "unknown_model");
        assert_eq!(err(&mut cfg, "nope/m"), "unknown_provider");
        apply_pick(&mut cfg, &i, Role::Translate, Some("openai/m".into())).unwrap();
        assert_eq!(cfg.models.translate.as_deref(), Some("openai/m"));
        apply_pick(&mut cfg, &i, Role::Ask, Some("openai/m".into())).unwrap();
        assert_eq!(cfg.modes.query.thinking_mode.as_deref(), Some("openai/m"));
        apply_pick(&mut cfg, &i, Role::Translate, None).unwrap();
        assert_eq!(cfg.models.translate, None);
        let list = build(&cfg, &i);
        let ask = list.picks.iter().find(|p| p.role == "ask").unwrap();
        assert_eq!(ask.resolved.as_ref().map(|r| r.auto), Some(false));
    }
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
