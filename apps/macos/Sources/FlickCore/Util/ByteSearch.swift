import Foundation

/// Substring search over UTF-8 bytes, for the per-keystroke scans that must stay under the 0.5 ms query budget
/// (emoji names, recent file names). Callers lowercase both sides first. The scan jumps between candidates with
/// `memchr` and compares with `memcmp`, so it stays fast in a debug build too.
enum ByteSearch {
    /// Where `needle` occurs in `hay`.
    enum Hit: Equatable {
        /// Not found.
        case none
        /// Found, but not at the start of a word.
        case inside
        /// Found at the start of the range or right after a space.
        case wordStart
    }

    /// Where `needle` first starts a space-separated word of `hay[start..<end]`, else whether it occurs there at
    /// all. An empty needle is `none`.
    static func find(
        _ hay: UnsafeBufferPointer<UInt8>, _ start: Int, _ end: Int, _ needle: UnsafeBufferPointer<UInt8>
    ) -> Hit {
        let n = needle.count
        guard n > 0, end - start >= n, let base = hay.baseAddress, let first = needle.baseAddress else {
            return .none
        }
        let last = end - n
        var at = start
        var found = Hit.none
        while at <= last {
            guard let raw = memchr(base + at, Int32(first.pointee), last - at + 1) else { break }
            let hit = UnsafeRawPointer(base).distance(to: UnsafeRawPointer(raw))
            if memcmp(base + hit, first, n) == 0 {
                if hit == start || base[hit - 1] == 32 {
                    return .wordStart
                }
                found = .inside
            }
            at = hit + 1
        }
        return found
    }

    /// True when `needle` occurs anywhere in `hay`.
    static func contains(_ hay: [UInt8], _ needle: [UInt8]) -> Bool {
        hay.withUnsafeBufferPointer { h in
            needle.withUnsafeBufferPointer { find(h, 0, h.count, $0) != .none }
        }
    }
}
