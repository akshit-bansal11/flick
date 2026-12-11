import Foundation

/// nucleo-matcher 0.3.1's constants (`score.rs`, `config.rs`, `matrix.rs`) under `Config::DEFAULT` with
/// `prefer_prefix` on: the configuration `FuzzyMatcher::new` in `crates/launcher-core/src/matcher.rs` uses.
enum Nucleo {
    static let scoreMatch = 16
    static let gapStart = 3
    static let gapExtension = 1
    static let boundary = scoreMatch / 2
    /// `Config::DEFAULT.bonus_boundary_white`: after whitespace or at the start.
    static let boundaryWhite = boundary + 2
    /// `Config::DEFAULT.bonus_boundary_delimiter`: after `/ , : ; |`.
    static let boundaryDelimiter = boundary + 1
    static let camel123 = boundary - gapStart
    static let nonWord = boundary
    static let consecutive = gapStart + gapExtension
    static let firstCharMultiplier = 2
    static let maxPrefixBonus = boundary
    static let prefixBonusScale = 2
    /// Past these bounds nucleo skips the optimal matcher for the greedy one (`MatrixSlab::alloc`).
    static let maxMatrixSize = 100 * 1024
    static let maxNeedleLength = 2048
    static let maxHaystackLength = 65_535
    /// `size_of::<MatcherData>()`: the slab every matrix layout must fit in.
    static let slabSize = 2048 * 4 + 2048 + 2048 * 2 + 2048 * 8 + maxMatrixSize

    /// `Config::bonus_for`: the bonus for matching a character of class `current` after one of class `previous`.
    static func bonus(_ previous: UInt8, _ current: UInt8) -> Int {
        if current > CharClass.delimiter {
            switch previous {
            case CharClass.whitespace: return boundaryWhite
            case CharClass.delimiter: return boundaryDelimiter
            case CharClass.nonWord: return boundary
            default: break
            }
        }
        if previous == CharClass.lower && current == CharClass.upper {
            return camel123
        }
        if previous != CharClass.number && current == CharClass.number {
            return camel123
        }
        if current == CharClass.whitespace {
            return boundaryWhite
        }
        return current == CharClass.nonWord ? nonWord : 0
    }

    /// True when nucleo would build the score matrix for `length` haystack and `count` needle characters: within
    /// its bounds and its `MatrixLayout` (haystack, bonuses, row offsets, score row, cells) fits the slab.
    static func matrixFits(_ length: Int, _ count: Int, ascii: Bool) -> Bool {
        if length * count > maxMatrixSize || length > maxHaystackLength || count > maxNeedleLength {
            return false
        }
        let width = length + 1 - count
        var bytes = length * (ascii ? 1 : 4) + length
        bytes = (bytes + 1) / 2 * 2 + count * 2
        bytes = (bytes + 7) / 8 * 8 + width * 8
        return bytes + width * count <= slabSize
    }
}

typealias Buffer = UnsafeBufferPointer<UInt32>
typealias Cells = UnsafeMutableBufferPointer<Int>

/// A haystack as one atom sees it.
struct Hay {
    /// The scalars as the atom compares them (folded by case and diacritics as it asks).
    let text: Buffer
    /// The scalars as typed.
    let raw: Buffer
    let classes: UnsafeBufferPointer<UInt8>
    let bonus: UnsafeBufferPointer<UInt8>
    let ascii: Bool
}

/// An atom's needle.
struct Needle {
    let text: Buffer
    let ascii: Bool
    let ignoreCase: Bool
}

/// The matching algorithms of nucleo-matcher 0.3.1, ported line by line: `fuzzy_matcher_impl`,
/// `substring_match_impl` and the exact, prefix and postfix matchers of `lib.rs`; `prefilter.rs`; `exact.rs`;
/// `calculate_score` of `score.rs`; the optimal matcher of `fuzzy_optimal.rs` with the bounds of `matrix.rs`; and
/// the greedy fallback of `fuzzy_greedy.rs`. nucleo's quirks are kept on purpose, so the scores match the Windows app.
extension FuzzyMatcher {
    func scoreAtom(_ kind: AtomKind, _ hay: Hay, _ needle: Needle) -> Int? {
        switch kind {
        case .fuzzy: return fuzzy(hay, needle)
        case .substring: return substring(hay, needle)
        case .exact: return exact(hay, needle)
        case .prefix: return prefix(hay, needle)
        case .postfix: return postfix(hay, needle)
        }
    }

