//! Text recognition. Each OS module exposes `read_text(&RgbaImage) -> Result<OcrText, OcrError>`.

pub use crate::error::OcrError;

#[cfg(target_os = "linux")]
mod linux;
#[cfg(target_os = "macos")]
mod macos;
#[cfg(windows)]
mod win;

#[cfg(target_os = "linux")]
use linux as platform;
#[cfg(target_os = "macos")]
use macos as platform;
#[cfg(windows)]
use win as platform;

/// Recognised text: lines trimmed on the right, blank runs collapsed, no blank edges.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct OcrText(String);

impl OcrText {
    /// Builds the text from recognised lines: trailing whitespace is trimmed, leading and trailing
    /// blank lines are dropped, runs of blank lines collapse to one, and lines join with `\n`.
    pub fn from_lines(lines: impl IntoIterator<Item = String>) -> Self {
        let mut kept: Vec<String> = Vec::new();
        for line in lines {
            let line = line.trim_end();
            if line.is_empty() && kept.last().is_none_or(String::is_empty) {
                continue;
            }
            kept.push(line.to_string());
        }
        while kept.last().is_some_and(String::is_empty) {
            kept.pop();
        }
        Self(kept.join("\n"))
    }

    /// The text.
    pub fn as_str(&self) -> &str {
        &self.0
    }

    /// True when nothing was recognised.
    pub fn is_empty(&self) -> bool {
        self.0.is_empty()
    }

    /// Number of lines, blank separators included.
    pub fn line_count(&self) -> usize {
        self.0.lines().count()
    }

    /// Number of whitespace-separated words.
    pub fn word_count(&self) -> usize {
        self.0.split_whitespace().count()
    }
}

/// Reads the text in `img` with the OS engine.
#[cfg(any(windows, target_os = "macos", target_os = "linux"))]
pub fn read_text(img: &image::RgbaImage) -> Result<OcrText, OcrError> {
    platform::read_text(img)
}

/// Reads the text in `img` with the OS engine.
#[cfg(not(any(windows, target_os = "macos", target_os = "linux")))]
pub fn read_text(_img: &image::RgbaImage) -> Result<OcrText, OcrError> {
    Err(OcrError::Unsupported(
        "Text recognition is not available on this system.".to_string(),
    ))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn text(lines: &[&str]) -> OcrText {
        OcrText::from_lines(lines.iter().map(|s| (*s).to_string()))
    }

    #[test]
    fn empty_input_is_empty() {
        let t = text(&[]);
        assert!(t.is_empty());
        assert_eq!(t.as_str(), "");
        assert_eq!((t.line_count(), t.word_count()), (0, 0));
    }

    #[test]
    fn only_whitespace_is_empty() {
        let t = text(&["", "   ", "\t", "\r"]);
        assert!(t.is_empty());
        assert_eq!(t.line_count(), 0);
    }

    #[test]
    fn crlf_and_trailing_spaces_are_trimmed() {
        let t = text(&["Hello  \r", "  world \t"]);
        assert_eq!(t.as_str(), "Hello\n  world");
    }

    #[test]
    fn blank_runs_collapse_and_edges_drop() {
        let t = text(&["", "", "a", "", " ", "", "b", "", ""]);
        assert_eq!(t.as_str(), "a\n\nb");
    }

    #[test]
    fn counts_lines_and_words() {
        let t = text(&["one two", "", "three"]);
        assert_eq!(t.line_count(), 3);
        assert_eq!(t.word_count(), 3);
        assert!(!t.is_empty());
    }
}
