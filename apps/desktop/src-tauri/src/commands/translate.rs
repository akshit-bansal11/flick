//! The `translate_text` and `translate_cancel` commands (Translate, `?=`, launcher window only).
//! Typed text goes to the user's AI providers only on Enter, after the secret check. The text is
//! never logged.
use crate::error::CommandError;
use crate::state::AppState;
use features::snip::SnipOptions;
use futures::{Stream, StreamExt};
use launcher_core::brand::APP_DISPLAY_NAME;
use launcher_core::detect::looks_secret;
use launcher_core::models::Role;
use parking_lot::Mutex;
use providers::hub::HubEvent;
use providers::{Message, Request};
use serde::Serialize;
use std::sync::Arc;
use tauri::State;
use tokio_util::sync::CancellationToken;

/// Longest text sent, in characters.
const MAX_CHARS: usize = 4000;
/// Output cap for a translation: two renderings of a screenful of text.
const TRANSLATE_MAX_TOKENS: u32 = 4096;

/// Cancels the translation in flight; a new one or `translate_cancel` fires it.
static CURRENT: Mutex<Option<CancellationToken>> = Mutex::new(None);

/// Result of `translate_text`.
#[derive(Debug, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct TranslateResult {
    /// The text sent (already secret-checked), else the model's transcription.
    source: String,
    /// The language the text is written in, as named by the model; empty if unknown.
    source_language: String,
    /// The language translated into.
    target: String,
    strict: String,
    conversational: String,
    provider: String,
    model: String,
    text_only: bool,
}

/// Maps a hub failure to `no_provider`, `offline` or `provider`. `all_failed` reports the last
/// provider's reason instead of the generic "every provider failed".
fn hub_error(code: &str, message: &str, last_reason: Option<&str>) -> CommandError {
    if code == "no_provider" {
        return CommandError::new(
            "no_provider",
            format!(
                "Translate needs an AI provider. {APP_DISPLAY_NAME} sends nothing until you add one."
            ),
        );
    }
    let why = if code == "all_failed" {
        last_reason.unwrap_or(message)
    } else {
        message
    };
    if why.starts_with("network error") {
        CommandError::new("offline", "You're offline. The text was not sent.")
    } else {
        CommandError::new("provider", why)
    }
}

/// The translation request: system = the translate instructions, one user turn with the text
/// wrapped so the model treats it as content.
fn translate_request(text: &str, lang: &str) -> Request {
    let msg = Message::user(format!("<snip>\n{text}\n</snip>"));
    let mut req = Request::new(vec![msg], None);
    req.system = Some(::snip::translate::instructions(lang));
    req.max_tokens = TRANSLATE_MAX_TOKENS;
    req
}

/// Drives a translate request's hub events to the end and parses the reply. `source` is the
/// checked text sent. Errors: `no_provider`, `offline`, `provider`, `cancelled`.
async fn run_translate(
    mut events: impl Stream<Item = HubEvent> + Unpin,
    source: String,
    target: String,
) -> Result<TranslateResult, CommandError> {
    let mut out = TranslateResult {
        source,
        target,
        ..TranslateResult::default()
    };
    let (mut reply, mut last_reason, mut done) = (String::new(), None, false);
    while let Some(ev) = events.next().await {
        match ev {
            HubEvent::Started { provider, model } => (out.provider, out.model) = (provider, model),
            HubEvent::Fallback { to, reason, .. } => {
                (out.provider, out.model) = (to, String::new());
                last_reason = Some(reason);
            }
            HubEvent::TextOnly { .. } => out.text_only = true,
            HubEvent::Thinking => {}
            HubEvent::Delta { text } => reply.push_str(&text),
            HubEvent::Done { provider } => {
                out.provider = provider;
                done = true;
            }
            HubEvent::Error { code, message } => {
                return Err(hub_error(&code, &message, last_reason.as_deref()));
            }
        }
    }
    if !done {
        return Err(CommandError::new(
            "cancelled",
            "The translation was stopped.",
        ));
    }
    let t = ::snip::translate::parse_translation(&reply);
    (out.strict, out.conversational) = (t.strict, t.conversational);
    out.source_language = t.source_language;
    if out.source.is_empty() {
        out.source = t.original;
    }
    Ok(out)
}

/// The trimmed text, or why it must not be sent. Runs before any provider is looked at.
fn checked(text: &str) -> Result<&str, CommandError> {
    let text = text.trim();
    if text.is_empty() {
        return Err(CommandError::new("empty", "Type some text to translate."));
    }
    if text.chars().count() > MAX_CHARS {
        return Err(CommandError::new(
            "too_long",
            "The text is longer than 4,000 characters. Translate a shorter part.",
        ));
    }
    if looks_secret(text).is_some() {
        return Err(CommandError::new(
            "secret_blocked",
            "The text looks like a secret or API key, so it was not sent.",
        ));
    }
    Ok(text)
}

/// Translate gate: errors with `mode_disabled` while the feature is off.
fn check_running(running: bool) -> Result<(), CommandError> {
    if running {
        Ok(())
    } else {
        Err(CommandError::new(
            "mode_disabled",
            "Translate is off. Turn it on in Settings, Prefixes.",
        ))
    }
}

