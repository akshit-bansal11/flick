import Foundation

/// Pure hotkey checks, a port of `crates/launcher-core/src/hotkeys.rs`: one spelling per accelerator, and
/// clashes between bindings. `vectors/hotkeys.txt` holds the cases both sides must agree on.
public enum Hotkeys {
    /// Modifier names in canonical order.
    private static let order = ["Ctrl", "Alt", "Shift", "Super"]

    private static func modifier(_ name: String) -> String? {
        switch name.lowercased() {
        case "ctrl", "control", "commandorcontrol", "cmdorctrl": return "Ctrl"
        case "alt", "option": return "Alt"
        case "shift": return "Shift"
        case "super", "win", "meta", "cmd", "command": return "Super"
        default: return nil
        }
    }

    /// One spelling of `accel`: case-insensitive, `Control` is `Ctrl`, `Win`/`Super`/`Meta`/`Command` are
    /// `Super`, `Option` is `Alt`, modifiers ordered Ctrl, Alt, Shift, Super, key uppercased. `nil` when empty
    /// or malformed (an empty part or an unknown modifier).
    public static func normalize(_ accel: String) -> String? {
        var parts = accel.split(separator: "+", omittingEmptySubsequences: false)
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
        guard let key = parts.popLast(), !key.isEmpty else { return nil }
        var found: [String] = []
        for part in parts {
            guard let name = modifier(part) else { return nil }
            found.append(name)
        }
        let mods = order.filter { found.contains($0) }
        return (mods + [key.uppercased()]).joined(separator: "+")
    }

    /// Two bindings that share one accelerator.
    public struct Conflict: Equatable {
        public let first: String
        public let second: String
        /// The shared accelerator, normalized.
        public let accelerator: String
    }

    /// Every pair of `(label, accelerator)` bindings that share one non-empty accelerator, in input order.
    public static func conflicts(_ bindings: [(label: String, accelerator: String)]) -> [Conflict] {
        let norm = bindings.map { (label: $0.label, accel: normalize($0.accelerator)) }
        var out: [Conflict] = []
        for (i, first) in norm.enumerated() {
            guard let accel = first.accel else { continue }
            for second in norm[(i + 1)...] where second.accel == accel {
                out.append(Conflict(first: first.label, second: second.label, accelerator: accel))
            }
        }
        return out
    }
}
