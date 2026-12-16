//! Global hotkey registration (Rust-side only).
use features::explain;
use features::snip::{SnipFn, SnipOptions};
use serde_json::json;
use tauri::{AppHandle, Emitter};
use tauri_plugin_global_shortcut::{GlobalShortcutExt, Shortcut, ShortcutState};

use std::sync::{Mutex, OnceLock};

use crate::error::CommandError;
use crate::window;

/// Default launcher accelerator.
pub const DEFAULT: &str = "Alt+Space";

/// Builds the global-shortcut plugin: Esc while recording stops the recording, the Explain and
/// Snip hotkeys run their features; any other registered shortcut toggles the launcher.
pub fn plugin() -> tauri::plugin::TauriPlugin<tauri::Wry> {
    tauri_plugin_global_shortcut::Builder::new()
        .with_handler(|app, shortcut, event| {
            if event.state() != ShortcutState::Pressed {
                return;
            }
            let pressed = |a: &str| a.parse::<Shortcut>().is_ok_and(|s| s == *shortcut);
            let snip = snip_active()
                .into_iter()
                .find(|(_, a)| pressed(a))
                .map(|(f, _)| f);
            if record_stop_held() && pressed(RECORD_STOP_KEY) {
                match STOP_HOOK.get() {
                    Some(stop) => stop(app),
                    None => tracing::warn!("Esc pressed while recording but no stop hook is set"),
                }
            } else if explain_active().is_some_and(|a| pressed(&a)) {
                crate::explain::on_hotkey(app);
            } else if let Some(kind) = snip {
                crate::snip::start(app, kind);
            } else {
                window::toggle(app, "hotkey");
            }
        })
        .build()
}

/// The launcher accelerator this app actually holds (may differ from config after a fallback).
static ACTIVE: Mutex<Option<String>> = Mutex::new(None);

fn active() -> Option<String> {
    ACTIVE.lock().unwrap_or_else(|p| p.into_inner()).clone()
}

/// Rejects accelerators without a modifier (Ctrl/Alt/Shift/Super) so a bare key can never
/// become a system-wide hotkey. Windows-reserved chords are not checked here: the OS refuses
/// them at registration, and the UI explains them first (hotkeyRules.ts).
pub fn validate(accelerator: &str) -> Result<(), CommandError> {
    let mut parts = accelerator.split('+');
    let _key = parts.next_back();
    let has_mod = parts.any(|p| {
        matches!(
            p.trim().to_ascii_lowercase().as_str(),
            "ctrl"
                | "control"
                | "alt"
                | "shift"
                | "super"
                | "win"
                | "meta"
                | "cmd"
                | "commandorcontrol"
                | "cmdorctrl"
        )
    });
    if has_mod {
        Ok(())
    } else {
        Err(CommandError::new(
            "hotkey_invalid",
            "A hotkey needs Ctrl, Alt, Shift or Win plus a key.",
        ))
    }
}

/// Binds the launcher hotkey to `new`, releasing the one this app held before.
/// A no-op when `new` is already ours; on failure the previous binding stays.
pub fn rebind_launcher(app: &AppHandle, new: &str) -> Result<(), CommandError> {
    validate(new)?;
    let prev = active();
    if prev.as_deref() == Some(new) {
        return Ok(());
    }
    register(app, "launcher", new)
        .map_err(|e| CommandError::new("hotkey_conflict", format!("{e:#}")))?;
    if let Some(p) = prev
        && let Err(err) = app.global_shortcut().unregister(p.as_str())
    {
        tracing::warn!(%err, "unregistering old hotkey failed");
    }
    *ACTIVE.lock().unwrap_or_else(|p| p.into_inner()) = Some(new.to_owned());
    Ok(())
}

/// The Explain accelerator this app holds right now; `None` while the feature is off.
static EXPLAIN: Mutex<Option<String>> = Mutex::new(None);

fn explain_active() -> Option<String> {
    EXPLAIN.lock().unwrap_or_else(|p| p.into_inner()).clone()
}

/// Makes the Explain binding match the feature: `accelerator` while the feature runs, none when
/// it is off. A no-op when already right; on failure the previous binding stays.
pub fn sync_explain(app: &AppHandle, accelerator: &str) -> Result<(), CommandError> {
    let want = explain::is_running().then_some(accelerator);
    if let Some(w) = want {
        validate(w)?;
    }
    let prev = explain_active();
    if prev.as_deref() == want {
        return Ok(());
    }
    if let Some(w) = want {
        register(app, "explain", w)
            .map_err(|e| CommandError::new("hotkey_conflict", format!("{e:#}")))?;
    }
    if let Some(p) = prev
        && let Err(err) = app.global_shortcut().unregister(p.as_str())
    {
        tracing::warn!(%err, "unregistering old explain hotkey failed");
    }
    *EXPLAIN.lock().unwrap_or_else(|p| p.into_inner()) = want.map(str::to_owned);
    Ok(())
}

