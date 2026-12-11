import Foundation

/// The general pasteboard, as clipboard history reads it. The app implements it with `NSPasteboard`; tests pass a
/// fake.
public protocol PasteboardSource: Sendable {
    /// A number that changes on every copy.
    func changeCount() -> Int
    /// Type identifiers of the current item.
    func types() -> [String]
    /// Plain text of the current item, if any.
    func text() -> String?
    /// Name of the app in front, taken as the app the text was copied in.
    func frontApp() async -> String
}

/// Clipboard history after `<` (`crates/features/src/clipboard/mod.rs`). Off by default. While on and not paused,
/// the pasteboard's change count is polled and each copied text is stored locally (SQLite, `clip_history`); Enter
/// pastes a row, Cmd+Shift+C copies it, Delete forgets it.
///
/// Privacy: nothing is stored when the item carries a concealed, transient or generated marker (password managers,
/// Flick's own copies), when the app is ignored, when paused, or when the text looks like a secret. Row ids are
/// `clip:<rowid>`, never text. Clipboard text and its length are never logged or sent anywhere. The feature is a
/// private frecency source, so picks are not recorded.
public final class ClipboardFeature: Feature, @unchecked Sendable {
    /// Action name for forgetting one row.
    static let deleteAction = "delete"
    /// Rows shown at most.
    static let limit = 16
    /// The in-memory list is reloaded from the store when older than this, in milliseconds (picks up a clear made
    /// from Settings).
    static let freshMs: Int64 = 750
    /// Longest row title, in Unicode scalars.
    static let titleChars = 120
    /// Stored rows by default, and the allowed range.
    static let defaultMax = 100
    static let minMax = 20
    static let maxMax = 500

    /// Options from `[features.clipboard]`.
    struct Options: Equatable {
        var maxItems = ClipboardFeature.defaultMax
        var paused = false
        var ignored: [String] = []
    }

    /// One stored row and its lower-cased text for matching.
    private struct Clip {
        let row: ClipRow
        let lower: String
    }

    private struct State {
        /// Set while running.
        var store: Store?
        var config: ConfigBox?
        var maxItems = ClipboardFeature.defaultMax
        /// Newest first.
        var list: [Clip] = []
        var loadedMs: Int64?
        /// Text of the last query, so a delete keeps the typed filter.
        var text = ""
    }

    private let source: PasteboardSource
    private let clock: UnixClock
    private let pollNanoseconds: UInt64
    private let state = Locked(State())

    /// The feature reading `source` every `pollMs` milliseconds while on, with ages from `clock`.
    public init(source: PasteboardSource, clock: UnixClock = SystemUnixClock(), pollMs: UInt64 = 500) {
        self.source = source
        self.clock = clock
        pollNanoseconds = pollMs * 1_000_000
    }

    /// `clipboard`.
    public let id = "clipboard"
    /// Name on the Features page.
    public let title = "Clipboard history"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "After `<`: paste something you copied earlier. Stored on this Mac only; off by default."
    /// Off by default.
    public let defaultEnabled = false
    /// Clipboard only.
    public let modes: [SearchMode] = [.clipboard]
    /// Items kept, pause and ignored apps.
    public let settingsSchema = SettingsSchema(fields: [
        Field(
            key: "max_items", label: "Items kept", help: "Older unpinned items are deleted beyond this number.",
            kind: .number(min: Double(ClipboardFeature.minMax), max: Double(ClipboardFeature.maxMax), step: 10),
            defaultValue: .number(Double(ClipboardFeature.defaultMax)), restart: true),
        // Restart so the pasteboard stops being polled while paused.
        Field(
            key: "paused", label: "Pause", help: "Stop recording copies; saved items stay until cleared.",
            kind: .bool, defaultValue: .bool(false), restart: true),
        Field(
            key: "ignored_apps", label: "Ignored apps",
            help: "App names whose copies are never saved, such as KeePassXC.", kind: .stringList,
            defaultValue: .array([])),
    ])

    /// Reads `[features.clipboard]`; a missing or wrong value takes its default, `max_items` is clamped.
    static func options(_ table: TomlTable) -> Options {
        var options = Options()
        switch table["max_items"] {
        case .integer(let whole)?: options.maxItems = Int(clamping: whole)
        case .float(let real)? where !real.isNaN:
            options.maxItems = Int(min(max(real, Double(minMax)), Double(maxMax)))
        default: break
        }
        options.maxItems = min(max(options.maxItems, minMax), maxMax)
        options.paused = table["paused"]?.bool ?? false
        options.ignored = table["ignored_apps"]?.array?.compactMap(\.string) ?? []
        return options
    }

    /// True while the pasteboard is being polled for this run.
    private var running: Bool { state.withLock { $0.store != nil } }

    public func start(_ ctx: FeatureCtx) throws {
        guard let store = ctx.store else { throw FeatureError.start(id: id, reason: "the store is not open") }
        let options = ClipboardFeature.options(ctx.options(id))
        state.withLock { $0 = State(store: store, config: ctx.config, maxItems: options.maxItems) }
        if options.paused {
            return
        }
        let source = self.source
        let interval = pollNanoseconds
        // What is on the pasteboard already was copied before history was on; only later copies count.
        let first = source.changeCount()
        // The app in front at the last tick: a copy is dropped when it or the app in front when the copy is seen is
        // ignored, so switching away from a password manager right after copying does not store the copy.
        ctx.tasks.spawn { [weak self] in
            var seen = first
            var front = await source.frontApp()
            while true {
                do {
                    try await Task.sleep(nanoseconds: interval)
                } catch {
                    return
                }
                guard let self, self.running else { return }
                let before = front
                front = await source.frontApp()
                let now = source.changeCount()
                if now != seen {
                    seen = now
                    await self.record(lastFront: before)
                }
            }
        }
    }

