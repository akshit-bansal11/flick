import Foundation

/// The rules for rebinding the Ask keys (`commands/keys.rs` and `validateBinding` of `shortcuts.ts`): the shape of a
/// chord, the chords macOS or the text box already use, and clashes with other shortcuts. Chords are in the table's
/// spelling: `Cmd`, `Ctrl`, `Alt` (Option) and `Shift`, then one key.
public enum AskKeyRules {
    /// Modifier names a chord may carry, in the order the table writes them.
    static let modifiers = ["Cmd", "Ctrl", "Alt", "Shift"]
    /// Longest key name.
    static let maxKey = 20

    /// Key names the reducer knows besides single characters, with their spelling.
    private static let named =
        [
            "Enter", "Esc", "Tab", "Up", "Down", "Left", "Right", "Backspace", "Delete", "Space",
        ] + (1...12).map { "F\($0)" }

    /// Chords macOS or the text box keeps for itself, or the bar already needs for typing.
    static let reserved: Set<String> = [
        "Cmd+Q", "Cmd+H", "Cmd+W", "Cmd+,", "Cmd+C", "Cmd+V", "Cmd+X", "Cmd+A", "Cmd+Z", "Cmd+M", "Cmd+Tab",
        "Cmd+Shift+Tab", "Cmd+Shift+Z", "Cmd+Left", "Cmd+Right", "Cmd+Backspace", "Cmd+Delete", "Alt+Left",
        "Alt+Right", "Alt+Backspace", "Alt+Delete", "Shift+Left", "Shift+Right", "Shift+Up", "Shift+Down", "Cmd+Space",
    ]

    /// True for `+`-joined modifiers (`Cmd Ctrl Alt Shift`, each at most once) then one non-empty key name of at most
    /// 20 characters without spaces or control characters.
    public static func validShape(_ chord: String) -> Bool {
        var parts = chord.split(separator: "+", omittingEmptySubsequences: false).map(String.init)
        guard let key = parts.popLast() else { return false }
        let keyOk =
            !key.isEmpty && key.count <= maxKey
            && !key.unicodeScalars.contains { $0.properties.isWhitespace || $0.properties.generalCategory == .control }
        var seen = Set<String>()
        for name in parts where !modifiers.contains(name) || !seen.insert(name).inserted {
            return false
        }
        return keyOk
    }

    /// The chord written the way a pressed key writes itself: modifiers in the order Cmd, Ctrl, Alt, Shift, then the
    /// key (a character in upper case, a named key in its own spelling). `nil` when it is not a key combination.
    public static func normalize(_ chord: String) -> String? {
        var parts = chord.trimmingCharacters(in: .whitespaces)
            .split(separator: "+", omittingEmptySubsequences: false).map(String.init)
        guard let raw = parts.popLast() else { return nil }
        parts = parts.map { part in modifiers.first { $0.caseInsensitiveCompare(part) == .orderedSame } ?? part }
        guard validShape((parts + [raw]).joined(separator: "+")) else { return nil }
        let key: String
        if raw.count == 1 {
            key = raw.uppercased()
        } else if let match = named.first(where: { $0.caseInsensitiveCompare(raw) == .orderedSame }) {
            key = match
        } else {
            return nil
        }
        let held = modifiers.filter { parts.contains($0) }
        return (held + [key]).joined(separator: "+")
    }

    /// Checks a binding map: known ids only; an empty value resets and is dropped. Chords are kept as typed apart
    /// from trimming.
    public static func clean(_ map: [String: String]) throws -> [String: String] {
        var out: [String: String] = [:]
        for (id, raw) in map {
            guard Shortcuts.rebindable.contains(id) else { throw SettingsError("that key cannot be rebound") }
            let chord = raw.trimmingCharacters(in: .whitespaces)
            if chord.isEmpty {
                continue
            }
            guard validShape(chord) else { throw SettingsError("that is not a key chord") }
            out[id] = chord
        }
        return out
    }

    /// Whether two scope lists can both fire on one key press: they share a scope, or one is launcher-wide.
    private static func overlap(_ a: [String], _ b: [String]) -> Bool {
        a.contains { b.contains($0) } || a.contains("launcher") || b.contains("launcher")
    }

    /// The plain-words reason `chord` cannot be bound to `id`, or `nil` when it can. `keys` are the overrides in
    /// force, which the other shortcuts are read with; it defaults to the live bindings.
    public static func validate(_ id: String, _ chord: String, keys: [String: String]? = nil) -> String? {
        let table = keys.map(Shortcuts.resolved) ?? Shortcuts.table
        guard Shortcuts.rebindable.contains(id), let own = table.first(where: { $0.id == id }) else {
            return "That key cannot be changed."
        }
        guard !chord.isEmpty else { return "Press a key combination." }
        guard normalize(chord) == chord else { return "That is not a valid key combination." }
        if reserved.contains(chord) || isGoTo(chord) {
            return "macOS or the text box already use that combination."
        }
        if isTyping(chord) {
            return typing
        }
        let clash = table.first { $0.id != id && $0.keys == chord && overlap(own.scopes, $0.scopes) }
        return clash.map { "That combination already does \u{201C}\($0.label)\u{201D}." }
    }

    /// A single character, alone or with Shift: it types into the bar.
    private static func isTyping(_ chord: String) -> Bool {
        let parts = chord.split(separator: "+").map(String.init)
        return parts.last?.count == 1 && parts.dropLast().allSatisfy { $0 == "Shift" }
    }

    /// `Cmd+1` to `Cmd+9`, which go to the mode tabs.
    private static func isGoTo(_ chord: String) -> Bool {
        chord.hasPrefix("Cmd+") && chord.count == 5 && chord.last.map { ("1"..."9").contains($0) } == true
    }
}

extension AskKeyRules {
    /// Why a lone key or Shift plus a key cannot be bound: the text box needs it for typing.
    static let typing = "The text box needs that key for typing."

    /// The chord a key press spells in the table's own words (Cmd, Ctrl, Alt, Shift, then the key),
    /// or `nil` for a key the reducer has no name for. Unlike a global hotkey it may have no modifier.
    public static func recorded(
        keyCode: UInt16, characters: String?, command: Bool, control: Bool, option: Bool, shift: Bool
    ) -> String? {
        KeyMap.input(
            keyCode: keyCode, characters: characters, command: command, control: control, option: option,
            shift: shift)?.chord
    }

    /// The key caps of a chord as a Mac shows them: `Alt` is Option.
    public static func caps(_ chord: String) -> [String] {
        chord.split(separator: "+").map { $0 == "Alt" ? "Option" : String($0) }
    }

    /// Stores `chord` as the override of `id`; an empty chord resets it. Throws the refusal in plain words.
    public static func set(_ id: String, _ chord: String, in config: inout Config) throws {
        guard chord.isEmpty else {
            if let why = validate(id, chord, keys: config.keys) {
                throw SettingsError(why)
            }
            config.keys[id] = chord
            return
        }
        guard Shortcuts.rebindable.contains(id) else { throw SettingsError("That key cannot be changed.") }
        config.keys[id] = nil
    }
}
