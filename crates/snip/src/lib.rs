//! Snip: the screen-capture half of Flick's Snip feature.
//!
//! Everything here is pure or OS-facing logic with no UI and no network: capture the monitor under
//! a point ([`capture`]), crop and encode pixels ([`imaging`]), write screenshot files ([`encode`],
//! [`files`]), map a selection to pixels and place the result card ([`geometry`]), read text offline
//! ([`ocr`]), and build and parse the translation prompt ([`translate`]). Providers and the clipboard
//! live elsewhere.
//!
//! Only Windows ships; the macOS and Linux paths are kept compiling by CI.

pub mod capture;
pub mod encode;
pub mod error;
pub mod files;
pub mod geometry;
pub mod imaging;
pub mod ocr;
pub mod record;
pub mod translate;

pub use error::{OcrError, RecordError, SnipError};
