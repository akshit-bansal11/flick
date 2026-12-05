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
/// `Utf32String`). Each haystack keeps its scalars as every atom compares them, the class of each scalar and the
/// bonus a match there earns. All haystacks share two flat arrays and a list of plain spans, so a search over a
/// large index walks memory in order and touches no reference counts.
public struct MatchIndex: Sendable {
    /// Where one haystack lives in `text` and `meta`.
    struct Span: Sendable {
        /// Start of its scalars in `text`: as typed, then lowercased; a non-ASCII haystack adds the two normalised
        /// forms.
        let text: Int
        /// Start of its classes in `meta`, followed by the bonus of each position (`Nucleo.bonus`).
        let meta: Int
        /// Scalars in the haystack.
        let count: Int
        /// True for an ASCII haystack, kept as its bytes; otherwise the first scalar of each grapheme.
        let ascii: Bool

        /// Where, from `text`, the form an atom compares with starts.
        func offset(ignoreCase: Bool, normalize: Bool) -> Int {
            if ascii {
                return ignoreCase ? count : 0
            }
            return ((ignoreCase ? 1 : 0) + (normalize ? 2 : 0)) * count
        }
    }

    let spans: [Span]
    let text: [UInt32]
    let meta: [UInt8]

    /// Converts every haystack.
    public init(_ haystacks: [String]) {
        var spans: [Span] = []
        spans.reserveCapacity(haystacks.count)
        var text: [UInt32] = []
        var meta: [UInt8] = []
        for string in haystacks {
            let ascii = string.utf8.allSatisfy { $0 < 0x80 }
            let raw = ascii ? string.utf8.map { UInt32($0) } : string.compactMap { $0.unicodeScalars.first?.value }
            spans.append(Span(text: text.count, meta: meta.count, count: raw.count, ascii: ascii))
            let classes = raw.map(Scalars.charClass)
            meta += classes
            var previous = CharClass.whitespace
            for current in classes {
                meta.append(UInt8(Nucleo.bonus(previous, current)))
                previous = current
            }
            text += raw
            let forms = ascii ? [(true, false)] : [(true, false), (false, true), (true, true)]
            for (ignoreCase, normalize) in forms {
                text += raw.map { Scalars.folded($0, ignoreCase: ignoreCase, normalize: normalize) }
            }
        }
        self.spans = spans
        self.text = text
        self.meta = meta
    }

    /// Number of haystacks.
    public var count: Int { spans.count }

    /// True when there are no haystacks.
    public var isEmpty: Bool { spans.isEmpty }

    /// Runs `body` with the index borrowed as raw buffers, for a loop over many haystacks.
    func withView<Result>(_ body: (MatchView) -> Result) -> Result {
        spans.withUnsafeBufferPointer { spans in
            text.withUnsafeBufferPointer { text in
                meta.withUnsafeBufferPointer { meta in
                    body(MatchView(spans: spans, text: text, meta: meta))
                }
            }
        }
    }
}

/// A `MatchIndex` borrowed as raw buffers: valid only inside `MatchIndex.withView`.
struct MatchView {
    let spans: UnsafeBufferPointer<MatchIndex.Span>
    let text: Buffer
    let meta: UnsafeBufferPointer<UInt8>

    /// Haystack `position` as an atom with these options sees it.
    func hay(_ position: Int, ignoreCase: Bool, normalize: Bool) -> Hay {
        let span = spans[position]
        let start = span.text + span.offset(ignoreCase: ignoreCase, normalize: normalize)
        let bonus = span.meta + span.count
        return Hay(
            text: Buffer(rebasing: text[start..<(start + span.count)]),
            raw: Buffer(rebasing: text[span.text..<(span.text + span.count)]),
            classes: UnsafeBufferPointer(rebasing: meta[span.meta..<bonus]),
            bonus: UnsafeBufferPointer(rebasing: meta[bonus..<(bonus + span.count)]),
            ascii: span.ascii)
    }
}
