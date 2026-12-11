import Foundation

/// A Spotify device or playlist.
public struct SpotifyNamed: Equatable, Sendable {
    /// Device id or playlist URI.
    public let id: String
    /// Display name.
    public let name: String
    /// Device type, or empty.
    public let detail: String
}

/// How a play request ended.
public enum SpotifyPlayed: Equatable, Sendable {
    /// Spotify is playing it.
    case api
    /// Could not play through the API; open this link instead.
    case fallback(String)
}

private struct SpotifyToken: Decodable {
    enum CodingKeys: String, CodingKey {
        case accessToken = "access_token"
        case expiresIn = "expires_in"
        case refreshToken = "refresh_token"
    }

    let accessToken: String
    let expiresIn: Int64
    let refreshToken: String?
}

private struct SpotifyErrorBody: Decodable {
    struct Detail: Decodable { let reason: String? }
    let error: Detail?
}

private struct SpotifyTrackSearch: Decodable {
    struct Track: Decodable { let uri: String }
    struct Tracks: Decodable { let items: [Track] }
    let tracks: Tracks?
}

private struct SpotifyDevices: Decodable {
    struct Device: Decodable {
        let id: String?
        let name: String?
        let type: String?
    }
    let devices: [Device]?
}

private struct SpotifyPlaylists: Decodable {
    struct Playlist: Decodable {
        let name: String?
        let uri: String?
    }
    let items: [Playlist?]?
}

private struct SpotifyCurrent: Decodable {
    struct Track: Decodable { let uri: String? }
    let item: Track?
}

private struct SpotifyMe: Decodable {
    enum CodingKeys: String, CodingKey {
        case displayName = "display_name"
        case id
    }

    let displayName: String?
    let id: String?
}

/// The optional Spotify connection (ADR-010, `crates/features/src/media/spotify.rs`): PKCE sign-in with the user's
/// own Client ID over a one-shot loopback listener, and the few Web API calls the media feature makes. The refresh
/// token lives only in the Keychain (`integration.spotify.refresh@accounts.spotify.com`), the access token only in
/// memory with its expiry. Every call happens on Enter or a Settings button, never on a keystroke.
public final class SpotifyClient: @unchecked Sendable {
    /// Host the refresh token is bound to.
    public static let accountsHost = "accounts.spotify.com"
    /// Host the YouTube key is bound to.
    public static let youtubeHost = "www.googleapis.com"
    /// How long the browser has to come back, in seconds.
    static let connectWait = 180
    /// Largest reply accepted.
    static let maxBody = 1 << 20

    private let transport: CaptureTransport
    private let secrets: SecretStore
    private let config: ConfigBox
    private let clock: UnixClock
    private let accounts: String
    private let api: String
    private let connected = Locked(false)
    private let access = Locked<(token: SecretString, expiresMs: Int64)?>(nil)
    /// The refresh running now; every caller joins it (single flight).
    private let refreshing = Locked<Task<SecretString, Error>?>(nil)

    /// The Keychain entry of the refresh token.
    public static var refreshName: SecretName? { SecretName.integration("spotify.refresh", host: accountsHost) }
    /// The Keychain entry of the YouTube key.
    public static var youtubeName: SecretName? { SecretName.integration("youtube", host: youtubeHost) }

    /// A client sending through `transport` (no redirects, capped bodies), keeping the refresh token in `secrets`
    /// and reading the Client ID from `config`. `accounts` and `api` are the bases tests point at a fake.
    public init(
        transport: CaptureTransport, secrets: SecretStore, config: ConfigBox, clock: UnixClock = SystemUnixClock(),
        accounts: String = "https://accounts.spotify.com", api: String = "https://api.spotify.com/v1"
    ) {
        self.transport = transport
        self.secrets = secrets
        self.config = config
        self.clock = clock
        self.accounts = accounts
        self.api = api
    }

    /// Cheap flag for `query()`.
    public var isConnected: Bool { connected.withLock { $0 } }

