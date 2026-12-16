//! OpenAI-compatible chat completions client (`/chat/completions`, SSE).

use crate::sse::SseEvent;
use crate::stream::{self, WireState};
use crate::{
    Delta, KeySource, Message, ModelInfo, ProbeResult, Provider, ProviderConfig, ProviderError,
    Request, Role, Usage,
};
use crate::{http, lists};
use async_trait::async_trait;
use futures::StreamExt;
use futures::stream::BoxStream;
use secrecy::ExposeSecret;
use serde_json::{Value, json};
use std::sync::Arc;
use std::time::Duration;
use tokio_util::sync::CancellationToken;
use zeroize::Zeroizing;

const SYSTEM_PROMPT: &str = "Answer directly and briefly. Markdown is allowed.";

/// Client for any server speaking the OpenAI chat completions wire.
pub struct OpenAiCompat {
    cfg: ProviderConfig,
    http: reqwest::Client,
    keys: Arc<dyn KeySource>,
}

impl OpenAiCompat {
    /// Build a client with the no-redirect, 2 s connect-timeout authed HTTP client.
    pub fn new(cfg: ProviderConfig, keys: Arc<dyn KeySource>) -> Result<Self, ProviderError> {
        Ok(Self {
            cfg,
            http: http::authed_client()?,
            keys,
        })
    }

    /// Probe with a caller-given timeout.
    pub async fn probe_with(&self, timeout: Duration) -> ProbeResult {
        stream::probe(&self.cfg.id, timeout, self.list_models()).await
    }

    fn url(&self, path: &str) -> String {
        format!(
            "{}/{}",
            self.cfg.base_url.as_str().trim_end_matches('/'),
            path
        )
    }

    async fn list_models(&self) -> Result<Vec<String>, ProviderError> {
        let rb = authorize(&self.cfg, &self.keys, self.http.get(self.url("models"))).await?;
        stream::list_models(rb).await
    }

    async fn fetch_model_list(&self) -> Result<Vec<ModelInfo>, ProviderError> {
        match self.cfg.id.as_str() {
            "ollama" => return lists::ollama::fetch(&self.http, &self.cfg.base_url).await,
            "lmstudio" => return lists::lmstudio::fetch(&self.http, &self.cfg.base_url).await,
            _ => {}
        }
        let rb = authorize(&self.cfg, &self.keys, self.http.get(self.url("models"))).await?;
        let v = stream::get_json(rb).await?;
        Ok(lists::parse(&self.cfg.id, &v))
    }
}

/// Set the sensitive bearer header when a key exists.
async fn authorize(
    cfg: &ProviderConfig,
    keys: &Arc<dyn KeySource>,
    rb: reqwest::RequestBuilder,
) -> Result<reqwest::RequestBuilder, ProviderError> {
    let Some(key) = http::authorize(cfg, keys).await? else {
        return Ok(rb);
    };
    let value = http::sensitive(&Zeroizing::new(format!("Bearer {}", key.expose_secret())))?;
    Ok(rb.header(reqwest::header::AUTHORIZATION, value))
}

fn role_str(r: Role) -> &'static str {
    match r {
        Role::System => "system",
        Role::User => "user",
        Role::Assistant => "assistant",
    }
}

/// A turn's content: the plain string, or the text part, one `image_url` per image, then one `video_url` per clip
/// (`video_url` is the de facto extension of vLLM, OpenRouter and Qwen-style servers; the provider answers if it refuses).
fn content_of(m: &Message) -> Value {
    if m.images.is_empty() && m.videos.is_empty() {
        return json!(m.content);
    }
    let mut parts = vec![json!({"type": "text", "text": m.content})];
    parts.extend(m.images.iter().map(|i| {
        json!({"type": "image_url",
            "image_url": {"url": format!("data:image/png;base64,{}", i.0)}})
    }));
    parts.extend(m.videos.iter().map(|v| {
        json!({"type": "video_url",
            "video_url": {"url": format!("data:video/mp4;base64,{}", v.0)}})
    }));
    json!(parts)
}

/// The JSON body of a streamed `/chat/completions` request. Pure; public so the shared
/// `vectors/wire.txt` can pin it.
pub fn build_body(cfg: &ProviderConfig, req: &Request) -> Value {
    let system = req.system.as_deref().unwrap_or(SYSTEM_PROMPT);
    let mut msgs = vec![json!({"role": "system", "content": system})];
    msgs.extend(
        req.messages
            .iter()
            .map(|m| json!({"role": role_str(m.role), "content": content_of(m)})),
    );
    let mut body = json!({
        "model": cfg.model, "messages": msgs, "stream": true, "max_tokens": req.max_tokens
    });
    if cfg.supports_effort
        && let Some(level) = &req.effort
    {
        body["reasoning_effort"] = level.as_str().into();
    }
    body
}

#[derive(Default)]
struct Wire {
    usage: Usage,
    thinking: bool,
}

impl WireState for Wire {
    const ENDED: &'static str = "stream ended without [DONE]";

    fn handle(&mut self, ev: SseEvent) -> Vec<Result<Delta, ProviderError>> {
        if ev.data.trim() == "[DONE]" {
            return vec![Ok(Delta::Done(self.usage))];
        }
        let Ok(v) = serde_json::from_str::<Value>(&ev.data) else {
            return vec![Err(ProviderError::Decode("event json"))];
        };
        let mut out = Vec::new();
        if let Some(u) = v.get("usage").filter(|u| !u.is_null())
            && let Ok(u) = serde_json::from_value::<Usage>(u.clone())
        {
            self.usage = u;
        }
        let d = &v["choices"][0]["delta"];
        let reasoning = ["reasoning_content", "reasoning"]
            .iter()
            .any(|k| d[*k].as_str().is_some_and(|s| !s.is_empty()));
        if reasoning && !self.thinking {
            self.thinking = true;
            out.push(Ok(Delta::Thinking));
        }
        if let Some(t) = d["content"].as_str().filter(|s| !s.is_empty()) {
            self.thinking = false;
            out.push(Ok(Delta::Text(t.to_owned())));
        }
        out
    }
}

#[async_trait]
impl Provider for OpenAiCompat {
    fn config(&self) -> &ProviderConfig {
        &self.cfg
    }

    fn stream(
        &self,
        req: Request,
        cancel: CancellationToken,
    ) -> BoxStream<'static, Result<Delta, ProviderError>> {
        let (cfg, keys, http) = (self.cfg.clone(), Arc::clone(&self.keys), self.http.clone());
        let post = self.url("chat/completions");
        futures::stream::once(async move {
            let rb = authorize(&cfg, &keys, http.post(post).json(&build_body(&cfg, &req))).await;
            stream::start(rb, Wire::default(), cancel)
        })
        .flatten()
        .boxed()
    }

    async fn probe(&self) -> ProbeResult {
        self.probe_with(Duration::from_secs(3)).await
    }

    async fn fetch_models(&self) -> Result<Vec<ModelInfo>, ProviderError> {
        stream::with_deadline(self.fetch_model_list()).await
    }
}
