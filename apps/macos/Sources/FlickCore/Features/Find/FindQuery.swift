import Foundation

/// A Find query. Empty `text` returns the most recently modified entries that pass the filters, and nothing when
/// there is no filter either.
public struct FindQuery: Equatable, Sendable {
    /// Fuzzy text matched against the file name.
    public var text: String
    /// Only entries under this root id.
    public var root: UInt8?
    /// Allowed extensions (no dot, any case); empty means any.
    public var exts: [String]
    /// Only entries modified at or after this time, Unix seconds.
    public var modifiedAfter: Int64?
    /// Only entries modified at or before this time, Unix seconds.
    public var modifiedBefore: Int64?
    /// Only folders.
    public var dirsOnly: Bool
    /// Most hits returned.
    public var limit: Int

    /// A query with these values.
    public init(
        text: String = "", root: UInt8? = nil, exts: [String] = [], modifiedAfter: Int64? = nil,
        modifiedBefore: Int64? = nil, dirsOnly: Bool = false, limit: Int = 20
    ) {
        self.text = text
        self.root = root
        self.exts = exts
        self.modifiedAfter = modifiedAfter
        self.modifiedBefore = modifiedBefore
        self.dirsOnly = dirsOnly
        self.limit = limit
    }

    var hasFilters: Bool {
        root != nil || !exts.isEmpty || modifiedAfter != nil || modifiedBefore != nil || dirsOnly
    }

    /// Whether an entry with these properties passes every filter. `lowered` is `exts` in lowercase.
    func passes(name: String, isDir: Bool, root entryRoot: UInt8, minutes: UInt32, lowered: Set<String>) -> Bool {
        if dirsOnly && !isDir {
            return false
        }
        if let root, root != entryRoot {
            return false
        }
        let seconds = Int64(minutes) * 60
        if let modifiedAfter, seconds < modifiedAfter {
            return false
        }
        if let modifiedBefore, seconds > modifiedBefore {
            return false
        }
        guard !lowered.isEmpty else { return true }
        guard let dot = name.lastIndex(of: "."), dot != name.startIndex else { return false }
        return lowered.contains(name[name.index(after: dot)...].lowercased())
    }
}

/// One Find result.
public struct FileHit: Equatable, Sendable {
    /// Full path.
    public var path: String
    /// File name.
    public var name: String
    /// Path of the folder holding it.
    public var parent: String
    /// Whether it is a folder.
    public var isDir: Bool
    /// Match score, higher is better.
    public var score: UInt32
    /// Modified time, Unix seconds.
    public var modified: Int64
}

extension FileItems {
    /// The row of a Find hit, scored as the matcher scored it.
    static func row(_ hit: FileHit) -> Item {
        var item = row(path: hit.path, isDirectory: hit.isDir, score: Float(hit.score))
        item.title = hit.name
        item.subtitle = hit.parent
        return item
    }
}
