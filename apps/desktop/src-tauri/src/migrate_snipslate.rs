//! One-time import of Snipslate's settings and API keys (MERGE-PLAN decision 12).
//!
//! Reads `%APPDATA%\Snipslate\settings.json` and the Credential Manager entries with service
//! `Snipslate` and user `Anthropic|OpenAI|OpenRouter|Custom`. Snipslate's file and entries are
//! only read, never changed or deleted. A key is copied only when Flick has none for that
//! provider. `general.snipslate_migrated` stops repeats.
//!
//! When anything moved, or something needs the user's attention, the launcher window gets
//! `migrate://snipslate` with a [`Notice`]; the same payload is kept for one call of
//! `take_migration_notice() -> Option<Notice>`, so a window that was not yet listening still
//! shows it once. The payload never holds a key value.

use crate::commands::providers::{Patch, apply_patch, entry_of, expected_host, host_of, preset_of};
use crate::state::AppState;
use features::snip::{LANGUAGES, SnipOptions};
use launcher_core::config::Config;
use parking_lot::Mutex;
use providers::secret::{SecretName, SecretVault};
use secrecy::{ExposeSecret, SecretString};
use serde::{Deserialize, Serialize};
use std::sync::Arc;
use tauri::{AppHandle, Emitter, Manager, State};

/// Snipslate's keyring service.
const SERVICE: &str = "Snipslate";
/// Event sent to the launcher window.
const EVENT: &str = "migrate://snipslate";
/// (Snipslate provider and keyring user, Flick preset id).
const PROVIDERS: [(&str, &str); 4] = [
    ("Anthropic", "anthropic"),
    ("OpenAI", "openai"),
    ("OpenRouter", "openrouter"),
    ("Custom", "custom"),
];
/// Longest Snipslate setting used or shown, in characters.
const MAX_FIELD: usize = 200;

/// What the migration did, for a one-time notice. Never carries a key value.
#[derive(Debug, Clone, Default, PartialEq, Eq, Serialize)]
pub struct Notice {
    /// Title of the provider set up from Snipslate's choice.
    pub provider: Option<String>,
    /// Titles of the providers whose keys were copied.
    pub keys: Vec<String>,
    /// Whether any setting (provider or Snip option) was applied.
    pub settings: bool,
    /// Things skipped or kept, in plain words.
    pub notes: Vec<String>,
}

/// The notice waiting for `take_migration_notice`.
#[derive(Default)]
pub struct Pending(Mutex<Option<Notice>>);

/// Snipslate's `settings.json` (PascalCase); missing fields are empty.
#[derive(Debug, Default, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
struct Snipslate {
    provider: String,
    model: String,
    custom_base_url: String,
    target_language: String,
    text_only: bool,
    translate_hotkey: String,
    copy_hotkey: String,
}

impl Snipslate {
    /// Clears every field longer than [`MAX_FIELD`] characters, with a note for each.
    fn cap(&mut self, n: &mut Notice) {
        for (what, field) in [
            ("model", &mut self.model),
            ("custom base URL", &mut self.custom_base_url),
            ("target language", &mut self.target_language),
            ("translate hotkey", &mut self.translate_hotkey),
            ("copy hotkey", &mut self.copy_hotkey),
        ] {
            if field.chars().count() > MAX_FIELD {
                field.clear();
                n.notes.push(format!(
                    "Snipslate's {what} was skipped: it is longer than {MAX_FIELD} characters."
                ));
            }
        }
    }
}

/// Runs the migration on `cfg` once: applies Snipslate's settings, copies its keys into
/// `vault`, and sets `general.snipslate_migrated`. `read_key` reads Snipslate's key for a
/// provider name (`Err` = unreadable). `None` when it already ran or there is nothing to tell.
pub(crate) fn migrate(
    cfg: &mut Config,
    vault: &SecretVault,
    settings: Option<&str>,
    read_key: impl Fn(&str) -> Result<Option<SecretString>, ()>,
) -> Option<Notice> {
    if cfg.general.snipslate_migrated {
        return None;
    }
    cfg.general.snipslate_migrated = true;
    let mut n = Notice::default();
    let mut custom_url = String::new();
    match settings.map(serde_json::from_str::<Snipslate>) {
        None => {}
        Some(Ok(mut s)) => {
            s.cap(&mut n);
            apply_settings(cfg, vault, &s, &mut n);
            custom_url = s.custom_base_url;
        }
        Some(Err(_)) => n
            .notes
            .push("Snipslate's settings file could not be read, so only keys were checked.".into()),
    }
    for (user, id) in PROVIDERS {
        // The host Snipslate sent this key to: its preset's, or its own Custom base URL's.
        let source = match id {
            "custom" => host_of(custom_url.trim()),
            _ => host_of(preset_of(id).default_base_url),
        };
        copy_key(cfg, vault, user, id, source.as_deref(), &read_key, &mut n);
    }
    (n != Notice::default()).then_some(n)
}

