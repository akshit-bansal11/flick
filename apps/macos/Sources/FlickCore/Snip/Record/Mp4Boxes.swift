import Foundation

/// A top-level ISO BMFF (MP4) box scanner (`crates/snip/src/record/mp4.rs`), used to check that recordings are
/// fragmented and so survive a crash up to the last fragment.
public enum Mp4Boxes {
    /// One top-level box.
    public struct Box: Equatable, Sendable {
        /// Four-character type, such as `moof`.
        public var type: String
        /// Size in bytes, header included.
        public var size: UInt64
    }

    /// Top-level boxes in order. Stops at the first box that is cut off or malformed, so a file truncated mid-write
    /// still lists every complete box before the cut.
    public static func scan(_ data: [UInt8]) -> [Box] {
        var out: [Box] = []
        var at = 0
        while at + 8 <= data.count {
            let size32 = data[at..<at + 4].reduce(UInt64(0)) { $0 << 8 | UInt64($1) }
            let type = String(decoding: data[at + 4..<at + 8], as: UTF8.self)
            let header = size32 == 1 ? 16 : 8
            let size: UInt64
            switch size32 {
            case 0: size = UInt64(data.count - at)
            case 1:
                guard at + 16 <= data.count else { return out }
                size = data[at + 8..<at + 16].reduce(UInt64(0)) { $0 << 8 | UInt64($1) }
            default: size = size32
            }
            guard size >= UInt64(header), size <= UInt64(data.count - at) else { return out }
            out.append(Box(type: type, size: size))
            at += Int(size)
        }
        return out
    }

    /// Whether `data` is a fragmented MP4: a `moov` plus at least one `moof`.
    public static func isFragmented(_ data: [UInt8]) -> Bool {
        let types = Set(scan(data).map(\.type))
        return types.contains("moov") && types.contains("moof")
    }
}
