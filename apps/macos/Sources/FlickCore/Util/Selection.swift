import Foundation

/// Moving a highlighted row up and down a list.
public enum Selection {
    /// `selected` moved by `delta` and wrapped inside `count` rows. Returns 0 for an empty list.
    public static func step(_ selected: Int, count: Int, by delta: Int) -> Int {
        guard count > 0 else { return 0 }
        return ((selected + delta) % count + count) % count
    }
}
