import Foundation

/// A transport command for the current player.
public enum MediaCmd: String, Equatable, Sendable {
    /// Toggle.
    case playPause = "playpause"
    /// Play (the Mac has one toggle key, so this toggles too).
    case play
    /// Pause (toggles too).
    case pause
    /// Next track.
    case next
    /// Previous track.
    case previous
}

/// What the typed text asks for.
public enum MediaAsk: Equatable, Sendable {
    /// Send a command to the current player.
    case cmd(MediaCmd)
    /// `play <q> on spotify`.
    case spotify(String)
    /// `play <q> on youtube`.
    case youTube(String)
    /// `queue <q>` (Spotify connected only).
    case queue(String)
    /// `like`: save the current track (Spotify connected only).
    case like
    /// `devices` (Spotify connected only).
    case devices
    /// `playlist <q>`: your own playlists (Spotify connected only).
    case playlist(String)

    private static let verbs = ["play", "pause", "next", "previous", "like", "devices"]

    private static func verb(_ text: String) -> MediaAsk? {
        switch text {
        case "play": return .cmd(.play)
        case "pause": return .cmd(.pause)
        case "next": return .cmd(.next)
        case "previous", "prev": return .cmd(.previous)
        case "like": return .like
        case "devices": return .devices
        default: return nil
        }
    }

    /// Parses the query text. Pure; no I/O. Stop and now playing of `crates/features/src/media/mod.rs` are not
    /// offered on the Mac.
    public static func parse(_ text: String) -> MediaAsk? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let lower = trimmed.lowercased()
        if let found = verb(lower) {
            return found
        }
        if !trimmed.contains(where: \.isWhitespace) {
            // A single mistyped verb ("plya", "pasue"); retried as the verb itself.
            return FuzzyPick.pick(lower, verbs).flatMap(verb)
        }
        for (prefix, make) in [("queue ", MediaAsk.queue), ("playlist ", MediaAsk.playlist)]
        where lower.hasPrefix(prefix) {
            let query = String(trimmed.dropFirst(prefix.count)).trimmingCharacters(in: .whitespacesAndNewlines)
            return query.isEmpty ? nil : make(query)
        }
        guard lower.hasPrefix("play ") else { return nil }
        let body = String(trimmed.dropFirst(5)).trimmingCharacters(in: .whitespacesAndNewlines)
        for (suffix, make) in [(" on spotify", MediaAsk.spotify), (" on youtube", MediaAsk.youTube)]
        where body.lowercased().hasSuffix(suffix) {
            // The suffix is ASCII and lowercasing keeps its length, so the same count is the suffix in `body`.
            let query = String(body.dropLast(suffix.count)).trimmingCharacters(in: .whitespacesAndNewlines)
            return query.isEmpty ? nil : make(query)
        }
        return nil
    }
}

/// Search links for players. The Mac opens web links only (`Opener.open(url:)` takes http and https), so Spotify
/// opens its web pages, which hand over to the app when it is installed.
public enum MediaLinks {
    /// Spotify web search.
    public static func spotify(_ query: String) -> String {
        "https://open.spotify.com/search/\(WebShortcuts.encode(query))"
    }

    /// YouTube results page.
    public static func youtube(_ query: String) -> String {
        "https://www.youtube.com/results?search_query=\(WebShortcuts.encode(query))"
    }

    /// The web page of a `spotify:track:<id>` URI; `nil` for anything else (the URI came from the network).
    public static func spotifyWeb(uri: String) -> String? {
        let prefix = "spotify:track:"
        guard uri.hasPrefix(prefix) else { return nil }
        let id = uri.dropFirst(prefix.count)
        guard !id.isEmpty, id.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber) }) else { return nil }
        return "https://open.spotify.com/track/\(id)"
    }
}

/// Sends transport commands to the current player. The app posts media-key events; tests pass a fake.
public protocol MediaBackend: Sendable {
    /// Presses the key for `cmd`.
    func control(_ cmd: MediaCmd) async throws
}

/// Media controls: play, pause, next, previous, and `play <q> on spotify|youtube` search links. With Spotify
/// connected (optional, `SpotifyClient`) queue, like, devices and playlist rows appear; the cheap connected flag
/// decides them and every API call happens in `execute`. `query` only parses text, and nothing runs in the
/// background.
public final class MediaFeature: Feature, @unchecked Sendable {
    private let backend: MediaBackend
    private let opener: Opener
    private let spotify: SpotifyClient?

    /// The feature sending keys through `backend`, opening links through `opener`, and reaching Spotify and the
    /// YouTube API through `spotify` (`nil`: links only).
    public init(backend: MediaBackend, opener: Opener, spotify: SpotifyClient? = nil) {
        self.backend = backend
        self.opener = opener
        self.spotify = spotify
    }

    /// `media`.
    public let id = "media"
    /// Name on the Features page.
    public let title = "Media controls"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "play, pause, next, previous; \"play <song> on spotify|youtube\"."
    /// On by default.
    public let defaultEnabled = true
    /// Commands.
    public let modes: [SearchMode] = [.command]
    /// No options.
    public let settingsSchema = SettingsSchema()