    /// Reads whether a refresh token is stored (a Keychain call, off the main thread).
    public func load() async {
        let secrets = self.secrets
        let present = await onBackground { SpotifyClient.refreshName.map { secrets.info($0).present } ?? false }
        connected.withLock { $0 = present }
    }

    /// The first video for `query` when `use_api` is on and a YouTube key is stored and works; `nil` means open
    /// the results page.
    public func youtubeFirst(_ query: String) async -> String? {
        guard config.current.integrations.youtubeUseApi, let name = SpotifyClient.youtubeName,
            let key = await secrets.read(name)
        else { return nil }
        defer { key.zero() }
        return await YoutubeSearch.first(transport, key: key, query: query)
    }

    /// Sends through the shared transport.
    func send(_ request: CaptureRequest) async throws -> CaptureReply {
        do {
            let reply = try await transport.send(request)
            guard reply.body.count <= SpotifyClient.maxBody else { throw SpotifyError.network }
            return reply
        } catch let error as SpotifyError {
            throw error
        } catch {
            throw SpotifyError.network
        }
    }

    // MARK: sign-in

    /// Runs the whole sign-in: loopback listener, browser, code exchange, Keychain, profile name. `openBrowser`
    /// opens the authorize URL.
    public func connect(
        loopback: LoopbackListener, openBrowser: @Sendable (URL) throws -> Void
    ) async throws -> String {
        let clientId = config.current.integrations.spotifyClientId.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !clientId.isEmpty else { throw SpotifyError.noClientId }
        let port = config.current.integrations.spotifyRedirectPort
        let session: LoopbackSession
        do {
            session = try loopback.open(port: port, seconds: SpotifyClient.connectWait)
        } catch LoopbackError.portBusy {
            throw SpotifyError.portBusy(port)
        } catch {
            throw SpotifyError.listenFailed
        }
        defer { session.close() }
        let redirect = SpotifyAuth.redirect(port: port)
        let verifier = SpotifyAuth.newVerifier()
        let state = SpotifyAuth.newState()
        let authorize = SpotifyAuth.authorizeURL(
            base: accounts, clientId: clientId, redirect: redirect, state: state, verifier: verifier)
        guard let url = authorize else { throw SpotifyError.other("bad authorize url") }
        do {
            try openBrowser(url)
        } catch {
            throw SpotifyError.other("could not open the browser")
        }
        let code = try await SpotifyAuth.waitCallback(session, state: state)
        let token = try await tokenRequest([
            ("grant_type", "authorization_code"), ("code", code), ("redirect_uri", redirect),
            ("client_id", clientId), ("code_verifier", verifier),
        ])
        guard let refresh = token.refreshToken else { throw SpotifyError.other("Spotify sent no refresh token") }
        try await storeRefresh(refresh)
        keep(token)
        connected.withLock { $0 = true }
        let me = try? await call("GET", "/me", as: SpotifyMe.self)
        return me?.displayName ?? me?.id ?? "Spotify user"
    }

    /// Deletes the refresh token and drops the access token.
    public func disconnect() async throws {
        let secrets = self.secrets
        let gone = await onBackground { SpotifyClient.refreshName.map { secrets.delete($0) } ?? false }
        guard gone else { throw SpotifyError.vault }
        forget()
    }

    private func forget() {
        access.withLock { $0 = nil }
        connected.withLock { $0 = false }
    }

    private func tokenRequest(_ form: [(String, String)]) async throws -> SpotifyToken {
        guard let url = URL(string: accounts + "/api/token") else { throw SpotifyError.other("bad token url") }
        let headers = ["Content-Type": "application/x-www-form-urlencoded"]
        let body = Data(SpotifyAuth.form(form).utf8)
        let reply = try await send(CaptureRequest(method: "POST", url: url, headers: headers, body: body))
        guard (200..<300).contains(reply.status) else {
            if reply.status == 400, String(decoding: reply.body, as: UTF8.self).contains("invalid_grant") {
                throw SpotifyError.other(SpotifyClient.invalidGrant)
            }
            throw SpotifyError.api(reply.status)
        }
        guard let token = try? JSONDecoder().decode(SpotifyToken.self, from: reply.body) else {
            throw SpotifyError.other("bad token response")
        }
        return token
    }

