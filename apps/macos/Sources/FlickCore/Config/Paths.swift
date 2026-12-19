import Foundation

/// Where Flick keeps its files. `~/Library/Application Support/Flick` holds the config, the store, the snippets
/// and the imported themes; `~/Library/Logs/Flick` holds the log.
public struct Paths: Equatable, Sendable {
    /// The folder the paths are under; the user's home folder unless a test passes another.
    public let home: URL

    /// Paths under `home`.
    public init(home: URL = FileManager.default.homeDirectoryForCurrentUser) {
        self.home = home
    }

    /// `~/Library/Application Support/Flick`.
    public var supportDirectory: URL {
        home.appendingPathComponent("Library/Application Support", isDirectory: true)
            .appendingPathComponent(Brand.displayName, isDirectory: true)
    }

    /// `config.toml`, the same file format as the Windows app.
    public var config: URL { supportDirectory.appendingPathComponent("config.toml") }

    /// Where a config that could not be read is moved to.
    public var configAside: URL { supportDirectory.appendingPathComponent("config.toml.bad") }

    /// The SQLite store.
    public var store: URL { supportDirectory.appendingPathComponent("store.db") }

    /// `snippets.toml`, beside the config.
    public var snippets: URL { supportDirectory.appendingPathComponent("snippets.toml") }

    /// Imported themes, saved as `<slug>.json`.
    public var themes: URL { supportDirectory.appendingPathComponent("themes", isDirectory: true) }

    /// `~/Library/Caches/<bundle id>`: files Flick can fetch again.
    public var cacheDirectory: URL {
        home.appendingPathComponent("Library/Caches", isDirectory: true)
            .appendingPathComponent(Brand.bundleId, isDirectory: true)
    }

    /// The modes whose one-time prefix hint was shown, as mode ids separated by commas.
    public var prefixHints: URL { supportDirectory.appendingPathComponent("prefix-hints") }

    /// The model index cache.
    public var models: URL { cacheDirectory.appendingPathComponent("models.json") }

    /// `~/Library/Logs/Flick`.
    public var logsDirectory: URL {
        home.appendingPathComponent("Library/Logs", isDirectory: true)
            .appendingPathComponent(Brand.displayName, isDirectory: true)
    }

    /// The log file.
    public var log: URL { logsDirectory.appendingPathComponent("app.log") }
}
