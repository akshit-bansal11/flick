import Foundation

/// Fuzzy matcher for app, command and file names. Haystacks are converted once into a `MatchIndex`; each
/// keystroke parses the pattern once and keeps the best `k` hits in a small heap.
///
/// nucleo, the matcher of the Windows app, has no Swift port, so this one is written to the same rules: a
/// query is whitespace-separated words that must all match; a word matches when its characters appear in order
/// (smart case: case matters only when the word has an uppercase letter; diacritics are ignored unless the word
/// has one); `^` anchors at the start, `$` at the end, `'` asks for the characters side by side, `!` excludes.
/// Scores favour a match at a word boundary, characters side by side, and a match near the start. The numbers are
/// not nucleo's, so `vectors/rank.txt` pins order constraints, not scores. Not thread-safe: keep one per thread.
public final class FuzzyMatcher {
    private static let match = 16
    private static let gapStart = 3
    private static let gapExtension = 1
    private static let boundary = 8
    private static let boundaryWhite = 10
    private static let boundaryDelimiter = 9
    private static let camel = 5
    private static let consecutive = 4
    private static let firstMultiplier = 2
    private static let noScore = Int32.min / 2

    private var previousScore: [Int32] = []
    private var currentScore: [Int32] = []
    private var previousRun: [Int32] = []
    private var currentRun: [Int32] = []
    private var bonuses: [Int32] = []

    /// A matcher for app and command names, where a match at the start is preferred.
    public init() {}

    /// The score of `query` matched against itself: the ceiling a hit can reach, so callers can put scores on one
    /// absolute scale. 0 for an empty query.
    public func perfectScore(_ query: String) -> UInt32 {
        let pattern = Pattern(query)
        if pattern.isEmpty {
            return 0
        }
        let index = MatchIndex([query])
        return score(pattern, index.entries[0]) ?? 0
    }

    /// The best `k` hits for `query`, best first (ties: lower index first). An empty query returns nothing; callers
    /// show the most used instead.
    public func topK(_ query: String, _ index: MatchIndex, k: Int) -> [Scored] {
        let pattern = Pattern(query)
        if pattern.isEmpty || k <= 0 {
            return []
        }
        var heap = WorstFirstHeap()
        for (offset, entry) in index.entries.enumerated() {
            guard let value = score(pattern, entry) else { continue }
            heap.push(Scored(index: offset, score: value))
            if heap.count > k {
                heap.popWorst()
            }
        }
        return heap.sortedBestFirst()
    }

    // MARK: scoring

    private func score(_ pattern: Pattern, _ entry: MatchIndex.Entry) -> UInt32? {
        var total = 0
        for atom in pattern.atoms {
            let hay = scalars(of: entry, for: atom)
            if atom.negated {
                if FuzzyMatcher.firstOccurrence(of: atom, in: hay) != nil {
                    return nil
                }
                continue
            }
            guard let value = score(atom, hay, entry.classes) else { return nil }
            total += value
        }
        return UInt32(max(total, 0))
    }

    /// The haystack as this atom compares it: lowercased and without diacritics for the usual lowercase word.
    private func scalars(of entry: MatchIndex.Entry, for atom: Atom) -> [UInt32] {
        if !atom.caseSensitive && !atom.keepsDiacritics {
            return entry.folded
        }
        if atom.caseSensitive && atom.keepsDiacritics {
            return entry.original
        }
        if atom.caseSensitive {
            return entry.original.map(Scalars.plain)
        }
        return entry.original.map(Scalars.lower)
    }

    private func needle(of atom: Atom) -> [UInt32] {
        atom.caseSensitive ? atom.needle : atom.needle.map(Scalars.lower)
    }

    private static func firstOccurrence(of atom: Atom, in hay: [UInt32]) -> Int? {
        let wanted = atom.caseSensitive ? atom.needle : atom.needle.map(Scalars.lower)
        let length = wanted.count
        if length > hay.count {
            return nil
        }
        for start in 0...(hay.count - length) where hay[start..<(start + length)].elementsEqual(wanted) {
            return start
        }
        return nil
    }

