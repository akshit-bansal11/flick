import Foundation

/// A recently used file or folder, as the platform reports it.
public struct RecentFile: Equatable, Sendable {
    /// Absolute path.
    public var path: String
    /// True for a folder.
    public var isDirectory: Bool

    /// A recent file with these values.
    public init(path: String, isDirectory: Bool) {
        self.path = path
        self.isDirectory = isDirectory
    }
}

/// Where recent files come from: Spotlight's last-used dates in the app, a fake in tests.
public protocol RecentSource: Sendable {
    /// At most `limit` recently used files, newest first.
    func newest(_ limit: Int) async -> [RecentFile]
}

/// Recently used files on top of the Open (`/`) list (`crates/features/src/recent/mod.rs`): the newest 300 are
/// cached and the three newest whose name contains every typed word are shown. The list loads in the feature's task
/// scope, at start and again from `prepare` when it is older than `reloadMs`; `query` only reads the cache. Off
/// holds no cache.
public final class RecentFeature: Feature, @unchecked Sendable {
    /// Files kept in the cache.
    static let keep = 300
    /// Rows shown at most.
    static let shown = 3
    /// Score of the newest row; each rank costs 0.01, so recent rows sort ahead of files.
    static let topScore: Float = 2.0
    /// Shortest gap between two loads, in milliseconds.
    static let reloadMs: Int64 = 30_000

    private struct Entry {
        let file: RecentFile
        /// Lower-cased file name as UTF-8.
        let name: [UInt8]
    }

    private struct State {
        /// The scope of the running start; `nil` while off.
        var scope: TaskScope?
        /// Newest first.
        var entries: [Entry] = []
        /// When the last load started, Unix ms.
        var loadedAt: Int64?
    }

    private let source: RecentSource
    private let opener: Opener
    private let clock: UnixClock
    private let state = Locked(State())

    /// The feature reading recent files from `source`, opening them with `opener`, timing reloads on `clock`.
    public init(source: RecentSource, opener: Opener, clock: UnixClock = SystemUnixClock()) {
        self.source = source
        self.opener = opener
        self.clock = clock
    }

    /// `recent`.
    public let id = "recent"
    /// Name on the Features page.
    public let title = "Recent files"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "Show the files you opened lately at the top of Open when their name matches."
    /// On by default.
    public let defaultEnabled = true
    /// Open only.
    public let modes: [SearchMode] = [.find]
    /// No options.
    public let settingsSchema = SettingsSchema()

    public func start(_ ctx: FeatureCtx) throws {
        state.withLock { $0 = State(scope: ctx.tasks) }
        reloadIfStale()
    }

    public func stop() {
        state.withLock { $0 = State() }
    }

    public func prepare(_ input: Input) async {
        if !input.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            reloadIfStale()
        }
    }

    /// Starts a load in the feature's scope unless one started less than `reloadMs` ago.
    private func reloadIfStale() {
        let now = clock.unixMs()
        let scope: TaskScope? = state.withLock { state in
            guard let scope = state.scope, state.loadedAt.map({ now - $0 >= RecentFeature.reloadMs }) ?? true else {
                return nil
            }
            state.loadedAt = now
            return scope
        }
        guard let scope else { return }
        let source = self.source
        scope.spawn { [weak self] in
            let files = await source.newest(RecentFeature.keep)
            self?.store(files, from: scope)
        }
    }

    /// Keeps `files` unless the feature was stopped (or restarted) while they loaded.
    private func store(_ files: [RecentFile], from scope: TaskScope) {
        let entries = files.prefix(RecentFeature.keep).map { file in
            Entry(file: file, name: Array(URL(fileURLWithPath: file.path).lastPathComponent.lowercased().utf8))
        }
        state.withLock { state in
            if state.scope === scope {
                state.entries = entries
            }
        }
    }

    /// Number of cached files.
    var cached: Int { state.withLock { $0.entries.count } }

    public func query(_ input: Input) -> [Item] {
        let words = input.text.lowercased().split(whereSeparator: \.isWhitespace).map { Array($0.utf8) }
        if words.isEmpty {
            return []
        }
        let entries = state.withLock { $0.entries }
        var rows: [Item] = []
        for entry in entries where words.allSatisfy({ ByteSearch.contains(entry.name, $0) }) {
            var row = FileItems.row(
                path: entry.file.path, isDirectory: entry.file.isDirectory,
                score: RecentFeature.topScore - 0.01 * Float(rows.count))
            row.source = id
            rows.append(row)
            if rows.count == RecentFeature.shown {
                break
            }
        }
        return rows
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard let path = item.payload.string("path") else { throw FeatureError.other("no recent file") }
        switch action.kind {
        case .primary:
            do {
                try opener.open(path: path)
            } catch {
                throw FeatureError.other("Could not open the file: \(String(describing: error))")
            }
            return .hideLauncher
        case .location:
            opener.reveal(path: path)
            return .hideLauncher
        case .copyPath:
            opener.copy(path)
            return .copied
        default:
            throw FeatureError.other("unsupported action")
        }
    }
}
