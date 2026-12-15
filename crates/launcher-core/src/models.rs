//! Model capability index, roles and the cheapest-first pick rule. Pure logic: no network, no disk.

use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;

/// Index file schema version; any other version loads as an empty index.
pub const INDEX_VERSION: u32 = 1;

/// What one model can do and costs. `None` price means unknown (ranked last).
#[derive(Debug, Clone, PartialEq, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct ModelCaps {
    /// Effort levels the model accepts, low to max; empty when none.
    pub efforts: Vec<String>,
    /// Accepts image input.
    pub image: bool,
    /// Accepts video input.
    pub video: bool,
    /// USD per 1M input tokens.
    pub price_in: Option<f64>,
    /// USD per 1M output tokens.
    pub price_out: Option<f64>,
}

impl ModelCaps {
    /// Rank key: input plus output price, `None` when either is unknown.
    pub fn rank(&self) -> Option<f64> {
        Some(self.price_in? + self.price_out?)
    }
}

/// One model id with its capabilities.
#[derive(Debug, Clone, PartialEq, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct ModelRecord {
    /// Model id as the provider names it.
    pub id: String,
    /// Capabilities.
    #[serde(flatten)]
    pub caps: ModelCaps,
}

/// Cached models of every provider.
#[derive(Debug, Clone, PartialEq, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct ModelIndex {
    /// Schema version.
    version: u32,
    /// Records by provider id.
    pub providers: BTreeMap<String, Vec<ModelRecord>>,
    /// Fetch time (RFC 3339 text) by provider id.
    pub fetched: BTreeMap<String, String>,
}

impl ModelIndex {
    /// Parse an index file. Garbage or a wrong version gives an empty index, never an error.
    pub fn from_json(text: &str) -> Self {
        match serde_json::from_str::<Self>(text) {
            Ok(i) if i.version == INDEX_VERSION => i,
            _ => Self::default(),
        }
    }

    /// Serialize for the cache file.
    pub fn to_json(&self) -> String {
        let mut copy = self.clone();
        copy.version = INDEX_VERSION;
        serde_json::to_string(&copy).unwrap_or_default()
    }

    /// Capabilities of `model` under `provider`, if indexed.
    pub fn get(&self, provider: &str, model: &str) -> Option<&ModelCaps> {
        self.providers
            .get(provider)?
            .iter()
            .find(|r| r.id == model)
            .map(|r| &r.caps)
    }

    /// Replace one provider's records and stamp the fetch time.
    pub fn replace(&mut self, provider: &str, records: Vec<ModelRecord>, fetched: &str) {
        self.providers.insert(provider.to_owned(), records);
        self.fetched.insert(provider.to_owned(), fetched.to_owned());
    }

    /// Forget one provider.
    pub fn remove(&mut self, provider: &str) {
        self.providers.remove(provider);
        self.fetched.remove(provider);
    }
}

/// What a model is picked for.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Role {
    /// Ask prefix.
    Ask,
    /// Translate prefix.
    Translate,
    /// Snip text to AI.
    SnipText,
    /// Snip screenshot to AI.
    SnipImage,
    /// Snip recording to AI.
    SnipVideo,
}

/// Input a role needs beyond text.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Needs {
    /// Text only.
    None,
    /// Image input.
    Image,
    /// Video input.
    Video,
}

impl Role {
    /// Stable name used in config and IPC.
    pub fn as_str(self) -> &'static str {
        match self {
            Role::Ask => "ask",
            Role::Translate => "translate",
            Role::SnipText => "snip_text",
            Role::SnipImage => "snip_image",
            Role::SnipVideo => "snip_video",
        }
    }

    /// Inverse of [`Role::as_str`].
    pub fn parse(s: &str) -> Option<Self> {
        Some(match s {
            "ask" => Role::Ask,
            "translate" => Role::Translate,
            "snip_text" => Role::SnipText,
            "snip_image" => Role::SnipImage,
            "snip_video" => Role::SnipVideo,
            _ => return None,
        })
    }

    /// Input the role needs.
    pub fn needs(self) -> Needs {
        match self {
            Role::SnipImage => Needs::Image,
            Role::SnipVideo => Needs::Video,
            _ => Needs::None,
        }
    }
}

/// A resolved provider and model.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Resolved {
    /// Provider id.
    pub provider: String,
    /// Model id.
    pub model: String,
    /// True when chosen by the cheapest rule, false for an explicit pick (pinned).
    pub auto: bool,
}

