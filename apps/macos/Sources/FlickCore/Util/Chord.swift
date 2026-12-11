import Foundation

/// A parsed accelerator: a macOS virtual key code and the modifiers that go with it.
public struct Chord: Equatable {
    /// Modifier flags, with the names the hotkey strings use (`Super` is Command, `Alt` is Option).
    public struct Modifiers: OptionSet {
        public let rawValue: Int
        public init(rawValue: Int) {
            self.rawValue = rawValue
        }

        public static let ctrl = Modifiers(rawValue: 1)
        public static let alt = Modifiers(rawValue: 2)
        public static let shift = Modifiers(rawValue: 4)
        public static let command = Modifiers(rawValue: 8)
    }

    /// The ANSI virtual key code (`kVK_*`).
    public let keyCode: UInt32
    public let modifiers: Modifiers

    /// ANSI virtual key codes by normalized (uppercase) key name. The values are the `kVK_ANSI_*`,
    /// `kVK_Space` and `kVK_F*` constants of `HIToolbox/Events.h`.
    private static let keyCodes: [String: UInt32] = [
        "A": 0,
        "S": 1,
        "D": 2,
        "F": 3,
        "H": 4,
        "G": 5,
        "Z": 6,
        "X": 7,
        "C": 8,
        "V": 9,
        "B": 11,
        "Q": 12,
        "W": 13,
        "E": 14,
        "R": 15,
        "Y": 16,
        "T": 17,
        "1": 18,
        "2": 19,
        "3": 20,
        "4": 21,
        "6": 22,
        "5": 23,
        "=": 24,
        "9": 25,
        "7": 26,
        "-": 27,
        "8": 28,
        "0": 29,
        "]": 30,
        "O": 31,
        "U": 32,
        "[": 33,
        "I": 34,
        "P": 35,
        "ENTER": 36,
        "RETURN": 36,
        "L": 37,
        "J": 38,
        "'": 39,
        "K": 40,
        ";": 41,
        "\\": 42,
        ",": 43,
        "/": 44,
        "N": 45,
        "M": 46,
        ".": 47,
        "TAB": 48,
        "SPACE": 49,
        "`": 50,
        "BACKSPACE": 51,
        "ESC": 53,
        "ESCAPE": 53,
        "F1": 122,
        "F2": 120,
        "F3": 99,
        "F4": 118,
        "F5": 96,
        "F6": 97,
        "F7": 98,
        "F8": 100,
        "F9": 101,
        "F10": 109,
        "F11": 103,
        "F12": 111,
    ]

    /// The key name an accelerator uses for `keyCode`, the shortest when there are two (`ESC`, not `ESCAPE`);
    /// `nil` for a key this table does not know.
    public static func keyName(_ keyCode: UInt32) -> String? {
        keyCodes.filter { $0.value == keyCode }.map(\.key).min { ($0.count, $0) < ($1.count, $1) }
    }

    /// Parses an accelerator string such as `Alt+Space`. `nil` when it is malformed or names a key this
    /// table does not know.
    public static func parse(_ accel: String) -> Chord? {
        guard let canonical = Hotkeys.normalize(accel) else { return nil }
        var parts = canonical.split(separator: "+", omittingEmptySubsequences: false).map(String.init)
        guard let key = parts.popLast(), let code = keyCodes[key] else { return nil }
        var mods: Modifiers = []
        for name in parts {
            switch name {
            case "Ctrl": mods.insert(.ctrl)
            case "Alt": mods.insert(.alt)
            case "Shift": mods.insert(.shift)
            default: mods.insert(.command)
            }
        }
        return Chord(keyCode: code, modifiers: mods)
    }
}