/// Translates `text` into the Snip target language. A newer call cancels this one (`cancelled`).
/// Errors: `empty`, `too_long`, `secret_blocked`, `mode_disabled`, `no_provider`, `offline`,
/// `provider`, `cancelled`.
#[tauri::command]
pub async fn translate_text(
    state: State<'_, Arc<AppState>>,
    text: String,
) -> Result<TranslateResult, CommandError> {
    let text = checked(&text)?.to_owned();
    check_running(features::translate::is_running())?;
    let hub = state.ctx.providers.load_full();
    if hub.is_empty() {
        return Err(hub_error("no_provider", "", None));
    }
    let target = SnipOptions::from_config(&state.config.load()).target_language;
    let cancel = CancellationToken::new();
    if let Some(old) = CURRENT.lock().replace(cancel.clone()) {
        old.cancel();
    }
    let route = {
        let (cfg, index) = (state.config.load(), state.models.load());
        super::models::role_route(&cfg, &index, Role::Translate, None)
    };
    let req = translate_request(&text, &target);
    let events = super::models::ask_along(&hub, &route, req, cancel);
    run_translate(events, text, target).await
}

/// Cancels the translation in flight, if any.
#[tauri::command]
pub fn translate_cancel() -> Result<(), CommandError> {
    if let Some(t) = CURRENT.lock().take() {
        t.cancel();
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn empty_and_too_long_are_refused() {
        assert_eq!(checked("   ").unwrap_err().code, "empty");
        assert_eq!(
            checked(&"a".repeat(MAX_CHARS + 1)).unwrap_err().code,
            "too_long"
        );
        assert_eq!(
            checked(&"é".repeat(MAX_CHARS)).ok().map(str::len),
            Some(MAX_CHARS * 2)
        );
    }

    #[test]
    fn secret_text_is_blocked_before_any_provider() {
        let key = format!("sk-{}", "aB3xK9mQ".repeat(5));
        let e = checked(&format!("translate {key}")).unwrap_err();
        assert_eq!(e.code, "secret_blocked");
        assert!(!e.message.contains(&key));
    }

    #[test]
    fn plain_text_is_trimmed() {
        assert_eq!(
            checked("  hola mundo \n").map_err(|e| e.code),
            Ok("hola mundo")
        );
    }

    #[test]
    fn gate_and_offline_wording() {
        assert!(check_running(true).is_ok());
        assert_eq!(check_running(false).unwrap_err().code, "mode_disabled");
        let e = hub_error("all_failed", "x", Some("network error: dns"));
        assert_eq!(e.message, "You're offline. The text was not sent.");
    }

    #[test]
    fn translate_request_is_text_only() {
        let r = translate_request("Hola", "English");
        assert!(r.messages[0].images.is_empty());
        assert_eq!(r.messages[0].content, "<snip>\nHola\n</snip>");
        assert_eq!(
            r.system.as_deref(),
            Some(::snip::translate::instructions("English").as_str())
        );
    }

    #[test]
    fn hub_errors_map_to_codes() {
        assert_eq!(hub_error("no_provider", "x", None).code, "no_provider");
        assert_eq!(
            hub_error(
                "all_failed",
                "every provider failed",
                Some("network error: dns")
            )
            .code,
            "offline"
        );
        let e = hub_error("provider_error", "server returned HTTP 401", None);
        assert_eq!(
            (e.code.as_str(), e.message.as_str()),
            ("provider", "server returned HTTP 401")
        );
    }

    fn started(provider: &str, model: &str) -> HubEvent {
        HubEvent::Started {
            provider: provider.into(),
            model: model.into(),
        }
    }

    async fn run(events: Vec<HubEvent>) -> Result<TranslateResult, CommandError> {
        run_translate(
            futures::stream::iter(events),
            String::new(),
            "English".into(),
        )
        .await
    }

    #[tokio::test]
    async fn the_loop_parses_a_finished_reply() {
        let reply = r#"{"original":"hola","source_language":"Spanish","strict":"hello","conversational":"hi"}"#;
        let r = run(vec![
            started("a", "m1"),
            HubEvent::Delta { text: reply.into() },
            HubEvent::Done {
                provider: "a".into(),
            },
        ])
        .await
        .expect("done");
        assert_eq!(
            (r.strict.as_str(), r.conversational.as_str()),
            ("hello", "hi")
        );
        assert_eq!(
            (r.source.as_str(), r.source_language.as_str()),
            ("hola", "Spanish")
        );
        assert_eq!(
            (r.provider.as_str(), r.model.as_str(), r.target.as_str()),
            ("a", "m1", "English")
        );
    }

    #[tokio::test]
    async fn the_loop_follows_a_fallback_and_maps_errors() {
        let r = run(vec![
            started("a", "m1"),
            HubEvent::Fallback {
                from: "a".into(),
                to: "b".into(),
                reason: "HTTP 500".into(),
            },
            HubEvent::Delta { text: "ok".into() },
            HubEvent::Done {
                provider: "b".into(),
            },
        ])
        .await
        .expect("done");
        assert_eq!((r.provider.as_str(), r.model.as_str()), ("b", ""));
        let e = run(vec![HubEvent::Error {
            code: "all_failed".into(),
            message: "every provider failed".into(),
        }])
        .await
        .expect_err("error");
        assert_eq!(e.code, "provider");
        let e = run(vec![started("a", "m1")]).await.expect_err("no done");
        assert_eq!(e.code, "cancelled");
    }

    #[test]
    fn cancel_with_nothing_running_is_ok() {
        assert!(translate_cancel().is_ok());
    }
}
