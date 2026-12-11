import Foundation

/// Which key presses are text for the input.
public enum Typing {
    /// The part of `characters` (an `NSEvent`'s characters) that is plain text: control characters and the
    /// private-use scalars AppKit gives arrow and function keys are dropped. `nil` when nothing is left.
    public static func insertable(_ characters: String?) -> String? {
        guard let characters else { return nil }
        let kept = characters.unicodeScalars.filter { scalar in
            scalar.value >= 0x20 && scalar.value != 0x7F && !(0xF700...0xF8FF).contains(scalar.value)
        }
        guard !kept.isEmpty else { return nil }
        var text = ""
        text.unicodeScalars.append(contentsOf: kept)
        return text
    }
}
