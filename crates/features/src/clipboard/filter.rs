//! Whether one clipboard change may be stored. Pure, so every skip reason is tested.

use launcher_core::detect::looks_secret;

/// Why a clipboard change is not stored.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Reason {
    /// The copying app asked to keep it out of clipboard history (password managers, Flick).
    Excluded,
    /// History is paused.
    Paused,
    /// The copying app is in the ignored-apps list.
    IgnoredApp,
    /// No text, or only whitespace.
    Empty,
    /// Longer than the stored maximum.
    TooLong,
    /// Looks like a secret or API key (the same detector Explain this uses).
    Secret,
}

/// Outcome of [`decide`].
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Decision {
    /// Store it.
    Keep,
    /// Drop it.
    Skip(Reason),
}

/// Whether `app` (an exe name such as `KeePassXC.exe`) matches an ignored entry, with or
/// without `.exe`, ignoring case.
fn ignored_app(app: &str, ignored: &[String]) -> bool {
    let app = app.trim().to_ascii_lowercase();
    if app.is_empty() {
        return false;
    }
    let stem = app.strip_suffix(".exe").unwrap_or(&app);
    ignored.iter().any(|i| {
        let i = i.trim().to_ascii_lowercase();
        let i = i.strip_suffix(".exe").unwrap_or(&i);
        !i.is_empty() && i == stem
    })
}

/// Decides whether clipboard `text` copied from `app` is stored. `excluded` is the history
/// exclusion check of the clipboard item; `max` is the longest stored text in characters.
pub fn decide(
    text: &str,
    app: &str,
    excluded: bool,
    paused: bool,
    ignored: &[String],
    max: usize,
) -> Decision {
    let reason = if excluded {
        Reason::Excluded
    } else if paused {
        Reason::Paused
    } else if ignored_app(app, ignored) {
        Reason::IgnoredApp
    } else if text.trim().is_empty() {
        Reason::Empty
    } else if text.chars().count() > max {
        Reason::TooLong
    } else if looks_secret(text).is_some() {
        Reason::Secret
    } else {
        return Decision::Keep;
    };
    Decision::Skip(reason)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn d(text: &str, app: &str, excluded: bool, paused: bool, ignored: &[&str]) -> Decision {
        let ignored: Vec<String> = ignored.iter().map(|s| (*s).to_owned()).collect();
        decide(text, app, excluded, paused, &ignored, 20)
    }

    #[test]
    fn plain_text_is_kept() {
        assert_eq!(
            d("hello world", "notepad.exe", false, false, &[]),
            Decision::Keep
        );
    }

    #[test]
    fn password_manager_exclusion_skips() {
        assert_eq!(
            d("hunter2", "KeePassXC.exe", true, false, &[]),
            Decision::Skip(Reason::Excluded)
        );
    }

    #[test]
    fn paused_skips() {
        assert_eq!(
            d("hello", "notepad.exe", false, true, &[]),
            Decision::Skip(Reason::Paused)
        );
    }

    #[test]
    fn ignored_app_matches_with_or_without_exe_any_case() {
        for entry in ["notepad.exe", "Notepad", " NOTEPAD.EXE "] {
            assert_eq!(
                d("hello", "notepad.exe", false, false, &[entry]),
                Decision::Skip(Reason::IgnoredApp),
                "{entry}"
            );
        }
        assert_eq!(
            d("hello", "notepad.exe", false, false, &["note"]),
            Decision::Keep
        );
        assert_eq!(d("hello", "", false, false, &[""]), Decision::Keep);
    }

    #[test]
    fn empty_and_whitespace_skip() {
        for t in ["", "  \n\t"] {
            assert_eq!(
                d(t, "a.exe", false, false, &[]),
                Decision::Skip(Reason::Empty)
            );
        }
    }

    #[test]
    fn over_max_skips_and_max_is_kept() {
        assert_eq!(
            d(&"a".repeat(21), "a.exe", false, false, &[]),
            Decision::Skip(Reason::TooLong)
        );
        assert_eq!(
            d(&"é".repeat(20), "a.exe", false, false, &[]),
            Decision::Keep
        );
    }

    #[test]
    fn fake_api_key_skips() {
        // Split so secret scanners do not flag the fake key.
        let key = concat!("ghp_", "abcdefghij");
        let ignored: Vec<String> = Vec::new();
        assert_eq!(
            decide(
                &format!("{key}klmnopqrstuvwxyz0123"),
                "code.exe",
                false,
                false,
                &ignored,
                100
            ),
            Decision::Skip(Reason::Secret)
        );
    }
}
