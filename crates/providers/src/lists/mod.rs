//! Model-list parsers, dispatched by preset id. Pure: they read an already fetched body.

mod gemini;
mod generic;
mod openrouter;

use crate::ModelInfo;
use serde_json::Value;

/// Parse an OpenAI-wire `GET /models` body for the preset `preset_id`. Presets with a
/// richer list (OpenRouter) get their own parser; the rest report ids only.
pub fn parse(preset_id: &str, v: &Value) -> Vec<ModelInfo> {
    match preset_id {
        "openrouter" => openrouter::parse(v),
        "gemini" => gemini::parse(v),
        _ => generic::parse(v),
    }
}
