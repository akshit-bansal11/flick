//! OpenRouter `GET /models`: prices (USD per token, as strings), input modalities and
//! `supported_parameters`. Docs: https://openrouter.ai/docs/guides/overview/models

use crate::MAX_FETCHED_MODELS;
use crate::ModelInfo;
use serde_json::Value;

/// Effort levels offered for a model that lists `reasoning`. The docs name more values
/// (minimal, xhigh, max) but not which model takes which, so only the common three.
const REASONING_EFFORTS: [&str; 3] = ["low", "medium", "high"];

/// USD per token (string or number) to USD per 1M tokens. Negative (dynamic routers) is unknown.
fn per_million(v: &Value) -> Option<f64> {
    let p = match v {
        Value::String(s) => s.trim().parse::<f64>().ok()?,
        Value::Number(n) => n.as_f64()?,
        _ => return None,
    };
    (p.is_finite() && p >= 0.0).then_some(p * 1e6)
}

pub(super) fn parse(v: &Value) -> Vec<ModelInfo> {
    let Some(data) = v["data"].as_array() else {
        return Vec::new();
    };
    data.iter()
        .filter_map(|m| {
            let id = m["id"].as_str()?.to_owned();
            let has = |key: &str, what: &str| {
                m[key]
                    .as_array()
                    .map(|a| a.iter().any(|x| x.as_str() == Some(what)))
            };
            let modal = |what: &str| has_modality(&m["architecture"]["input_modalities"], what);
            Some(ModelInfo {
                id,
                efforts: has("supported_parameters", "reasoning").map(|r| {
                    if r {
                        REASONING_EFFORTS.map(str::to_owned).to_vec()
                    } else {
                        Vec::new()
                    }
                }),
                image: modal("image"),
                video: modal("video"),
                price_in: per_million(&m["pricing"]["prompt"]),
                price_out: per_million(&m["pricing"]["completion"]),
            })
        })
        .take(MAX_FETCHED_MODELS)
        .collect()
}

fn has_modality(v: &Value, what: &str) -> Option<bool> {
    v.as_array()
        .map(|a| a.iter().any(|x| x.as_str() == Some(what)))
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn reads_price_modalities_and_reasoning() {
        let v = json!({ "data": [
            { "id": "v/a", "pricing": { "prompt": "0.0000025", "completion": "0.00001" },
              "architecture": { "input_modalities": ["text", "image", "video"] },
              "supported_parameters": ["tools", "reasoning"] },
            { "id": "v/b:free", "pricing": { "prompt": "0", "completion": "0" },
              "architecture": { "input_modalities": ["text"] },
              "supported_parameters": ["tools"] },
            { "id": "router", "pricing": { "prompt": "-1", "completion": "-1" } },
            { "nope": 1 }
        ]});
        let got = parse(&v);
        assert_eq!(got.len(), 3);
        assert_eq!(got[0].price_in, Some(2.5));
        assert_eq!(got[0].price_out, Some(10.0));
        assert_eq!((got[0].image, got[0].video), (Some(true), Some(true)));
        assert_eq!(got[0].efforts.as_deref().map(<[_]>::len), Some(3));
        assert_eq!(got[1].price_in, Some(0.0));
        assert_eq!((got[1].image, got[1].video), (Some(false), Some(false)));
        assert_eq!(got[1].efforts, Some(Vec::new()));
        assert_eq!(got[2].price_in, None);
        assert_eq!((got[2].image, got[2].efforts.clone()), (None, None));
    }

    #[test]
    fn garbage_is_empty() {
        assert!(parse(&json!("x")).is_empty());
    }
}
