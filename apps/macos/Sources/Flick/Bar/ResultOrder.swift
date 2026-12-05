import FlickCore
import Foundation

/// The order a search shows its rows in.
enum ResultOrder {
    /// `items` by score, highest first; equal scores keep the order the features returned them in. At most
    /// `limit` rows when given.
    static func sorted(_ items: [Item], limit: Int?) -> [Item] {
        let ranked = items.enumerated()
            .sorted { lhs, rhs in
                lhs.element.score != rhs.element.score ? lhs.element.score > rhs.element.score : lhs.offset < rhs.offset
            }
            .map(\.element)
        return limit.map { Array(ranked.prefix($0)) } ?? ranked
    }
}
