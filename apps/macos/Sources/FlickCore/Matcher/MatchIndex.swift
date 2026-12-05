import Foundation

/// One hit: the index of the haystack and its score. Higher is better.
public struct Scored: Equatable, Sendable {
    /// Index into the haystack list.
    public let index: Int
    /// Match score.
    public let score: UInt32
}

/// nucleo's character classes (`chars.rs`), in its order: every class after `delimiter` is a word character.
enum CharClass {
    static let whitespace: UInt8 = 0
    static let nonWord: UInt8 = 1
    static let delimiter: UInt8 = 2
    static let lower: UInt8 = 3
    static let upper: UInt8 = 4
    static let letter: UInt8 = 5
    static let number: UInt8 = 6
}

/// Scalar helpers shared by the index, the pattern and the matcher.
enum Scalars {
    /// The simple lowercase of `value`: the first scalar of its lowercase mapping.
    static func lower(_ value: UInt32) -> UInt32 {
        if value < 128 {
            return value >= 65 && value <= 90 ? value + 32 : value
        }
        guard let scalar = Unicode.Scalar(value) else { return value }
        return scalar.properties.lowercaseMapping.unicodeScalars.first?.value ?? value
    }

    /// `value` without its diacritic: the first scalar of its folded form. Stands in for nucleo's Latin
    /// normalisation table.
    static func plain(_ value: UInt32) -> UInt32 {
        if value < 128 {
            return value
        }
        guard let scalar = Unicode.Scalar(value) else { return value }
        let folded = String(scalar).folding(options: .diacriticInsensitive, locale: nil)
        return folded.unicodeScalars.first?.value ?? value
    }

    /// True when `value` has a lowercase form (nucleo's `is_upper_case`, a case-folding table lookup).
    static func isUpper(_ value: UInt32) -> Bool {
        lower(value) != value
    }

    /// Rust's `char::is_whitespace`.
    static func isWhitespace(_ value: UInt32) -> Bool {
        Unicode.Scalar(value)?.properties.isWhitespace ?? false
    }

    /// Rust's `u8::is_ascii_whitespace`: space, tab, line feed, form feed, carriage return.
    static func isAsciiWhitespace(_ value: UInt32) -> Bool {
        value == 32 || value == 9 || value == 10 || value == 12 || value == 13
    }

    /// `value` as an atom compares it (`char_class_and_normalize`): ASCII is only lowercased; other scalars lose
    /// their diacritic when `normalize`, then are lowercased when `ignoreCase`.
    static func folded(_ value: UInt32, ignoreCase: Bool, normalize: Bool) -> UInt32 {
        if value < 128 {
            return ignoreCase ? lower(value) : value
        }
        var result = value
        if normalize {
            result = plain(result)
        }
        return ignoreCase ? lower(result) : result
    }

    /// nucleo's class of `value` under `Config::DEFAULT` (delimiters `/,:;|`).
    static func charClass(_ value: UInt32) -> UInt8 {
        if value < 128 {
            switch value {
            case 97...122: return CharClass.lower
            case 65...90: return CharClass.upper
            case 48...57: return CharClass.number
            case 9, 10, 12, 13, 32: return CharClass.whitespace
            case 44, 47, 58, 59, 124: return CharClass.delimiter
            default: return CharClass.nonWord
            }
        }
        guard let scalar = Unicode.Scalar(value) else { return CharClass.nonWord }
        let properties = scalar.properties
        if properties.isLowercase {
            return CharClass.lower
        }
        if isUpper(value) {
            return CharClass.upper
        }
        switch properties.generalCategory {
        case .decimalNumber, .letterNumber, .otherNumber: return CharClass.number
        default: break
        }
        if properties.isAlphabetic {
            return CharClass.letter
        }
        return properties.isWhitespace ? CharClass.whitespace : CharClass.nonWord
    }
}

/// Haystacks converted once, when the list changes, so each keystroke only compares numbers (nucleo's
/// `Utf32String`). Each entry keeps its scalars as every atom compares them, the class of each scalar and the bonus a
/// match there earns.
public struct MatchIndex: Sendable {
    struct Entry: Sendable {
        /// Scalars in the haystack.
        let count: Int
        /// True for an ASCII haystack, kept as its bytes; otherwise the first scalar of each grapheme.
        let ascii: Bool
        /// The scalars as typed, then lowercased; a non-ASCII haystack adds the two normalised forms.
        let text: [UInt32]
        /// The class of each scalar, then the bonus of each position (`Nucleo.bonus`).
        let meta: [UInt8]

        init(_ string: String) {
            ascii = string.utf8.allSatisfy { $0 < 0x80 }
            let raw = ascii ? string.utf8.map { UInt32($0) } : string.compactMap { $0.unicodeScalars.first?.value }
            count = raw.count
            let classes = raw.map(Scalars.charClass)
            var bonus: [UInt8] = []
            bonus.reserveCapacity(count)
            var previous = CharClass.whitespace
            for current in classes {
                bonus.append(UInt8(Nucleo.bonus(previous, current)))
                previous = current
            }
            meta = classes + bonus
            var text = raw
            let forms = ascii ? [(true, false)] : [(true, false), (false, true), (true, true)]
            for (ignoreCase, normalize) in forms {
                text += raw.map { Scalars.folded($0, ignoreCase: ignoreCase, normalize: normalize) }
            }
            self.text = text
        }

        /// Where in `text` the form an atom compares with starts.
        func offset(ignoreCase: Bool, normalize: Bool) -> Int {
            if ascii {
                return ignoreCase ? count : 0
            }
            return ((ignoreCase ? 1 : 0) + (normalize ? 2 : 0)) * count
        }
    }

    let entries: [Entry]

    /// Converts every haystack.
    public init(_ haystacks: [String]) {
        entries = haystacks.map(Entry.init)
    }

    /// Number of haystacks.
    public var count: Int { entries.count }

    /// True when there are no haystacks.
    public var isEmpty: Bool { entries.isEmpty }
}
