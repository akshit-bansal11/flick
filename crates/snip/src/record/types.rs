//! What to record and how: area, sound and file format.

use std::path::PathBuf;

use crate::geometry::PixelRect;

/// The part of the screen to record.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Area {
    /// A rectangle in physical pixels, relative to the monitor's top-left.
    Rect(PixelRect),
    /// A top-level window, by its `HWND` value. Captured as itself, so windows on top do not show.
    Window(isize),
    /// The whole monitor.
    Screen,
}

/// Which sound goes into the recording.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Sound {
    /// No audio track.
    #[default]
    None,
    /// The default microphone.
    Mic,
    /// What the default speakers play (loopback).
    System,
    /// Microphone and system sound mixed.
    Both,
}

impl Sound {
    /// Parses the config value (`none`, `mic`, `system`, `both`).
    pub fn parse(s: &str) -> Option<Self> {
        match s {
            "none" => Some(Self::None),
            "mic" => Some(Self::Mic),
            "system" => Some(Self::System),
            "both" => Some(Self::Both),
            _ => None,
        }
    }

    /// Whether the microphone is captured.
    pub fn mic(self) -> bool {
        matches!(self, Self::Mic | Self::Both)
    }

    /// Whether system sound is captured.
    pub fn system(self) -> bool {
        matches!(self, Self::System | Self::Both)
    }
}

/// Container and codecs, all written by Media Foundation.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Format {
    /// Fragmented MP4, H.264 and AAC.
    #[default]
    Mp4,
    /// Fragmented MP4, H.265 and AAC. Needs an HEVC encoder on this PC.
    Mp4Hevc,
    /// ASF, WMV9 and WMA.
    Wmv,
}

impl Format {
    /// Parses the config value (`mp4`, `mp4-hevc`, `wmv`).
    pub fn parse(s: &str) -> Option<Self> {
        match s {
            "mp4" => Some(Self::Mp4),
            "mp4-hevc" => Some(Self::Mp4Hevc),
            "wmv" => Some(Self::Wmv),
            _ => None,
        }
    }

    /// File extension without the dot.
    pub fn ext(self) -> &'static str {
        match self {
            Self::Mp4 | Self::Mp4Hevc => "mp4",
            Self::Wmv => "wmv",
        }
    }
}

/// Everything a recording needs to start.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct RecordConfig {
    /// Top-left of the monitor to record, in physical pixels of the virtual desktop. Picks the
    /// monitor for [`Area::Rect`] and [`Area::Screen`].
    pub monitor_origin: (i32, i32),
    /// What to record.
    pub area: Area,
    /// Which sound to record.
    pub sound: Sound,
    /// Container and codecs.
    pub format: Format,
    /// Output file; written while recording.
    pub path: PathBuf,
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn sound_parses_and_splits() {
        assert_eq!(Sound::parse("both"), Some(Sound::Both));
        assert_eq!(Sound::parse("loud"), None);
        assert!(Sound::Both.mic() && Sound::Both.system());
        assert!(!Sound::None.mic() && !Sound::None.system());
        assert!(Sound::Mic.mic() && !Sound::Mic.system());
    }

    #[test]
    fn format_parses_and_names_ext() {
        assert_eq!(Format::parse("mp4-hevc"), Some(Format::Mp4Hevc));
        assert_eq!(Format::parse("webm"), None);
        assert_eq!(Format::Mp4Hevc.ext(), "mp4");
        assert_eq!(Format::Wmv.ext(), "wmv");
    }
}
