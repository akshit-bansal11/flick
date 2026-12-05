import Foundation

/// How one word of a query is matched.
enum AtomKind: Equatable {
    /// The characters in order, anywhere.
    case fuzzy
    /// `'text`: the characters side by side.
    case substring
    /// `^text`: at the start.
    case prefix
    /// `text$`: at the end.
    case postfix
    /// `^text$`: the whole haystack.
    case exact
}

/// One whitespace-separated word of a query, with the fzf syntax resolved: `!` excludes, `^` anchors at the
/// start, `$` at the end, `'` asks for the characters side by side.
struct Atom {
    let kind: AtomKind
    let negated: Bool
    /// The needle scalars as typed (case kept).
    let needle: [UInt32]
    /// True when the needle has an uppercase letter, so case matters (smart case).
    let caseSensitive: Bool
    /// True when the needle has a letter with a diacritic, so diacritics matter.
    let keepsDiacritics: Bool

    init?(_ word: [UInt32]) {
        var text = word[...]
        var negated = false
        if text.first == 0x21 {
            negated = true
            text = text.dropFirst()
        }
        var kind = AtomKind.fuzzy
        if text.first == 0x5E {
            kind = .prefix
            text = text.dropFirst()
        } else if text.first == 0x27 {
            kind = .substring
            text = text.dropFirst()
        }
        if text.last == 0x24 {
            kind = kind == .prefix ? .exact : .postfix
            text = text.dropLast()
        }
        if negated && kind == .fuzzy {
            kind = .substring
        }
        if text.isEmpty {
            return nil
        }
        self.kind = kind
        self.negated = negated
        needle = Array(text)
        caseSensitive = text.contains { Scalars.lower($0) != $0 }
        keepsDiacritics = text.contains { Scalars.plain($0) != $0 }
    }
}

/// A parsed query: atoms that must all match, their scores added.
struct Pattern {
    let atoms: [Atom]

    /// Splits `query` on whitespace (`\ ` keeps a space inside a word) and resolves each word.
    init(_ query: String) {
        var words: [[UInt32]] = []
        var current: [UInt32] = []
        var scalars = query.unicodeScalars.map(\.value)[...]
        while let value = scalars.popFirst() {
            if value == 0x5C, let next = scalars.first, next == 0x20 {
                current.append(next)
                scalars = scalars.dropFirst()
            } else if Unicode.Scalar(value)?.properties.isWhitespace == true {
                if !current.isEmpty {
                    words.append(current)
                }
                current = []
            } else {
                current.append(value)
            }
        }
        if !current.isEmpty {
            words.append(current)
        }
        atoms = words.compactMap { Atom($0) }
    }

    var isEmpty: Bool { atoms.isEmpty }
}
