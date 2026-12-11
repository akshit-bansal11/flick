import Foundation

/// How one word of a query is matched (nucleo's `AtomKind`).
enum AtomKind: Equatable {
    /// The characters in order, anywhere.
    case fuzzy
    /// `'text`: the characters side by side.
    case substring
    /// `^text`: at the start.
    case prefix
    /// `text$`: at the end.
    case postfix
    /// `^text$` or `'text$`: the whole haystack.
    case exact
}

/// One space-separated word of a query, parsed as nucleo's `Atom::parse` does with `CaseMatching::Smart` and
/// `Normalization::Smart`: `!` excludes, `^` anchors at the start, `$` at the end, `'` asks for the characters side
/// by side; a backslash before `!`, `^`, `'` or a final `$` keeps it literal, and `\ ` is a space inside the word.
struct Atom {
    private static let space: UInt32 = 0x20
    private static let bang: UInt32 = 0x21
    private static let dollar: UInt32 = 0x24
    private static let quote: UInt32 = 0x27
    private static let backslash: UInt32 = 0x5C
    private static let caret: UInt32 = 0x5E

    let kind: AtomKind
    let negated: Bool
    /// The needle as nucleo stores it: the bytes of an ASCII word, else the first scalar of each grapheme.
    let needle: [UInt32]
    /// True for an ASCII word (nucleo's `Utf32String::Ascii`). A non-ASCII needle never matches an ASCII haystack.
    let ascii: Bool
    /// Smart case: case is ignored unless the word has an uppercase letter.
    let ignoreCase: Bool
    /// Smart normalisation: diacritics are ignored unless the word has one.
    let normalize: Bool

    init?(_ word: [UInt32]) {
        var text = word[...]
        var negated = false
        if text.first == Atom.bang {
            negated = true
            text = text.dropFirst()
        } else if text.starts(with: [Atom.backslash, Atom.bang]) {
            text = text.dropFirst()
        }
        var kind = AtomKind.fuzzy
        if text.first == Atom.caret {
            kind = .prefix
            text = text.dropFirst()
        } else if text.first == Atom.quote {
            kind = .substring
            text = text.dropFirst()
        } else if text.starts(with: [Atom.backslash, Atom.caret]) || text.starts(with: [Atom.backslash, Atom.quote]) {
            text = text.dropFirst()
        }
        var appendDollar = false
        if text.count >= 2 && text.suffix(2).elementsEqual([Atom.backslash, Atom.dollar]) {
            appendDollar = true
            text = text.dropLast(2)
        } else if text.last == Atom.dollar {
            kind = kind == .fuzzy ? .postfix : .exact
            text = text.dropLast()
        }
        if negated && kind == .fuzzy {
            kind = .substring
        }
        var needle: [UInt32] = []
        var ignoreCase = true
        var normalize = true
        let ascii = text.allSatisfy { $0 < 0x80 }
        if ascii {
            var previous: UInt32 = 0
            for value in text {
                if value == Atom.space && previous == Atom.backslash {
                    needle[needle.count - 1] = Atom.space
                } else {
                    needle.append(value)
                }
                previous = value
            }
            ignoreCase = !needle.contains { $0 >= 0x41 && $0 <= 0x5A }
        } else {
            // nucleo's escape loop for a non-ASCII word, quirks included: the backslash of `\ ` stays, and a
            // backslash before anything else is doubled.
            var scalars = String.UnicodeScalarView()
            scalars.append(contentsOf: text.compactMap { Unicode.Scalar($0) })
            var sawBackslash = false
            for character in String(scalars) {
                guard let value = character.unicodeScalars.first?.value else { continue }
                if sawBackslash {
                    if value == Atom.space {
                        needle.append(value)
                        sawBackslash = false
                        continue
                    }
                    needle.append(Atom.backslash)
                }
                sawBackslash = value == Atom.backslash
                ignoreCase = ignoreCase && !Scalars.isUpper(value)
                normalize = normalize && Scalars.plain(value) == value
                needle.append(value)
            }
        }
        if appendDollar {
            needle.append(Atom.dollar)
        }
        if needle.isEmpty {
            return nil
        }
        self.kind = kind
        self.negated = negated
        self.needle = needle
        self.ascii = ascii
        self.ignoreCase = ignoreCase
        self.normalize = normalize
    }
}

/// A parsed query: atoms that must all match, their scores added.
struct Pattern {
    let atoms: [Atom]

    /// Splits `query` on spaces, except a space after a backslash (nucleo's `pattern_atoms`), and parses each word.
    init(_ query: String) {
        var words: [[UInt32]] = [[]]
        var previous: UInt32 = 0
        for scalar in query.unicodeScalars {
            if scalar.value == 0x20 && previous != 0x5C {
                words.append([])
            } else {
                words[words.count - 1].append(scalar.value)
            }
            previous = scalar.value
        }
        atoms = words.compactMap { Atom($0) }
    }

    var isEmpty: Bool { atoms.isEmpty }
}

/// An atom as the search loop reads it: plain values and a borrowed needle, so scoring one haystack retains nothing.
struct AtomView {
    let kind: AtomKind
    let negated: Bool
    let normalize: Bool
    let needle: Needle
}

extension Pattern {
    /// Runs `body` with every atom borrowed as an `AtomView`, valid only inside `body`.
    func withView<Result>(_ body: (UnsafeBufferPointer<AtomView>) -> Result) -> Result {
        let joined = atoms.flatMap(\.needle)
        return joined.withUnsafeBufferPointer { all in
            var views: [AtomView] = []
            var start = 0
            for atom in atoms {
                let text = Buffer(rebasing: all[start..<(start + atom.needle.count)])
                start += atom.needle.count
                let needle = Needle(text: text, ascii: atom.ascii, ignoreCase: atom.ignoreCase)
                views.append(
                    AtomView(kind: atom.kind, negated: atom.negated, normalize: atom.normalize, needle: needle))
            }
            return views.withUnsafeBufferPointer(body)
        }
    }
}
