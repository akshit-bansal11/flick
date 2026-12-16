import Foundation

/// A key press as the pure reducer sees it. `key` is a normalized name: a single uppercase character, or one of
/// `Enter`, `Esc`, `Tab`, `Up`, `Down`, `Left`, `Right`, `Backspace`, `Delete`, `Space`, `F1` to `F12`.
public struct KeyInput: Equatable, Sendable {
    /// Normalized key name.
    public var key: String
    /// Command held.
    public var command: Bool
    /// Control held.
    public var control: Bool
    /// Option held.
    public var option: Bool
    /// Shift held.
    public var shift: Bool

    /// A key press.
    public init(
        _ key: String, command: Bool = false, control: Bool = false, option: Bool = false, shift: Bool = false
    ) {
        self.key = key
        self.command = command
        self.control = control
        self.option = option
        self.shift = shift
    }

    /// Normalized chord, modifiers in the order Cmd, Ctrl, Alt, Shift, then the key: `Cmd+Shift+C`.
    public var chord: String {
        var parts: [String] = []
        if command { parts.append("Cmd") }
        if control { parts.append("Ctrl") }
        if option { parts.append("Alt") }
        if shift { parts.append("Shift") }
        parts.append(key)
        return parts.joined(separator: "+")
    }
}

/// Runtime facts a shortcut can depend on; the footer hides the hint without them.
public enum Condition: String, Sendable {
    case armedProcess, copyValue, attachment, answer, pathItem, revealable, pinnable, windowRow, armedClip
}

/// One entry of the shortcut table.
public struct Shortcut: Equatable, Sendable {
    /// Id the reducer switches on.
    public let id: String
    /// Normalized chord.
    public let keys: String
    /// Label for the shortcut sheet.
    public let label: String
    /// `launcher` (every mode), `none` (the all tab) or a mode id.
    public let scopes: [String]
    /// Fact that must hold for the footer to show the hint.
    public let when: Condition?
    /// Short footer label; `nil` means the footer does not show it.
    public let foot: String?
}

/// The Mac shortcut table: the Windows table with Command in place of Control, no Run-as-admin, and Control+Tab
/// kept for the tab cycle (macOS gives it to apps). Reducer, footer and sheet read it; no chord string lives
/// anywhere else. Forward Delete (fn+Backspace) ends a process or removes a clip, so Backspace keeps editing text.
public enum Shortcuts {
    private static let list = ["none", "find", "commands", "calc"]
    private static let launcher = ["launcher"]

    private static func row(
        _ id: String, _ keys: String, _ label: String, _ scopes: [String], when: Condition? = nil, foot: String? = nil
    ) -> Shortcut {
        Shortcut(id: id, keys: keys, label: label, scopes: scopes, when: when, foot: foot)
    }

    private static let first: [Shortcut] = [
        row("kill", "Delete", "End process", ["none", "commands"], when: .armedProcess, foot: "kill"),
        row("open", "Enter", "Open", list, foot: "open"),
        row("location", "Cmd+Enter", "Show in Finder", ["none", "find"], when: .revealable, foot: "reveal"),
        row("copyPath", "Cmd+Shift+C", "Copy path", ["find"], when: .pathItem, foot: "copy path"),
        row("ask", "Enter", "Ask", ["query"], foot: "ask"),
        row("copyAnswer", "Cmd+Shift+C", "Copy answer", ["query"], when: .answer, foot: "copy answer"),
        row("focus", "Enter", "Focus window", ["windows"], foot: "focus"),
        row("closeWindow", "Cmd+W", "Close window", ["windows"], when: .windowRow, foot: "close"),
        row("paste", "Enter", "Paste", ["snippets", "clipboard", "emoji"], foot: "paste"),
        row("forgetClip", "Delete", "Remove from history", ["clipboard"], when: .armedClip, foot: "remove"),
        row("translate", "Enter", "Translate", ["translate"], foot: "translate"),
        row(
            "copyAlt", "Cmd+Shift+C", "Copy without pasting", ["clipboard", "emoji", "snippets", "translate"],
            when: .copyValue, foot: "copy"),
        row("model", "Cmd+T", "Next model", ["query"], foot: "model"),
        row("effort", "Shift+Tab", "Next effort", ["query"], foot: "effort"),
        row(
            "removeAttachment", "Cmd+Shift+X", "Remove attached text", ["query"], when: .attachment,
            foot: "remove text"),
        row("up", "Up", "Previous result", launcher),
        row("down", "Down", "Next result", launcher),
    ]