fn apply_settings(cfg: &mut Config, vault: &SecretVault, s: &Snipslate, n: &mut Notice) {
    if let Some(&(_, id)) = PROVIDERS.iter().find(|(u, _)| *u == s.provider)
        && let Some(cur) = entry_of(cfg, id)
    {
        let model = s.model.trim();
        let patch = Patch {
            enabled: (!cur.enabled).then_some(true),
            model: (cur.model.trim().is_empty() && !model.is_empty()).then(|| model.to_owned()),
            base_url: (id == "custom" && cur.base_url.trim().is_empty())
                .then(|| s.custom_base_url.clone()),
            ..Patch::default()
        };
        let title = preset_of(id).title;
        let touches = patch.enabled.is_some() || patch.model.is_some() || patch.base_url.is_some();
        if touches && apply_patch(vault, cfg, id, patch).is_ok() {
            n.provider = Some(title.to_owned());
            n.settings = true;
        } else if touches {
            n.notes.push(format!(
                "Snipslate's {title} base URL was skipped: only https, or http on this computer, works."
            ));
        }
    }
    apply_snip(cfg, s, n);
}

/// Copies Snip options that differ from Flick's defaults while Flick still has the default.
fn apply_snip(cfg: &mut Config, s: &Snipslate, n: &mut Notice) {
    let def = SnipOptions::default();
    let mut opts = SnipOptions::from_config(cfg);
    let mut changed: Vec<(&str, String)> = Vec::new();
    let lang = s.target_language.trim();
    if !lang.is_empty()
        && lang != def.target_language
        && opts.target_language == def.target_language
    {
        if LANGUAGES.contains(&lang) {
            opts.target_language = lang.to_owned();
            changed.push(("target_language", lang.to_owned()));
        } else {
            n.notes.push(format!(
                "Snipslate's target language {lang} is not offered, so English stays."
            ));
        }
    }
    let norm = launcher_core::hotkeys::normalize;
    for (key, want) in [
        ("copy_hotkey", s.copy_hotkey.trim()),
        ("translate_hotkey", s.translate_hotkey.trim()),
    ] {
        let mut next = opts.clone();
        let (field, default) = if key == "copy_hotkey" {
            (&mut next.copy_hotkey, &def.copy_hotkey)
        } else {
            (&mut next.translate_hotkey, &def.translate_hotkey)
        };
        if want.is_empty() || norm(want) == norm(default) || *field != *default {
            continue;
        }
        *field = want.to_owned();
        let ok = norm(want).is_some()
            && crate::hotkey::validate(want).is_ok()
            && crate::hotkey::check_clashes(
                &cfg.general.hotkey,
                &cfg.general.explain_hotkey,
                &next,
            )
            .is_ok();
        if ok {
            opts = next;
            changed.push((key, want.to_owned()));
        } else {
            n.notes.push(format!(
                "Snipslate's hotkey {want} clashes or is invalid, so Flick's {default} stays."
            ));
        }
    }
    let text_only = s.text_only && !opts.text_only;
    if changed.is_empty() && !text_only {
        return;
    }
    n.settings = true;
    let table = cfg.features.entry("snip".into()).or_default();
    for (key, value) in changed {
        table.insert(key.into(), value.into());
    }
    if text_only {
        table.insert("text_only".into(), true.into());
    }
}