    private func fuzzy(_ hay: Hay, _ needle: Needle) -> Int? {
        let count = needle.text.count
        let length = hay.text.count
        if count > length {
            return nil
        }
        if count == length {
            return FuzzyMatcher.exactRange(hay, needle, 0, length)
        }
        if hay.ascii {
            if !needle.ascii {
                return nil
            }
            if count == 1 {
                return FuzzyMatcher.singleAscii(hay, needle.text[0])
            }
            guard let span = FuzzyMatcher.prefilterAscii(hay.text, needle.text) else { return nil }
            if count == span.end - span.start {
                return FuzzyMatcher.calculateScore(hay, needle.text, span.start, span.greedyEnd)
            }
            return optimal(hay, needle.text, span.start, span.greedyEnd, span.end)
        }
        guard let start = FuzzyMatcher.firstStart(hay.text, needle.text) else { return nil }
        if count == 1 {
            return FuzzyMatcher.singleUnicode(hay, needle.text[0], start)
        }
        guard let end = FuzzyMatcher.lastEnd(hay.text, needle.text, start) else { return nil }
        if count == end - start {
            return FuzzyMatcher.exactRange(hay, needle, start, end)
        }
        return optimal(hay, needle.text, start, start + 1, end)
    }

    private func substring(_ hay: Hay, _ needle: Needle) -> Int? {
        let count = needle.text.count
        let length = hay.text.count
        if count > length {
            return nil
        }
        if count == length {
            return FuzzyMatcher.exactRange(hay, needle, 0, length)
        }
        if hay.ascii {
            if !needle.ascii {
                return nil
            }
            if count == 1 {
                return FuzzyMatcher.singleAscii(hay, needle.text[0])
            }
            return FuzzyMatcher.substringAscii(hay, needle)
        }
        guard let start = FuzzyMatcher.firstStart(hay.text, needle.text) else { return nil }
        if count == 1 {
            return FuzzyMatcher.singleUnicode(hay, needle.text[0], start)
        }
        if FuzzyMatcher.lastEnd(hay.text, needle.text, start) == nil {
            return nil
        }
        return FuzzyMatcher.substringUnicode(hay, needle.text, start)
    }

    private func exact(_ hay: Hay, _ needle: Needle) -> Int? {
        let length = hay.raw.count
        let lead = Scalars.isWhitespace(needle.text[0]) ? 0 : FuzzyMatcher.leadingWhitespace(hay)
        let trail = Scalars.isWhitespace(needle.text[needle.text.count - 1]) ? 0 : FuzzyMatcher.trailingWhitespace(hay)
        if trail == length {
            return nil
        }
        return FuzzyMatcher.exactRange(hay, needle, lead, length - trail)
    }

    private func prefix(_ hay: Hay, _ needle: Needle) -> Int? {
        let count = needle.text.count
        let lead = Scalars.isWhitespace(needle.text[0]) ? 0 : FuzzyMatcher.leadingWhitespace(hay)
        if hay.raw.count - lead < count {
            return nil
        }
        return FuzzyMatcher.exactRange(hay, needle, lead, lead + count)
    }

    private func postfix(_ hay: Hay, _ needle: Needle) -> Int? {
        let count = needle.text.count
        let length = hay.raw.count
        let trail = Scalars.isWhitespace(needle.text[count - 1]) ? 0 : FuzzyMatcher.trailingWhitespace(hay)
        if length - trail < count {
            return nil
        }
        return FuzzyMatcher.exactRange(hay, needle, length - count - trail, length - trail)
    }

    // MARK: whitespace and comparison

    private static func isSpace(_ value: UInt32, ascii: Bool) -> Bool {
        ascii ? Scalars.isAsciiWhitespace(value) : Scalars.isWhitespace(value)
    }

