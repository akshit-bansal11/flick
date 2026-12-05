import Foundation

/// One path the file system reported as changed.
public struct FsEvent: Equatable, Sendable {
    /// The path that changed.
    public var path: String
    /// True when events were dropped or a whole tree changed, so the index must be rebuilt rather than patched.
    public var overflow: Bool

    /// An event with these values.
    public init(path: String, overflow: Bool = false) {
        self.path = path
        self.overflow = overflow
    }
}

/// A running watch. Stopping ends the stream; stopping twice is harmless.
public protocol FileWatchHandle: AnyObject, Sendable {
    /// Ends the watch and releases everything it holds.
    func stop()
}

/// Reports changes under folders. The app implements it with FSEvents; tests pass a fake.
public protocol FileWatcher: Sendable {
    /// Starts watching `paths` and calls `onEvents` with each batch, on a background queue. `nil` when the watch
    /// could not start.
    func watch(_ paths: [String], onEvents: @escaping @Sendable ([FsEvent]) -> Void) -> FileWatchHandle?
}