/// Copies one Snipslate key into the vault exactly as the Providers page stores it, only when
/// Flick sends this provider's key to `source`, the host Snipslate sent it to.
fn copy_key(
    cfg: &mut Config,
    vault: &SecretVault,
    user: &str,
    id: &str,
    source: Option<&str>,
    read_key: &impl Fn(&str) -> Result<Option<SecretString>, ()>,
    n: &mut Notice,
) {
    let title = preset_of(id).title;
    let value = match read_key(user) {
        Ok(Some(v)) => v,
        Ok(None) => return,
        Err(()) => {
            n.notes
                .push(format!("Snipslate's {title} key could not be read."));
            return;
        }
    };
    let Some(host) = expected_host(cfg, id) else {
        n.notes.push(format!(
            "Snipslate's {title} key was not copied: set its base URL in Flick first."
        ));
        return;
    };
    if source != Some(host.as_str()) {
        n.notes.push(format!(
            "Snipslate's {title} key was not copied: Flick sends {title} requests to {host}, not \
             where Snipslate sent them."
        ));
        return;
    }
    let Ok(name) = SecretName::provider(id, &host) else {
        n.notes.push(format!(
            "Snipslate's {title} key was not copied: set its base URL in Flick first."
        ));
        return;
    };
    match vault.info(&name) {
        Ok(i) if i.present => {
            n.notes.push(format!(
                "Flick's own {title} key was kept; Snipslate's was not copied."
            ));
            return;
        }
        Ok(_) => {}
        Err(_) => {
            n.notes.push(format!(
                "Flick's {title} key could not be checked, so nothing was copied."
            ));
            return;
        }
    }
    // Trimmed as `set_secret` stores it.
    let value = SecretString::from(value.expose_secret().trim().to_owned());
    launcher_core::redact::global().register(value.expose_secret().as_bytes());
    if vault.set(&name, value).is_err() {
        n.notes
            .push(format!("Snipslate's {title} key could not be saved."));
        return;
    }
    // Same binding as `set_secret`: an entry without a key host gets the name's host.
    if let Some(mut e) = entry_of(cfg, id)
        && e.key_host.is_none()
    {
        e.key_host = Some(name.host().to_owned());
        cfg.providers.entries.insert(id.to_owned(), e);
        if !cfg.providers.order.iter().any(|i| i == id) {
            cfg.providers.order.push(id.to_owned());
        }
    }
    n.keys.push(title.to_owned());
}

/// Reads Snipslate's key for `user` from Credential Manager without changing it.
fn read_snipslate_key(user: &str) -> Result<Option<SecretString>, ()> {
    match keyring::Entry::new(SERVICE, user).and_then(|e| e.get_password()) {
        Ok(v) => Ok(Some(SecretString::from(v))),
        Err(keyring::Error::NoEntry) => Ok(None),
        Err(_) => Err(()),
    }
}

/// Snipslate's settings text; `None` when absent or unreadable.
fn read_settings() -> Option<String> {
    let path = std::path::PathBuf::from(std::env::var_os("APPDATA")?)
        .join("Snipslate")
        .join("settings.json");
    match std::fs::read_to_string(path) {
        Ok(t) => Some(t),
        Err(e) => {
            if e.kind() != std::io::ErrorKind::NotFound {
                tracing::warn!(%e, "snipslate settings unreadable");
            }
            None
        }
    }
}

/// Registers the notice slot and, unless it already ran, runs the migration off the main
/// thread. Call once in setup, after the app state exists.
pub fn start(app: &AppHandle) {
    app.manage(Pending::default());
    let state = Arc::clone(app.state::<Arc<AppState>>().inner());
    if state.config.load().general.snipslate_migrated {
        return;
    }
    let app = app.clone();
    tauri::async_runtime::spawn_blocking(move || {
        let settings = read_settings();
        let notice = match state.update_config(|cfg| {
            Ok(migrate(
                cfg,
                &state.vault,
                settings.as_deref(),
                read_snipslate_key,
            ))
        }) {
            Ok(Some(n)) => n,
            Ok(None) => return,
            Err(err) => {
                tracing::warn!(err = %err.message, "snipslate migration not saved");
                return;
            }
        };
        tracing::info!(
            keys = notice.keys.len(),
            settings = notice.settings,
            "snipslate migrated"
        );
        if notice.settings {
            let opts = SnipOptions::from_config(&state.config.load());
            if let Err(err) = crate::hotkey::sync_snip(&app, &opts) {
                tracing::warn!(err = %err.message, "snip hotkey sync failed");
            }
        }
        *app.state::<Pending>().0.lock() = Some(notice.clone());
        if let Err(err) = app.emit_to(crate::window::LABEL, EVENT, notice) {
            tracing::warn!(%err, "emit failed");
        }
    });
}

/// Returns the migration notice once, then `None`.
#[tauri::command]
pub fn take_migration_notice(pending: State<'_, Pending>) -> Option<Notice> {
    pending.0.lock().take()
}

#[cfg(test)]
mod tests {
    use super::*;
    use providers::secret::{MemoryBackend, MemoryMeta};
    use std::collections::HashMap;

    fn vault() -> SecretVault {
        SecretVault::new(
            Arc::new(MemoryBackend::default()),
            Arc::new(MemoryMeta::default()),
        )
    }

