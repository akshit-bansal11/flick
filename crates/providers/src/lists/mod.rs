//! Model-list parsers, dispatched by preset id. Pure: they read an already fetched body.

mod gemini;
mod generic;
mod llamacpp;
pub(crate) mod lmstudio;
pub(crate) mod ollama;
mod openrouter;

use crate::ModelInfo;
use serde_json::Value;

/// Parse an OpenAI-wire `GET /models` body for the preset `preset_id`. Presets with a
/// richer list (OpenRouter) get their own parser; the rest report ids only.
pub fn parse(preset_id: &str, v: &Value) -> Vec<ModelInfo> {
    match preset_id {
        "openrouter" => openrouter::parse(v),
        "gemini" => gemini::parse(v),
        "llamacpp" => llamacpp::parse(v),
        _ => generic::parse(v),
    }
}

/// Whether a JSON string array (`input_modalities`) lists `what`; `None` when it is absent.
pub(super) fn modality(v: &Value, what: &str) -> Option<bool> {
    v.as_array()
        .map(|a| a.iter().any(|x| x.as_str() == Some(what)))
}
