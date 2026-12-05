import Foundation

/// A change the file watcher saw since the last full scan.
public enum FileChange: Equatable, Sendable {
    /// A file or folder that now exists.
    case upsert(path: String, isDir: Bool, minutes: UInt32, root: UInt8)
    /// A path that is gone, with everything below it.
    case remove(path: String)
}

/// Changes layered over a store until the next scan folds them in. `added` entries are always visible; `removed`
/// hides the store's copy of a path and of everything below it.
struct FileOverlay: Sendable {
    struct Entry: Sendable {
        let path: String
        let name: String
        let isDir: Bool
        let minutes: UInt32
        let root: UInt8
    }

    private var added: [String: Entry] = [:]
    private(set) var removed: Set<String> = []
    /// `added` in path order, and its names prepared for the matcher.
    private(set) var entries: [Entry] = []
    private(set) var names = MatchIndex([])

    /// Number of changes held.
    var count: Int { added.count + removed.count }

    mutating func apply(_ changes: [FileChange]) {
        for change in changes {
            switch change {
            case .upsert(let path, let isDir, let minutes, let root):
                let name = (path as NSString).lastPathComponent
                added[path] = Entry(path: path, name: name, isDir: isDir, minutes: minutes, root: root)
                removed.insert(path)
            case .remove(let path):
                added = added.filter { $0.key != path && !$0.key.hasPrefix(path + "/") }
                removed.insert(path)
            }
        }
        entries = added.values.sorted { $0.path < $1.path }
        names = MatchIndex(entries.map(\.name))
    }

    /// Whether `path`, or a folder above it, was removed.
    func hides(_ path: String) -> Bool {
        if removed.isEmpty {
            return false
        }
        var current = path
        while !current.isEmpty && current != "/" {
            if removed.contains(current) {
                return true
            }
            current = (current as NSString).deletingLastPathComponent
        }
        return false
    }
}