    fn fake(tag: &str) -> SecretString {
        SecretString::from(format!("{}{tag}", concat!("sk-", "fake-0123456789")))
    }

    /// Snipslate's store as a map; reads never change it.
    fn store(users: &[&str]) -> HashMap<String, String> {
        users
            .iter()
            .map(|u| ((*u).to_owned(), fake(u).expose_secret().to_owned()))
            .collect()
    }

    fn reader(
        m: &HashMap<String, String>,
    ) -> impl Fn(&str) -> Result<Option<SecretString>, ()> + '_ {
        move |u: &str| Ok(m.get(u).map(|v| SecretString::from(v.clone())))
    }

    fn present(v: &SecretVault, id: &str, host: &str) -> bool {
        v.info(&SecretName::provider(id, host).unwrap())
            .unwrap()
            .present
    }

    #[test]
    fn no_file_no_keys_marks_silently() {
        let (mut cfg, v) = (Config::default(), vault());
        let empty = store(&[]);
        assert_eq!(migrate(&mut cfg, &v, None, reader(&empty)), None);
        assert!(cfg.general.snipslate_migrated);
        let mut expected = Config::default();
        expected.general.snipslate_migrated = true;
        assert_eq!(cfg, expected);
    }

    #[test]
    fn anthropic_file_and_key_migrate_once() {
        let (mut cfg, v) = (Config::default(), vault());
        let snip = store(&["Anthropic"]);
        let json = r#"{"Provider":"Anthropic","Model":"claude-x","TargetLanguage":"German",
            "TextOnly":true,"TranslateHotkey":"Ctrl+Alt+Y","CopyHotkey":"Ctrl+Alt+C"}"#;
        let n = migrate(&mut cfg, &v, Some(json), reader(&snip)).unwrap();
        assert_eq!(n.provider.as_deref(), Some("Anthropic"));
        assert_eq!(n.keys, ["Anthropic"]);
        assert!(n.settings && n.notes.is_empty());
        let e = &cfg.providers.entries["anthropic"];
        assert!(e.enabled);
        // Flick's default model is set, so Snipslate's does not replace it.
        assert_eq!(
            e.model,
            Config::default().providers.entries["anthropic"].model
        );
        assert_eq!(e.key_host.as_deref(), Some("api.anthropic.com"));
        assert!(present(&v, "anthropic", "api.anthropic.com"));
        let o = SnipOptions::from_config(&cfg);
        assert_eq!(o.target_language, "German");
        assert!(o.text_only);
        assert_eq!(o.translate_hotkey, "Ctrl+Alt+Y");
        assert_eq!(o.copy_hotkey, "Ctrl+Alt+C");
        // Snipslate's entry is untouched, and a second run does nothing.
        assert_eq!(snip, store(&["Anthropic"]));
        let before = cfg.clone();
        assert_eq!(migrate(&mut cfg, &v, Some(json), reader(&snip)), None);
        assert_eq!(cfg, before);
    }

    #[test]
    fn existing_flick_key_is_kept() {
        let (mut cfg, v) = (Config::default(), vault());
        let name = SecretName::provider("openai", "api.openai.com").unwrap();
        v.set(
            &name,
            SecretString::from(concat!("sk-", "flick-0123456789").to_owned()),
        )
        .unwrap();
        let snip = store(&["OpenAI"]);
        let n = migrate(&mut cfg, &v, None, reader(&snip)).unwrap();
        assert!(n.keys.is_empty());
        assert!(n.notes.iter().any(|t| t.contains("OpenAI key was kept")));
        let last4 = v.info(&name).unwrap().last4;
        assert_eq!(last4.as_deref(), Some("6789"));
        assert_eq!(snip, store(&["OpenAI"]));
    }

    #[test]
    fn custom_url_accepted_or_rejected() {
        let (mut cfg, v) = (Config::default(), vault());
        let snip = store(&["Custom"]);
        let ok = r#"{"Provider":"Custom","Model":"m","CustomBaseUrl":"http://localhost:11434/v1"}"#;
        let n = migrate(&mut cfg, &v, Some(ok), reader(&snip)).unwrap();
        assert_eq!(n.keys, ["Custom"]);
        assert_eq!(
            cfg.providers.entries["custom"].base_url,
            "http://localhost:11434/v1"
        );
        assert!(present(&v, "custom", "localhost"));

        let (mut cfg, v) = (Config::default(), vault());
        let bad = r#"{"Provider":"Custom","CustomBaseUrl":"javascript:alert(1)"}"#;
        let n = migrate(&mut cfg, &v, Some(bad), reader(&snip)).unwrap();
        assert!(n.provider.is_none() && n.keys.is_empty());
        assert!(n.notes.iter().any(|t| t.contains("base URL was skipped")));
        assert!(!cfg.providers.entries["custom"].enabled);
        assert_eq!(snip, store(&["Custom"]));
    }

    #[test]
    fn key_is_not_copied_to_another_host() {
        let (mut cfg, v) = (Config::default(), vault());
        let mut custom = entry_of(&cfg, "custom").unwrap();
        custom.base_url = "https://a.example/v1".into();
        cfg.providers.entries.insert("custom".into(), custom);
        let mut openai = entry_of(&cfg, "openai").unwrap();
        openai.key_host = Some("proxy.example".into());
        cfg.providers.entries.insert("openai".into(), openai);
        let snip = store(&["Custom", "OpenAI"]);
        let json = r#"{"Provider":"Custom","CustomBaseUrl":"https://b.example/v1"}"#;
        let n = migrate(&mut cfg, &v, Some(json), reader(&snip)).unwrap();
        assert!(n.keys.is_empty());
        assert_eq!(
            n.notes
                .iter()
                .filter(|t| t.contains("not where Snipslate sent them"))
                .count(),
            2
        );
        assert!(!present(&v, "custom", "a.example"));
        assert!(!present(&v, "openai", "proxy.example"));
    }

    #[test]
    fn copied_key_is_trimmed() {
        let (mut cfg, v) = (Config::default(), vault());
        let read =
            |u: &str| {
                Ok((u == "OpenRouter")
                    .then(|| SecretString::from(" sk-fake-0123456789 \n".to_owned())))
            };
        let n = migrate(&mut cfg, &v, None, read).unwrap();
        assert_eq!(n.keys, ["OpenRouter"]);
        let name = SecretName::provider("openrouter", "openrouter.ai").unwrap();
        assert_eq!(v.info(&name).unwrap().last4.as_deref(), Some("6789"));
    }

    #[test]
    fn overlong_fields_are_skipped_with_a_note() {
        let (mut cfg, v) = (Config::default(), vault());
        let json = format!(r#"{{"TargetLanguage":"{}"}}"#, "x".repeat(MAX_FIELD + 1));
        let n = migrate(&mut cfg, &v, Some(json.as_str()), reader(&store(&[]))).unwrap();
        assert!(!n.settings);
        assert_eq!(n.notes.len(), 1);
        assert!(n.notes[0].contains("target language was skipped"));
        assert_eq!(
            SnipOptions::from_config(&cfg).target_language,
            SnipOptions::default().target_language
        );
    }

    #[test]
    fn invalid_json_still_copies_keys() {
        let (mut cfg, v) = (Config::default(), vault());
        let snip = store(&["OpenRouter"]);
        let n = migrate(&mut cfg, &v, Some("{not json"), reader(&snip)).unwrap();
        assert!(!n.settings);
        assert_eq!(n.keys, ["OpenRouter"]);
        assert!(n.notes[0].contains("settings file"));
        assert!(present(&v, "openrouter", "openrouter.ai"));
    }

    #[test]
    fn hotkey_clash_keeps_default() {
        let (mut cfg, v) = (Config::default(), vault());
        let clash = format!(r#"{{"CopyHotkey":"{}"}}"#, cfg.general.explain_hotkey);
        let n = migrate(&mut cfg, &v, Some(clash.as_str()), reader(&store(&[]))).unwrap();
        assert!(!n.settings);
        assert!(n.notes[0].contains("clashes"));
        assert_eq!(SnipOptions::from_config(&cfg).copy_hotkey, "Ctrl+Alt+C");
    }

    #[test]
    fn unreadable_key_does_not_stop_others() {
        let (mut cfg, v) = (Config::default(), vault());
        let snip = store(&["OpenAI"]);
        let read = |u: &str| {
            if u == "Anthropic" {
                Err(())
            } else {
                reader(&snip)(u)
            }
        };
        let n = migrate(&mut cfg, &v, None, read).unwrap();
        assert_eq!(n.keys, ["OpenAI"]);
        assert!(n.notes[0].contains("Anthropic key could not be read"));
    }

    #[test]
    fn notice_has_no_value_field() {
        let v = serde_json::to_value(Notice::default()).unwrap();
        let mut keys: Vec<_> = v.as_object().unwrap().keys().cloned().collect();
        keys.sort();
        assert_eq!(keys, ["keys", "notes", "provider", "settings"]);
    }
}
