//! The symbols that enter each mode of the bar. Every mode has a default; `[prefixes]` in the
//! config replaces some of them. Two modes can never share a symbol.

use std::collections::{BTreeMap, BTreeSet};

/// Mode ids and their default prefixes, in the order the bar shows them.
pub const DEFAULTS: [(&str, &str); 9] = [
    ("find", "/"),
    ("commands", ">"),
    ("calc", "="),
    ("query", "?"),
    ("translate", "?="),
    ("windows", "@"),
    ("snippets", ";"),
    ("clipboard", "<"),
    ("emoji", ":"),
];

/// Longest prefix, in characters.
const MAX_LEN: usize = 2;

/// Why a prefix was refused. The text is shown to the user.
#[derive(thiserror::Error, Debug, Clone, PartialEq, Eq)]
pub enum PrefixError {
    /// No mode has this id.
    #[error("unknown mode")]
    UnknownMode,
    /// Not one or two symbols. Letters and digits would start ordinary searches.
    #[error("use one or two symbols, not letters, numbers or spaces")]
    NotASymbol,
    /// Another mode already uses it.
    #[error("another mode already uses that prefix")]
    Taken,
}

/// ASCII punctuation, plus the symbols other keyboard layouts have keys for (`§`, `£`, `€`).
fn is_symbol(c: char) -> bool {
    c.is_ascii_punctuation()
        || c == '€'
        || (('\u{a1}'..='\u{bf}').contains(&c) && !c.is_alphanumeric() && c != '\u{ad}')
}

fn well_formed(prefix: &str) -> bool {
    (1..=MAX_LEN).contains(&prefix.chars().count()) && prefix.chars().all(is_symbol)
}

/// Checks a full set of overrides (mode id to prefix). Blank values and values equal to the default
/// are dropped, so the result holds real changes only.
pub fn validate(
    overrides: BTreeMap<String, String>,
) -> Result<BTreeMap<String, String>, PrefixError> {
    let mut out = BTreeMap::new();
    for (mode, raw) in overrides {
        let (_, default) = DEFAULTS
            .iter()
            .find(|(id, _)| *id == mode)
            .ok_or(PrefixError::UnknownMode)?;
        let prefix = raw.trim();
        if prefix.is_empty() || prefix == *default {
            continue;
        }
        if !well_formed(prefix) {
            return Err(PrefixError::NotASymbol);
        }
        out.insert(mode, prefix.to_owned());
    }
    let mut seen = BTreeSet::new();
    for (id, default) in DEFAULTS {
        if !seen.insert(out.get(id).map_or(default, String::as_str)) {
            return Err(PrefixError::Taken);
        }
    }
    Ok(out)
}

/// Load-time check of a hand-edited table: one bad entry puts every prefix back to its default.
pub(crate) fn sanitize(overrides: BTreeMap<String, String>) -> BTreeMap<String, String> {
    validate(overrides).unwrap_or_default()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn map(pairs: &[(&str, &str)]) -> BTreeMap<String, String> {
        pairs
            .iter()
            .map(|(k, v)| ((*k).to_owned(), (*v).to_owned()))
            .collect()
    }

    #[test]
    fn defaults_never_clash() {
        assert_eq!(validate(BTreeMap::new()), Ok(BTreeMap::new()));
    }

    #[test]
    fn changes_are_kept_and_blanks_and_defaults_dropped() {
        let got = validate(map(&[
            ("windows", "!"),
            ("emoji", "::"),
            ("calc", " "),
            ("find", "/"),
        ]));
        assert_eq!(got, Ok(map(&[("windows", "!"), ("emoji", "::")])));
    }

    #[test]
    fn two_modes_never_share_a_symbol() {
        for clash in [
            map(&[("windows", "/")]),
            map(&[("find", "@")]),
            map(&[("windows", "!"), ("emoji", "!")]),
        ] {
            assert_eq!(validate(clash), Err(PrefixError::Taken));
        }
        // A symbol freed by its mode can be taken, so two modes can swap.
        assert!(validate(map(&[("windows", "/"), ("find", "@")])).is_ok());
    }

    #[test]
    fn letters_spaces_and_long_text_are_refused() {
        for bad in ["a", "1", "/x", "///", "é", "! !", "😀", "\u{ad}"] {
            assert_eq!(
                validate(map(&[("find", bad)])),
                Err(PrefixError::NotASymbol),
                "{bad:?}"
            );
        }
        for good in ["§", "£", "€", "\\", "!!"] {
            assert!(validate(map(&[("find", good)])).is_ok(), "{good}");
        }
        assert_eq!(
            validate(map(&[("nope", "!")])),
            Err(PrefixError::UnknownMode)
        );
    }

    #[test]
    fn a_bad_hand_edit_falls_back_to_the_defaults() {
        assert!(sanitize(map(&[("windows", "/")])).is_empty());
        assert_eq!(sanitize(map(&[("windows", "!")])).len(), 1);
    }
}
