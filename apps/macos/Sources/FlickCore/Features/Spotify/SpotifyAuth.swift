import CryptoKit
import Foundation

/// Spotify failures (`SpotifyError` in `crates/features/src/media/spotify.rs`). Messages never carry tokens.
public enum SpotifyError: Error, Equatable, Sendable, CustomStringConvertible {
    /// The user denied access or never came back.
    case authCancelled
    /// The loopback port is taken.
    case portBusy(UInt16)
    /// The loopback listener could not be opened for another reason.
    case listenFailed
    /// Transport failure or timeout.
    case network
    /// No Client ID saved.
    case noClientId
    /// No stored refresh token.
    case notConnected
    /// Spotify has no device to play on.
    case noActiveDevice
    /// Premium-only action on a free account.
    case premiumRequired
    /// Nothing is playing.
    case nothingPlaying
    /// Any other non-success status.
    case api(Int)
    /// The Keychain failed.
    case vault
    /// Unexpected response or local failure.
    case other(String)

    public var description: String {
        switch self {
        case .authCancelled: return "Spotify sign-in was cancelled"
        case .portBusy(let port): return "Port \(port) is in use \u{2014} close the app using it and retry"
        case .listenFailed: return "Could not listen on the loopback address"
        case .network: return "Could not reach Spotify"
        case .noClientId: return "Save your Spotify Client ID first"
        case .notConnected: return "Spotify is not connected"
        case .noActiveDevice: return "No active Spotify device - start playing in Spotify once"
        case .premiumRequired: return "Spotify Premium is required for this action"
        case .nothingPlaying: return "Nothing is playing on Spotify"
        case .api(let status): return "Spotify returned status \(status)"
        case .vault: return "Could not use the Keychain"
        case .other(let message): return message
        }
    }
}

/// What a request line on the loopback listener means.
public enum SpotifyCallback: Equatable, Sendable {
    /// Authorization code with the matching state.
    case code(String)
    /// The user denied, or Spotify reported an error, with the matching state.
    case denied
    /// Not our callback (other path, wrong state, malformed).
    case ignore
}

/// The OAuth PKCE pieces of the Spotify sign-in (RFC 7636), pure so they are tested with vectors.
public enum SpotifyAuth {
    /// Least scopes for the media actions (as Windows, docs checked 2026-10).
    public static let scopes =
        "user-modify-playback-state user-read-playback-state user-read-currently-playing user-library-modify "
        + "playlist-read-private"

    /// The redirect URI for the configured `[integrations.spotify] redirect_port`, as Windows registers it, so one
    /// Spotify app works on every OS.
    public static func redirect(port: UInt16) -> String {
        "http://127.0.0.1:\(port)/callback"
    }

    /// Base64url without padding.
    static func base64url(_ data: Data) -> String {
        let plain = data.base64EncodedString().replacingOccurrences(of: "=", with: "")
        return plain.replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_")
    }

    /// A code verifier from `random` (64 bytes give 86 url-safe characters, RFC 7636 allows 43 to 128).
    public static func verifier(_ random: [UInt8]) -> String {
        base64url(Data(random))
    }

    /// A fresh verifier from the system random source.
    public static func newVerifier() -> String {
        verifier(DevIds.randomBytes(64))
    }

    /// A fresh `state` value: 16 random bytes.
    public static func newState() -> String {
        base64url(Data(DevIds.randomBytes(16)))
    }

    /// The S256 code challenge of `verifier`.
    public static func challenge(_ verifier: String) -> String {
        base64url(Data(SHA256.hash(data: Data(verifier.utf8))))
    }

    /// `k=v&k=v` with every value percent-encoded (form bodies and query strings).
    static func form(_ pairs: [(String, String)]) -> String {
        pairs.map { "\($0.0)=\(WebShortcuts.encode($0.1))" }.joined(separator: "&")
    }

    /// The authorize page the browser opens.
    public static func authorizeURL(
        base: String, clientId: String, redirect: String, state: String, verifier: String
    ) -> URL? {
        let pairs = [
            ("client_id", clientId), ("response_type", "code"), ("redirect_uri", redirect), ("state", state),
            ("scope", scopes), ("code_challenge_method", "S256"), ("code_challenge", challenge(verifier)),
        ]
        return URL(string: base + "/authorize?" + form(pairs))
    }

    /// Parses `GET /callback?...` against the expected `state`.
    public static func parseCallback(_ requestLine: String, state: String) -> SpotifyCallback {
        let parts = requestLine.split(separator: " ", omittingEmptySubsequences: true)
        guard parts.count >= 2, parts[0] == "GET", parts[1].hasPrefix("/"),
            let url = URLComponents(string: "http://127.0.0.1" + String(parts[1])), url.path == "/callback"
        else { return .ignore }
        let items = url.queryItems ?? []
        func get(_ key: String) -> String? { items.first { $0.name == key }?.value }
        guard get("state") == state else { return .ignore }
        if get("error") != nil {
            return .denied
        }
        guard let code = get("code"), !code.isEmpty else { return .ignore }
        return .code(code)
    }
}

/// One open loopback listener. The app listens on 127.0.0.1 on the configured port; tests pass a fake.
public protocol LoopbackSession: Sendable {
    /// The first line of the next request; `nil` once the wait is over or the listener failed.
    func nextRequestLine() async -> String?
    /// Answers the request `nextRequestLine` returned and closes that connection.
    func reply(status: String, body: String) async
    /// Stops listening.
    func close()
}

/// Why a loopback listener could not be opened.
public enum LoopbackError: Error, Equatable {
    /// Another app holds the port.
    case portBusy
    /// Any other socket failure.
    case failed
}

/// Opens loopback listeners.
public protocol LoopbackListener: Sendable {
    /// Listens on 127.0.0.1 on `port` for at most `seconds`; throws `LoopbackError`.
    func open(port: UInt16, seconds: Int) throws -> LoopbackSession
}

extension SpotifyAuth {
    static let page =
        "<!doctype html><meta charset=utf-8><title>Connected</title><body style=\"font-family:sans-serif\">"
        + "<p>You can close this tab and return to the launcher.</p>"
    static let pageDenied =
        "<!doctype html><meta charset=utf-8><title>Cancelled</title><body style=\"font-family:sans-serif\">"
        + "<p>Sign-in cancelled. You can close this tab.</p>"

    /// Waits for our callback and returns the code. Other requests get 404; the caller closes the session after.
    public static func waitCallback(_ session: LoopbackSession, state: String) async throws -> String {
        while let line = await session.nextRequestLine() {
            switch parseCallback(line, state: state) {
            case .code(let code):
                await session.reply(status: "200 OK", body: page)
                return code
            case .denied:
                await session.reply(status: "200 OK", body: pageDenied)
                throw SpotifyError.authCancelled
            case .ignore:
                await session.reply(status: "404 Not Found", body: "")
            }
        }
        throw SpotifyError.authCancelled
    }
}
