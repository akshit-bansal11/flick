//! Ids-only list for OpenAI-wire servers that report nothing else.

use crate::MAX_FETCHED_MODELS;
use crate::ModelInfo;
use serde_json::Value;

/// Model ids from `{"data":[{"id":..}]}` in API order; every other field is "said nothing".
pub(super) fn parse(v: &Value) -> Vec<ModelInfo> {
    v["data"]
        .as_array()
        .map(|a| {
            a.iter()
                .filter_map(|m| m["id"].as_str())
                .take(MAX_FETCHED_MODELS)
                .map(|id| ModelInfo {
                    id: id.to_owned(),
                    ..ModelInfo::default()
                })
                .collect()
        })
        .unwrap_or_default()
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn ids_only_and_cap() {
        let v = json!({ "data": [{ "id": "a" }, { "object": "x" }, { "id": "b" }] });
        let got = parse(&v);
        assert_eq!(got.len(), 2);
        assert_eq!(got[1].id, "b");
        assert_eq!(
            got[0],
            ModelInfo {
                id: "a".into(),
                ..ModelInfo::default()
            }
        );
        let data: Vec<_> = (0..2100)
            .map(|i| json!({ "id": format!("m{i}") }))
            .collect();
        assert_eq!(parse(&json!({ "data": data })).len(), MAX_FETCHED_MODELS);
        assert!(parse(&json!({})).is_empty());
    }
}
