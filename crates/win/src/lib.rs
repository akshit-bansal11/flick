//! Win32 and WinRT wrappers used by several crates: power and session, recycle bin, Explorer restart, radios, media session, port tables, UI Automation, window switching, clipboard watching, paste, dark mode, the folder picker and registry reads. Allowed unsafe code, each block with a SAFETY comment.

pub mod clipboard;
pub mod clipboard_watch;
pub mod com;
pub mod dialog;
pub mod drives;
pub mod dwm;
pub mod error;
pub mod explorer;
pub mod foreground;
pub mod known_folders;
pub mod media;
pub mod paste;
pub mod personalize;
pub mod ports;
pub mod power;
pub mod radios;
pub mod recycle;
pub mod registry;
pub mod thread;
pub mod uia;
pub mod webview;
pub mod windows;

pub use com::ComGuard;
pub use error::WinError;
