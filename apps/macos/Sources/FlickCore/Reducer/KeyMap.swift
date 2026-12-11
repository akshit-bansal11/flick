import Foundation

/// Where a key press goes: the reducer (navigation, shortcuts, Backspace), the text input system (typing, dead keys,
/// input methods) or a paste of the clipboard's text.
public enum KeyRoute: Equatable, Sendable {
    case reducer
    case text
    case paste
}

/// Turns a Mac key press into the reducer's `KeyInput` and decides how it edits the text field. Typed text comes
/// through the text input system, so dead keys (Option+E, E) and input methods compose before reaching the reducer.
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

    /// Where a key goes. While an input method or a dead key is composing (`composing`), every key is its own;
    /// otherwise shortcuts and named keys go to the reducer, Cmd+V pastes, and plain or Option characters type.
    public static func route(_ state: LauncherState, key: KeyInput?, composing: Bool) -> KeyRoute {
        guard !composing, let key else { return .text }
        if Shortcuts.id(for: state.mode, key) != nil {
            return .reducer
        }
        if key.command || key.control {
            let paste = key.command && !key.control && !key.option && !key.shift && key.key == "V"
            return paste ? .paste : .reducer
        }
        return key.key == "Space" || key.key.count == 1 ? .text : .reducer
    }

    /// The text field with `text` appended (typed, composed or pasted), or `nil` when nothing in it is plain text.
    /// Line breaks and tabs become spaces, so a pasted paragraph stays one query.
    public static func appended(_ state: LauncherState, _ text: String?) -> String? {
        let flat = text.map { String($0.map { $0.isNewline || $0 == "\t" ? " " : $0 }) }
        return Typing.insertable(flat).map { state.input + $0 }
    }
}
