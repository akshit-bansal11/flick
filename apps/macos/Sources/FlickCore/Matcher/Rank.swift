import Foundation

/// Extra score for an item, for example from usage history. Called per item per query.
public protocol RankHook {
    /// Boost added to the normalised match score (0 to 1 scale). May be negative.
    func boost(query: String, itemId: String) -> Float
}

/// Blends scores and sorts `items` best first, exactly as `rank` in `crates/launcher-core/src/ranking.rs`.
///
/// On entry `item.score` holds the raw match score. It is normalised by the best score in the list (so 0 to 1),
/// then every hook's boost is added. Ties: shorter title first (in characters), then case-insensitive
/// alphabetical by UTF-8 bytes, then the order the items came in.
public func rank(_ items: inout [Item], query: String, hooks: [RankHook]) {
    let best = items.map(\.score).reduce(0, max)
    for index in items.indices {
        let base = best > 0 ? items[index].score / best : 0
        let boost = hooks.reduce(Float(0)) { $0 + $1.boost(query: query, itemId: items[index].id) }
        items[index].score = base + boost
    }
    let keyed = items.enumerated().map { RankKey(position: $0.offset, item: $0.element) }
    items = keyed.sorted { $0.precedes($1) }.map(\.item)
}

private struct RankKey {
    let position: Int
    let item: Item
    let length: Int
    let folded: [UInt8]

    init(position: Int, item: Item) {
        self.position = position
        self.item = item
        length = item.title.unicodeScalars.count
        folded = Array(item.title.unicodeScalars.flatMap { $0.properties.lowercaseMapping.utf8 })
    }

    func precedes(_ other: RankKey) -> Bool {
        let mine = item.score
        let theirs = other.item.score
        if !mine.isTotallyOrdered(belowOrEqualTo: theirs) {
            return true
        }
        if !theirs.isTotallyOrdered(belowOrEqualTo: mine) {
            return false
        }
        if length != other.length {
            return length < other.length
        }
        if folded != other.folded {
            return folded.lexicographicallyPrecedes(other.folded)
        }
        return position < other.position
    }
}
