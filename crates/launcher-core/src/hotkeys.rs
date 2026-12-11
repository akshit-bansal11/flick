//! Pure hotkey checks: one spelling per accelerator, and clashes between bindings.

/// Modifier names in canonical order.
const ORDER: [&str; 4] = ["Ctrl", "Alt", "Shift", "Super"];

fn modifier(name: &str) -> Option<&'static str> {
    match name.to_ascii_lowercase().as_str() {
        "ctrl" | "control" | "commandorcontrol" | "cmdorctrl" => Some("Ctrl"),
        "alt" | "option" => Some("Alt"),
        "shift" => Some("Shift"),
        "super" | "win" | "meta" | "cmd" | "command" => Some("Super"),
        _ => None,
    }
}

/// One spelling of `accel`: case-insensitive, `Control` = `Ctrl`, `Win`/`Super`/`Meta` = `Super`,
/// `Option` = `Alt`, modifiers ordered Ctrl, Alt, Shift, Super, key uppercased. `None` when empty or
/// malformed (an empty part or an unknown modifier).
pub fn normalize(accel: &str) -> Option<String> {
    let mut parts: Vec<&str> = accel.split('+').map(str::trim).collect();
    let key = parts.pop()?;
    if key.is_empty() {
        return None;
    }
    let mut mods = parts
        .into_iter()
        .map(modifier)
        .collect::<Option<Vec<_>>>()?;
    mods.sort_by_key(|m| ORDER.iter().position(|o| o == m));
    mods.dedup();
    let mut out = mods.join("+");
    if !out.is_empty() {
        out.push('+');
    }
    out.push_str(&key.to_uppercase());
    Some(out)
}

/// Every pair of `(label, accelerator)` bindings that share one non-empty accelerator, as
/// `(first label, second label, normalized accelerator)` in input order.
pub fn conflicts(bindings: &[(&str, &str)]) -> Vec<(String, String, String)> {
    let norm: Vec<(&str, Option<String>)> = bindings
        .iter()
        .map(|(label, a)| (*label, normalize(a)))
        .collect();
    let mut out = Vec::new();
    for (i, (first, a)) in norm.iter().enumerate() {
        let Some(a) = a else { continue };
        for (second, b) in &norm[i + 1..] {
            if b.as_ref() == Some(a) {
                out.push(((*first).to_owned(), (*second).to_owned(), a.clone()));
            }
        }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn aliases_and_case() {
        assert_eq!(normalize("control+alt+t").as_deref(), Some("Ctrl+Alt+T"));
        assert_eq!(normalize("Win+Shift+s").as_deref(), Some("Shift+Super+S"));
        assert_eq!(normalize("Meta+Option+a").as_deref(), Some("Alt+Super+A"));
        assert_eq!(normalize("Alt+Space").as_deref(), Some("Alt+SPACE"));
    }

    #[test]
    fn modifier_order_does_not_matter() {
        assert_eq!(normalize("Shift+Alt+Ctrl+K"), normalize("Ctrl+Alt+Shift+K"));
        assert_eq!(normalize("Alt+Ctrl+C").as_deref(), Some("Ctrl+Alt+C"));
    }

    #[test]
    fn empty_and_malformed_are_none() {
        assert_eq!(normalize(""), None);
        assert_eq!(normalize("Ctrl+"), None);
        assert_eq!(normalize("Hyper+K"), None);
    }

    #[test]
    fn empty_bindings_never_clash() {
        assert!(conflicts(&[("Pick colour", ""), ("Other", "")]).is_empty());
        assert!(
            conflicts(&[
                ("Launcher", "Alt+Space"),
                ("Explain this", "Alt+Shift+Space")
            ])
            .is_empty()
        );
    }

    #[test]
    fn three_way_clash_lists_every_pair() {
        let c = conflicts(&[
            ("Explain this", "Ctrl+Alt+T"),
            ("Launcher", "Alt+Space"),
            ("Translate", "alt+control+t"),
            ("Copy text", "Control+Alt+T"),
        ]);
        let t = "Ctrl+Alt+T".to_owned();
        assert_eq!(
            c,
            vec![
                ("Explain this".into(), "Translate".into(), t.clone()),
                ("Explain this".into(), "Copy text".into(), t.clone()),
                ("Translate".into(), "Copy text".into(), t),
            ]
        );
    }
}