    /// `leading_white_space`: 0 when the haystack is all whitespace.
    private static func leadingWhitespace(_ hay: Hay) -> Int {
        var count = 0
        while count < hay.raw.count && isSpace(hay.raw[count], ascii: hay.ascii) {
            count += 1
        }
        return count == hay.raw.count ? 0 : count
    }

    /// `trailing_white_space`: 0 when the haystack is all whitespace.
    private static func trailingWhitespace(_ hay: Hay) -> Int {
        var count = 0
        while count < hay.raw.count && isSpace(hay.raw[hay.raw.count - 1 - count], ascii: hay.ascii) {
            count += 1
        }
        return count == hay.raw.count ? 0 : count
    }

    /// True when `hay[at...]` holds `needle[from...]`.
    private static func same(_ hay: Buffer, _ at: Int, _ needle: Buffer, from: Int) -> Bool {
        if at + needle.count - from > hay.count {
            return false
        }
        var index = from
        while index < needle.count {
            if hay[at + index - from] != needle[index] {
                return false
            }
            index += 1
        }
        return true
    }

    /// `exact_match_impl`: the needle exactly at `start..<end`.
    private static func exactRange(_ hay: Hay, _ needle: Needle, _ start: Int, _ end: Int) -> Int? {
        let count = needle.text.count
        if count != end - start {
            return nil
        }
        if hay.ascii {
            if !needle.ascii {
                return nil
            }
            if needle.ignoreCase {
                var index = 0
                while index < count {
                    if hay.text[start + index] != Scalars.lower(needle.text[index]) {
                        return nil
                    }
                    index += 1
                }
            } else if hay.raw.count != count || !same(hay.raw, 0, needle.text, from: 0) {
                // nucleo compares the whole haystack here, not the range: a case-sensitive `^Word` only matches a
                // haystack that is exactly the word.
                return nil
            }
        } else if !same(hay.text, start, needle.text, from: 0) {
            return nil
        }
        return calculateScore(hay, needle.text, start, end)
    }

    // MARK: prefilters

    struct Span {
        let start: Int
        let greedyEnd: Int
        let end: Int
    }

    /// `prefilter_ascii`: the first place the needle can start, the end of the greedy match, and the end extended
    /// to the last occurrence of the needle's last character.
    private static func prefilterAscii(_ text: Buffer, _ needle: Buffer) -> Span? {
        guard let start = firstStart(text, needle) else { return nil }
        var greedyEnd = start + 1
        var index = 1
        while index < needle.count {
            while greedyEnd < text.count && text[greedyEnd] != needle[index] {
                greedyEnd += 1
            }
            if greedyEnd == text.count {
                return nil
            }
            greedyEnd += 1
            index += 1
        }
        var end = text.count
        while end > greedyEnd && text[end - 1] != needle[needle.count - 1] {
            end -= 1
        }
        return Span(start: start, greedyEnd: greedyEnd, end: end)
    }

    /// The first place `needle[0]` occurs early enough for the rest of the needle to fit.
    private static func firstStart(_ text: Buffer, _ needle: Buffer) -> Int? {
        let first = needle[0]
        var start = 0
        while start <= text.count - needle.count {
            if text[start] == first {
                return start
            }
            start += 1
        }
        return nil
    }

    /// `prefilter_non_ascii`: one past the last occurrence of the needle's last character after `start`, or nil
    /// when there is none or the needle cannot fit.
    private static func lastEnd(_ text: Buffer, _ needle: Buffer, _ start: Int) -> Int? {
        let last = needle[needle.count - 1]
        var end = text.count
        while end > start + 1 && text[end - 1] != last {
            end -= 1
        }
        if end == start + 1 || end - start < needle.count {
            return nil
        }
        return end
    }

    // MARK: single characters and substrings (exact.rs)