/// The Snip accelerators this app holds right now, by function; empty while the feature is off.
static SNIP: Mutex<Vec<(SnipFn, String)>> = Mutex::new(Vec::new());

fn snip_active() -> Vec<(SnipFn, String)> {
    SNIP.lock().unwrap_or_else(|p| p.into_inner()).clone()
}

/// Makes the Snip bindings match the feature: the hotkey of every function that is on while it
/// runs, none when it is off. Keys no longer wanted are released first; a key that fails to
/// register is left out and its error returned after the rest are bound.
pub fn sync_snip(app: &AppHandle, opts: &SnipOptions) -> Result<(), CommandError> {
    let want: Vec<(SnipFn, String)> = if features::snip::is_running() {
        opts.hotkeys()
    } else {
        Vec::new()
    };
    for (_, a) in &want {
        validate(a)?;
    }
    let prev = snip_active();
    if prev == want {
        return Ok(());
    }
    for (_, p) in &prev {
        if !want.iter().any(|(_, w)| w == p)
            && let Err(err) = app.global_shortcut().unregister(p.as_str())
        {
            tracing::warn!(%err, "unregistering old snip hotkey failed");
        }
    }
    let mut held = Vec::new();
    let mut failed = None;
    for (m, a) in want {
        if prev.iter().any(|(_, p)| *p == a) || register(app, "snip", &a).is_ok() {
            held.push((m, a));
        } else {
            failed = Some(a);
        }
    }
    *SNIP.lock().unwrap_or_else(|p| p.into_inner()) = held;
    match failed {
        Some(a) => Err(CommandError::new(
            "hotkey_conflict",
            format!("{a} could not be registered; another app may use it."),
        )),
        None => Ok(()),
    }
}

/// Refuses bindings where two of launcher, Explain and the Snip functions that are on share one
/// accelerator, e.g. "Alt+Shift+T is used by Explain this and Copy text. Pick another key for one
/// of them."
pub fn check_clashes(
    launcher: &str,
    explain: &str,
    snip: &SnipOptions,
) -> Result<(), CommandError> {
    let snip = snip.hotkeys();
    let mut all = vec![("Launcher", launcher), ("Explain this", explain)];
    all.extend(snip.iter().map(|(f, a)| (f.label(), a.as_str())));
    match launcher_core::hotkeys::conflicts(&all).into_iter().next() {
        Some((a, b, accel)) => Err(CommandError::new(
            "hotkey_clash",
            format!("{accel} is used by {a} and {b}. Pick another key for one of them."),
        )),
        None => Ok(()),
    }
}

/// The key that stops a recording. Held globally only while recording, so it takes Esc from
/// every app for that time; it has no modifier, so it bypasses [`validate`] on purpose.
pub const RECORD_STOP_KEY: &str = "Escape";

/// What Esc runs while recording; the recorder sets it once at startup.
static STOP_HOOK: OnceLock<fn(&AppHandle)> = OnceLock::new();

/// Sets the routine Esc runs while recording. Only the first call counts.
pub fn set_record_stop_hook(stop: fn(&AppHandle)) {
    if STOP_HOOK.set(stop).is_err() {
        tracing::warn!("record stop hook already set");
    }
}

/// True while this app holds [`RECORD_STOP_KEY`].
static RECORD_STOP: Mutex<bool> = Mutex::new(false);

fn record_stop_held() -> bool {
    *RECORD_STOP.lock().unwrap_or_else(|p| p.into_inner())
}

/// Holds Esc as a global shortcut while `on` (a recording runs) and releases it otherwise.
/// A no-op when already right; on failure nothing is held.
pub fn sync_record_stop(app: &AppHandle, on: bool) -> Result<(), CommandError> {
    let mut held = RECORD_STOP.lock().unwrap_or_else(|p| p.into_inner());
    if *held == on {
        return Ok(());
    }
    if on {
        register(app, "record-stop", RECORD_STOP_KEY)
            .map_err(|e| CommandError::new("hotkey_conflict", format!("{e:#}")))?;
    } else if let Err(err) = app.global_shortcut().unregister(RECORD_STOP_KEY) {
        tracing::warn!(%err, "releasing Esc after recording failed");
    }
    *held = on;
    Ok(())
}

