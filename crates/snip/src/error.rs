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

/// Screen-recording failures. Messages are plain and say what to do next.
#[derive(thiserror::Error, Debug, Clone, PartialEq, Eq)]
pub enum RecordError {
    /// Recording is not available on this system; the text says why.
    #[error("Screen recording is not available here: {0}")]
    Unsupported(String),
    /// Windows.Graphics.Capture is missing (Windows 10 version 1903 or later is needed).
    #[error("Screen recording needs Windows 10 version 1903 or later.")]
    NoCaptureSupport,
    /// The chosen sound source has no default device; the text names it.
    #[error("No {0} found. Connect one or choose another sound option.")]
    NoAudioDevice(&'static str),
    /// The encoder or capture pipeline failed; the text is the system's message.
    #[error("The recording failed: {0}")]
    Encoder(String),
    /// Reading or writing the file failed.
    #[error("Could not write the recording: {0}")]
    Io(String),
    /// The disk is full; what was recorded so far is kept.
    #[error("The disk is full. The recording was stopped and saved up to this point.")]
    DiskFull,
    /// The captured window or screen went away, or the recording was already stopped.
    #[error("The recording stopped because the window or screen it was capturing went away.")]
    Stopped,
}