    /// `substring_match_1_ascii`: the best-placed occurrence of one character. No prefix bonus, as in nucleo.
    private static func singleAscii(_ hay: Hay, _ value: UInt32) -> Int? {
        let white = Nucleo.boundaryWhite
        var best = 0
        var index = 0
        while index < hay.text.count {
            if hay.text[index] == value {
                let bonus = Int(hay.bonus[index])
                let score = bonus * Nucleo.firstCharMultiplier + Nucleo.scoreMatch
                if score > best {
                    best = score
                    if bonus >= white {
                        break
                    }
                }
            }
            index += 1
        }
        return best == 0 ? nil : best
    }

    /// `substring_match_1_non_ascii`. nucleo's previous class only moves on a match there, so the bonus is
    /// recomputed rather than read from the index.
    private static func singleUnicode(_ hay: Hay, _ value: UInt32, _ start: Int) -> Int {
        var previous = start > 0 ? hay.classes[start - 1] : CharClass.whitespace
        var best = 0
        var index = start
        while index < hay.text.count {
            if hay.text[index] == value {
                let current = hay.classes[index]
                let bonus = Nucleo.bonus(previous, current)
                previous = current
                let score = bonus * Nucleo.firstCharMultiplier + Nucleo.scoreMatch
                if score > best {
                    best = score
                    if bonus >= Nucleo.boundaryWhite {
                        break
                    }
                }
            }
            index += 1
        }
        return best
    }

    /// `substring_match_ascii`: the best-placed occurrence of the whole needle side by side, then scored in full.
    private static func substringAscii(_ hay: Hay, _ needle: Needle) -> Int? {
        let count = needle.text.count
        let length = hay.text.count
        var best = 0
        var bestStart = 0
        var letter: Int?
        if needle.ignoreCase {
            letter = needle.text.firstIndex { $0 >= 0x61 && $0 <= 0x7A }
        }
        if let letter {
            // nucleo finds candidates by the first character when the first lowercase letter is at 0 or 1, and
            // otherwise by a case-sensitive search for the whole needle that stops `count - letter` short of the end.
            let limit = letter <= 1 ? length - count + 1 : length - 2 * count + letter + 1
            var start = 0
            while start < limit {
                let found = letter <= 1 ? hay.text[start] == needle.text[0] : same(hay.raw, start, needle.text, from: 0)
                if found {
                    let bonus = Int(hay.bonus[start])
                    let score = bonus * Nucleo.firstCharMultiplier + Nucleo.scoreMatch
                    if score > best && same(hay.text, start + 1, needle.text, from: 1) {
                        best = score
                        bestStart = start
                        if bonus >= Nucleo.boundaryWhite {
                            break
                        }
                    }
                }
                start += 1
            }
            return best == 0 ? nil : calculateScore(hay, needle.text, bestStart, bestStart + count)
        }
        var start = 0
        while start + count <= length {
            if same(hay.raw, start, needle.text, from: 0) {
                let bonus = Int(hay.bonus[start])
                let score = bonus * Nucleo.firstCharMultiplier + Nucleo.scoreMatch
                if score > best {
                    best = score
                    bestStart = start
                    if bonus >= Nucleo.boundaryWhite {
                        break
                    }
                }
            }
            start += 1
        }
        return best == 0 ? nil : calculateScore(hay, needle.text, bestStart, bestStart + count)
    }

    /// `substring_match_non_ascii`, with nucleo's quirks: the previous class only moves on a first-character
    /// match, and the last possible start is never tried.
    private static func substringUnicode(_ hay: Hay, _ needle: Buffer, _ start: Int) -> Int? {
        var previous = start > 0 ? hay.classes[start - 1] : CharClass.whitespace
        let end = hay.text.count - needle.count
        var best = 0
        var bestStart = 0
        var index = start
        while index < end {
            if hay.text[index] == needle[0] {
                let current = hay.classes[index]
                let bonus = Nucleo.bonus(previous, current)
                previous = current
                let score = bonus * Nucleo.firstCharMultiplier + Nucleo.scoreMatch
                if score > best && same(hay.text, index + 1, needle, from: 1) {
                    best = score
                    bestStart = index
                    if bonus >= Nucleo.boundaryWhite {
                        break
                    }
                }
            }
            index += 1
        }
        return best == 0 ? nil : calculateScore(hay, needle, bestStart, bestStart + needle.count)
    }

    // MARK: scoring

