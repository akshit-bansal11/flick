import Foundation

/// The file index Find searches: the last full scan plus the changes the watcher saw since. Readable from any
/// thread; a scan replaces the store whole and clears the changes.
public final class FileIndex: @unchecked Sendable {
    private struct State {
        var store = FileStore.empty
        var overlay = FileOverlay()
    }

    private static let chunk = 16 * 1024
    private let state = Locked(State())

    /// An empty index.
    public init() {}

    /// Number of scanned entries.
    public var count: Int { state.withLock { $0.store.count } }

    /// The scanned store, for saving a snapshot.
    public var store: FileStore { state.withLock { $0.store } }

    /// The scan roots of the current store.
    public var roots: [FileRoot] { state.withLock { $0.store.roots } }

    /// Changes held on top of the store.
    public var pendingChanges: Int { state.withLock { $0.overlay.count } }

    /// Publishes a fresh scan and drops the changes it already covers.
    public func replace(_ store: FileStore) {
        state.withLock {
            $0.store = store
            $0.overlay = FileOverlay()
        }
    }

    /// Drops everything held (the feature stopped).
    public func clear() {
        replace(.empty)
    }

    /// Layers watcher changes over the store.
    public func apply(_ changes: [FileChange]) {
        state.withLock { $0.overlay.apply(changes) }
    }

    /// Runs `query` over the store merged with the changes.
    public func find(_ query: FindQuery) -> [FileHit] {
        let (store, overlay) = state.withLock { ($0.store, $0.overlay) }
        return FileIndex.run(query, store: store, overlay: overlay)
    }

    // MARK: search

    private struct Candidate {
        var score: UInt32
        /// An index into the store, or `store.count + n` for the n-th overlay entry.
        var at: Int

        static func better(_ left: Candidate, _ right: Candidate) -> Bool {
            left.score != right.score ? left.score > right.score : left.at < right.at
        }
    }

    /// Keeps the best few candidates of one chunk, trimming now and then so a query most names match stays cheap.
    /// Entries arrive in index order, so once `limit` are kept a later one needs more than the worst kept score (a
    /// tie goes to the lower index, which came first).
    private struct Best {
        let limit: Int
        var items: [Candidate] = []
        var cutoff: UInt32?

        mutating func add(_ score: UInt32, _ at: Int) {
            if let cutoff, score <= cutoff {
                return
            }
            items.append(Candidate(score: score, at: at))
            if items.count >= limit * 4 + 16 {
                trim()
            }
        }

        mutating func trim() {
            items.sort(by: Candidate.better)
            if items.count > limit {
                items.removeLast(items.count - limit)
            }
            if items.count == limit {
                cutoff = items.last?.score
            }
        }
    }

    /// The letters every matching name must contain, as a bit set: the letters and digits of each positive atom.
    private static func requiredLetters(_ pattern: Pattern) -> UInt64 {
        var set: UInt64 = 0
        for atom in pattern.atoms where !atom.negated {
            for scalar in atom.needle {
                set |= FileStore.letterBit(scalar)
            }
        }
        return set
    }

    /// Searches `store` and `overlay`. The store is matched in chunks on every core; a name that lacks a letter the
    /// query needs is ruled out by one AND before the matcher sees it. The score of a hit is its name's score plus
    /// an eighth of its folder's name score.
    static func run(_ query: FindQuery, store: FileStore, overlay: FileOverlay) -> [FileHit] {
        let pattern = Pattern(query.text)
        let byRecency = pattern.isEmpty
        if query.limit <= 0 || (byRecency && !query.hasFilters) {
            return []
        }
        let lowered = Set(query.exts.map { $0.lowercased() })
        let wanted = byRecency ? 0 : requiredLetters(pattern)
        let keep = query.limit + min(overlay.removed.count, 64)
        let chunks = (store.count + chunk - 1) / chunk
        let slots = Locked([[Candidate]](repeating: [], count: chunks))
        let filtered = query.hasFilters
        DispatchQueue.concurrentPerform(iterations: chunks) { index in
            let matcher = FuzzyMatcher()
            var best = Best(limit: keep)
            let range = (index * chunk)..<min(store.count, (index + 1) * chunk)
            // Borrowed buffers for the whole chunk: the loop below retains nothing and reads the names in order.
            pattern.withView { atoms in
                store.match.withView { view in
                    store.letters.withUnsafeBufferPointer { letters in
                        for at in range {
                            if letters[at] & wanted != wanted {
                                continue
                            }
                            if filtered {
                                let passes = query.passes(
                                    name: store.names[at], isDir: store.isDir[at], root: store.rootIds[at],
                                    minutes: store.minutes[at], lowered: lowered)
                                guard passes else { continue }
                            }
                            if byRecency {
                                best.add(store.minutes[at], at)
                            } else if let score = matcher.score(atoms, view, at: at) {
                                best.add(score, at)
                            }
                        }
                    }
                }
            }
            best.trim()
            slots.withLock { $0[index] = best.items }
        }
        let matcher = FuzzyMatcher()
        var found = slots.withLock { $0 }.flatMap { $0 }
        if !byRecency {
            for position in found.indices {
                guard let parent = store.parent(found[position].at) else { continue }
                found[position].score += (matcher.score(pattern, store.match, at: parent) ?? 0) / 8
            }
        }
        for (position, entry) in overlay.entries.enumerated() {
            let passes = query.passes(
                name: entry.name, isDir: entry.isDir, root: entry.root, minutes: entry.minutes, lowered: lowered)
            guard passes else { continue }
            if byRecency {
                found.append(Candidate(score: entry.minutes, at: store.count + position))
            } else if let score = matcher.score(pattern, overlay.names, at: position) {
                found.append(Candidate(score: score, at: store.count + position))
            }
        }
        found.sort(by: Candidate.better)
        var hits: [FileHit] = []
        for candidate in found {
            if hits.count == query.limit {
                break
            }
            if candidate.at < store.count {
                let path = store.path(candidate.at)
                if overlay.hides(path) {
                    continue
                }
                hits.append(
                    FileHit(
                        path: path, name: store.names[candidate.at], parent: store.parentPath(candidate.at),
                        isDir: store.isDir[candidate.at], score: candidate.score,
                        modified: Int64(store.minutes[candidate.at]) * 60))
            } else {
                let entry = overlay.entries[candidate.at - store.count]
                hits.append(
                    FileHit(
                        path: entry.path, name: entry.name, parent: (entry.path as NSString).deletingLastPathComponent,
                        isDir: entry.isDir, score: candidate.score, modified: Int64(entry.minutes) * 60))
            }
        }
        return hits
    }
}
