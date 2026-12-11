//! Placeholder expansion for snippet text.

use chrono::{DateTime, Local};

/// Expanded snippet text and where the caret goes.
#[derive(Debug, PartialEq, Eq)]
pub struct Expanded {
    /// Text to paste.
    pub text: String,
    /// Left key presses after the paste to reach `{cursor}`: one per character (Unicode scalar
    /// value), as Left moves over an emoji in one press, not two UTF-16 units.
    // ponytail: counts chars, not grapheme clusters; a ZWJ sequence or a letter with a combining
    // mark after `{cursor}` still lands too far left. Count graphemes with unicode-segmentation
    // if that matters.
    pub caret_back: usize,
}

/// True when `template` contains `{clipboard}`, so the caller knows to read the clipboard.
pub fn needs_clipboard(template: &str) -> bool {
    template.contains("{clipboard}")
}

/// Expands `{date}` (YYYY-MM-DD), `{time}` (HH:MM), `{clipboard}` and `{cursor}`. The first
/// `{cursor}` marks the caret; later ones are removed. Unknown `{x}` stays literal. Text
/// inserted for a placeholder is never expanded again.
pub fn expand(template: &str, now: DateTime<Local>, clipboard: Option<&str>) -> Expanded {
    let mut out = String::with_capacity(template.len());
    let mut caret: Option<usize> = None;
    let mut rest = template;
    while let Some(open) = rest.find('{') {
        out.push_str(&rest[..open]);
        rest = &rest[open..];
        let Some(close) = rest.find('}') else { break };
        match &rest[1..close] {
            "date" => out.push_str(&now.format("%Y-%m-%d").to_string()),
            "time" => out.push_str(&now.format("%H:%M").to_string()),
            "clipboard" => out.push_str(clipboard.unwrap_or("")),
            "cursor" => {
                caret.get_or_insert(out.len());
            }
            _ => {
                out.push('{');
                rest = &rest[1..];
                continue;
            }
        }
        rest = &rest[close + 1..];
    }
    out.push_str(rest);
    let caret_back = caret.map_or(0, |at| out[at..].chars().count());
    Expanded {
        text: out,
        caret_back,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use chrono::TimeZone;

    fn now() -> DateTime<Local> {
        Local
            .with_ymd_and_hms(2026, 12, 5, 9, 7, 3)
            .single()
            .expect("valid local time")
    }

    #[test]
    fn date_time_clipboard() {
        let e = expand("{date} {time} [{clipboard}]", now(), Some("clip"));
        assert_eq!(e.text, "2026-12-05 09:07 [clip]");
        assert_eq!(e.caret_back, 0);
        assert_eq!(expand("[{clipboard}]", now(), None).text, "[]");
        assert!(needs_clipboard("a{clipboard}"));
        assert!(!needs_clipboard("{date}"));
    }

    #[test]
    fn cursor_counts_left_presses_not_utf16_units() {
        // An emoji is a surrogate pair (two UTF-16 units) but one Left press.
        let e = expand("a{cursor}\u{1F600}b", now(), None);
        assert_eq!(e.text, "a\u{1F600}b");
        assert_eq!(e.caret_back, 2);
        // Known ceiling: a ZWJ family (man, ZWJ, woman, ZWJ, girl) is one Left press in most
        // editors but counts as five chars here.
        let e = expand(
            "{cursor}\u{1F468}\u{200D}\u{1F469}\u{200D}\u{1F467}",
            now(),
            None,
        );
        assert_eq!(e.caret_back, 5);
        let e = expand("h\u{e9}{cursor}llo", now(), None);
        assert_eq!(e.caret_back, 3);
    }

    #[test]
    fn later_cursors_are_removed() {
        let e = expand("x{cursor}y{cursor}z", now(), None);
        assert_eq!(e.text, "xyz");
        assert_eq!(e.caret_back, 2);
    }

    #[test]
    fn unknown_placeholders_stay_literal() {
        assert_eq!(expand("{nope} {", now(), None).text, "{nope} {");
        assert_eq!(expand("{{date}", now(), None).text, "{2026-12-05");
        assert_eq!(expand("a}b", now(), None).text, "a}b");
    }

    #[test]
    fn clipboard_text_is_not_expanded() {
        let e = expand("{clipboard}", now(), Some("{cursor}{date}"));
        assert_eq!(e.text, "{cursor}{date}");
        assert_eq!(e.caret_back, 0);
    }
}
