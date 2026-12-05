import Foundation

/// Fuzzy matcher for app, command and file names: a port of nucleo-matcher 0.3.1, the matcher of the Windows app
/// (`crates/launcher-core/src/matcher.rs`), with the same configuration: `Config::DEFAULT` with `prefer_prefix` on,
/// `CaseMatching::Smart` and `Normalization::Smart`. The scores are nucleo's (see `Nucleo.swift`); only diacritic
/// folding and case folding of non-ASCII text use Foundation's tables instead of nucleo's.
///
/// Haystacks are converted once into a `MatchIndex`; each keystroke parses the pattern once and keeps the best `k`
/// hits in a small heap. Not thread-safe: keep one per thread.
public final class FuzzyMatcher {
    /// Scratch for the optimal matcher (one score row, its bonuses, the row offsets), kept between calls.
    var scratch: [Int] = []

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
        return topK(pattern, index, range: 0..<index.count, k: k)
    }

    /// The best `k` hits among `index.entries[range]` for an already parsed pattern, best first. `Scored.index` is
    /// the position in the whole index. Lets File search match chunks of a large index on several threads, one
    /// matcher each.
    func topK(_ pattern: Pattern, _ index: MatchIndex, range: Range<Int>, k: Int) -> [Scored] {
        var heap = WorstFirstHeap()
        for offset in range {
            guard let value = score(pattern, index.entries[offset]) else { continue }
            heap.push(Scored(index: offset, score: value))
            if heap.count > k {
                heap.popWorst()
            }
        }
        return heap.sortedBestFirst()
    }

    /// The score of one entry of `index`, or `nil` when the pattern does not match it.
    func score(_ pattern: Pattern, _ index: MatchIndex, at position: Int) -> UInt32? {
        score(pattern, index.entries[position])
    }

    /// `Pattern::score`: every atom must match; their scores add up.
    private func score(_ pattern: Pattern, _ entry: MatchIndex.Entry) -> UInt32? {
        var total: UInt32 = 0
        for atom in pattern.atoms {
            guard let value = score(atom, entry) else { return nil }
            total += UInt32(value)
        }
        return total
    }

    /// `Atom::score`: a negated atom scores 0 when its needle does not match, and rejects the haystack when it does.
    private func score(_ atom: Atom, _ entry: MatchIndex.Entry) -> Int? {
        let count = entry.count
        let offset = entry.offset(ignoreCase: atom.ignoreCase, normalize: atom.normalize)
        let found = entry.text.withUnsafeBufferPointer { all -> Int? in
            entry.meta.withUnsafeBufferPointer { meta -> Int? in
                atom.needle.withUnsafeBufferPointer { wanted -> Int? in
                    let text = Buffer(rebasing: all[offset..<(offset + count)])
                    let raw = Buffer(rebasing: all[0..<count])
                    let classes = UnsafeBufferPointer(rebasing: meta[0..<count])
                    let bonus = UnsafeBufferPointer(rebasing: meta[count..<(count * 2)])
                    let hay = Hay(text: text, raw: raw, classes: classes, bonus: bonus, ascii: entry.ascii)
                    let needle = Needle(text: wanted, ascii: atom.ascii, ignoreCase: atom.ignoreCase)
                    return scoreAtom(atom.kind, hay, needle)
                }
            }
        }
        if atom.negated {
            return found == nil ? 0 : nil
        }
        return found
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
