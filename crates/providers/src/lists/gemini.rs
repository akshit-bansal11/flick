//! Gemini's OpenAI-compatible `GET /models`: ids come as `models/<id>`; nothing else is
//! reported, so the catalog fills prices and efforts.

use crate::ModelInfo;
use serde_json::Value;

pub(super) fn parse(v: &Value) -> Vec<ModelInfo> {
    let mut out = super::generic::parse(v);
    for m in &mut out {
        if let Some(rest) = m.id.strip_prefix("models/") {
            m.id = rest.to_owned();
        }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn strips_models_prefix() {
        let v = json!({ "data": [{ "id": "models/gemini-4-carbon" }, { "id": "plain" }] });
        let got = parse(&v);
        assert_eq!(got[0].id, "gemini-4-carbon");
        assert_eq!(got[1].id, "plain");
        assert_eq!(got[0].price_in, None);
    }
}
