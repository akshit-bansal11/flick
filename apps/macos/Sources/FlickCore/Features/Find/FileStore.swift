import Foundation

/// A folder tree to index.
public struct FileRoot: Equatable, Sendable {
    /// Id stored on every entry under this root.
    public var id: UInt8
    /// Absolute folder path.
    public var path: String
    /// Display label.
    public var label: String

    /// A root with these values.
    public init(id: UInt8, path: String, label: String) {
        self.id = id
        self.path = path
        self.label = label
    }
}

/// Parent index marking a root entry.
let noParent = UInt32.max

/// Most entries a store holds, so a scan of a huge drive cannot use all memory.
public let maxIndexedFiles = 1_000_000

/// Collects entries during a scan. Parents are pushed before their children.
struct FileStoreBuilder {
    private(set) var names: [String] = []
    private(set) var parents: [UInt32] = []
    private(set) var isDir: [Bool] = []
    private(set) var rootIds: [UInt8] = []
    private(set) var minutes: [UInt32] = []

    var count: Int { names.count }

    /// Appends an entry and returns its index; `nil` once the store is full or the name is too long to keep.
    mutating func push(
        name: String, parent: UInt32, isDir dir: Bool, minutes modified: UInt32, root: UInt8
    ) -> UInt32? {
        guard names.count < maxIndexedFiles, name.utf8.count <= Int(UInt16.max) else { return nil }
        names.append(name)
        parents.append(parent)
        isDir.append(dir)
        rootIds.append(root)
        minutes.append(modified)
        return UInt32(names.count - 1)
    }

    func finish(roots: [FileRoot]) -> FileStore {
        FileStore(
            roots: roots, names: names, parents: parents, isDir: isDir, rootIds: rootIds, minutes: minutes)
    }
}

/// An immutable set of indexed files and folders, held as parallel arrays, plus what Find needs to match fast: the
/// names converted once for the matcher and one 64-bit letter set per name that rules most names out in one AND.
public struct FileStore: Sendable {
    /// Scan roots.
    public let roots: [FileRoot]
    let names: [String]
    let parents: [UInt32]
    let isDir: [Bool]
    let rootIds: [UInt8]
    let minutes: [UInt32]
    let match: MatchIndex
    let letters: [UInt64]

    /// An empty store.
    public static let empty = FileStore(roots: [], names: [], parents: [], isDir: [], rootIds: [], minutes: [])

    init(roots: [FileRoot], names: [String], parents: [UInt32], isDir: [Bool], rootIds: [UInt8], minutes: [UInt32]) {
        self.roots = roots
        self.names = names
        self.parents = parents
        self.isDir = isDir
        self.rootIds = rootIds
        self.minutes = minutes
        match = MatchIndex(names)
        letters = names.map(FileStore.letterSet)
    }

    /// Number of entries.
    public var count: Int { names.count }

    /// The name of entry `index`.
    public func name(_ index: Int) -> String { names[index] }

    /// Whether entry `index` is a folder.
    public func isDirectory(_ index: Int) -> Bool { isDir[index] }

    /// The root id of entry `index`.
    public func rootId(_ index: Int) -> UInt8 { rootIds[index] }

    /// The modified time of entry `index` in minutes since 1970.
    public func modifiedMinutes(_ index: Int) -> UInt32 { minutes[index] }

    /// The index of the parent of entry `index`, `nil` for a root.
    public func parent(_ index: Int) -> Int? {
        parents[index] == noParent ? nil : Int(parents[index])
    }

    /// The full path of entry `index`, from its parents. A root's name is its own path.
    public func path(_ index: Int) -> String {
        var chain: [String] = []
        var current: Int? = index
        while let at = current, chain.count < 4096 {
            chain.append(names[at])
            current = parent(at)
        }
        return chain.reversed().joined(separator: "/")
    }

    /// The path of the folder holding entry `index`.
    public func parentPath(_ index: Int) -> String {
        parent(index).map(path) ?? (path(index) as NSString).deletingLastPathComponent
    }

    /// The letters and digits of `name` as bits (a to z, 0 to 9, ignoring case). A name with a non-ASCII character
    /// gets every bit, because diacritic folding can make it match any letter.
    static func letterSet(_ name: String) -> UInt64 {
        var set: UInt64 = 0
        for byte in name.utf8 {
            switch byte {
            case 97...122: set |= 1 << UInt64(byte - 97)
            case 65...90: set |= 1 << UInt64(byte - 65)
            case 48...57: set |= 1 << UInt64(26 + byte - 48)
            case 128...255: return .max
            default: break
            }
        }
        return set
    }
}

extension FileStore {
    /// The bit of one scalar in a letter set; 0 for anything but an ASCII letter or digit.
    static func letterBit(_ scalar: UInt32) -> UInt64 {
        switch scalar {
        case 97...122: return 1 << UInt64(scalar - 97)
        case 65...90: return 1 << UInt64(scalar - 65)
        case 48...57: return 1 << UInt64(26 + scalar - 48)
        default: return 0
        }
    }
}
