//! Model index commands for the settings window. No key data is ever returned.
use super::blocking;
use super::providers::{enabled_ids, entry_of, parse_mode_id, preset_of};
use crate::error::CommandError;
use crate::state::AppState;
use futures::stream::BoxStream;
use launcher_core::models::{ModelIndex, Resolved, Role, resolve};
use providers::Request;
use providers::hub::{HubEvent, ProviderHub};
use providers::presets::{Group, PRESETS};
use serde::Serialize;
use std::sync::Arc;
use tauri::{AppHandle, Emitter, State};
use tokio_util::sync::CancellationToken;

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

/// How a request is sent for one role.
#[derive(Debug, Clone, PartialEq, Eq)]
pub(crate) enum Route {
    /// The user's pick: this provider and model only, no fallback, its errors shown as they are.
    Pinned(String, String),
    /// The cheapest capable model first; the other providers stay as fallback.
    Auto(String, String),
    /// Nothing resolved (empty index): the hub's own order and models.
    None,
}

impl Route {
    /// `<provider>/<model>` of a resolved route.
    pub(crate) fn id(&self) -> Option<String> {
        match self {
            Route::Pinned(p, m) | Route::Auto(p, m) => Some(format!("{p}/{m}")),
            Route::None => None,
        }
    }
}

/// Route for a [`resolve`] result: an explicit pick is pinned, a cheapest-rule pick is auto
/// (this includes a stale pick, which `resolve` already replaced by the cheapest model).
pub(crate) fn route(resolved: Option<Resolved>) -> Route {
    match resolved {
        Some(r) if r.auto => Route::Auto(r.provider, r.model),
        Some(r) => Route::Pinned(r.provider, r.model),
        None => Route::None,
    }
}

/// Route of `role` from the config pick. `bar` is the thinking mode the Ask bar sends: it is a
/// choice only when it differs from the cheapest model (the bar shows the default too).
pub(crate) fn role_route(
    cfg: &launcher_core::Config,
    index: &ModelIndex,
    role: Role,
    bar: Option<&str>,
) -> Route {
    let enabled = enabled_ids(cfg);
    let auto = resolve(index, &enabled, role, None).map(|r| format!("{}/{}", r.provider, r.model));
    let chosen = bar.filter(|b| Some(*b) != auto.as_deref());
    route(resolve(index, &enabled, role, chosen.or(cfg.pick(role))))
}

/// Starts a request along `route`. A route that cannot be built (provider off, bad URL) falls
/// back to the hub's plain order.
pub(crate) fn ask_along(
    hub: &ProviderHub,
    route: &Route,
    req: Request,
    cancel: CancellationToken,
) -> BoxStream<'static, HubEvent> {
    match route {
        Route::Pinned(p, m) => match hub.with_model(p, m) {
            Some(provider) => hub.ask_pinned(req, cancel, provider),
            None => hub.ask(req, cancel),
        },
        Route::Auto(p, m) => hub.ask_with(req, cancel, hub.with_model(p, m)),
        Route::None => hub.ask(req, cancel),
    }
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
    fn routes_cover_pinned_auto_stale_and_none() {
        let mut cfg = launcher_core::Config::default();
        cfg.providers.entries.get_mut("openai").unwrap().enabled = true;
        let mut i = ModelIndex::default();
        let priced = |p| ModelCaps {
            price_in: Some(p),
            price_out: Some(p),
            ..ModelCaps::default()
        };
        i.replace(
            "openai",
            vec![
                ModelRecord {
                    id: "cheap".into(),
                    caps: priced(1.0),
                },
                ModelRecord {
                    id: "dear".into(),
                    caps: priced(9.0),
                },
            ],
            "t",
        );
        let r = |cfg: &launcher_core::Config, bar| role_route(cfg, &i, Role::Translate, bar);
        let auto = Route::Auto("openai".into(), "cheap".into());
        assert_eq!(r(&cfg, None), auto);
        cfg.models.translate = Some("openai/dear".into());
        assert_eq!(r(&cfg, None), Route::Pinned("openai".into(), "dear".into()));
        cfg.models.translate = Some("openai/gone".into());
        assert_eq!(r(&cfg, None), auto);
        assert_eq!(route(None), Route::None);
        // The Ask bar sends the default too: that alone is not a choice.
        let ask = |cfg: &launcher_core::Config, bar| role_route(cfg, &i, Role::Ask, bar);
        assert_eq!(ask(&cfg, Some("openai/cheap")), auto);
        assert_eq!(
            ask(&cfg, Some("openai/dear")),
            Route::Pinned("openai".into(), "dear".into())
        );
        assert_eq!(
            role_route(&cfg, &ModelIndex::default(), Role::Ask, None),
            Route::None
        );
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