    /// `calculate_score`: the score of the needle matched greedily from `start` (a needle character) to `end`.
    static func calculateScore(_ hay: Hay, _ needle: Buffer, _ start: Int, _ end: Int) -> Int {
        let match = Nucleo.scoreMatch
        let boundary = Nucleo.boundary
        let consecutiveBonus = Nucleo.consecutive
        var firstBonus = Int(hay.bonus[start])
        var score = match + firstBonus * Nucleo.firstCharMultiplier
        var next = needle.count > 1 ? 1 : 0
        var wanted = needle[next]
        var inGap = false
        var consecutive = 1
        var index = start + 1
        while index < end {
            if hay.text[index] == wanted {
                var bonus = Int(hay.bonus[index])
                if consecutive != 0 {
                    if bonus >= boundary && bonus > firstBonus {
                        firstBonus = bonus
                    }
                    bonus = max(bonus, firstBonus, consecutiveBonus)
                } else {
                    firstBonus = bonus
                }
                score += match + bonus
                inGap = false
                consecutive += 1
                if next + 1 < needle.count {
                    next += 1
                    wanted = needle[next]
                }
            } else {
                score = max(score - (inGap ? Nucleo.gapExtension : Nucleo.gapStart), 0)
                inGap = true
                consecutive = 0
            }
            index += 1
        }
        if start == 0 {
            return score + Nucleo.maxPrefixBonus
        }
        let penalty = Nucleo.gapStart + Nucleo.gapStart * (start - 1)
        return score + max(Nucleo.maxPrefixBonus - penalty / Nucleo.prefixBonusScale, 0)
    }

    /// `fuzzy_match_greedy_`: used when the matrix would be too large. Matches forward, then tightens the start by
    /// matching backward from the end, then scores.
    private static func greedy(_ hay: Hay, _ needle: Buffer, _ start: Int, _ greedyEnd: Int) -> Int? {
        var start = start
        var end = greedyEnd
        if !hay.ascii {
            var next = 1
            var index = greedyEnd
            var found = false
            while index < hay.text.count {
                if hay.text[index] == needle[next] {
                    if next == needle.count - 1 {
                        end = index + 1
                        found = true
                        break
                    }
                    next += 1
                }
                index += 1
            }
            if !found {
                return nil
            }
        }
        var next = needle.count - 1
        var index = end - 1
        while index >= start {
            if hay.text[index] == needle[next] {
                if next == 0 {
                    start = index
                    break
                }
                next -= 1
            }
            index -= 1
        }
        return calculateScore(hay, needle, start, end)
    }

    /// `fuzzy_match_optimal`: the best alignment of the needle in `start..<end` by dynamic programming, one row per
    /// needle character, in the scratch buffer (no allocation once it has grown).
    private func optimal(_ hay: Hay, _ needle: Buffer, _ start: Int, _ greedyEnd: Int, _ end: Int) -> Int? {
        let length = end - start
        let count = needle.count
        if !Nucleo.matrixFits(length, count, ascii: hay.ascii) {
            return FuzzyMatcher.greedy(hay, needle, start, greedyEnd)
        }
        let needed = (length + 1 - count) * 2 + count
        if scratch.count < needed {
            scratch = [Int](repeating: 0, count: max(needed, scratch.count * 2))
        }
        return scratch.withUnsafeMutableBufferPointer { cells in
            FuzzyMatcher.populate(hay, needle, start, length, cells)
        }
    }

    /// `next_m_cell`: the score and consecutive bonus of matching the next needle character here, given the best
    /// score with a gap (`gap`), the bonus here, and the cell of the previous character one column back.
    private static func nextCell(_ gap: Int, _ bonus: Int, _ score: Int, _ run: Int) -> (Int, Int) {
        if score == 0 {
            return (gap + bonus + Nucleo.scoreMatch, bonus)
        }
        var chunk = max(run, Nucleo.consecutive)
        if bonus >= Nucleo.boundary && bonus > chunk {
            chunk = bonus
        }
        let viaMatch = score + max(chunk, bonus)
        let viaGap = gap + bonus
        if viaMatch > viaGap {
            return (viaMatch + Nucleo.scoreMatch, chunk)
        }
        return (viaGap + Nucleo.scoreMatch, bonus)
    }

