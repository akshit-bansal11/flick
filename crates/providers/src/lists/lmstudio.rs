//! LM Studio REST model list (`GET /api/v1/models`): `capabilities.vision` and
//! `capabilities.reasoning.allowed_options`. Docs: https://lmstudio.ai/docs/developer/rest/list

use crate::stream;
use crate::{EFFORT_LEVELS, MAX_FETCHED_MODELS, ModelInfo, ProviderError};
use serde_json::Value;
use url::Url;

pub(crate) fn parse(v: &Value) -> Vec<ModelInfo> {
    let Some(models) = v["models"].as_array() else {
        return Vec::new();
    };
    models
        .iter()
        .filter(|m| m["type"].as_str().is_none_or(|t| t == "llm"))
        .filter_map(|m| {
            let caps = &m["capabilities"];
            let efforts = caps.is_object().then(|| {
                caps["reasoning"]["allowed_options"]
                    .as_array()
                    .map(|a| {
                        EFFORT_LEVELS
                            .iter()
                            .filter(|l| a.iter().any(|x| x.as_str() == Some(**l)))
                            .map(|l| (*l).to_owned())
                            .collect()
                    })
                    .unwrap_or_default()
            });
            Some(ModelInfo {
                id: m["key"].as_str()?.to_owned(),
                efforts,
                image: caps["vision"].as_bool(),
                ..ModelInfo::default()
            })
        })
        .take(MAX_FETCHED_MODELS)
        .collect()
}

/// One request to the server root; the `/v1` of the OpenAI base is not part of this path.
pub(crate) async fn fetch(
    http: &reqwest::Client,
    base: &Url,
) -> Result<Vec<ModelInfo>, ProviderError> {
    let url = base
        .join("/api/v1/models")
        .map_err(|_| ProviderError::Decode("invalid base url"))?;
    Ok(parse(&stream::get_json(http.get(url)).await?))
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn reads_vision_reasoning_and_skips_embeddings() {
        let v = json!({ "models": [
            { "type": "llm", "key": "a", "capabilities": { "vision": true,
              "reasoning": { "allowed_options": ["off", "low", "high"], "default": "low" } } },
            { "type": "llm", "key": "b", "capabilities": { "vision": false } },
            { "type": "embedding", "key": "e" },
            { "type": "llm", "key": "c" }
        ]});
        let got = parse(&v);
        assert_eq!(got.len(), 3);
        assert_eq!(got[0].image, Some(true));
        assert_eq!(got[0].efforts, Some(vec!["low".to_owned(), "high".into()]));
        assert_eq!(
            (got[1].image, got[1].efforts.clone()),
            (Some(false), Some(vec![]))
        );
        assert_eq!((got[2].image, got[2].efforts.clone()), (None, None));
    }
}
