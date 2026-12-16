//! Guards ADR-011 rule 3: strict CSP and minimal per-window capabilities.
//! `style-src 'unsafe-inline'` is required because React emits inline style attributes.

use serde_json::Value;

const CSP: &str = "default-src 'self'; connect-src ipc: http://ipc.localhost; img-src 'self' data:; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'";

fn load(path: &str) -> Value {
    let full = format!("{}/{path}", env!("CARGO_MANIFEST_DIR"));
    let text = std::fs::read_to_string(&full).unwrap();
    serde_json::from_str(&text).unwrap()
}

fn perms(name: &str) -> Vec<String> {
    load(&format!("capabilities/{name}.json"))["permissions"]
        .as_array()
        .unwrap()
        .iter()
        .map(|p| p.as_str().unwrap().to_owned())
        .collect()
}

#[test]
fn csp_is_exact() {
    let conf = load("tauri.conf.json");
    assert_eq!(conf["app"]["security"]["csp"].as_str(), Some(CSP));
}

#[test]
fn no_forbidden_permissions() {
    for name in ["default", "settings"] {
        for p in perms(name) {
            for bad in [
                "shell:",
                "fs:",
                "http:",
                "opener:",
                "global-shortcut:",
                "autostart:",
                // The Tauri clipboard plugin; Flick's own `clipboard-clear` command is allowed.
                "clipboard-manager:",
                "core:default",
            ] {
                assert!(!p.contains(bad), "{name} has {p}");
            }
        }
    }
}

#[test]
fn launcher_lacks_settings_commands() {
    let p = perms("default");
    for c in [
        "set-secret",
        "delete-secret",
        "list-secrets",
        "set-provider",
        "list-models",
        "set-model-pick",
        "get-key-bindings",
        "set-key-bindings",
        "preview-vscode-theme",
        "save-imported-theme",
        "delete-imported-theme",
        "capture-folder-info",
        "pick-capture-folder",
        "open-capture-folder",
        "snippets-get",
        "snippets-save",
        "snippets-reveal",
        "clipboard-clear",
    ] {
        assert!(!p.contains(&format!("allow-{c}")), "launcher has {c}");
    }
}

#[test]
fn settings_lacks_launcher_commands() {
    let p = perms("settings");
    for c in [
        "launch",
        "item-action",
        "search",
        "ask-stream",
        "web-search",
        "tray-action",
        "home-items",
        "toggle-pin",
        "translate-text",
        "translate-cancel",
    ] {
        assert!(!p.contains(&format!("allow-{c}")), "settings has {c}");
    }
}

#[test]
fn translate_is_launcher_only() {
    for c in ["allow-translate-text", "allow-translate-cancel"] {
        assert!(
            perms("default").contains(&c.to_owned()),
            "launcher lacks {c}"
        );
        for name in ["settings", "snip"] {
            assert!(!perms(name).contains(&c.to_owned()), "{name} has {c}");
        }
    }
}

#[test]
fn launcher_and_settings_both_set_appearance() {
    for name in ["default", "settings"] {
        assert!(
            perms(name).contains(&"allow-set-appearance".to_owned()),
            "{name} lacks set-appearance"
        );
    }
}

#[test]
fn snip_shot_and_text_are_overlay_only() {
    for c in [
        "allow-snip-text",
        "allow-snip-shot",
        "allow-snip-ai-text",
        "allow-snip-ai-shot",
    ] {
        assert!(perms("snip").contains(&c.to_owned()), "overlay lacks {c}");
        for name in ["default", "settings"] {
            assert!(!perms(name).contains(&c.to_owned()), "{name} has {c}");
        }
    }
}

#[test]
fn snip_record_start_is_overlay_only() {
    let c = "allow-snip-record-start";
    assert!(perms("snip").contains(&c.to_owned()), "overlay lacks {c}");
    for name in ["default", "settings"] {
        assert!(!perms(name).contains(&c.to_owned()), "{name} has {c}");
    }
}
