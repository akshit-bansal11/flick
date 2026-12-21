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

/// Box of one recognised line, in image pixels.
#[cfg(any(windows, test))]
#[derive(Clone, Copy, Debug)]
pub(crate) struct Rect {
    pub x: f32,
    pub y: f32,
    pub h: f32,
}

/// Puts recognised lines in reading order: lines on the same row join left to right with a
/// space, rows run top to bottom, and a space before a lone closing-punctuation word is dropped.
// ponytail: a line joins a row when either centre lies inside the other's range (first line of the
// row vs this line, vertical [top, top + height]); no skew or multi-column handling.
#[cfg(any(windows, test))]
pub(crate) fn order_lines(mut lines: Vec<(Rect, String)>) -> Vec<String> {
    lines.sort_by(|a, b| a.0.y.total_cmp(&b.0.y));
    let mut rows: Vec<Vec<(Rect, String)>> = Vec::new();
    for line in lines {
        let centre = |r: &Rect| r.y + r.h / 2.0;
        let inside = |c: f32, r: &Rect| c >= r.y && c <= r.y + r.h;
        match rows.last_mut() {
            Some(row)
                if inside(centre(&line.0), &row[0].0) || inside(centre(&row[0].0), &line.0) =>
            {
                row.push(line);
            }
            _ => rows.push(vec![line]),
        }
    }
    rows.into_iter()
        .map(|mut row| {
            row.sort_by(|a, b| a.0.x.total_cmp(&b.0.x));
            let joined = row
                .into_iter()
                .map(|(_, t)| t)
                .collect::<Vec<_>>()
                .join(" ");
            drop_space_before_punct(&joined)
        })
        .collect()
}

/// Removes a space before a word that is only closing punctuation: `selected .` -> `selected.`.
#[cfg(any(windows, test))]
fn drop_space_before_punct(s: &str) -> String {
    let chars: Vec<char> = s.chars().collect();
    let mut out = String::with_capacity(s.len());
    for (i, &c) in chars.iter().enumerate() {
        let lone = ".,;:!?)%".contains(c) && chars.get(i + 1).is_none_or(|n| n.is_whitespace());
        if lone && out.ends_with(' ') {
            out.pop();
        }
        out.push(c);
    }
    out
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

    fn l(x: f32, y: f32, t: &str) -> (Rect, String) {
        (Rect { x, y, h: 20.0 }, t.to_string())
    }

    #[test]
    fn numbers_rejoin_their_text() {
        let out = order_lines(vec![
            l(0.0, 0.0, "4."),
            l(0.0, 40.0, "5."),
            l(30.0, 0.0, "Play any song"),
            l(30.0, 40.0, "Press Alt+Shift+T"),
            l(30.0, 20.0, "now playing"),
        ]);
        assert_eq!(
            out,
            ["4. Play any song", "now playing", "5. Press Alt+Shift+T"]
        );
    }

    #[test]
    fn row_pieces_join_left_to_right() {
        let out = order_lines(vec![
            l(200.0, 1.0, "and press"),
            l(0.0, 0.0, "type > sleep"),
        ]);
        assert_eq!(out, ["type > sleep and press"]);
    }

    #[test]
    fn lone_punctuation_loses_its_space() {
        let out = order_lines(vec![l(0.0, 0.0, "selected ."), l(0.0, 40.0, "a .b")]);
        assert_eq!(out, ["selected.", "a .b"]);
    }

    #[test]
    fn counts_lines_and_words() {
        let t = text(&["one two", "", "three"]);
        assert_eq!(t.line_count(), 3);
        assert_eq!(t.word_count(), 3);
        assert!(!t.is_empty());
    }

    fn lh(x: f32, y: f32, h: f32, t: &str) -> (Rect, String) {
        (Rect { x, y, h }, t.to_string())
    }

    #[test]
    fn short_number_box_joins_taller_text() {
        let low = order_lines(vec![
            lh(0.0, 4.0, 12.0, "4."),
            lh(30.0, 0.0, 26.0, "Play any song"),
        ]);
        let high = order_lines(vec![
            lh(0.0, 0.0, 12.0, "4."),
            lh(30.0, 1.0, 26.0, "Play any song"),
        ]);
        assert_eq!(low, ["4. Play any song"]);
        assert_eq!(high, ["4. Play any song"]);
    }
}
