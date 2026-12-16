import Foundation

/// A provider failure (`crates/providers/src/error.rs`). Messages are the Rust ones and never carry secrets, user
/// text or response bodies.
public enum ProviderError: Error, Equatable, CustomStringConvertible {
    /// The server answered non-2xx (body discarded).
    case status(Int)
    /// Could not connect, or the connection broke; named by kind only, never the URL.
    case network(String)
    /// Nothing came within the time allowed for the named phase.
    case timeout(String)
    /// Cancelled by the caller.
    case cancelled
    /// The provider's wire cannot carry the named media (such as `video`); the hub tries the next provider.
    case mediaUnsupported(media: String, provider: String)
    /// The reply could not be decoded.
    case decode(String)
    /// A key is required but none is stored.
    case noKey(host: String)
    /// The key is bound to another host than the request goes to.
    case hostMismatch(bound: String, actual: String)
    /// A key would go over plain http to a host that is not this machine.
    case insecureUrl(host: String)

    /// True for connect, timeout, 429 and 5xx failures: the hub tries the next provider.
    public var isFallbackWorthy: Bool {
        switch self {
        case .network, .timeout, .mediaUnsupported: return true
        case .status(let code): return code == 429 || code >= 500
        default: return false
        }
    }

    public var description: String {
        switch self {
        case .status(let code): return "server returned HTTP \(code)"
        case .network(let what): return "network error: \(what)"
        case .timeout(let phase): return "timed out waiting for \(phase)"
        case .cancelled: return "cancelled"
        case .mediaUnsupported(let media, let provider):
            return "\(provider) cannot take \(media). Remove it or pick another provider."
        case .decode(let what): return "bad response: \(what)"
        case .noKey(let host): return "no key stored for \(host)"
        case .hostMismatch(let bound, let actual): return "key is bound to \(bound), request goes to \(actual)"
        case .insecureUrl(let host): return "refusing to send a key over insecure http to \(host)"
        }
    }
}
