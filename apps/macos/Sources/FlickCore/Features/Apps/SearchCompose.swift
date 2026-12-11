import Foundation

/// Joins the rows of several features into the list the bar shows, as `crates/features/src/search.rs` does.
public enum SearchCompose {
    /// Files that keep a place in the Open list when any exist.
    public static let reservedForFiles = 3

    /// The best `k` of `items`: higher score first, then the shorter title (in characters), then the title
    /// alphabetically ignoring case, then the order the rows came in.
    public static func topKSorted(_ items: [Item], k: Int) -> [Item] {
        let keyed = items.enumerated().map {
            (position: $0.offset, item: $0.element, title: $0.element.title.lowercased())
        }
        let sorted = keyed.sorted { left, right in
            if left.item.score != right.item.score {
                return left.item.score > right.item.score
            }
            let (short, long) = (left.item.title.count, right.item.title.count)
            if short != long {
                return short < long
            }
            if left.title != right.title {
                return left.title < right.title
            }
            return left.position < right.position
        }
        return sorted.prefix(max(k, 0)).map(\.item)
    }

    /// Command mode: apps and features whose modes include `input.mode`, with the usage boost added, at most `k`.
    public static func commandSearch(_ registry: Registry, _ input: Input, k: Int) -> [Item] {
        var items = registry.queryAll(input)
        for at in items.indices {
            items[at].score += registry.rankBoostAll(input, items[at])
        }
        return topKSorted(items, k: k)
    }

    /// `items` without the file rows that a recent row already shows (same id, ignoring case).
    public static func withoutRecentDuplicates(_ items: [Item]) -> [Item] {
        let recent = Set(items.filter { $0.source == "recent" }.map { $0.id.lowercased() })
        if recent.isEmpty {
            return items
        }
        return items.filter { $0.source != "files" || !recent.contains($0.id.lowercased()) }
    }

    /// Open mode (`/`): feature rows first, then apps, then files and folders, at most `k`. Up to
    /// `reservedForFiles` rows are kept for files when any exist; unused room goes to the other side. A recent row
    /// that points at a file replaces the same file from the index.
    public static func open(_ registry: Registry, _ input: Input, k: Int) -> [Item] {
        let all = withoutRecentDuplicates(commandSearch(registry, input, k: Int.max))
        let files = all.filter { $0.source == "files" }
        let apps = all.filter { $0.source == "apps" }
        var rows = Array(all.filter { $0.source != "apps" && $0.source != "files" }.prefix(k))
        let room = k - rows.count
        let reserved = min(files.count, reservedForFiles, room)
        let appTake = min(apps.count, room - reserved)
        let fileTake = min(files.count, room - appTake)
        rows += apps.prefix(appTake)
        rows += files.prefix(fileTake)
        return rows
    }
}
