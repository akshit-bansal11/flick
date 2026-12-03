//! Error types. Messages say what to do next and never carry screen content.

/// Text-recognition failures.
#[derive(thiserror::Error, Debug)]
pub enum OcrError {
    /// Windows has no recognition language installed.
    #[error(
        "Windows has no text-recognition language installed. Add one in Settings > Time & language > Language & region."
    )]
    NoLanguage,
    /// This system has no usable recognition engine; the text says what to install.
    #[error("{0}")]
    Unsupported(String),
    /// The engine started and failed.
    #[error("Text recognition failed: {0}")]
    Failed(String),
}

/// Failures from capture, imaging and recognition.
#[derive(thiserror::Error, Debug)]
pub enum SnipError {
    /// The OS refused or failed the capture.
    #[error("Could not capture the screen: {0}")]
    Capture(String),
    /// The OS blocked screen capture for this app.
    #[error(
        "The system blocked the screen capture. Allow Flick under Settings > Privacy & security > Screen capture, then try again."
    )]
    PermissionDenied,
    /// No monitor was found.
    #[error("No monitor was found. Connect a display and try again.")]
    NoMonitor,
    /// Pixels could not be encoded.
    #[error("Could not encode the screenshot: {0}")]
    Encode(String),
    /// Text recognition failed.
    #[error(transparent)]
    Ocr(#[from] OcrError),
}
