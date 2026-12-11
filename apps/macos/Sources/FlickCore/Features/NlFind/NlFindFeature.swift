import Foundation

/// The natural-language finder (ADR-005). A plain-language phrase typed after `/` is parsed offline, matched against
/// the file index, and opened only when the winner is clear and of an allowlisted type. Otherwise the engines the
/// user turned on may pick (they get file names and folders only, never contents), else the ranked candidates are
/// listed. Nothing here runs on the keystroke path except the cheap `isNatural` check in `query`.
public final class NlFindFeature: Feature, @unchecked Sendable {
    /// Lowest fuzzy score the parser alone may open.
    public static let autoMinScore: UInt32 = 80
    /// The winner must beat the runner-up by this factor to open.
    public static let lead = 1.1
    /// Hits fetched per root.
    static let fetch = 20
    /// Hits fetched when a known folder has no root of its own and the result is filtered by path.
    static let fetchUnrooted = 400

    private struct State {
        var running = false
        var store: Store?
        var config: ConfigBox?
    }

    private let index: FileIndex
    private let opener: Opener
    private let home: String
    private let today: @Sendable () -> CivilDate
    private let engines: @Sendable (Config) -> [DecisionEngine]
    private let realFile: @Sendable (String) -> String?
    private let state = Locked(State())

    /// The finder over `index`. `today` supplies the current day; `engines` builds the engines the config enabled
    /// (`DecisionEngines.build`). `realFile` is the auto-open gate (`autoOpenTarget`); tests replace it.
    public init(
        index: FileIndex, opener: Opener, home: String, today: @escaping @Sendable () -> CivilDate = NlFindFeature.now,
        engines: @escaping @Sendable (Config) -> [DecisionEngine] = { _ in [] },
        realFile: @escaping @Sendable (String) -> String? = { NlFindFeature.autoOpenTarget($0) }
    ) {
        self.index = index
        self.opener = opener
        self.home = home
        self.today = today
        self.engines = engines
        self.realFile = realFile
    }

    /// Today in the local time zone.
    public static let now: @Sendable () -> CivilDate = {
        let parts = Calendar.current.dateComponents([.year, .month, .day], from: Date())
        return CivilDate(parts.year ?? 1970, parts.month ?? 1, parts.day ?? 1)
    }

    /// `nlfind`.
    public let id = "nlfind"
    /// Name on the Features page.
    public let title = "Natural-language finder"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "Find files by describing them. Opens only a clear winner of a safe type."
    /// On by default.
    public let defaultEnabled = true
    /// Open mode.
    public let modes: [SearchMode] = [.find]
    /// The engine options live on the Decision engine page.
    public let settingsSchema = SettingsSchema()

    public func start(_ ctx: FeatureCtx) throws {
        state.withLock {
            $0.running = true
            $0.store = ctx.store
            $0.config = ctx.config
        }
    }

    public func stop() {
        state.withLock {
            $0.running = false
            $0.store = nil
            $0.config = nil
        }
    }

    public func query(_ input: Input) -> [Item] {
        let text = input.text.trimmingCharacters(in: .whitespaces)
        guard input.mode == .find, NlParser.isNatural(text), state.withLock({ $0.running }) else { return [] }
        return [
            Item(
                id: "nlfind:run", kind: .command, title: "Find: \(text)", subtitle: "Plain-language search · Enter",
                score: 1.0, source: "nlfind", actions: [.primary], payload: .object(["text": .string(text)]))
        ]
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        let (store, live) = state.withLock { ($0.store, $0.config) }
        guard let live else { throw FeatureError.other("natural-language finder is off") }
        guard let text = item.payload.string("text") else { throw FeatureError.other("missing phrase") }
        let settings = live.current
        return try await resolve(
            text, store: store, engines: engines(settings), threshold: settings.decision.threshold,
            maxCandidates: Int(settings.decision.candidates))
    }

    // MARK: resolving

    private static func cacheKey(_ text: String) -> String {
        text.split(whereSeparator: \.isWhitespace).map { $0.lowercased() }.joined(separator: " ")
    }

    private static func ext(of hit: FileHit) -> String {
        hit.isDir ? "" : (hit.name as NSString).pathExtension
    }

    /// Stage 1: a clear, allowlisted winner.
    static func clearWinner(_ hits: [FileHit]) -> Bool {
        guard let top = hits.first else { return false }
        let ahead = hits.count < 2 || Double(top.score) >= Double(hits[1].score) * lead
        return !top.isDir && top.score >= autoMinScore && ahead && NlParser.mayAutoOpen(ext(of: top))
    }