/// Registers `accelerator`; on failure emits `hotkey://conflict` and returns the error.
pub fn register(app: &AppHandle, which: &str, accelerator: &str) -> Result<(), anyhow::Error> {
    app.global_shortcut()
        .register(accelerator)
        .map(|()| {
            tracing::info!(which, accelerator, "hotkey registered");
        })
        .map_err(|err| {
            tracing::warn!(%err, which, accelerator, "hotkey registration failed");
            if let Err(e) = app.emit(
                "hotkey://conflict",
                json!({ "which": which, "accelerator": accelerator }),
            ) {
                tracing::warn!(%e, "emit failed");
            }
            anyhow::Error::new(err).context(format!("registering {which} hotkey {accelerator}"))
        })
}

/// True while the tour holds the global hotkeys released so its demo can see the keys.
static PAUSED: Mutex<bool> = Mutex::new(false);

/// Releases (`true`) or restores (`false`) the launcher, Explain and Snip global shortcuts.
/// The bindings in `ACTIVE`/`EXPLAIN`/`SNIP` stay put, so resume restores exactly what was held.
/// Idempotent: pausing twice or resuming while running does nothing.
pub fn set_paused(app: &AppHandle, paused: bool) {
    let mut flag = PAUSED.lock().unwrap_or_else(|p| p.into_inner());
    if *flag == paused {
        return;
    }
    *flag = paused;
    let snip = snip_active().into_iter().map(|(_, a)| ("snip", Some(a)));
    for (which, acc) in [("launcher", active()), ("explain", explain_active())]
        .into_iter()
        .chain(snip)
    {
        let Some(acc) = acc else { continue };
        if paused {
            match app.global_shortcut().unregister(acc.as_str()) {
                Ok(()) => tracing::info!(which, acc, "hotkey paused"),
                Err(err) => tracing::warn!(%err, which, acc, "pausing hotkey failed"),
            }
        } else if app.global_shortcut().is_registered(acc.as_str()) {
            // Re-registered while paused (rebind, sync_explain) or never released: nothing to restore.
            tracing::info!(which, acc, "hotkey already registered");
        } else if register(app, which, &acc).is_ok() {
            tracing::info!(which, acc, "hotkey resumed");
        }
    }
}

/// Tour command: pause or resume the global hotkeys.
#[tauri::command]
pub fn set_hotkeys_paused(app: AppHandle, paused: bool) -> Result<(), CommandError> {
    set_paused(&app, paused);
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::{RECORD_STOP_KEY, Shortcut, SnipOptions, check_clashes, validate};

    #[test]
    fn clash_names_both_bindings() {
        let snip = SnipOptions::default();
        let e = check_clashes("Alt+Space", "shift+alt+t", &snip).unwrap_err();
        assert_eq!(e.code, "hotkey_clash");
        assert_eq!(
            e.message,
            "Alt+Shift+T is used by Explain this and Copy text. Pick another key for one of them."
        );
        assert!(check_clashes("Alt+Space", "Alt+Shift+Space", &snip).is_ok());
        // A function that is off holds no key, so it cannot clash.
        let off = SnipOptions {
            text_enabled: false,
            ..SnipOptions::default()
        };
        assert!(check_clashes("Alt+Space", "Alt+Shift+T", &off).is_ok());
        let e = check_clashes("Alt+Shift+S", "Alt+Shift+Space", &snip).unwrap_err();
        assert!(e.message.contains("Launcher and Screenshot"));
        let e = check_clashes("Alt+Space", "Alt+Shift+R", &snip).unwrap_err();
        assert!(e.message.contains("Explain this and Record"));
    }

    #[test]
    fn requires_a_modifier() {
        assert_eq!(validate("Tab").unwrap_err().code, "hotkey_invalid");
        assert_eq!(validate("A").unwrap_err().code, "hotkey_invalid");
        assert_eq!(validate("").unwrap_err().code, "hotkey_invalid");
        assert!(validate("Alt+Space").is_ok());
        assert!(validate("Ctrl+Shift+K").is_ok());
        assert!(validate("Super+L").is_ok());
    }

    #[test]
    fn esc_stop_key_parses_but_is_never_a_user_hotkey() {
        assert!(RECORD_STOP_KEY.parse::<Shortcut>().is_ok());
        assert_eq!(
            validate(RECORD_STOP_KEY).unwrap_err().code,
            "hotkey_invalid"
        );
    }
}
