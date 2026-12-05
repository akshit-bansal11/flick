import Foundation

/// Turns a Mac key press into the reducer's `KeyInput` and decides how it edits the text field. The bar has no
/// text control of its own, so this is where typing, Backspace and prefix characters reach the reducer.
public enum KeyMap {
    /// Virtual key codes of the keys the reducer names (`kVK_*`).
    private static let names: [UInt16: String] = [
        36: "Enter", 76: "Enter", 53: "Esc", 48: "Tab", 126: "Up", 125: "Down", 123: "Left", 124: "Right",
        51: "Backspace", 117: "Delete", 49: "Space", 122: "F1", 120: "F2", 99: "F3", 118: "F4", 96: "F5",
        97: "F6", 98: "F7", 100: "F8", 101: "F9", 109: "F10", 103: "F11", 111: "F12",
    ]

    /// The key as the reducer sees it. `characters` is the event's characters ignoring modifiers. `nil` for a key
    /// with no name (a dead key, a function key past F12).
    public static func input(
        keyCode: UInt16, characters: String?, command: Bool, control: Bool, option: Bool, shift: Bool
    ) -> KeyInput? {
        let name: String
        if let known = names[keyCode] {
            name = known
        } else if let characters, characters.count == 1 {
            name = characters.uppercased()
        } else {
            return nil
        }
        return KeyInput(name, command: command, control: control, option: option, shift: shift)
    }

    /// The text field after `key`, or `nil` when the key does not edit it. `typed` is the event's characters.
    /// Shortcuts and Command or Control chords never type; Backspace removes the last character.
    public static func edit(_ state: LauncherState, key: KeyInput, typed: String?) -> String? {
        if key.command || key.control {
            return nil
        }
        if key.key == "Backspace" {
            return state.input.isEmpty ? nil : String(state.input.dropLast())
        }
        if Shortcuts.id(for: state.mode, key) != nil {
            return nil
        }
        return Typing.insertable(typed).map { state.input + $0 }
    }
}