    static let invalidGrant = "Spotify rejected the saved sign-in - connect again"

    private func storeRefresh(_ token: String) async throws {
        let secrets = self.secrets
        let value = SecretString(token)
        let saved = await onBackground { () -> Bool in
            defer { value.zero() }
            guard let name = SpotifyClient.refreshName else { return false }
            return secrets.save(name, value) == .saved
        }
        guard saved else { throw SpotifyError.vault }
    }

    @discardableResult
    private func keep(_ token: SpotifyToken) -> SecretString {
        let secret = SecretString(token.accessToken)
        Redactor.global.register(token.accessToken)
        let expires = clock.unixMs() + token.expiresIn * 1000
        access.withLock { $0 = (secret, expires) }
        return secret
    }

    private func refresh() async throws -> SecretString {
        guard let name = SpotifyClient.refreshName, let stored = await secrets.read(name) else {
            throw SpotifyError.notConnected
        }
        defer { stored.zero() }
        let clientId = config.current.integrations.spotifyClientId.trimmingCharacters(in: .whitespacesAndNewlines)
        let token: SpotifyToken
        do {
            token = try await tokenRequest([
                ("grant_type", "refresh_token"), ("refresh_token", stored.reveal()), ("client_id", clientId),
            ])
        } catch SpotifyError.other(let message) where message == SpotifyClient.invalidGrant {
            // Revoked or issued for another Client ID: forget it, so Settings shows Connect again.
            let secrets = self.secrets
            _ = await onBackground { secrets.delete(name) }
            forget()
            throw SpotifyError.notConnected
        }
        if let rotated = token.refreshToken {
            try await storeRefresh(rotated)
        }
        return keep(token)
    }

    /// The access token in use and its expiry, refreshing it when it is missing or about to expire.
    private func bearer() async throws -> (token: SecretString, expiresMs: Int64) {
        if let current = access.withLock({ $0 }), current.expiresMs > clock.unixMs() + 30_000 {
            return current
        }
        return try await refreshOnce(rejected: nil)
    }

    /// Single-flight refresh. Spotify rotates the refresh token, so a second concurrent refresh would send a spent
    /// one, get invalid_grant and sign the user out. Callers join the running refresh; after taking the slot the
    /// expiry is checked again, and a token other than `rejected` (the one a 401 refused) is kept.
    private func refreshOnce(rejected: SecretString?) async throws -> (token: SecretString, expiresMs: Int64) {
        let now = clock.unixMs()
        let task = refreshing.withLock { running -> Task<SecretString, Error>? in
            if let running {
                return running
            }
            if let current = access.withLock({ $0 }), current.expiresMs > now + 30_000,
                current.token !== rejected
            {
                return nil
            }
            let started = Task { try await self.refresh() }
            running = started
            return started
        }
        if let task {
            defer { refreshing.withLock { if $0 == task { $0 = nil } } }
            _ = try await task.value
        }
        guard let current = access.withLock({ $0 }) else { throw SpotifyError.notConnected }
        return current
    }

    // MARK: Web API

    /// One API call; refreshes once on 401. Returns the body (empty when none).
    private func raw(
        _ method: String, _ path: String, query: [(String, String)] = [], json: JSONValue? = nil
    ) async throws -> Data {
        let suffix = query.isEmpty ? "" : "?" + SpotifyAuth.form(query)
        guard let url = URL(string: api + path + suffix) else { throw SpotifyError.other("bad api url") }
        let body = json.flatMap { try? CaptureJSON.encode($0) }
        for attempt in 0..<2 {
            let auth = try await bearer()
            var headers = ["Authorization": "Bearer " + auth.token.reveal()]
            if body != nil {
                headers["Content-Type"] = "application/json"
            }
            let reply = try await send(CaptureRequest(method: method, url: url, headers: headers, body: body))
            if reply.status == 401, attempt == 0 {
                _ = try await refreshOnce(rejected: auth.token)
                continue
            }
            if (200..<300).contains(reply.status) {
                return reply.body
            }
            let reason = (try? JSONDecoder().decode(SpotifyErrorBody.self, from: reply.body))?.error?.reason
            switch reason {
            case "NO_ACTIVE_DEVICE": throw SpotifyError.noActiveDevice
            case "PREMIUM_REQUIRED": throw SpotifyError.premiumRequired
            default: throw SpotifyError.api(reply.status)
            }
        }
        throw SpotifyError.api(401)
    }

