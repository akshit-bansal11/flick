import Foundation

/// Frecency ranking, a port of `crates/features/src/frecency/mod.rs`: a rank boost from how often and how
/// recently an item was run, plus per-prefix learning.
///
/// The store keeps one aggregate `score` per item as of `lastUsedMs`; each launch adds 1 and older launches decay
/// by `0.5^(age / halfLife)`. Now the aggregate is `s = score * 0.5^((now - last) / halfLife)`, squashed into a
/// bounded nudge `maxBoost * s / (s + soft)`. A remembered prefix choice adds `prefixBoost`, which beats any
/// frecency nudge. `vectors/frecency.txt` pins the numbers.
public enum Frecency {
    /// Largest frecency boost, added to a 0 to 1 match score.
    public static let maxBoost: Float = 0.6
    /// Aggregate score at which the boost reaches half of `maxBoost`.
    public static let soft = 3.0
    /// Boost for the remembered choice of the typed prefix.
    public static let prefixBoost: Float = 2.0
    /// Most prefixes kept in memory.
    public static let prefixCap = 512
    /// Sources whose picks are never recorded: their rows or text are private or ephemeral.
    public static let privateSources = ["windows", "snippets", "clipboard", "emoji", "devutils", "translate"]

    private static let msPerDay = 86_400_000.0

    /// `score` decayed from `last` to `now` (Unix ms) with the given half-life in days (at least 1).
    public static func decayed(_ score: Double, last: Int64, now: Int64, halfLifeDays: Double) -> Double {
        let age = Double(max(now - last, 0)) / msPerDay
        return score * pow(0.5, age / max(halfLifeDays, 1))
    }

    /// The boost for an item: the squashed nudge of its decayed aggregate (none when it was never picked), plus
    /// `prefixBoost` when the typed text was learned to resolve to it.
    public static func boost(
        _ known: FrecencyScore?, now: Int64, halfLifeDays: Double, prefixLearned: Bool
    ) -> Float {
        var boost: Float = 0
        if let known {
            let aggregate = decayed(known.score, last: known.lastUsedMs, now: now, halfLifeDays: halfLifeDays)
            boost += squash(aggregate)
        }
        if prefixLearned {
            boost += prefixBoost
        }
        return boost
    }

    /// The bounded boost for a decayed aggregate `s`.
    public static func squash(_ s: Double) -> Float {
        maxBoost * Float(s / (s + soft))
    }
}

/// One frecency row of the store, or the in-memory aggregate of one item.
public struct FrecencyScore: Equatable, Sendable {
    /// Aggregate as of `lastUsedMs`.
    public var score: Double
    /// Last launch, Unix ms.
    public var lastUsedMs: Int64

    /// A score of `score` as of `lastUsedMs`.
    public init(score: Double, lastUsedMs: Int64) {
        self.score = score
        self.lastUsedMs = lastUsedMs
    }
}

/// What a pick teaches: the item key to record and the lowercased prefix that led to it, if any.
public struct FrecencyPick: Equatable, Sendable {
    /// The item key.
    public let itemKey: String
    /// The lowercased typed text, when prefix learning is on and the text is not blank.
    public let prefix: String?
}

/// The in-memory side of frecency: aggregates loaded from the store, updated on each pick, and the learned choice
/// per typed prefix. The store is only touched by the caller, with what `chosen` returns.
public struct FrecencyBook: Sendable {
    /// What is known about a typed prefix.
    private enum Learned: Sendable {
        /// Looked up, nothing learned.
        case nothing
        /// The item key picked most for this prefix.
        case item(String)
    }

    /// Half-life in days, 1 to 90.
    public var halfLifeDays: Double
    /// Whether picks teach prefixes.
    public var learning: Bool
    private var scores: [String: FrecencyScore] = [:]
    private var prefixes: [String: Learned] = [:]

    /// An empty book.
    public init(halfLifeDays: Double = 7, learning: Bool = true) {
        self.halfLifeDays = halfLifeDays
        self.learning = learning
    }

    /// Adds the rows read from the store. Launches recorded while the rows loaded win over older rows.
    public mutating func load(_ rows: [FrecencyRow]) {
        for row in rows where scores[row.itemKey] == nil {
            scores[row.itemKey] = FrecencyScore(score: row.score, lastUsedMs: row.lastUsedMs)
        }
    }

    /// The aggregate of `itemKey`, if it was ever picked.
    public func score(of itemKey: String) -> FrecencyScore? {
        scores[itemKey]
    }

    /// The boost for an item: the squashed frecency nudge, plus `Frecency.prefixBoost` when the typed `text` was
    /// learned to resolve to this item.
    public func boost(text: String, itemKey: String, now: Int64) -> Float {
        var learned = false
        if learning && !text.isEmpty, case .item(let key)? = prefixes[text.lowercased()] {
            learned = key == itemKey
        }
        return Frecency.boost(scores[itemKey], now: now, halfLifeDays: halfLifeDays, prefixLearned: learned)
    }

    /// Records a pick. Private sources teach nothing and return `nil`. Otherwise the aggregate rises by one launch
    /// and the prefix, when learning is on and `text` is not blank, is remembered; the caller writes the returned
    /// pick to the store.
    public mutating func chosen(itemKey: String, source: String, text: String, now: Int64) -> FrecencyPick? {
        if Frecency.privateSources.contains(source) {
            return nil
        }
        var previous = 0.0
        if let known = scores[itemKey] {
            previous = Frecency.decayed(known.score, last: known.lastUsedMs, now: now, halfLifeDays: halfLifeDays)
        }
        scores[itemKey] = FrecencyScore(score: previous + 1, lastUsedMs: now)
        var prefix: String?
        if learning && !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            let lowered = text.lowercased()
            prefix = lowered
            remember(lowered, .item(itemKey), onlyIfAbsent: false)
        }
        return FrecencyPick(itemKey: itemKey, prefix: prefix)
    }

    /// True when the choice for `prefix` was already looked up in the store (found or not).
    public func knows(prefix: String) -> Bool {
        prefixes[prefix] != nil
    }

    /// Notes the store's answer for `prefix`: the item key picked most for it, or `nil` for none. A pick made in
    /// this session is never overwritten by an older lookup.
    public mutating func learned(prefix: String, choice: String?) {
        remember(prefix, choice.map { .item($0) } ?? .nothing, onlyIfAbsent: true)
    }

    /// Forgets every score and prefix (the Clear history button).
    public mutating func clear() {
        scores = [:]
        prefixes = [:]
    }

    /// Inserts into the bounded prefix cache. Misses are evicted first, then the cache is cleared; whatever was
    /// dropped is read from the store again on the next keystroke that needs it.
    private mutating func remember(_ prefix: String, _ value: Learned, onlyIfAbsent: Bool) {
        if prefixes.count >= Frecency.prefixCap && prefixes[prefix] == nil {
            prefixes = prefixes.filter { entry in
                if case .item = entry.value { return true }
                return false
            }
            if prefixes.count >= Frecency.prefixCap {
                prefixes = [:]
            }
        }
        if onlyIfAbsent && prefixes[prefix] != nil {
            return
        }
        prefixes[prefix] = value
    }
}
