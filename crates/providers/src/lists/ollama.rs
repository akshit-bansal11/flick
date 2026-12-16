//! Ollama: `GET /api/tags` for names, then `POST /api/show` per model for `capabilities`.
//! Docs: https://github.com/ollama/ollama/blob/main/docs/api.md

use crate::stream;
use crate::{MAX_FETCHED_MODELS, ModelInfo, ProviderError};
use futures::StreamExt;
use serde_json::{Value, json};
use std::time::Duration;
use tokio::time::{Instant, timeout, timeout_at};
use url::Url;

/// `/api/show` calls in flight at once.
const IN_FLIGHT: usize = 8;
/// Per `/api/show` call.
const SHOW_TIMEOUT: Duration = Duration::from_secs(2);
/// All `/api/show` calls together; models not answered by then stay "said nothing".
const SHOW_BUDGET: Duration = Duration::from_secs(6);

/// Model names from a `/api/tags` body.
pub(crate) fn parse_tags(v: &Value) -> Vec<String> {
    v["models"]
        .as_array()
        .map(|a| {
            a.iter()
                .filter_map(|m| m["name"].as_str().map(str::to_owned))
                .take(MAX_FETCHED_MODELS)
                .collect()
        })
        .unwrap_or_default()
}

/// Facts for one model from its `/api/show` body, or `None` to drop a model that cannot
/// complete text (an embedding model must never win "cheapest"). `show` is `None` when the
/// call failed: the model is kept with nothing known.
pub(crate) fn from_show(name: &str, show: Option<&Value>) -> Option<ModelInfo> {
    let mut info = ModelInfo {
        id: name.to_owned(),
        ..ModelInfo::default()
    };
    if let Some(caps) = show.and_then(|s| s["capabilities"].as_array()) {
        let has = |c: &str| caps.iter().any(|x| x.as_str() == Some(c));
        if !has("completion") {
            return None;
        }
        info.image = Some(has("vision"));
    }
    Some(info)
}

/// List the local models. Requests: one tags call plus one show call per model.
pub(crate) async fn fetch(
    http: &reqwest::Client,
    base: &Url,
) -> Result<Vec<ModelInfo>, ProviderError> {
    let root = |p: &str| {
        base.join(p)
            .map_err(|_| ProviderError::Decode("invalid base url"))
    };
    let names = parse_tags(&stream::get_json(http.get(root("/api/tags")?)).await?);
    let show_url = root("/api/show")?;
    let mut shown: Vec<Option<Value>> = Vec::with_capacity(names.len());
    let requests: Vec<reqwest::RequestBuilder> = names
        .iter()
        .map(|n| http.post(show_url.clone()).json(&json!({ "model": n })))
        .collect();
    let mut calls = futures::stream::iter(requests)
        .map(|rb| async move { timeout(SHOW_TIMEOUT, stream::get_json(rb)).await.ok()?.ok() })
        .buffered(IN_FLIGHT);
    let deadline = Instant::now() + SHOW_BUDGET;
    while let Ok(Some(v)) = timeout_at(deadline, calls.next()).await {
        shown.push(v);
    }
    Ok(names
        .iter()
        .enumerate()
        .filter_map(|(i, n)| from_show(n, shown.get(i).and_then(Option::as_ref)))
        .collect())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn tags_and_show() {
        let tags = json!({ "models": [{ "name": "llava:7b" }, { "x": 1 }, { "name": "nomic" }] });
        assert_eq!(parse_tags(&tags), ["llava:7b", "nomic"]);
        let vis = json!({ "capabilities": ["completion", "vision"] });
        assert_eq!(from_show("a", Some(&vis)).unwrap().image, Some(true));
        let txt = json!({ "capabilities": ["completion"] });
        assert_eq!(from_show("a", Some(&txt)).unwrap().image, Some(false));
        let emb = json!({ "capabilities": ["embedding"] });
        assert!(from_show("a", Some(&emb)).is_none());
        assert_eq!(from_show("a", None).unwrap().image, None);
        assert_eq!(from_show("a", Some(&json!({}))).unwrap().image, None);
    }
}