    /// Local midnight at the start of `day` as Unix seconds.
    private static func dayStart(_ day: CivilDate) -> Int64 {
        let parts = DateComponents(year: day.year, month: day.month, day: day.day)
        let midnight = Calendar.current.date(from: parts) ?? Date(timeIntervalSince1970: Double(day.days) * 86_400)
        return Int64(midnight.timeIntervalSince1970)
    }

    /// Runs the parsed filters through the index. A root that is not indexed contributes nothing unless its folder
    /// exists under the home folder, where the hits are filtered by path.
    func search(_ parsed: Parsed) -> [FileHit] {
        var base = FindQuery(text: parsed.terms.joined(separator: " "), exts: parsed.exts, limit: NlFindFeature.fetch)
        if let range = parsed.modified {
            base.modifiedAfter = NlFindFeature.dayStart(range.start)
            base.modifiedBefore = NlFindFeature.dayStart(range.end) + 86_399
        }
        var hits: [FileHit] = []
        if parsed.roots.isEmpty {
            hits = index.find(base)
        }
        for root in parsed.roots {
            let label = root.rawValue
            if let id = index.roots.first(where: { $0.label == label })?.id {
                var query = base
                query.root = id
                hits += index.find(query)
                continue
            }
            let folder = home + "/" + (root == .videos ? "Movies" : label)
            var query = base
            query.limit = NlFindFeature.fetchUnrooted
            hits += index.find(query).filter { $0.path.hasPrefix(folder + "/") }
        }
        hits.sort { $0.score != $1.score ? $0.score > $1.score : $0.modified > $1.modified }
        var seen = Set<String>()
        return hits.filter { seen.insert($0.path).inserted }
    }

    /// The real file an automatic open may launch: links followed, a regular file (not a folder or bundle) whose own
    /// extension passes `NlParser.mayAutoOpen`. `nil` means show the list instead. A link named `x.pdf` that points at
    /// an app is refused here, because the check runs on the target, not the name.
    public static func autoOpenTarget(_ path: String) -> String? {
        let real = URL(fileURLWithPath: path).resolvingSymlinksInPath()
        guard let values = try? real.resourceValues(forKeys: [.isRegularFileKey, .isPackageKey]),
            values.isRegularFile == true, values.isPackage != true,
            NlParser.mayAutoOpen(real.pathExtension)
        else { return nil }
        return real.path
    }

    private func open(_ path: String) throws -> Outcome {
        do {
            try opener.open(path: path)
        } catch {
            throw FeatureError.other(String(describing: error))
        }
        return .hideLauncher
    }

    private func resolve(
        _ text: String, store: Store?, engines: [DecisionEngine], threshold: Double, maxCandidates: Int
    ) async throws -> Outcome {
        let key = NlFindFeature.cacheKey(text)
        let parsed = NlParser.parse(text, today: today())
        // A relative-date phrase ("last week") means something different later: never cached.
        let cacheable = parsed.modified == nil
        if cacheable, let store, let cached = try? store.nlCacheGet(key) {
            if let target = realFile(cached.chosenPath) {
                store.nlCachePut(cached)
                return try open(target)
            }
        }
        let hits = await onBackground { [self] in search(parsed) }
        var chosen: (index: Int, engine: String, probability: Double?)?
        if NlFindFeature.clearWinner(hits) {
            chosen = (0, "parser", nil)
        } else if hits.count > 1 {
            let shown = hits.prefix(min(max(maxCandidates, 1), 8))
            let candidates = shown.map { NlCandidate(name: $0.name, parent: $0.parent) }
            let question = ChoiceQuestion(phrase: text, candidates: candidates)
            for engine in engines {
                guard let answer = try? await engine.choose(question) else { continue }
                if answer.probability >= threshold, answer.index >= 0, answer.index < candidates.count,
                    NlParser.mayAutoOpen(NlFindFeature.ext(of: hits[answer.index]))
                {
                    chosen = (answer.index, answer.engine, answer.probability)
                }
                break  // An answer, accepted or not, ends the chain.
            }
        }
        guard let chosen, let target = realFile(hits[chosen.index].path) else {
            return .showItems(hits.map { FileItems.row($0) })
        }
        let path = hits[chosen.index].path
        if cacheable, let store {
            store.nlCachePut(
                NlCacheEntry(
                    cacheKey: key, phrase: text, chosenPath: path, engine: chosen.engine, p: chosen.probability))
        }
        return try open(target)
    }
}
