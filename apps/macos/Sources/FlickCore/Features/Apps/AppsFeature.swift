import Foundation

/// Installed apps in Command and Open mode. The scan runs in the background after `start`, the result is cached
/// in `apps.json`, and the list is rebuilt when a root folder's mtime changes (checked at most every 30 s, from
/// `prepare`). `query` only reads memory.
public final class AppsFeature: Feature, @unchecked Sendable {
    /// Highest score an app gets: nucleo scores are unbounded, feature items score 0 to 1. Apps are squashed into
    /// 0 to 0.9 so an exact feature keyword (1.0) outranks a fuzzy app hit while apps still order among themselves.
    public static let ceiling: Float = 0.9
    /// Hits kept per query.
    public static let candidates = 24
    private static let recheckSeconds = 30.0

    private struct State {
        var running = false
        var index: AppIndex?
        var checkedAt = Date.distantPast
        var cached: (key: String, items: [Item])?
        let matcher = FuzzyMatcher()
    }

    private let catalog: AppCatalog
    private let opener: Opener
    private let cacheFile: URL?
    private let state = Locked(State())

    /// The feature over `catalog`. `cacheFile` is `apps.json` in Application Support; `nil` keeps no cache.
    public init(catalog: AppCatalog, opener: Opener, cacheFile: URL? = nil) {
        self.catalog = catalog
        self.opener = opener
        self.cacheFile = cacheFile
    }

    /// `apps`.
    public let id = "apps"
    /// Name on the Features page.
    public let title = "Apps"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "Installed applications, searched by name."
    /// On by default.
    public let defaultEnabled = true
    /// Command and Open mode.
    public let modes: [SearchMode] = [.command, .find]
    /// No options.
    public let settingsSchema = SettingsSchema()

    public func start(_ ctx: FeatureCtx) throws {
        state.withLock { $0.running = true }
        ctx.tasks.spawn { [self] in
            if let url = cacheFile, let saved = await onBackground({ AppsFeature.readCache(url) }) {
                adopt(saved)
            }
            await refresh()
        }
    }

    public func stop() {
        state.withLock {
            $0.running = false
            $0.index = nil
            $0.cached = nil
            $0.checkedAt = .distantPast
        }
    }

    public func prepare(_ input: Input) async {
        let due = state.withLock { state -> Bool in
            guard state.running, Date().timeIntervalSince(state.checkedAt) >= AppsFeature.recheckSeconds else {
                return false
            }
            state.checkedAt = Date()
            return true
        }
        if due {
            await refresh()
        }
        _ = results(for: input)
    }

    public func query(_ input: Input) -> [Item] {
        results(for: input)
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard let path = item.payload.string("path") else { throw FeatureError.other("missing app path") }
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

    /// The current index, for the home list.
    public var index: AppIndex? {
        state.withLock { $0.index }
    }

    // MARK: matching

    /// The row of one app. `score` is 0 for the home list.
    public static func row(_ app: AppEntry, score: Float = 0) -> Item {
        var payload: [String: JSONValue] = ["path": .string(app.path)]
        if let bundleId = app.bundleId {
            payload["bundleId"] = .string(bundleId)
        }
        return Item(
            id: "app:\(app.path)", kind: .app, title: app.name, score: score, source: "apps",
            actions: [.primary, .location, .copyPath], payload: .object(payload))
    }

    /// Rows for `text`: every app at score 0 for empty text, else the best fuzzy hits scaled into 0 to `ceiling`
    /// by `max(best hit, perfect score of the query)`, one absolute scale. With no hit and a single word of four
    /// letters or more, apps with a name word one edit away score `0.3 * ceiling` (`spotifu` finds Spotify).
    public static func match(_ text: String, in index: AppIndex, matcher: FuzzyMatcher) -> [Item] {
        if text.isEmpty {
            return index.apps.map { row($0) }
        }
        let hits = matcher.topK(text, index.names, k: candidates)
        if hits.isEmpty {
            return oneEdit(text, in: index.apps)
        }
        let best = hits.reduce(Float(0)) { max($0, Float($1.score)) }
        let top = max(best, Float(matcher.perfectScore(text)))
        return hits.map { hit in
            row(index.apps[hit.index], score: top > 0 ? ceiling * Float(hit.score) / top : 0)
        }
    }

    private static func oneEdit(_ text: String, in apps: [AppEntry]) -> [Item] {
        let word = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if word.count < 4 || word.contains(where: \.isWhitespace) {
            return []
        }
        let found = apps.lazy.filter { app in
            app.name.split(whereSeparator: { !$0.isLetter && !$0.isNumber }).contains {
                KeywordMatch.oneEdit(word, String($0))
            }
        }
        return found.prefix(candidates).map { row($0, score: 0.3 * ceiling) }
    }

    private func results(for input: Input) -> [Item] {
        let key = "\(input.mode.rawValue)\u{1}\(input.text)"
        return state.withLock { state in
            if let cached = state.cached, cached.key == key {
                return cached.items
            }
            guard state.running, let index = state.index else { return [] }
            let items = AppsFeature.match(input.text, in: index, matcher: state.matcher)
            state.cached = (key, items)
            return items
        }
    }

    // MARK: scanning

    private static func readCache(_ url: URL) -> AppIndex? {
        (try? Data(contentsOf: url)).flatMap { AppIndex(decoding: $0) }
    }

    private func adopt(_ index: AppIndex) {
        state.withLock { state in
            if state.running {
                state.index = index
                state.cached = nil
            }
        }
    }

    /// Rescans when a root's stamp changed, then keeps the cache file current.
    private func refresh() async {
        let source = self.catalog
        let current = await onBackground { source.stamps() }
        if let known = index, !known.isStale(against: current) {
            return
        }
        if Task.isCancelled {
            return
        }
        let fresh = await onBackground { AppIndex(apps: source.scan(), stamps: current) }
        if Task.isCancelled {
            return
        }
        adopt(fresh)
        if let url = cacheFile {
            // A cache that cannot be written only costs a rescan at the next start.
            await onBackground {
                if let data = try? fresh.encoded() {
                    try? AtomicFile.write(data, to: url)
                }
            }
        }
    }
}
