import Foundation

/// Typo-tolerant keyword matching, a port of `one_edit` and `keyword_score` in
/// `crates/launcher-core/src/matcher.rs`. `vectors/rank.txt` pins the cases both sides must agree on.
///
/// Text is compared as lower-cased Unicode scalars, as the Rust compares lower-cased `char`s. A list scored on every
/// keystroke prepares its keywords once (`Prepared`) and the typed text once per query (`Typed`); the `String`
/// entry points prepare both on each call.
public enum KeywordMatch {
    /// A keyword lower-cased and split once, for scoring against many queries.
    public struct Prepared: Sendable {
        /// Lower-cased scalars.
        let scalars: [Unicode.Scalar]
        /// Words split on single spaces, empty ones kept, as ranges into `scalars`.
        let words: [Range<Int>]
        /// Scalars that are not spaces.
        let nonSpace: Int
        /// Length of the longest word.
        let longestWord: Int

        /// Prepares `keyword`.
        public init(_ keyword: String) {
            scalars = KeywordMatch.lowered(keyword)
            var words: [Range<Int>] = []
            var start = 0
            for (at, scalar) in scalars.enumerated() where scalar == " " {
                words.append(start..<at)
                start = at + 1
            }
            words.append(start..<scalars.count)
            self.words = words
            nonSpace = scalars.count - (words.count - 1)
            longestWord = words.map(\.count).max() ?? 0
        }
    }

    /// Typed text trimmed, lower-cased and split into words once per query.
    public struct Typed: Sendable {
        /// Lower-cased scalars of the trimmed text.
        let scalars: [Unicode.Scalar]
        /// Whitespace-separated words, empty ones dropped, as ranges into `scalars`.
        let words: [Range<Int>]

        /// Prepares `query`.
        public init(_ query: String) {
            scalars = KeywordMatch.lowered(query.trimmingCharacters(in: .whitespacesAndNewlines))
            var words: [Range<Int>] = []
            var start: Int?
            for (at, scalar) in scalars.enumerated() {
                if scalar.properties.isWhitespace {
                    if let begin = start {
                        words.append(begin..<at)
                        start = nil
                    }
                } else if start == nil {
                    start = at
                }
            }
            if let begin = start {
                words.append(begin..<scalars.count)
            }
            self.words = words
        }
    }

    /// True when `a` and `b` are within one Damerau-Levenshtein edit (insert, delete, substitute or adjacent swap),
    /// case-insensitively. Equal strings count as within one edit.
    public static func oneEdit(_ a: String, _ b: String) -> Bool {
        oneEdit(lowered(a)[...], lowered(b)[...])
    }

    /// Scores a query against one keyword (alias): exact 1.0, prefix 0.95, a later word's prefix 0.6, then fuzzy
    /// tiers (subsequence 0.45, one edit 0.4) that need a query of at least 3 characters. A multi-word query must
    /// match the keyword's words one by one; the worst word sets the score.
    public static func score(_ query: String, _ keyword: String) -> Float? {
        score(Typed(query), Prepared(keyword))
    }

    /// `score(_:_:)` on text and a keyword prepared beforehand; allocates nothing.
    public static func score(_ typed: Typed, _ keyword: Prepared) -> Float? {
        let query = typed.scalars[...]
        let key = keyword.scalars
        if query.isEmpty {
            return nil
        }
        if query.count <= key.count, key.starts(with: query) {
            return query.count == key.count ? 1.0 : 0.95
        }
        for word in keyword.words.dropFirst() where key[word].starts(with: query) {
            return 0.6
        }
        if query.count < 3 {
            return nil
        }
        guard let first = typed.words.first else { return nil }
        if typed.words.count == 1 {
            let single = typed.scalars[first]
            // Every remaining tier needs the keyword (spaces removed) or one of its words to be about as long.
            if single.count > keyword.nonSpace, single.count - 1 > keyword.longestWord {
                return nil
            }
            // Single word: also try the keyword with its spaces removed ("shtdwn" in "shut down"). The word holds no
            // space, so the keyword as it is gives the same answer.
            if isSubsequence(single, of: key[...]) {
                return 0.45
            }
            return bestTier(single, keyword)
        }
        var worst: Float = 1.0
        for word in typed.words {
            guard let best = bestTier(typed.scalars[word], keyword) else { return nil }
            worst = min(worst, best)
        }
        return worst
    }

    static func lowered(_ text: String) -> [Unicode.Scalar] {
        var out: [Unicode.Scalar] = []
        out.reserveCapacity(text.unicodeScalars.count)
        for scalar in text.unicodeScalars {
            if scalar.isASCII {
                let value = scalar.value
                out.append(value >= 65 && value <= 90 ? Unicode.Scalar(UInt8(value + 32)) : scalar)
            } else {
                out.append(contentsOf: scalar.properties.lowercaseMapping.unicodeScalars)
            }
        }
        return out
    }

    private static func oneEdit(_ a: ArraySlice<Unicode.Scalar>, _ b: ArraySlice<Unicode.Scalar>) -> Bool {
        if abs(a.count - b.count) > 1 {
            return false
        }
        var (left, right) = (a.startIndex, b.startIndex)
        while left < a.endIndex, right < b.endIndex, a[left] == b[right] {
            left += 1
            right += 1
        }
        var (leftEnd, rightEnd) = (a.endIndex, b.endIndex)
        while leftEnd > left, rightEnd > right, a[leftEnd - 1] == b[rightEnd - 1] {
            leftEnd -= 1
            rightEnd -= 1
        }
        switch (leftEnd - left, rightEnd - right) {
        case (0, 0), (1, 0), (0, 1), (1, 1): return true
        case (2, 2): return a[left] == b[right + 1] && a[left + 1] == b[right]
        default: return false
        }
    }

    /// True when `query` appears in order in `haystack`. For a query without spaces the answer is the same on the
    /// haystack with its spaces removed.
    private static func isSubsequence(
        _ query: ArraySlice<Unicode.Scalar>, of haystack: ArraySlice<Unicode.Scalar>
    ) -> Bool {
        if query.count > haystack.count {
            return false
        }
        var wanted = query.startIndex
        for scalar in haystack where wanted < query.endIndex && scalar == query[wanted] {
            wanted += 1
        }
        return wanted == query.endIndex
    }

    /// Best fuzzy tier of one query word over the keyword's words.
    private static func bestTier(_ query: ArraySlice<Unicode.Scalar>, _ keyword: Prepared) -> Float? {
        var best: Float?
        for word in keyword.words {
            if let tier = wordTier(query, keyword.scalars[word]), tier > (best ?? 0) {
                best = tier
            }
        }
        return best
    }

    /// Fuzzy tier of one query word against one keyword word: prefix or subsequence 0.45, one edit 0.4.
    private static func wordTier(_ query: ArraySlice<Unicode.Scalar>, _ word: ArraySlice<Unicode.Scalar>) -> Float? {
        if query.count <= word.count, word.starts(with: query) {
            return 0.45
        }
        if query.count < 3 || query.count > word.count + 1 {
            return nil
        }
        if isSubsequence(query, of: word) {
            return 0.45
        }
        return oneEdit(query, word) ? 0.4 : nil
    }
}
