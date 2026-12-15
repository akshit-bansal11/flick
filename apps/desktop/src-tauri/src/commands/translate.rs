//! The `translate_text` and `translate_cancel` commands (Translate, `?=`, launcher window only).
//! Typed text goes to the user's AI providers only on Enter, after the secret check, through the
//! same request and hub loop as Snip's translate. The text is never logged.
use crate::error::CommandError;
use crate::snip::{TranslateResult, hub_error, run_translate, translate_request};
use crate::state::AppState;
use features::snip::SnipOptions;
use launcher_core::detect::looks_secret;
use launcher_core::models::Role;
use parking_lot::Mutex;
use std::sync::Arc;
use tauri::State;
use tokio_util::sync::CancellationToken;

/// Longest text sent, in characters.
const MAX_CHARS: usize = 4000;

/// Cancels the translation in flight; a new one or `translate_cancel` fires it.
static CURRENT: Mutex<Option<CancellationToken>> = Mutex::new(None);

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

/// Snip's offline copy talks about the snip; this one is about typed text.
fn typed_wording(e: CommandError) -> CommandError {
    if e.code == "offline" {
        CommandError::new("offline", "You're offline. The text was not sent.")
    } else {
        e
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
    let req = translate_request(&text, None, &target);
    let events = super::models::ask_along(&hub, &route, req, cancel);
    run_translate(events, text, target, false)
        .await
        .map_err(typed_wording)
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
        let e = typed_wording(hub_error("all_failed", "x", Some("network error: dns")));
        assert_eq!(e.message, "You're offline. The text was not sent.");
        assert_eq!(
            typed_wording(CommandError::new("provider", "HTTP 401")).message,
            "HTTP 401"
        );
    }

    #[test]
    fn cancel_with_nothing_running_is_ok() {
        assert!(translate_cancel().is_ok());
    }
}
