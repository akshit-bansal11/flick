//! Request, delta and configuration types shared by all providers.

use serde::{Deserialize, Serialize};
use url::Url;

/// Chat role.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum Role {
    /// System prompt.
    System,
    /// User turn.
    User,
    /// Assistant turn.
    Assistant,
}

/// One chat message.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Message {
    /// Who said it.
    pub role: Role,
    /// Message text.
    pub content: String,
    /// Screenshots attached to this turn. Callers also put the image's OCR text in
    /// `content`, so a model without vision still gets the text.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub images: Vec<PngImage>,
}

impl Message {
    /// A user turn with text only.
    pub fn user(content: impl Into<String>) -> Self {
        Self {
            role: Role::User,
            content: content.into(),
            images: Vec::new(),
        }
    }
}

/// A base64-encoded PNG. `Debug` prints the length only, never the data.
#[derive(Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct PngImage(pub String);

impl std::fmt::Debug for PngImage {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        write!(f, "PngImage({} bytes b64)", self.0.len())
    }
}

/// Effort levels a request may carry, ordered low to max.
pub const EFFORT_LEVELS: [&str; 5] = ["low", "medium", "high", "xhigh", "max"];

/// The level for a stored or wire effort string. Old `think` is `high`; `fast`, `auto`,
/// empty and unknown values are `None` (omit the parameter).
pub fn parse_effort(raw: &str) -> Option<&'static str> {
    let raw = raw.trim();
    if raw == "think" {
        return Some("high");
    }
    EFFORT_LEVELS.iter().copied().find(|l| *l == raw)
}

/// Most models kept from one model-list fetch.
pub const MAX_FETCHED_MODELS: usize = 2000;

/// One model read from a provider's model list. `None` means the API said nothing.
#[derive(Debug, Clone, PartialEq, Default)]
pub struct ModelInfo {
    /// Model id as the API names it.
    pub id: String,
    /// Effort levels the model accepts, low to max; `Some(empty)` = none.
    pub efforts: Option<Vec<String>>,
    /// Accepts image input.
    pub image: Option<bool>,
    /// Accepts video input.
    pub video: Option<bool>,
    /// USD per 1M input tokens.
    pub price_in: Option<f64>,
    /// USD per 1M output tokens.
    pub price_out: Option<f64>,
}

/// A completion request.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Request {
    /// Conversation so far (no system prompt; the client adds it).
    pub messages: Vec<Message>,
    /// Reasoning effort; `None` = auto, the parameter is omitted.
    pub effort: Option<String>,
    /// Output token cap.
    pub max_tokens: u32,
    /// System prompt; `None` = the provider's default prompt.
    pub system: Option<String>,
}

impl Request {
    /// Request with the default 1024 token cap and the default system prompt.
    pub fn new(messages: Vec<Message>, effort: Option<String>) -> Self {
        Self {
            messages,
            effort,
            max_tokens: 1024,
            system: None,
        }
    }
}

/// Token usage reported at the end of a stream.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct Usage {
    /// Prompt tokens.
    #[serde(default)]
    pub prompt_tokens: u32,
    /// Completion tokens.
    #[serde(default)]
    pub completion_tokens: u32,
}

/// One streamed item.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Delta {
    /// Answer text.
    Text(String),
    /// The model is reasoning (marker only, no text).
    Thinking,
    /// Stream finished.
    Done(Usage),
}

/// Wire protocol spoken by a provider.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub enum Wire {
    /// OpenAI chat completions.
    OpenAi,
    /// Anthropic messages.
    Anthropic,
}

/// Model-name fragments (lowercase) of OpenAI-compatible models known to accept images.
const VISION_MODELS: [&str; 13] = [
    "gpt-4o",
    "gpt-4.1",
    "gpt-5",
    "o3",
    "o4",
    "vision",
    "-vl",
    "llava",
    "gemma3",
    "pixtral",
    "minicpm-v",
    "claude",
    "gemini",
];

/// Whether `model` on `wire` is expected to accept images.
// ponytail: name heuristic; upgrade: read input modalities from the model list
pub fn supports_vision(wire: Wire, model: &str) -> bool {
    let model = model.to_lowercase();
    wire == Wire::Anthropic || VISION_MODELS.iter().any(|m| model.contains(m))
}

/// Static description of one provider.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ProviderConfig {
    /// Stable id.
    pub id: String,
    /// Wire protocol.
    pub wire: Wire,
    /// API base, e.g. `https://api.openai.com/v1`.
    pub base_url: Url,
    /// Model name.
    pub model: String,
    /// Host the key was entered for.
    pub key_host: Option<String>,
    /// Whether `reasoning_effort` may be sent.
    pub supports_effort: bool,
}

/// Outcome of a reachability probe.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct ProbeResult {
    /// Provider id.
    pub id: String,
    /// Whether the server answered successfully.
    pub reachable: bool,
    /// Model ids reported.
    pub models: Vec<String>,
    /// Round-trip milliseconds.
    pub ms: u64,
    /// Short error text, never containing secrets.
    pub error: Option<String>,
}

#[cfg(test)]
mod tests {
    use super::{PngImage, Wire, parse_effort, supports_vision};

    #[test]
    fn vision_by_wire_and_model_name() {
        assert!(supports_vision(Wire::Anthropic, "anything"));
        assert!(supports_vision(Wire::OpenAi, "GPT-4o-mini"));
        assert!(supports_vision(Wire::OpenAi, "llama3.2-vision"));
        assert!(supports_vision(Wire::OpenAi, "qwen2.5-VL-7b"));
        assert!(!supports_vision(Wire::OpenAi, "llama3.1"));
        assert!(!supports_vision(Wire::OpenAi, "gpt-3.5-turbo"));
    }

    #[test]
    fn png_debug_hides_data() {
        let s = format!("{:?}", PngImage("QUJD".into()));
        assert!(!s.contains("QUJD"));
        assert!(s.contains('4'));
    }

    #[test]
    fn parse_effort_maps_stored_values() {
        assert_eq!(parse_effort("think"), Some("high"));
        assert_eq!(parse_effort("fast"), None);
        assert_eq!(parse_effort("auto"), None);
        assert_eq!(parse_effort(""), None);
        assert_eq!(parse_effort("max"), Some("max"));
        assert_eq!(parse_effort("bogus"), None);
    }
}
