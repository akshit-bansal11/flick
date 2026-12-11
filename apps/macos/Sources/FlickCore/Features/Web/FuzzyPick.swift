import Foundation

/// Picks the keyword a typed word means (`fuzzy_pick` of `crates/features/src/search.rs`): the word itself when it
/// is one, else the single keyword it is a fuzzy (subsequence or one-edit) match for. Prefixes are not accepted, so
/// correct or half-typed input never changes. Words under 4 characters match nothing; a tie matches nothing.
public enum FuzzyPick {
    /// The keyword `word` means, or `nil`.
    public static func pick(_ word: String, _ keywords: [String]) -> String? {
        if word.count < 4 {
            return nil
        }
        var best: (score: Float, keyword: String)?
        var tie = false
        for keyword in keywords {
            guard let score = KeywordMatch.score(word, keyword), score >= 1.0 || score < 0.5 else { continue }
            if let current = best {
                if score < current.score {
                    continue
                }
                if score == current.score {
                    tie = true
                    continue
                }
            }
            best = (score, keyword)
            tie = false
        }
        return tie ? nil : best?.keyword
    }
}