    private static let goTo: [Shortcut] = Mode.allCases.enumerated().map { offset, mode in
        row("go:\(mode.rawValue)", "Cmd+\(offset + 1)", "Go to \(mode.label)", launcher)
    }

    private static let last: [Shortcut] = [
        row("tabNext", "Ctrl+Tab", "Next mode tab", launcher),
        row("tabPrev", "Ctrl+Shift+Tab", "Previous mode tab", launcher),
        row("leave", "Backspace", "Leave mode (empty input)", launcher),
        row("back", "Esc", "Close, clear or hide", launcher),
        row("pin", "Cmd+P", "Pin or unpin", ["none", "find"], when: .pinnable, foot: "pin"),
        row("openSettings", "Cmd+,", "Open Settings", launcher),
        row("sheet", "F1", "Shortcut list", launcher, foot: "shortcuts"),
        row("sheetAlt", "Cmd+/", "Shortcut list", launcher),
    ]

    private static let defaults: [Shortcut] = first + goTo + last

    /// Ids the user may rebind in Settings > Models; every other entry is fixed.
    public static let rebindable = ["model", "effort", "tabPrev"]

    private static let live = Locked<[Shortcut]>(defaults)

    /// The overrides that count: rebindable ids with a chord that is a key combination, written as a pressed key
    /// writes it. Anything else leaves the default in place.
    static func usable(_ map: [String: String]) -> [String: String] {
        var next: [String: String] = [:]
        for id in rebindable {
            if let chord = map[id].flatMap(AskKeyRules.normalize) {
                next[id] = chord
            }
        }
        return next
    }

    /// Replaces the user's key overrides (id to chord, in the `Cmd` spelling of this table); see `usable`.
    public static func setBindings(_ map: [String: String]) {
        let next = resolved(map)
        live.withLock { $0 = next }
    }

    /// The built-in chord of `id`.
    public static func defaultKeys(_ id: String) -> String? {
        defaults.first { $0.id == id }?.keys
    }

    /// The table with `map`'s overrides applied (`usable`), without touching the live bindings.
    public static func resolved(_ map: [String: String]) -> [Shortcut] {
        let map = usable(map)
        guard !map.isEmpty else { return defaults }
        return defaults.map { entry in
            guard let keys = map[entry.id] else { return entry }
            return Shortcut(
                id: entry.id, keys: keys, label: entry.label, scopes: entry.scopes, when: entry.when, foot: entry.foot)
        }
    }

    /// Every entry, in sheet order, with the user's overrides applied. Reducer, footer and sheet read this.
    public static var table: [Shortcut] {
        live.withLock { $0 }
    }

    /// Entries declared for exactly this scope.
    public static func inScope(_ scope: String) -> [Shortcut] {
        table.filter { $0.scopes.contains(scope) }
    }

    /// Id of the shortcut a key press triggers in a mode (mode entries first, then launcher-wide); `nil` for the
    /// all tab is `mode == nil`.
    public static func id(for mode: Mode?, _ key: KeyInput) -> String? {
        let chord = key.chord
        for scope in [mode?.rawValue ?? "none", "launcher"] {
            if let hit = inScope(scope).first(where: { $0.keys == chord }) {
                return hit.id
            }
        }
        return nil
    }
}
