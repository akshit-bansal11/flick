//! Screen recording that is written to disk while it runs, so a crash keeps what was recorded.
//!
//! [`types`] says what to record, [`mixer`] keeps audio on the video clock, [`mp4`] checks that
//! an MP4 file is fragmented, [`sink`] writes the file, and [`capture`] and [`audio`] supply
//! frames and sound. Only the system parts are Windows-only.

pub mod audio;
pub mod capture;
pub mod mixer;
pub mod mp4;
pub mod recorder;
pub mod sink;
pub mod types;

pub use recorder::{Recorder, Saved};
pub use types::{Area, Format, RecordConfig, Sound};

use crate::error::RecordError;

/// One video frame: top-down BGRA of the recording's (even) size.
#[derive(Debug)]
pub struct Frame {
    /// Presentation time from the recording start, in 100-ns units.
    pub ts_hns: i64,
    /// Pixels, 4 bytes each.
    pub bgra: Vec<u8>,
}

/// One audio chunk: interleaved stereo `f32` at 48 kHz.
#[derive(Debug)]
pub struct Chunk {
    /// Which source sent it (an index the recorder assigns).
    pub source: usize,
    /// Capture time from the recording start, in 100-ns units.
    pub ts_hns: i64,
    /// Samples.
    pub samples: Vec<f32>,
}

/// What the capture threads send to the writer.
#[derive(Debug)]
pub enum Msg {
    /// A video frame.
    Video(Frame),
    /// An audio chunk.
    Audio(Chunk),
    /// A source failed or went away; the recording stops and keeps what it has.
    Lost(RecordError),
}

/// The recording clock: the performance counter in 100-ns units, the base that Graphics Capture
/// and WASAPI timestamps share.
#[cfg(windows)]
pub fn now_hns() -> i64 {
    use windows::Win32::System::Performance::{QueryPerformanceCounter, QueryPerformanceFrequency};
    let (mut count, mut freq) = (0i64, 0i64);
    // SAFETY: both calls write one i64 to a local; they cannot fail on Windows XP or later.
    unsafe {
        let _ = QueryPerformanceCounter(&mut count);
        let _ = QueryPerformanceFrequency(&mut freq);
    }
    if freq <= 0 {
        return 0;
    }
    (i128::from(count) * i128::from(mixer::HNS) / i128::from(freq)) as i64
}
