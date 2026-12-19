import Foundation

/// The rules for the symbols that enter each mode (`crates/launcher-core/src/prefixes.rs`): one or two symbols, no
/// letters, digits or spaces, and no two modes sharing one. `[prefixes]` in the config holds only the changes. This
/// is the one place the rules live.
public enum PrefixRules {
    /// Longest prefix, in characters.
    static let maxLength = 2

    /// Checks a full set of overrides (mode id to prefix). Blank values and values equal to the default are dropped,
    /// so the result holds real changes only. Throws the reason in plain words when one is refused.
    public static func validate(_ overrides: [String: String]) throws -> [String: String] {
        var changes: [String: String] = [:]
        for id in overrides.keys.sorted() {
            guard let mode = Mode(rawValue: id) else { throw SettingsError("unknown mode") }
            let prefix = (overrides[id] ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            if prefix.isEmpty || prefix == mode.defaultPrefix {
                continue
            }
            guard wellFormed(prefix) else {
                throw SettingsError("use one or two symbols, not letters, numbers or spaces")
            }
            changes[id] = prefix
        }
        var seen = Set<String>()
        for mode in Mode.allCases where !seen.insert(changes[mode.rawValue] ?? mode.defaultPrefix).inserted {
            throw SettingsError("another mode already uses that prefix")
        }
        return changes
    }

    /// Load-time check of a hand-edited table: one bad entry puts every prefix back to its default.
    public static func sanitize(_ overrides: [String: String]) -> [String: String] {
        (try? validate(overrides)) ?? [:]
    }

    /// Sets `mode`'s prefix in `config`; blank puts the default back. Throws why it is refused.
    public static func set(_ mode: Mode, _ text: String, in config: inout Config) throws {
        var next = config.prefixes
        next[mode.rawValue] = text
        config.prefixes = try validate(next)
    }

    /// ASCII punctuation, plus the symbols other keyboard layouts have keys for (`§`, `£`, `€`).
    private static func isSymbol(_ scalar: Unicode.Scalar) -> Bool {
        switch scalar.value {
        case 0x21...0x2F, 0x3A...0x40, 0x5B...0x60, 0x7B...0x7E, 0x20AC: return true
        case 0xA1...0xBF:
            return scalar.value != 0xAD && !scalar.properties.isAlphabetic && scalar.properties.numericType == nil
        default: return false
        }
    }

    private static func wellFormed(_ prefix: String) -> Bool {
        (1...maxLength).contains(prefix.unicodeScalars.count) && prefix.unicodeScalars.allSatisfy(isSymbol)
    }
}
