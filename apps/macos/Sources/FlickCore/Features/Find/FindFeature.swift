import Foundation

/// File search for Open mode (`/`). A background scan builds the index (a snapshot on disk makes the next start
/// instant), a file watcher keeps it current, and `stop` ends both: off means no scan, no stream, no memory held.
/// The match itself runs in `prepare`; `query` only reads its result.
public final class FindFeature: Feature, @unchecked Sendable {
    /// What the feature needs from the machine besides the disk it scans.
    public struct Environment: Sendable {
        /// The user's home folder.
        public var home: String
        /// `index-files.bin` in Application Support, or `nil` to keep no snapshot.
        public var snapshotFile: URL?
        /// The mounted external volumes (listed lazily, off the keystroke path).
        public var volumes: @Sendable () -> [String]
        /// The change watcher, or `nil` for none.
        public var watcher: FileWatcher?

        /// An environment with these values.
        public init(
            home: String, snapshotFile: URL? = nil, volumes: @escaping @Sendable () -> [String] = { [] },
            watcher: FileWatcher? = nil
        ) {
            self.home = home
            self.snapshotFile = snapshotFile
            self.volumes = volumes
            self.watcher = watcher
        }
    }

    /// Hits fetched per query.
    public static let fetch = 20
    private static let snapshotMaxAge: TimeInterval = 3600
    private static let rescanAfterChanges = 2000
    private static let rescanSpacing: TimeInterval = 300

    private struct State {
        var running = false
        var generation = 0
        var scope: TaskScope?
        var watch: FileWatchHandle?
        var scanning = false
        var scannedAt = Date.distantPast
        var cached: (key: String, items: [Item])?
    }

    private let opener: Opener
    private let environment: Environment
    private let state = Locked(State())
    /// The index; tests and Natural-language find read it directly.
    public let index = FileIndex()

    /// The feature over `environment`.
    public init(opener: Opener, environment: Environment) {
        self.opener = opener
        self.environment = environment
    }

    /// `find`.
    public let id = "files"
    /// Name on the Features page.
    public let title = "Files"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "Find files and folders by name in your folders."
    /// On by default.
    public let defaultEnabled = true
    /// Open mode.
    public let modes: [SearchMode] = [.find]
    /// No options here: the folders live under `[modes.find]`.
    public let settingsSchema = SettingsSchema()

    public func start(_ ctx: FeatureCtx) throws {
        let config = ctx.config.current
        guard config.modes.find.enabled else { return }
        let skip = SkipMatcher(entries: SkipMatcher.builtin + config.apps.skip)
        let mode = config.modes.find
        let generation = state.withLock { state -> Int in
            state.running = true
            state.generation += 1
            state.scope = ctx.tasks
            return state.generation
        }
        ctx.tasks.spawn { [self] in
            await build(mode, skip, generation)
        }
    }

    public func stop() {
        let handle = state.withLock { state -> FileWatchHandle? in
            state.running = false
            state.generation += 1
            state.scope = nil
            state.cached = nil
            state.scanning = false
            defer { state.watch = nil }
            return state.watch
        }
        handle?.stop()
        index.clear()
    }

    public func prepare(_ input: Input) async {
        let text = input.text.trimmingCharacters(in: .whitespaces)
        guard input.mode == .find, !text.isEmpty, state.withLock({ $0.running }) else { return }
        let files = index
        let hits = await onBackground { files.find(FindQuery(text: text, limit: FindFeature.fetch)) }
        if Task.isCancelled {
            return
        }
        let items = hits.map { FileItems.row($0) }
        state.withLock { state in
            if state.running {
                state.cached = (text, items)
            }
        }
    }