    private func call<T: Decodable>(
        _ method: String, _ path: String, query: [(String, String)] = [], as type: T.Type
    ) async throws -> T {
        let data = try await raw(method, path, query: query)
        guard let value = try? JSONDecoder().decode(type, from: data) else {
            throw SpotifyError.other("unexpected Spotify response")
        }
        return value
    }

    private func searchTrack(_ query: String) async throws -> SpotifyTrackSearch.Track? {
        let found = try await call(
            "GET", "/search", query: [("q", query), ("type", "track"), ("limit", "1")], as: SpotifyTrackSearch.self)
        return found.tracks?.items.first
    }

    /// Plays the top track for `query`. No device or no Premium falls back to opening the track's page.
    public func playQuery(_ query: String) async throws -> SpotifyPlayed {
        guard let track = try await searchTrack(query) else { return .fallback(MediaLinks.spotify(query)) }
        do {
            _ = try await raw("PUT", "/me/player/play", json: .object(["uris": .array([.string(track.uri)])]))
            return .api
        } catch SpotifyError.noActiveDevice, SpotifyError.premiumRequired {
            return .fallback(MediaLinks.spotifyWeb(uri: track.uri) ?? MediaLinks.spotify(query))
        }
    }

    /// Plays an album, artist or playlist URI. Premium.
    public func playContext(_ uri: String) async throws {
        _ = try await raw("PUT", "/me/player/play", json: .object(["context_uri": .string(uri)]))
    }

    /// Adds the top track for `query` to the queue. Premium.
    public func queue(_ query: String) async throws {
        guard let track = try await searchTrack(query) else { throw SpotifyError.other("No track found") }
        _ = try await raw("POST", "/me/player/queue", query: [("uri", track.uri)])
    }

    /// Saves the current track to the library.
    public func like() async throws {
        let data = try await raw("GET", "/me/player/currently-playing")
        guard let uri = (try? JSONDecoder().decode(SpotifyCurrent.self, from: data))?.item?.uri else {
            throw SpotifyError.nothingPlaying
        }
        _ = try await raw("PUT", "/me/library", query: [("uris", uri)])
    }

    /// Connect devices.
    public func devices() async throws -> [SpotifyNamed] {
        let found = try await call("GET", "/me/player/devices", as: SpotifyDevices.self)
        return (found.devices ?? []).compactMap { device -> SpotifyNamed? in
            guard let id = device.id, let name = device.name else { return nil }
            return SpotifyNamed(id: id, name: name, detail: device.type ?? "")
        }
    }

    /// Moves playback to a device and keeps playing. Premium.
    public func transfer(_ deviceId: String) async throws {
        _ = try await raw(
            "PUT", "/me/player", json: .object(["device_ids": .array([.string(deviceId)]), "play": .bool(true)]))
    }

    /// Your own playlists whose name contains `query` (the first 50 are searched), up to 10.
    public func playlists(_ query: String) async throws -> [SpotifyNamed] {
        let found = try await call("GET", "/me/playlists", query: [("limit", "50")], as: SpotifyPlaylists.self)
        let needle = query.lowercased()
        let hits = (found.items ?? []).compactMap { list -> SpotifyNamed? in
            guard let list, let name = list.name, let uri = list.uri, name.lowercased().contains(needle) else {
                return nil
            }
            return SpotifyNamed(id: uri, name: name, detail: "")
        }
        return Array(hits.prefix(10))
    }
}
