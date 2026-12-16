import Foundation

/// A mode reachable by a typed prefix: how it is typed, shown and searched. The one prefix table, mirroring
/// `MODES` in `apps/desktop/src/launcher/reducer.ts` (key order is tab order).
public enum Mode: String, CaseIterable, Sendable {
    case find, commands, calc, query, translate, windows, snippets, clipboard, emoji

    /// The text that enters the mode.
    public var prefix: String {
        switch self {
        case .find: return "/"
        case .commands: return ">"
        case .calc: return "="
        case .query: return "?"
        case .translate: return "?="
        case .windows: return "@"
        case .snippets: return ";"
        case .clipboard: return "<"
        case .emoji: return ":"
        }
    }

    /// The tab label.
    public var label: String {
        switch self {
        case .find: return "Open"
        case .commands: return "Commands"
        case .calc: return "Calc"
        case .query: return "Ask"
        case .translate: return "Translate"
        case .windows: return "Windows"
        case .snippets: return "Snippets"
        case .clipboard: return "Clipboard"
        case .emoji: return "Emoji"
        }
    }

    /// Input placeholder while the mode is active.
    public var placeholder: String {
        switch self {
        case .find: return "Open an app, file or folder"
        case .commands: return "Run a command or web shortcut"
        case .calc: return "Math, units, currency or time zones"
        case .query: return "Ask anything"
        case .translate: return "Text to translate"
        case .windows: return "Switch to an open window"
        case .snippets: return "Paste a saved snippet"
        case .clipboard: return "Paste from clipboard history"
        case .emoji: return "Find an emoji or symbol"
        }
    }

    /// Placeholder of the plain (no prefix) bar: lists every prefix.
    public static var plainPlaceholder: String {
        plainPlaceholder(among: allCases)
    }

    /// The plain placeholder listing only the prefixes in `modes`, those the bar offers now.
    public static func plainPlaceholder(among modes: [Mode]) -> String {
        "Search apps and commands, or type " + modes.map(\.prefix).joined(separator: " ")
    }

    /// The mode among `modes` whose prefix starts `text`; the longest prefix wins (`?=` over `?`).
    public static func of(_ text: String, among modes: [Mode] = Mode.allCases) -> Mode? {
        modes.filter { text.hasPrefix($0.prefix) }.max { $0.prefix.count < $1.prefix.count }
    }
}