    public func query(_ input: Input) -> [Item] {
        let text = input.text.trimmingCharacters(in: .whitespaces)
        return state.withLock { state in
            guard input.mode == .find, state.running, let cached = state.cached, cached.key == text else { return [] }
            return cached.items
        }
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard let path = item.payload.string("path") else { throw FeatureError.other("missing file path") }
        switch action.kind {
        case .primary:
            try opener.open(path: path)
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

    // MARK: building

    private func isCurrent(_ generation: Int) -> Bool {
        state.withLock { $0.running && $0.generation == generation }
    }

    private func build(_ mode: FindMode, _ skip: SkipMatcher, _ generation: Int) async {
        let host = self.environment
        let roots = await onBackground {
            FindRoots.resolve(mode, home: host.home, volumes: mode.includeDrives ? host.volumes() : [])
        }
        guard isCurrent(generation) else { return }
        var fresh = false
        if let file = environment.snapshotFile {
            let saved = await onBackground { FindFeature.readSnapshot(file) }
            if let (store, age) = saved, store.roots == roots, isCurrent(generation) {
                index.replace(store)
                fresh = age < FindFeature.snapshotMaxAge
            }
        }
        startWatching(roots, skip, generation)
        if !fresh {
            await rescan(roots, skip, generation)
        }
    }

    private static func readSnapshot(_ file: URL) -> (FileStore, TimeInterval)? {
        guard let data = try? Data(contentsOf: file), let store = FileSnapshot.decode(data) else { return nil }
        let saved = (try? FileManager.default.attributesOfItem(atPath: file.path)[.modificationDate]) as? Date
        return (store, saved.map { Date().timeIntervalSince($0) } ?? .infinity)
    }

    /// Scans in the background and publishes the result unless the feature stopped meanwhile.
    private func rescan(_ roots: [FileRoot], _ skip: SkipMatcher, _ generation: Int) async {
        let started = state.withLock { state -> Bool in
            guard state.running, state.generation == generation, !state.scanning else { return false }
            state.scanning = true
            return true
        }
        guard started else { return }
        let scanned = await onBackground { [self] in
            FileScanner.scan(roots: roots, skip: skip, isCancelled: { !isCurrent(generation) })
        }
        let current = state.withLock { state -> Bool in
            state.scanning = false
            state.scannedAt = Date()
            return state.running && state.generation == generation
        }
        guard current, let store = scanned else { return }
        index.replace(store)
        if let file = environment.snapshotFile {
            // A snapshot that cannot be written only costs a scan at the next start.
            await onBackground { try? AtomicFile.write(FileSnapshot.encode(store), to: file) }
        }
    }

    // MARK: watching

    private func startWatching(_ roots: [FileRoot], _ skip: SkipMatcher, _ generation: Int) {
        guard let watcher = environment.watcher, !roots.isEmpty else { return }
        let stream = watcher.watch(roots.map { $0.path }) { [self] events in
            handle(events, roots, skip, generation)
        }
        guard let stream else { return }
        let kept = state.withLock { state -> Bool in
            guard state.running, state.generation == generation else { return false }
            state.watch = stream
            return true
        }
        if !kept {
            stream.stop()
        }
    }

    private func handle(_ events: [FsEvent], _ roots: [FileRoot], _ skip: SkipMatcher, _ generation: Int) {
        guard isCurrent(generation) else { return }
        var changes: [FileChange] = []
        var overflow = false
        for event in events {
            overflow = overflow || event.overflow
            if let change = FindFeature.change(for: event.path, roots: roots, skip: skip) {
                changes.append(change)
            }
        }
        index.apply(changes)
        let due = state.withLock { state -> TaskScope? in
            let spaced = Date().timeIntervalSince(state.scannedAt) >= FindFeature.rescanSpacing
            let heavy = overflow || index.pendingChanges >= FindFeature.rescanAfterChanges
            return state.running && heavy && spaced && !state.scanning ? state.scope : nil
        }
        // ponytail: a burst of changes triggers one full rescan, at most every five minutes; patching the
        // snapshot in place would avoid the walk.
        due?.spawn { [self] in
            await rescan(roots, skip, generation)
        }
    }

    /// What a watcher event means for the index: the entry now at `path`, or its removal. `nil` for a path outside
    /// the roots, a hidden or excluded one, or a root itself.
    static func change(for path: String, roots: [FileRoot], skip: SkipMatcher) -> FileChange? {
        guard let root = roots.filter({ path.hasPrefix($0.path + "/") }).max(by: { $0.path.count < $1.path.count })
        else { return nil }
        let parts = path.dropFirst(root.path.count + 1).split(separator: "/").map(String.init)
        guard !parts.isEmpty, !parts.contains(where: { $0.hasPrefix(".") }) else { return nil }
        for at in 0..<(parts.count - 1) where skip.excludes(parents: Array(parts[..<at]), name: parts[at]) {
            return nil
        }
        var isFolder: ObjCBool = false
        guard FileManager.default.fileExists(atPath: path, isDirectory: &isFolder) else { return .remove(path: path) }
        let keys: Set<URLResourceKey> = [.isPackageKey, .contentModificationDateKey]
        let values = try? URL(fileURLWithPath: path).resourceValues(forKeys: keys)
        let isDir = isFolder.boolValue && !(values?.isPackage ?? false)
        if isDir && skip.excludes(parents: Array(parts.dropLast()), name: parts[parts.count - 1]) {
            return nil
        }
        let seconds = values?.contentModificationDate?.timeIntervalSince1970 ?? 0
        return .upsert(path: path, isDir: isDir, minutes: UInt32(clamping: Int(max(seconds, 0) / 60)), root: root.id)
    }
}
