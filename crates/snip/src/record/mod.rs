//! Screen recording that is written to disk while it runs, so a crash keeps what was recorded.
//!
//! [`types`] says what to record, [`mixer`] keeps audio on the video clock and [`mp4`] checks
//! that an MP4 file is fragmented. Only the system parts are Windows-only.

pub mod mixer;
pub mod mp4;
pub mod sink;
pub mod types;

pub use types::{Area, Format, RecordConfig, Sound};