/// Resolve a role. `enabled` is the provider order. An explicit `pick` (`<provider>/<model>`)
/// whose provider is enabled and whose model is indexed wins and is pinned. Otherwise the
/// cheapest enabled model meeting the role's needs; ties go to provider order, then id.
pub fn resolve(
    index: &ModelIndex,
    enabled: &[&str],
    role: Role,
    pick: Option<&str>,
) -> Option<Resolved> {
    if let Some((p, m)) = pick.and_then(|s| s.split_once('/'))
        && enabled.contains(&p)
        && index.get(p, m).is_some()
    {
        return Some(Resolved {
            provider: p.into(),
            model: m.into(),
            auto: false,
        });
    }
    let needs = role.needs();
    let mut best: Option<(f64, usize, &str, &str)> = None;
    for (pos, &p) in enabled.iter().enumerate() {
        for r in index.providers.get(p).into_iter().flatten() {
            let ok = match needs {
                Needs::None => true,
                Needs::Image => r.caps.image,
                Needs::Video => r.caps.video,
            };
            if !ok {
                continue;
            }
            let key = (r.caps.rank().unwrap_or(f64::INFINITY), pos, r.id.as_str());
            let better = best.is_none_or(|(c, bp, _, bid)| (key.0, key.1, key.2) < (c, bp, bid));
            if better {
                best = Some((key.0, key.1, p, key.2));
            }
        }
    }
    best.map(|(_, _, p, m)| Resolved {
        provider: p.into(),
        model: m.into(),
        auto: true,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn rec(id: &str, pi: Option<f64>, po: Option<f64>, image: bool, video: bool) -> ModelRecord {
        ModelRecord {
            id: id.into(),
            caps: ModelCaps {
                efforts: vec![],
                image,
                video,
                price_in: pi,
                price_out: po,
            },
        }
    }

    fn idx() -> ModelIndex {
        let mut i = ModelIndex::default();
        i.replace(
            "a",
            vec![
                rec("unknown", None, None, false, false),
                rec("pricey", Some(5.0), Some(15.0), true, false),
                rec("cheap", Some(0.1), Some(0.4), true, false),
            ],
            "t",
        );
        i.replace(
            "local",
            vec![rec("l", Some(0.0), Some(0.0), false, false)],
            "t",
        );
        i
    }

    #[test]
    fn unknown_price_ranks_last() {
        let i = idx();
        let r = resolve(&i, &["a"], Role::Ask, None).unwrap();
        assert_eq!(r.model, "cheap");
        let mut only = ModelIndex::default();
        only.replace("a", vec![rec("unknown", None, None, false, false)], "t");
        assert_eq!(
            resolve(&only, &["a"], Role::Ask, None).unwrap().model,
            "unknown"
        );
    }

    #[test]
    fn local_zero_wins() {
        let r = resolve(&idx(), &["a", "local"], Role::Ask, None).unwrap();
        assert_eq!((r.provider.as_str(), r.model.as_str()), ("local", "l"));
        assert!(r.auto);
    }

    #[test]
    fn image_and_video_roles_filter() {
        let i = idx();
        let r = resolve(&i, &["a", "local"], Role::SnipImage, None).unwrap();
        assert_eq!(r.model, "cheap");
        assert!(resolve(&i, &["a", "local"], Role::SnipVideo, None).is_none());
    }

    #[test]
    fn explicit_pick_wins_and_is_pinned() {
        let r = resolve(&idx(), &["a", "local"], Role::SnipImage, Some("a/unknown")).unwrap();
        assert_eq!(r.model, "unknown");
        assert!(!r.auto);
    }

    #[test]
    fn stale_pick_falls_to_auto() {
        let i = idx();
        let disabled = resolve(&i, &["a"], Role::Ask, Some("local/l")).unwrap();
        assert!(disabled.auto);
        let missing = resolve(&i, &["a"], Role::Ask, Some("a/gone")).unwrap();
        assert!(missing.auto);
    }

    #[test]
    fn ties_go_to_provider_order_then_id() {
        let mut i = ModelIndex::default();
        i.replace("x", vec![rec("b", Some(1.0), Some(1.0), false, false)], "t");
        i.replace("y", vec![rec("a", Some(1.0), Some(1.0), false, false)], "t");
        assert_eq!(
            resolve(&i, &["y", "x"], Role::Ask, None).unwrap().provider,
            "y"
        );
    }

    #[test]
    fn garbage_json_is_empty_and_round_trip_works() {
        assert_eq!(ModelIndex::from_json("nope"), ModelIndex::default());
        assert_eq!(
            ModelIndex::from_json("{\"version\":99}"),
            ModelIndex::default()
        );
        let i = idx();
        assert_eq!(ModelIndex::from_json(&i.to_json()).providers, i.providers);
    }

    #[test]
    fn role_names_round_trip() {
        for r in [
            Role::Ask,
            Role::Translate,
            Role::SnipText,
            Role::SnipImage,
            Role::SnipVideo,
        ] {
            assert_eq!(Role::parse(r.as_str()), Some(r));
        }
        assert_eq!(Role::parse("x"), None);
    }
}
