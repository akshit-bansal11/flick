import Foundation

/// The mtime of one folder apps are looked for in. A changed stamp means the folder gained or lost an entry.
public struct AppRootStamp: Codable, Equatable, Sendable {
    /// Folder path.
    public var path: String
    /// Modification time in seconds since 1970, 0 when the folder is missing.
    public var mtime: Double

    /// A stamp with these values.
    public init(path: String, mtime: Double) {
        self.path = path
        self.mtime = mtime
    }
}

/// Where the installed apps come from. The app reads the disk; tests pass a fake.
public protocol AppCatalog: Sendable {
    /// The current stamp of every root. Cheap: one `stat` per root.
    func stamps() -> [AppRootStamp]
    /// Scans every root for application bundles. Blocking: call it off the keystroke path.
    func scan() -> [AppEntry]
}