    private func score(_ atom: Atom, _ hay: [UInt32], _ classes: [CharClass]) -> Int? {
        let wanted = needle(of: atom)
        if wanted.count > hay.count {
            return nil
        }
        computeBonuses(classes)
        switch atom.kind {
        case .fuzzy: return fuzzyScore(wanted, hay)
        case .substring: return bestAligned(wanted, hay, from: 0, through: hay.count - wanted.count)
        case .prefix: return bestAligned(wanted, hay, from: 0, through: 0)
        case .postfix:
            let last = hay.count - wanted.count
            return bestAligned(wanted, hay, from: last, through: last)
        case .exact: return wanted.count == hay.count ? bestAligned(wanted, hay, from: 0, through: 0) : nil
        }
    }

    private func computeBonuses(_ classes: [CharClass]) {
        bonuses.removeAll(keepingCapacity: true)
        var previous = CharClass.whitespace
        for current in classes {
            bonuses.append(Int32(FuzzyMatcher.bonus(previous, current)))
            previous = current
        }
    }

    private static func bonus(_ previous: CharClass, _ current: CharClass) -> Int {
        switch current {
        case .lower, .upper, .digit:
            switch previous {
            case .whitespace: return boundaryWhite
            case .delimiter: return boundaryDelimiter
            case .other: return boundary
            case .lower: return current == .upper || current == .digit ? camel : 0
            case .upper, .digit: return current == .digit && previous == .upper ? camel : 0
            }
        default:
            return 0
        }
    }

    /// Resets `buffer` to `count` copies of `value`, keeping its storage so a keystroke allocates little.
    private static func fill(_ buffer: inout [Int32], _ count: Int, _ value: Int32) {
        buffer.removeAll(keepingCapacity: true)
        buffer.append(contentsOf: repeatElement(value, count: count))
    }

    private static func prefixBonus(_ position: Int) -> Int {
        max(0, boundary - position) * 2
    }

    /// The best score of the word placed side by side at a start in `from...through`, or nil when none fits.
    private func bestAligned(_ wanted: [UInt32], _ hay: [UInt32], from: Int, through: Int) -> Int? {
        var best: Int?
        if from > through {
            return nil
        }
        for start in from...through where hay[start..<(start + wanted.count)].elementsEqual(wanted) {
            let value = alignedScore(count: wanted.count, at: start)
            if best == nil || value > best ?? 0 {
                best = value
            }
        }
        return best
    }

    private func alignedScore(count: Int, at start: Int) -> Int {
        var total = FuzzyMatcher.match + Int(bonuses[start]) * FuzzyMatcher.firstMultiplier
        total += FuzzyMatcher.prefixBonus(start)
        var run = Int(bonuses[start])
        for offset in 1..<max(count, 1) {
            let bonus = Int(bonuses[start + offset])
            if bonus >= FuzzyMatcher.boundary && bonus > run {
                run = bonus
            }
            total += FuzzyMatcher.match + max(run, bonus, FuzzyMatcher.consecutive)
        }
        return total
    }

