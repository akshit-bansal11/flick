import Foundation

/// Capture failures. Messages never carry tokens, webhook URLs or paths.
public enum CaptureError: Error, Equatable, CustomStringConvertible {
    /// The target is not set up.
    case notConfigured(String)
    /// Transport failure or timeout.
    case network
    /// Unexpected HTTP status.
    case status(Int)
    /// The webhook URL's host is not the one its secret is bound to, or it is not https.
    case hostMismatch
    /// Local file failure.
    case io(String)
    /// Anything else, already user-readable.
    case other(String)

    /// The message shown to the user.
    public var description: String {
        switch self {
        case .notConfigured(let text), .other(let text): return text
        case .network: return "Could not reach the service"
        case .status(let code): return "The service returned status \(code)"
        case .hostMismatch: return "The webhook URL's host does not match the saved host"
        case .io(let kind): return "Could not write the file (\(kind))"
        }
    }
}
