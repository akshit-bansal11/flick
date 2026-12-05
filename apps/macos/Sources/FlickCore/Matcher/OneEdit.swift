import Foundation

/// Typo-tolerant keyword matching, a port of `one_edit` and `keyword_score` in
/// `crates/launcher-core/src/matcher.rs`. `vectors/rank.txt` pins the cases both sides must agree on.
public enum KeywordMatch {
    /// True when `a` and `b` are within one Damerau-Levenshtein edit (insert, delete, substitute or adjacent swap),
    /// case-insensitively. Equal strings count as within one edit.
    public static func oneEdit(_ a: String, _ b: String) -> Bool {
        var left = lowered(a)
        var right = lowered(b)
        if abs(left.count - right.count) > 1 {
            return false
        }
        var prefix = 0
        while prefix < min(left.count, right.count), left[prefix] == right[prefix] {
            prefix += 1
        }
        left.removeFirst(prefix)
        right.removeFirst(prefix)
        var suffix = 0
        while suffix < min(left.count, right.count), left[left.count - 1 - suffix] == right[right.count - 1 - suffix] {
            suffix += 1
        }
        left.removeLast(suffix)
        right.removeLast(suffix)
        switch (left.count, right.count) {
        case (0, 0), (1, 0), (0, 1), (1, 1): return true
        case (2, 2): return left[0] == right[1] && left[1] == right[0]
        default: return false
        }
    }

    /// Scores a query against one keyword (alias): exact 1.0, prefix 0.95, a later word's prefix 0.6, then fuzzy
    /// tiers (subsequence 0.45, one edit 0.4) that need a query of at least 3 characters. A multi-word query must
    /// match the keyword's words one by one; the worst word sets the score.
    public static func score(_ query: String, _ keyword: String) -> Float? {
        let q = query.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let k = keyword.lowercased()
        if q.isEmpty {
            return nil
        }
        if q == k {
            return 1.0
        }
        if k.hasPrefix(q) {
            return 0.95
        }
        let words = k.split(separator: " ", omittingEmptySubsequences: false).map(String.init)
        if words.dropFirst().contains(where: { $0.hasPrefix(q) }) {
            return 0.6
        }
        if q.unicodeScalars.count < 3 {
            return nil
        }
        let queryWords = q.split(whereSeparator: \.isWhitespace).map(String.init)
        guard let first = queryWords.first else { return nil }
        if queryWords.count == 1 {
            // Single word: also try the keyword with its spaces removed ("shtdwn" in "shut down").
            if isSubsequence(first, of: k.filter { $0 != " " }) {
                return 0.45
            }
            return words.compactMap { wordTier(first, $0) }.max()
        }
        var worst: Float = 1.0
        for word in queryWords {
            guard let best = words.compactMap({ wordTier(word, $0) }).max() else { return nil }
            worst = min(worst, best)
        }
        return worst
    }

    private static func lowered(_ text: String) -> [Unicode.Scalar] {
        text.unicodeScalars.flatMap { Array($0.properties.lowercaseMapping.unicodeScalars) }
    }

    private static func isSubsequence(_ query: String, of haystack: String) -> Bool {
        var wanted = query.unicodeScalars.makeIterator()
        var next = wanted.next()
        for scalar in haystack.unicodeScalars where next == scalar {
            next = wanted.next()
        }
        return next == nil
    }

    /// Fuzzy tier of one query word against one keyword word: prefix or subsequence 0.45, one edit 0.4.
    private static func wordTier(_ query: String, _ word: String) -> Float? {
        if word.hasPrefix(query) {
            return 0.45
        }
        if query.unicodeScalars.count < 3 {
            return nil
        }
        if isSubsequence(query, of: word) {
            return 0.45
        }
        return oneEdit(query, word) ? 0.4 : nil
    }
}