    /// Characters in order, best alignment by dynamic programming over (word character, haystack position).
    private func fuzzyScore(_ wanted: [UInt32], _ hay: [UInt32]) -> Int? {
        let count = wanted.count
        let length = hay.count
        // Leftmost and rightmost positions each character can take; none means no match.
        var lowest = [Int](repeating: 0, count: count)
        var highest = [Int](repeating: 0, count: count)
        var position = 0
        for (offset, value) in wanted.enumerated() {
            while position < length && hay[position] != value {
                position += 1
            }
            if position == length {
                return nil
            }
            lowest[offset] = position
            position += 1
        }
        position = length - 1
        for offset in stride(from: count - 1, through: 0, by: -1) {
            while hay[position] != wanted[offset] {
                position -= 1
            }
            highest[offset] = position
            position -= 1
        }
        let none = FuzzyMatcher.noScore
        FuzzyMatcher.fill(&previousScore, length, none)
        FuzzyMatcher.fill(&currentScore, length, none)
        FuzzyMatcher.fill(&previousRun, length, 0)
        FuzzyMatcher.fill(&currentRun, length, 0)
        for offset in 0..<count {
            var gapBest = none
            for slot in lowest[offset]...highest[offset] {
                // Best of every earlier position at least two behind, minus the gap it leaves.
                if slot >= 2 && offset > 0 {
                    let viaPrevious = previousScore[slot - 2] - Int32(FuzzyMatcher.gapStart)
                    gapBest = max(gapBest - Int32(FuzzyMatcher.gapExtension), viaPrevious)
                } else {
                    gapBest = max(gapBest - Int32(FuzzyMatcher.gapExtension), none)
                }
                currentScore[slot] = none
                if hay[slot] != wanted[offset] {
                    continue
                }
                let bonus = bonuses[slot]
                if offset == 0 {
                    let first = Int32(FuzzyMatcher.match) + bonus * Int32(FuzzyMatcher.firstMultiplier)
                    currentScore[slot] = first + Int32(FuzzyMatcher.prefixBonus(slot))
                    currentRun[slot] = bonus
                    continue
                }
                var best = none
                var run = bonus
                if slot >= 1 && previousScore[slot - 1] > none / 2 {
                    var chunk = previousRun[slot - 1]
                    if bonus >= Int32(FuzzyMatcher.boundary) && bonus > chunk {
                        chunk = bonus
                    }
                    let gain = max(chunk, bonus, Int32(FuzzyMatcher.consecutive))
                    best = previousScore[slot - 1] + Int32(FuzzyMatcher.match) + gain
                    run = chunk
                }
                if gapBest > none / 2 {
                    let viaGap = gapBest + Int32(FuzzyMatcher.match) + bonus
                    if viaGap > best {
                        best = viaGap
                        run = bonus
                    }
                }
                currentScore[slot] = best
                currentRun[slot] = run
            }
            swap(&previousScore, &currentScore)
            swap(&previousRun, &currentRun)
            for slot in 0..<length where slot < lowest[offset] || slot > highest[offset] {
                previousScore[slot] = none
            }
        }
        let best = previousScore.max() ?? none
        return best > none / 2 ? Int(best) : nil
    }
}

/// A binary heap that keeps the worst hit on top, so the best `k` survive a pass over the haystacks.
private struct WorstFirstHeap {
    private var items: [Scored] = []

    var count: Int { items.count }

    /// True when `a` is a worse hit than `b`: a lower score, or the same score and a later index.
    private static func worse(_ a: Scored, _ b: Scored) -> Bool {
        a.score != b.score ? a.score < b.score : a.index > b.index
    }

    mutating func push(_ hit: Scored) {
        items.append(hit)
        var child = items.count - 1
        while child > 0 {
            let parent = (child - 1) / 2
            if !WorstFirstHeap.worse(items[child], items[parent]) {
                break
            }
            items.swapAt(child, parent)
            child = parent
        }
    }

    mutating func popWorst() {
        guard let last = items.popLast(), !items.isEmpty else { return }
        items[0] = last
        var parent = 0
        while true {
            let left = parent * 2 + 1
            let right = left + 1
            var worst = parent
            if left < items.count && WorstFirstHeap.worse(items[left], items[worst]) {
                worst = left
            }
            if right < items.count && WorstFirstHeap.worse(items[right], items[worst]) {
                worst = right
            }
            if worst == parent {
                return
            }
            items.swapAt(parent, worst)
            parent = worst
        }
    }

    func sortedBestFirst() -> [Scored] {
        items.sorted { WorstFirstHeap.worse($1, $0) }
    }
}
