import Foundation

/// Lifecycle state of one feature.
public enum FeatureState: String, Sendable {
    /// Known, not yet started or stopped by config.
    case registered
    /// `start()` running.
    case starting
    /// Started; queried on every keystroke.
    case running
    /// `stop()` running.
    case stopping
    /// Off; holds no tasks.
    case stopped
    /// `start()` failed; skipped by `queryAll`.
    case failed
}

/// What the Features page shows for one feature.
public struct FeatureView: Equatable, Sendable {
    /// Feature id.
    public var id: String
    /// Title.
    public var title: String
    /// Version tag.
    public var versionTag: String
    /// One-line description.
    public var summary: String
    /// True when on (running, starting or failed to start).
    public var enabled: Bool
    /// Lifecycle state.
    public var status: FeatureState
    /// Start error, if failed.
    public var error: String?
    /// Options schema.
    public var schema: SettingsSchema
    /// Current `[features.<id>]` table.
    public var options: TomlTable
}

/// Which features a query draws from.
public enum FeatureSel: Equatable, Sendable {
    /// No feature.
    case none
    /// Every running feature whose modes include the request mode.
    case all
    /// Only the listed feature ids (still filtered by mode and running state).
    case ids([String])

    fileprivate func picks(_ feature: Feature, _ input: Input) -> Bool {
        let selected: Bool
        switch self {
        case .none: selected = false
        case .all: selected = true
        case .ids(let ids): selected = ids.contains(feature.id)
        }
        return selected && feature.modes.contains(input.mode)
    }
}

