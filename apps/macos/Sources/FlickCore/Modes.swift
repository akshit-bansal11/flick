import Foundation

/// A mode reachable by a typed prefix: how it is typed, shown and searched. The one prefix table, mirroring
/// `MODES` in `apps/desktop/src/launcher/reducer.ts` (key order is tab order).
public enum Mode: String, CaseIterable, Sendable {
    case find, commands, calc, query, translate, windows, snippets, clipboard, emoji

    /// The default prefix. The tour and the quick start teach these.
    public var defaultPrefix: String {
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

    /// The user's prefixes (mode id to symbol, already checked by `PrefixRules`); empty means every default.
    private static let custom = Locked<[Mode: String]>([:])

    /// Makes `map` the prefixes in use; an empty map restores the defaults.
    public static func setPrefixes(_ map: [String: String]) {
        let next = Dictionary(
            uniqueKeysWithValues: allCases.compactMap { mode in map[mode.rawValue].map { (mode, $0) } })
        custom.withLock { $0 = next }
    }

    /// The text that enters the mode now: the user's own, else the default.
    public var prefix: String {
        Mode.custom.withLock { $0[self] } ?? defaultPrefix
    }

    /// What the prefix does, shown after it the first time it is typed (`hint` in `reducer.ts`; Commands cannot run
    /// a typed program here).
    public var hint: String {
        switch self {
        case .find: return "finds apps, files and folders"
        case .commands: return "runs commands and web shortcuts"
        case .calc: return "does math and converts units, currency and time zones"
        case .query: return "asks your AI provider"
        case .translate: return "translates what you type"
        case .windows: return "searches open windows"
        case .snippets: return "pastes a saved snippet"
        case .clipboard: return "pastes from your clipboard history"
        case .emoji: return "finds emojis and symbols"
        }
    }

    /// The line shown once under the bar when the prefix is first typed.
    public var hintLine: String {
        "\(prefix) \(hint). Press backspace to go back."
    }

    /// The word beside the prefix in the empty bar; `nil` for a mode the bar is too short to name.
    public var word: String? {
        switch self {
        case .find: return "files"
        case .commands: return "commands"
        case .calc: return "math"
        case .query: return "ask"
        case .windows: return "windows"
        case .translate, .snippets, .clipboard, .emoji: return nil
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

    /// Placeholder of the plain (no prefix) bar with every mode offered.
    public static var plainPlaceholder: String {
        plainPlaceholder(among: allCases)
    }

    /// The plain placeholder for the modes in `modes` (those the bar offers now) that have a word, by their current
    /// prefix: `Search, or type / files · > commands`; `Search` when none has one.
    public static func plainPlaceholder(among modes: [Mode]) -> String {
        let named = modes.compactMap { mode in mode.word.map { "\(mode.prefix) \($0)" } }
        return named.isEmpty ? "Search" : "Search, or type " + named.joined(separator: " \u{00B7} ")
    }

    /// The mode among `modes` whose prefix starts `text`; the longest prefix wins (`?=` over `?`).
    public static func of(_ text: String, among modes: [Mode] = Mode.allCases) -> Mode? {
        modes.filter { text.unicodeScalars.starts(with: $0.prefix.unicodeScalars) }
            .max { $0.prefix.unicodeScalars.count < $1.prefix.unicodeScalars.count }
    }
}