    /// The matrix of `fuzzy_optimal.rs` (`setup`, `score_row`, `populate_matrix`), kept to one row as nucleo does.
    /// `cells` holds the row's scores (`width`), their consecutive bonuses (`width`) and the row offsets (`count`).
    /// Row `k` stores column `c` at `c - k`. A score of 0 is nucleo's `UNMATCHED`.
    private static func populate(_ hay: Hay, _ needle: Buffer, _ start: Int, _ length: Int, _ cells: Cells) -> Int? {
        let text = hay.text
        let bonus = hay.bonus
        let count = needle.count
        let width = length + 1 - count
        let offsets = width * 2
        let gapStart = Nucleo.gapStart
        let gapExtension = Nucleo.gapExtension
        // setup: the leftmost column each needle character can take; none for the last means no match.
        var row = 0
        var column = 0
        while column < length {
            if text[start + column] == needle[row] {
                cells[offsets + row] = column
                if row == count - 1 {
                    break
                }
                row += 1
            }
            column += 1
        }
        if column == length {
            return nil
        }
        // The first row: nucleo's prefix bonus falls by one per column from the start of the range.
        let prefixMax = Nucleo.maxPrefixBonus * Nucleo.prefixBonusScale
        var prefix = start == 0 ? prefixMax : max(prefixMax - gapStart - (start - 1) * gapExtension, 0)
        let first = needle[0]
        let second = needle[1]
        var previousGap = 0
        var previousMatch = 0
        var next = cells[offsets + 1] - 1
        column = 0
        while column < next {
            let gap = max(previousMatch - gapStart, previousGap - gapExtension, 0)
            previousMatch = 0
            if text[start + column] == first {
                previousMatch = Int(bonus[start + column]) * 2 + Nucleo.scoreMatch + prefix / 2
            }
            prefix = max(prefix - gapExtension, 0)
            previousGap = gap
            column += 1
        }
        var stop = next + min(length - next - 1, width - next)
        while column < stop {
            let gap = max(previousMatch - gapStart, previousGap - gapExtension, 0)
            var matchScore = 0
            var matchBonus = 0
            if text[start + column] == first {
                matchBonus = Int(bonus[start + column])
                matchScore = matchBonus * 2 + Nucleo.scoreMatch + prefix / 2
            }
            prefix = max(prefix - gapExtension, 0)
            if text[start + column + 1] == second {
                let here = Int(bonus[start + column + 1])
                (cells[column], cells[width + column]) = nextCell(gap, here, matchScore, matchBonus)
            } else {
                cells[column] = 0
                cells[width + column] = 0
            }
            previousGap = gap
            previousMatch = matchScore
            column += 1
        }
        // The other rows, each read and rewritten in place: row k at column c becomes row k + 1 at column c + 1.
        var k = 1
        while k < count - 1 {
            let wanted = needle[k + 1]
            previousGap = 0
            previousMatch = 0
            next = cells[offsets + k + 1] - 1
            column = cells[offsets + k]
            while column < next {
                let gap = max(previousMatch - gapStart, previousGap - gapExtension, 0)
                previousMatch = cells[column - k]
                previousGap = gap
                column += 1
            }
            stop = next + min(length - next - 1, width - (next - k))
            while column < stop {
                let gap = max(previousMatch - gapStart, previousGap - gapExtension, 0)
                let matchScore = cells[column - k]
                let matchBonus = cells[width + column - k]
                if text[start + column + 1] == wanted {
                    let here = Int(bonus[start + column + 1])
                    (cells[column - k], cells[width + column - k]) = nextCell(gap, here, matchScore, matchBonus)
                } else {
                    cells[column - k] = 0
                    cells[width + column - k] = 0
                }
                previousGap = gap
                previousMatch = matchScore
                column += 1
            }
            k += 1
        }
        var best = 0
        column = cells[offsets + count - 1] - (count - 1)
        while column < width {
            best = max(best, cells[column])
            column += 1
        }
        return best
    }
}
