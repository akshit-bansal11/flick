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
        return score(pattern, MatchIndex([query]), at: 0) ?? 0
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

    /// The best `k` hits among the haystacks of `index` in `range` for an already parsed pattern, best first.
    /// `Scored.index` is the position in the whole index.
    func topK(_ pattern: Pattern, _ index: MatchIndex, range: Range<Int>, k: Int) -> [Scored] {
        var heap = WorstFirstHeap()
        pattern.withView { atoms in
            index.withView { view in
                for offset in range {
                    guard let value = score(atoms, view, at: offset) else { continue }
                    heap.push(Scored(index: offset, score: value))
                    if heap.count > k {
                        heap.popWorst()
                    }
                }
            }
        }
        return heap.sortedBestFirst()
    }

    /// The score of one haystack of `index`, or `nil` when the pattern does not match it.
    func score(_ pattern: Pattern, _ index: MatchIndex, at position: Int) -> UInt32? {
        pattern.withView { atoms in
            index.withView { score(atoms, $0, at: position) }
        }
    }

    /// `Pattern::score` over borrowed buffers: every atom must match and their scores add up; a negated atom scores
    /// 0 when its needle does not match, and rejects the haystack when it does. Retains nothing, so a search can call
    /// it once per haystack.
    func score(_ atoms: UnsafeBufferPointer<AtomView>, _ view: MatchView, at position: Int) -> UInt32? {
        var total: UInt32 = 0
        for atom in atoms {
            let hay = view.hay(position, ignoreCase: atom.needle.ignoreCase, normalize: atom.normalize)
            let found = scoreAtom(atom.kind, hay, atom.needle)
            if atom.negated {
                if found != nil {
                    return nil
                }
            } else {
                guard let value = found else { return nil }
                total += UInt32(value)
            }
        }
        return total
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
