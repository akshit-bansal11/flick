//! llama.cpp `GET /v1/models`: `architecture.input_modalities` says whether the loaded model
//! reads images. The server is free to run, so the price comes from the local rule.

use crate::{MAX_FETCHED_MODELS, ModelInfo};
use serde_json::Value;

pub(super) fn parse(v: &Value) -> Vec<ModelInfo> {
    let Some(data) = v["data"].as_array() else {
        return Vec::new();
    };
    data.iter()
        .filter_map(|m| {
            let modal = |what| super::modality(&m["architecture"]["input_modalities"], what);
            Some(ModelInfo {
                id: m["id"].as_str()?.to_owned(),
                image: modal("image"),
                video: modal("video"),
                ..ModelInfo::default()
            })
        })
        .take(MAX_FETCHED_MODELS)
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn reads_modalities_and_tolerates_old_servers() {
        let v = json!({ "data": [
            { "id": "a.gguf", "architecture": { "input_modalities": ["text", "image"] } },
            { "id": "b.gguf" }
        ]});
        let got = parse(&v);
        assert_eq!(got[0].image, Some(true));
        assert_eq!(got[0].video, Some(false));
        assert_eq!(got[1].image, None);
    }
}
