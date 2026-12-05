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

    private static let verbs = ["play", "pause", "next", "previous"]

    private static func verb(_ text: String) -> MediaAsk? {
        switch text {
        case "play": return .cmd(.play)
        case "pause": return .cmd(.pause)
        case "next": return .cmd(.next)
        case "previous", "prev": return .cmd(.previous)
        default: return nil
        }
    }

    /// Parses the query text. Pure; no I/O. Stop, now playing and the connected-Spotify asks of
    /// `crates/features/src/media/mod.rs` are not offered on the Mac.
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
/// opens its web search, which hands over to the app when it is installed.
public enum MediaLinks {
    /// Spotify web search.
    public static func spotify(_ query: String) -> String {
        "https://open.spotify.com/search/\(WebShortcuts.encode(query))"
    }

    /// YouTube results page.
    public static func youtube(_ query: String) -> String {
        "https://www.youtube.com/results?search_query=\(WebShortcuts.encode(query))"
    }
}

/// Sends transport commands to the current player. The app posts media-key events; tests pass a fake.
public protocol MediaBackend: Sendable {
    /// Presses the key for `cmd`.
    func control(_ cmd: MediaCmd) async throws
}

/// Media controls: play, pause, next, previous, and `play <q> on spotify|youtube` search links. `query` only parses
/// text; keys and links go out in `execute`, and nothing runs in the background.
public final class MediaFeature: Feature, @unchecked Sendable {
    private let backend: MediaBackend
    private let opener: Opener

    /// The feature sending keys through `backend` and opening links through `opener`.
    public init(backend: MediaBackend, opener: Opener) {
        self.backend = backend
        self.opener = opener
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

    public func start(_ ctx: FeatureCtx) throws {}

    public func stop() {}

    private func row(_ id: String, _ title: String, _ subtitle: String, _ payload: JSONValue) -> Item {
        Item(
            id: id, kind: .media, title: title, subtitle: subtitle, score: 1.0, source: "media", actions: [.primary],
            payload: payload)
    }

    public func query(_ input: Input) -> [Item] {
        guard let ask = MediaAsk.parse(input.text) else { return [] }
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
            return [
                row(
                    "media:spotify:\(query)", "Search Spotify for \(query)", "Opens Spotify in your browser",
                    .object(["url": .string(MediaLinks.spotify(query))]))
            ]
        case .youTube(let query):
            return [
                row(
                    "media:youtube:\(query)", "Search YouTube for \(query)", "Opens your browser",
                    .object(["url": .string(MediaLinks.youtube(query))]))
            ]
        }
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .primary else { throw FeatureError.other("unsupported action") }
        if let url = item.payload.string("url") {
            do {
                try opener.open(url: url)
            } catch {
                throw FeatureError.other("Could not open that link")
            }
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
}