    private static let premium = "Spotify Premium"

    public func start(_ ctx: FeatureCtx) throws {
        guard let spotify else { return }
        ctx.tasks.spawn { await spotify.load() }
    }

    public func stop() {}

    private func row(_ id: String, _ title: String, _ subtitle: String, _ payload: JSONValue) -> Item {
        Item(
            id: id, kind: .media, title: title, subtitle: subtitle, score: 1.0, source: "media", actions: [.primary],
            payload: payload)
    }

    private func spotifyRow(_ kind: String, _ key: String, _ title: String, _ sub: String, _ q: String?) -> Item {
        var fields: [String: JSONValue] = ["sp": .string(kind)]
        if let q {
            fields["q"] = .string(q)
        }
        return row("media:sp:\(kind):\(key)", title, sub, .object(fields))
    }

    public func query(_ input: Input) -> [Item] {
        guard let ask = MediaAsk.parse(input.text) else { return [] }
        let connected = spotify?.isConnected ?? false
        switch ask {
        case .cmd(let cmd):
            let title: String
            switch cmd {
            case .playPause: title = "Play/Pause"
            case .play: title = "Play"
            case .pause: title = "Pause"
            case .next: title = "Next track"
            case .previous: title = "Previous track"
            }
            return [
                row("media:\(cmd.rawValue)", title, "Current media player", .object(["cmd": .string(cmd.rawValue)]))
            ]
        case .spotify(let query):
            var rows: [Item] = []
            if connected {
                let sub = "Premium; opens Spotify instead without it"
                rows.append(spotifyRow("play", query, "Play \(query) on Spotify", sub, query))
            }
            rows.append(
                row(
                    "media:spotify:\(query)", "Search Spotify for \(query)", "Opens Spotify in your browser",
                    .object(["url": .string(MediaLinks.spotify(query))])))
            return rows
        case .youTube(let query):
            return [
                row(
                    "media:youtube:\(query)", "Search YouTube for \(query)", "Opens your browser",
                    .object(["url": .string(MediaLinks.youtube(query)), "yt": .string(query)]))
            ]
        case _ where !connected:
            return []
        case .queue(let query):
            return [spotifyRow("queue", query, "Queue \(query) on Spotify", MediaFeature.premium, query)]
        case .like:
            return [spotifyRow("like", "", "Like current Spotify track", "Saves it to your library", nil)]
        case .devices:
            return [spotifyRow("devices", "", "Spotify devices", "Pick one to move playback (Premium)", nil)]
        case .playlist(let query):
            let sub = "Plays it on Spotify (Premium)"
            return [spotifyRow("playlists", query, "Find your playlist \(query)", sub, query)]
        }
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .primary else { throw FeatureError.other("unsupported action") }
        if item.payload.string("sp") != nil {
            do {
                return try await runSpotify(item)
            } catch let error as SpotifyError {
                throw FeatureError.other(error.description)
            }
        }
        if let url = item.payload.string("url") {
            var target = url
            if let query = item.payload.string("yt"), let hit = await spotify?.youtubeFirst(query) {
                target = hit
            }
            try open(target)
            return .hideLauncher
        }
        guard let name = item.payload.string("cmd"), let cmd = MediaCmd(rawValue: name) else {
            throw FeatureError.other("unsupported action")
        }
        do {
            try await backend.control(cmd)
        } catch {
            throw FeatureError.other("Media control failed")
        }
        return .hideLauncher
    }

    private func open(_ url: String) throws {
        do {
            try opener.open(url: url)
        } catch {
            throw FeatureError.other("Could not open that link")
        }
    }

    private func runSpotify(_ item: Item) async throws -> Outcome {
        guard let spotify else { throw SpotifyError.notConnected }
        let query = item.payload.string("q") ?? ""
        let id = item.payload.string("id") ?? ""
        switch item.payload.string("sp") ?? "" {
        case "play":
            if case .fallback(let url) = try await spotify.playQuery(query) {
                try open(url)
            }
        case "queue": try await spotify.queue(query)
        case "like": try await spotify.like()
        case "transfer": try await spotify.transfer(id)
        case "context": try await spotify.playContext(id)
        case "devices":
            let empty = "No Spotify devices found - open Spotify on a device"
            let found = try await spotify.devices()
            return try list(found, "transfer", "Move playback here (Premium)", empty)
        case "playlists":
            let empty = "None of your first 50 playlists match"
            let found = try await spotify.playlists(query)
            return try list(found, "context", "Play on Spotify (Premium)", empty)
        default:
            throw FeatureError.other("unsupported action")
        }
        return .hideLauncher
    }

    private func list(_ found: [SpotifyNamed], _ kind: String, _ sub: String, _ empty: String) throws -> Outcome {
        guard !found.isEmpty else { throw FeatureError.other(empty) }
        return .showItems(
            found.map { named in
                let title = named.detail.isEmpty ? named.name : "\(named.name) (\(named.detail))"
                let payload: JSONValue = .object(["sp": .string(kind), "id": .string(named.id)])
                return row("media:sp:\(kind):\(named.id)", title, sub, payload)
            })
    }
}
