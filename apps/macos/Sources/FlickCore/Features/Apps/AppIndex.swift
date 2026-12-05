import Foundation

/// The installed apps, the stamps of the folders they were read from, and the names prepared for matching. Immutable:
/// a rescan builds a new one.
public struct AppIndex: Sendable {
    /// The cache file layout, saved as `apps.json`.
    private struct Saved: Codable {
        static let version = 1
        var version: Int
        var stamps: [AppRootStamp]
        var apps: [AppEntry]
    }

    /// The apps, sorted by name.
    public let apps: [AppEntry]
    /// Folder stamps at scan time.
    public let stamps: [AppRootStamp]
    /// The names converted once, so a keystroke only compares numbers.
    let names: MatchIndex
    private let positions: [String: Int]

    /// An index over `apps`.
    public init(apps: [AppEntry], stamps: [AppRootStamp]) {
        self.apps = apps
        self.stamps = stamps
        names = MatchIndex(apps.map(\.name))
        var positions: [String: Int] = [:]
        for (at, app) in apps.enumerated() where positions[app.path] == nil {
            positions[app.path] = at
        }
        self.positions = positions
    }

    /// The app whose bundle is at `path`.
    public func app(at path: String) -> AppEntry? {
        positions[path].map { apps[$0] }
    }

    /// True when a folder gained or lost an entry since this index was scanned.
    public func isStale(against current: [AppRootStamp]) -> Bool {
        stamps != current
    }

    /// The cache file content.
    public func encoded() throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        return try encoder.encode(Saved(version: Saved.version, stamps: stamps, apps: apps))
    }

    /// An index read from cache content; `nil` for another version or damaged data (the caller rescans).
    public init?(decoding data: Data) {
        guard let saved = try? JSONDecoder().decode(Saved.self, from: data), saved.version == Saved.version else {
            return nil
        }
        self.init(apps: saved.apps, stamps: saved.stamps)
    }
}
