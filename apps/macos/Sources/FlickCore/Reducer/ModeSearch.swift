import Foundation

/// How a mode searches: the wire mode and sources sent to the search, and the sources that must be live for its
/// prefix to be offered. Mirrors `ModeDef` in `apps/desktop/src/launcher/reducer.ts`. The prefix, label and
/// placeholder live on `Mode` itself (`Modes.swift` in the parent folder).
public struct ModeSearch: Equatable, Sendable {
    /// Wire mode sent to the search; query and translate never search.
    public let wire: SearchMode
    /// Source ids sent to the search; empty for query and translate.
    public let sources: [String]
    /// Live source ids; the prefix is offered while one of them is live.
    public let needs: [String]
    /// Rows the search may return, when it caps them.
    public let limit: Int?
}

extension Mode {
    /// How this mode searches. The Mac source ids are the Windows ones; there is no `recent` difference.
    public var search: ModeSearch {
        switch self {
        case .find:
            return ModeSearch(wire: .find, sources: ["apps", "files", "nlfind", "recent"], needs: ["apps"], limit: nil)
        case .commands:
            let sources = ["syscmd", "web", "media", "ports", "capture", "links", "winsettings"]
            return ModeSearch(wire: .command, sources: sources, needs: sources.filter { $0 != "links" }, limit: nil)
        case .calc:
            return ModeSearch(wire: .calc, sources: ["math", "devutils"], needs: ["math", "devutils"], limit: nil)
        case .query:
            return ModeSearch(wire: .query, sources: [], needs: ["ask"], limit: nil)
        case .translate:
            return ModeSearch(wire: .query, sources: [], needs: ["translate"], limit: nil)
        case .windows:
            return ModeSearch(wire: .windows, sources: ["windows"], needs: ["windows"], limit: nil)
        case .snippets:
            return ModeSearch(wire: .snippets, sources: ["snippets"], needs: ["snippets"], limit: nil)
        case .clipboard:
            return ModeSearch(wire: .clipboard, sources: ["clipboard"], needs: ["clipboard"], limit: nil)
        case .emoji:
            return ModeSearch(wire: .emoji, sources: ["emoji"], needs: ["emoji"], limit: 16)
        }
    }

    /// Ask and Translate: typed text is a message, sent on Enter, never searched.
    public var isConversational: Bool { self == .query || self == .translate }

    /// Modes the user can enter now, in hint-panel order: those with a live source in `needs`. `nil` (nothing
    /// reported yet) offers every mode.
    public static func available(_ enabled: [String]?) -> [Mode] {
        allCases.filter { mode in enabled.map { live in mode.search.needs.contains { live.contains($0) } } ?? true }
    }
}

/// Plain text typed with no prefix: apps plus every feature that answers the command wire.
public enum PlainSearch {
    /// Wire mode.
    public static let wire = SearchMode.command
    /// Source ids.
    public static let sources = ["apps", "features"]
}

extension Mode {
    /// The source ids the bar can offer (`live_sources` on Windows): every running feature, `ask` while Ask is on and a
    /// provider is enabled, and no `translate` without a provider. `?` and `?=` stay plain text without them.
    public static func liveSources(_ config: Config, running: [String]) -> [String] {
        let hasProvider = config.providers.entries.values.contains { $0.enabled }
        let ask = config.modes.query.enabled && hasProvider ? ["ask"] : []
        return running.filter { hasProvider || $0 != "translate" } + ask
    }
}
