import FlickCore
import Foundation

/// The app's error lines. There is no log file yet (`~/Library/Logs/Flick/app.log` is planned), so they go to
/// standard error, and every line passes through `Redactor.global` first (ADR-011 rule 7): key-shaped text and every
/// secret the store saved or read becomes `[REDACTED]`.
enum Log {
    /// Writes `text`, redacted, as one `flick:` line on standard error.
    static func error(_ text: String) {
        fputs("flick: \(Redactor.global.redact(text))\n", stderr)
    }
}