/// Owns all features. Toggles are serialized by the actor; the keystroke path reads a lock-protected snapshot of
/// the running features and never awaits.
public actor Registry {
    private struct Entry {
        let feature: Feature
        var state = FeatureState.registered
        var scope: TaskScope?
        var error: String?
    }

    private final class Snapshot: @unchecked Sendable {
        private let lock = NSLock()
        private var running: [Feature] = []
        private var ids: [String] = []

        var features: [Feature] {
            lock.lock()
            defer { lock.unlock() }
            return running
        }

        var known: [String] {
            lock.lock()
            defer { lock.unlock() }
            return ids
        }

        func setRunning(_ features: [Feature]) {
            lock.lock()
            running = features
            lock.unlock()
        }

        func add(_ id: String) {
            lock.lock()
            ids.append(id)
            lock.unlock()
        }
    }

    private var entries: [Entry] = []
    private nonisolated let snapshot = Snapshot()

    /// An empty registry.
    public init() {}

    private static func wanted(_ config: Config, _ feature: Feature) -> Bool {
        config.features[feature.id]?["enabled"]?.bool ?? feature.defaultEnabled
    }

    private func publish() {
        snapshot.setRunning(entries.filter { $0.state == .running }.map(\.feature))
    }

    private func index(of id: String) throws -> Int {
        guard let at = entries.firstIndex(where: { $0.feature.id == id }) else { throw FeatureError.unknown(id) }
        return at
    }

    /// Runs `start()` in a fresh child scope. A failed start has its scope shut down.
    private func start(_ at: Int, _ ctx: FeatureCtx) async {
        entries[at].state = .starting
        let scope = ctx.tasks.child()
        var scoped = ctx
        scoped.tasks = scope
        do {
            try entries[at].feature.start(scoped)
            entries[at].state = .running
            entries[at].scope = scope
            entries[at].error = nil
        } catch {
            entries[at].state = .failed
            entries[at].error = "\(error)"
            await scope.shutdown()
        }
    }

    private func stop(_ at: Int) async {
        entries[at].state = .stopping
        entries[at].feature.stop()
        if let scope = entries[at].scope {
            entries[at].scope = nil
            await scope.shutdown()
        }
        entries[at].error = nil
        entries[at].state = .stopped
    }

    /// Starts a feature again after a restart's stop, unless it was switched off while stopping: the stop awaits, so
    /// `setEnabled(false)` can run in between and finds it `stopping` (off means stopped).
    private func startIfWanted(_ at: Int, _ ctx: FeatureCtx) async {
        guard Registry.wanted(ctx.config.current, entries[at].feature) else { return }
        await start(at, ctx)
    }

    /// Adds a feature in the `registered` state.
    public func register(_ feature: Feature) {
        snapshot.add(feature.id)
        entries.append(Entry(feature: feature))
    }

    /// Starts features the config enables and stops those it disables. Failed features are left alone unless
    /// disabled.
    public func applyConfig(_ config: Config, _ ctx: FeatureCtx) async {
        for at in entries.indices {
            let want = Registry.wanted(config, entries[at].feature)
            switch (want, entries[at].state) {
            case (true, .registered), (true, .stopped): await start(at, ctx)
            case (false, .running), (false, .failed): await stop(at)
            case (false, .registered): entries[at].state = .stopped
            default: break
            }
        }
        publish()
    }

    /// Turns one feature on or off. Returns the updated config for the caller to persist.
    @discardableResult
    public func setEnabled(_ id: String, _ on: Bool, _ ctx: FeatureCtx) async throws -> Config {
        let at = try index(of: id)
        let config = ctx.config.update { config in
            var table = config.features[id] ?? TomlTable()
            table["enabled"] = .bool(on)
            config.features[id] = table
        }
        switch (on, entries[at].state) {
        case (true, .registered), (true, .stopped), (true, .failed): await start(at, ctx)
        case (false, .running), (false, .failed): await stop(at)
        case (false, .registered): entries[at].state = .stopped
        default: break
        }
        publish()
        return config
    }

    /// Validates and applies new options (`enabled` is kept). Restarts only when the feature says so. Returns the
    /// updated config for the caller to persist.
    @discardableResult
    public func setOptions(_ id: String, _ options: TomlTable, _ ctx: FeatureCtx) async throws -> Config {
        let at = try index(of: id)
        var table = options
        try SchemaCheck.validate(entries[at].feature.settingsSchema, table)
        let old = ctx.options(id)
        if let enabled = old["enabled"] {
            table["enabled"] = enabled
        }
        let changed = Set(old.keys).union(table.keys).filter { old[$0] != table[$0] }.sorted()
        let config = ctx.config.update { $0.features[id] = table }
        if entries[at].state == .running && entries[at].feature.needsRestart(for: changed) {
            await stop(at)
            await startIfWanted(at, ctx)
        }
        publish()
        return config
    }

    /// Stops then starts a running feature so it reads the config again (Find after its folders change, a
    /// rebuilt index). Nothing happens to a feature that is off.
    public func restart(_ id: String, _ ctx: FeatureCtx) async throws {
        let at = try index(of: id)
        guard entries[at].state == .running else { return }
        await stop(at)
        await startIfWanted(at, ctx)
        publish()
    }

    /// Whether a feature with this id is registered (running, stopped or failed). Lock-free.
    public nonisolated func knows(_ id: String) -> Bool {
        snapshot.known.contains(id)
    }

    /// Items from running features whose modes include `input.mode` and that `sel` selects. Sync.
    public nonisolated func querySel(_ input: Input, _ sel: FeatureSel) -> [Item] {
        snapshot.features.filter { sel.picks($0, input) }.flatMap { $0.query(input) }
    }

    /// Awaits `prepare` on the features `querySel` would ask, so their I/O is done before it.
    public nonisolated func prepareSel(_ input: Input, _ sel: FeatureSel) async {
        for feature in snapshot.features where sel.picks(feature, input) {
            await feature.prepare(input)
        }
    }

    /// Items from all running features whose modes include `input.mode`.
    public nonisolated func queryAll(_ input: Input) -> [Item] {
        querySel(input, .all)
    }

    /// Sum of running features' rank boosts for `item`.
    public nonisolated func rankBoostAll(_ input: Input, _ item: Item) -> Float {
        snapshot.features.filter { $0.modes.contains(input.mode) }.reduce(0) { $0 + $1.rankBoost(input, item) }
    }

    /// Tells running features the user chose `item`.
    public nonisolated func onChosenAll(_ input: Input, _ item: Item) {
        for feature in snapshot.features {
            feature.onChosen(input, item)
        }
    }

    /// Ids of the running features, in registration order. Lock-free.
    public nonisolated func runningIds() -> [String] {
        snapshot.features.map(\.id)
    }

    /// Looks up a running feature by id, for `execute`.
    public nonisolated func get(_ id: String) -> Feature? {
        snapshot.features.first { $0.id == id }
    }

    /// One view per feature, in registration order.
    public func views(_ config: Config) -> [FeatureView] {
        entries.map { entry in
            FeatureView(
                id: entry.feature.id, title: entry.feature.title, versionTag: entry.feature.versionTag,
                summary: entry.feature.summary,
                enabled: [.running, .starting, .failed].contains(entry.state), status: entry.state,
                error: entry.error, schema: entry.feature.settingsSchema,
                options: config.features[entry.feature.id] ?? TomlTable())
        }
    }

    /// `(running, total)`.
    public func onCount() -> (running: Int, total: Int) {
        (entries.filter { $0.state == .running }.count, entries.count)
    }

    /// Stops every feature (app quit).
    public func stopAll() async {
        for at in entries.indices where [.running, .failed].contains(entries[at].state) {
            await stop(at)
        }
        publish()
    }
}