    public func stop() {
        state.withLock { $0 = State() }
    }

    /// Reads the current item and stores it when `ClipFilter.decide` keeps it, then reloads the list. `lastFront` is
    /// the app in front at the previous tick; when it or the current one is ignored, nothing is stored.
    private func record(lastFront: String) async {
        let (held, config, cap) = state.withLock { ($0.store, $0.config, $0.maxItems) }
        guard let store = held else { return }
        let options = ClipboardFeature.options(config?.current.features[id] ?? TomlTable())
        let before = source.changeCount()
        let excluded = ClipFilter.excluded(types: source.types())
        // An excluded item (a password) is never read.
        var text = ""
        var app = ""
        if !excluded {
            // A new copy between the two reads (a password manager) would pair its text with the old types: drop it.
            guard let copied = source.text(), source.changeCount() == before else { return }
            text = copied
            app = await source.frontApp()
        }
        let decision = ClipFilter.decide(
            text: text, app: app, excluded: excluded, paused: options.paused, ignored: options.ignored,
            max: Store.clipMaxChars)
        guard decision == .keep, !ClipFilter.ignoredApp(lastFront, options.ignored) else { return }
        store.clipPut(text: text, app: app, ts: clock.unixMs(), cap: cap)
        if let rows = try? store.clipList(cap) {
            install(rows)
        }
    }

    /// Replaces the list when still running.
    private func install(_ rows: [ClipRow]) {
        let list = rows.map { Clip(row: $0, lower: $0.text.lowercased()) }
        let now = clock.unixMs()
        state.withLock { state in
            guard state.store != nil else { return }
            state.list = list
            state.loadedMs = now
        }
    }

    public func prepare(_ input: Input) async {
        let now = clock.unixMs()
        let due = state.withLock { state -> (store: Store, cap: Int)? in
            guard let store = state.store else { return nil }
            if let loaded = state.loadedMs, now >= loaded, now - loaded < ClipboardFeature.freshMs {
                return nil
            }
            return (store: store, cap: state.maxItems)
        }
        guard let due else { return }
        let rows = await onBackground { try? due.store.clipList(due.cap) }
        if let rows {
            install(rows)
        }
    }

    /// "just now", "5 min ago", "3 h ago", "2 d ago".
    static func age(now: Int64, ts: Int64) -> String {
        let seconds = max(now - ts, 0) / 1000
        switch seconds {
        case ..<60: return "just now"
        case ..<3600: return "\(seconds / 60) min ago"
        case ..<86_400: return "\(seconds / 3600) h ago"
        default: return "\(seconds / 86_400) d ago"
        }
    }

    private static func item(_ clip: Clip, _ score: Float, now: Int64) -> Item {
        let row = clip.row
        let first = row.text.split(whereSeparator: \.isNewline).first { !$0.allSatisfy(\.isWhitespace) } ?? ""
        let trimmed = first.trimmingCharacters(in: .whitespacesAndNewlines)
        let when = age(now: now, ts: row.ts)
        return Item(
            id: "clip:\(row.id)", kind: .clip,
            title: String(String.UnicodeScalarView(trimmed.unicodeScalars.prefix(titleChars))),
            subtitle: row.app.isEmpty ? when : "\(row.app) - \(when)", score: score, source: "clipboard",
            actions: [.primary, .copyResult, .custom(deleteAction)], payload: .object(["value": .string(row.text)]))
    }

    /// Rows for `text`: pinned first, then newest; every typed word must appear in the text.
    // ponytail: substring scan over at most 500 stored texts; add an index if queries get slow.
    private static func rows(_ list: [Clip], _ text: String, now: Int64) -> [Item] {
        let words = text.lowercased().split(whereSeparator: \.isWhitespace)
        let hits = list.filter { clip in words.allSatisfy { clip.lower.contains($0) } }
        let ordered = hits.filter(\.row.pinned) + hits.filter { !$0.row.pinned }
        return ordered.prefix(limit).enumerated().map { item($0.element, 1000 - Float($0.offset), now: now) }
    }

    public func query(_ input: Input) -> [Item] {
        let list = state.withLock { state -> [Clip] in
            state.text = input.text
            return state.list
        }
        return ClipboardFeature.rows(list, input.text, now: clock.unixMs())
    }

    /// Forgets row `rowId` (store and list) and returns the remaining rows for the last typed text.
    private func forget(_ rowId: Int64) throws -> [Item] {
        let (list, text) = try state.withLock { state -> ([Clip], String) in
            guard let store = state.store else { throw FeatureError.other("clipboard history is off") }
            store.clipDelete(rowId)
            state.list.removeAll { $0.row.id == rowId }
            return (state.list, state.text)
        }
        return ClipboardFeature.rows(list, text, now: clock.unixMs())
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        switch action.kind {
        case .primary:
            guard let text = item.payload.string("value") else { throw FeatureError.other("no clipboard text") }
            return .paste(text: text, caretBack: 0)
        case .copyResult:
            return .copied
        case .custom(let name) where name == ClipboardFeature.deleteAction:
            guard item.id.hasPrefix("clip:"), let rowId = Int64(item.id.dropFirst("clip:".count)) else {
                throw FeatureError.other("not a clipboard row")
            }
            return .showItems(try forget(rowId))
        default:
            throw FeatureError.other("unsupported action")
        }
    }
}
