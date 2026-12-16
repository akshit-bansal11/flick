import Foundation

/// One global hotkey the Settings window edits.
public struct HotkeyBinding: Equatable, Sendable {
    /// `hotkey`, `explain_hotkey` or a `[features.snip]` hotkey key.
    public let id: String
    /// What it does, for a clash message.
    public let label: String
    /// The accelerator; empty when unset.
    public let accelerator: String
}

/// The checks a recorded hotkey goes through before it is saved (`hotkeyRules.ts` and `check_clashes` on
/// Windows), with macOS's own reserved shortcuts and Mac key names.
public enum HotkeyRules {
    /// A combo without a modifier.
    public static let noModifier = "Add Control, Option, Shift or Command."
    /// A combo macOS keeps for itself.
    public static let reserved = "macOS keeps this shortcut."
    /// A key the hotkey table cannot bind.
    public static let unknownKey = "Pick a letter, digit, Space, Tab, Return or a function key."

    /// Shortcuts macOS handles before any app: app switcher, Quit, Lock Screen, Spotlight, Force Quit.
    private static let reservedCombos = ["Super+Tab", "Super+Q", "Ctrl+Super+Q", "Super+Space", "Alt+Super+Esc"]

    /// The bindings `config` holds: the launcher, Explain this and the hotkey of each Snip function that is on, set or
    /// not (a function that is off holds no key, so it cannot clash).
    public static func bindings(_ config: Config) -> [HotkeyBinding] {
        let snip = SnipOptions(config)
        let snipBindings = SnipFn.allCases.filter(snip.enabled).map { f in
            HotkeyBinding(id: f.hotkeyKey, label: "Snip \(f.label)", accelerator: snip.hotkey(f))
        }
        let general = [
            HotkeyBinding(id: "hotkey", label: "the launcher", accelerator: config.general.hotkey),
            HotkeyBinding(id: "explain_hotkey", label: "Explain this", accelerator: config.general.explainHotkey),
        ]
        return general + snipBindings
    }

    /// True for a Snip function's hotkey key, such as `text_hotkey`.
    public static func isSnip(_ id: String) -> Bool {
        SnipFn.allCases.contains { $0.hotkeyKey == id }
    }

    /// Why `combo` cannot be bound to `id`, or `nil` when it may be tried. A clash names the binding it hits.
    public static func validate(_ combo: String, for id: String, in config: Config) -> String? {
        guard let norm = Hotkeys.normalize(combo), norm.contains("+") else { return noModifier }
        if reservedCombos.compactMap({ Hotkeys.normalize($0) }).contains(norm) {
            return reserved
        }
        if let hit = bindings(config).first(where: { $0.id != id && Hotkeys.normalize($0.accelerator) == norm }) {
            return "This shortcut is used for \(hit.label)."
        }
        return Chord.parse(norm) == nil ? unknownKey : nil
    }

    /// Stores `combo` as binding `id`. Snip hotkeys may be cleared with an empty combo; the others may not.
    public static func set(_ combo: String, for id: String, in config: inout Config) throws {
        let clearing = combo.isEmpty && id != "hotkey" && id != "explain_hotkey"
        if !clearing, let why = validate(combo, for: id, in: config) {
            throw SettingsError(why)
        }
        switch id {
        case "hotkey": config.general.hotkey = combo
        case "explain_hotkey": config.general.explainHotkey = combo
        default:
            guard isSnip(id) else {
                throw SettingsError("no such hotkey")
            }
            var table = config.features["snip"] ?? TomlTable()
            table[id] = .string(combo)
            config.features["snip"] = table
        }
    }

    /// The accelerator a key press spells, or `nil` for a key the hotkey table cannot bind.
    public static func combo(keyCode: UInt32, control: Bool, option: Bool, shift: Bool, command: Bool) -> String? {
        guard let name = Chord.keyName(keyCode) else { return nil }
        let pairs = [(control, "Ctrl"), (option, "Alt"), (shift, "Shift"), (command, "Super")]
        let mods = pairs.filter { $0.0 }.map { $0.1 }
        return (mods + [titled(name)]).joined(separator: "+")
    }

    /// The combo as people read it on a Mac: Control, Option, Shift, Cmd.
    public static func display(_ combo: String) -> String {
        guard let norm = Hotkeys.normalize(combo) else { return combo }
        return norm.split(separator: "+").map { part -> String in
            switch part {
            case "Ctrl": return "Control"
            case "Alt": return "Option"
            case "Super": return "Cmd"
            case "Shift": return "Shift"
            default: return titled(String(part))
            }
        }.joined(separator: "+")
    }

    /// `SPACE` as `Space`; a one-character key stays as it is.
    private static func titled(_ key: String) -> String {
        key.count > 1 ? String(key.prefix(1)) + key.dropFirst().lowercased() : key
    }
}
