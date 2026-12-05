import Foundation

/// One hit: the index of the haystack and its score. Higher is better.
public struct Scored: Equatable, Sendable {
    /// Index into the haystack list.
    public let index: Int
    /// Match score.
    public let score: UInt32
}

/// Character classes that decide the bonus a match gets.
enum CharClass: UInt8 {
    case whitespace
    case delimiter
    case other
    case lower
    case upper
    case digit
}

/// Scalar helpers shared by the index and the matcher.
enum Scalars {
    /// The simple lowercase of `value`: the first scalar of its lowercase mapping.
    static func lower(_ value: UInt32) -> UInt32 {
        if value < 128 {
            return value >= 65 && value <= 90 ? value + 32 : value
        }
        guard let scalar = Unicode.Scalar(value) else { return value }
        return scalar.properties.lowercaseMapping.unicodeScalars.first?.value ?? value
    }

    /// `value` without its diacritic: the first scalar of its decomposition when that is a letter.
    static func plain(_ value: UInt32) -> UInt32 {
        if value < 128 {
            return value
        }
        guard let scalar = Unicode.Scalar(value) else { return value }
        let folded = String(scalar).folding(options: .diacriticInsensitive, locale: nil)
        return folded.unicodeScalars.first?.value ?? value
    }

    static func charClass(_ value: UInt32) -> CharClass {
        if value < 128 {
            switch value {
            case 97...122: return .lower
            case 65...90: return .upper
            case 48...57: return .digit
            case 32, 9, 10, 13: return .whitespace
            case 47, 44, 58, 59, 124: return .delimiter
            default: return .other
            }
        }
        guard let scalar = Unicode.Scalar(value) else { return .other }
        let properties = scalar.properties
        if properties.isWhitespace {
            return .whitespace
        }
        if properties.isLowercase {
            return .lower
        }
        if properties.isUppercase {
            return .upper
        }
        if properties.numericType != nil {
            return .digit
        }
        return properties.isAlphabetic ? .lower : .other
    }
}

/// Haystacks converted once, when the list changes, so each keystroke only compares numbers. Holds the scalars of
/// every haystack, the same scalars lowercased and without diacritics (what a lowercase query is compared with),
/// and the character class of each scalar.
public struct MatchIndex: Sendable {
    struct Entry: Sendable {
        let original: [UInt32]
        let folded: [UInt32]
        let classes: [CharClass]
    }

    let entries: [Entry]

    /// Converts every haystack.
    public init(_ haystacks: [String]) {
        entries = haystacks.map { text in
            let original = text.unicodeScalars.map(\.value)
            let folded = original.map { Scalars.lower(Scalars.plain($0)) }
            return Entry(original: original, folded: folded, classes: original.map(Scalars.charClass))
        }
    }

    /// Number of haystacks.
    public var count: Int { entries.count }

    /// True when there are no haystacks.
    public var isEmpty: Bool { entries.isEmpty }
}
