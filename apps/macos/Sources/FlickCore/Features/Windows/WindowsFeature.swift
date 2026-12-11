import Foundation

/// One open window (`WinInfo` of `crates/win/src/windows.rs`).
public struct WindowInfo: Equatable, Sendable {
    /// Process that owns it.
    public var pid: Int32
    /// Its window number, or `-1 - n` for the owner's `n`-th Accessibility window when no number matched. With `pid`
    /// it is the handle the source resolves again on focus or close.
    public var number: Int
    /// Window title.
    public var title: String
    /// Name of the owning app.
    public var app: String
    /// True when minimised to the Dock.
    public var minimised: Bool

    /// A window with these values.
    public init(pid: Int32, number: Int, title: String, app: String, minimised: Bool) {
        self.pid = pid
        self.number = number
        self.title = title
        self.app = app
        self.minimised = minimised
    }
}

/// Why a window could not be raised or closed.
public enum WindowError: Error, Equatable, Sendable {
    /// The window no longer exists.
    case gone
    /// macOS refused to bring it to the front.
    case denied
    /// Any other failure, with the text to show.
    case failed(String)

    /// The text the bar shows (`message` in `crates/features/src/windows/mod.rs`).
    public var message: String {
        switch self {
        case .gone: return "That window is gone."
        case .denied: return "macOS would not bring that window to the front."
        case .failed(let text): return text
        }
    }
}

/// Ties one app's Accessibility windows to its window-server entries by frame, both lists front first. Each entry is
/// used at most once, so two windows with the same frame get different entries and a handle never names another
/// window of the app. Listing and resolving a handle both pair this way, so they agree.
public enum WindowPairing {
    /// For each window frame, the index of its entry in `shown`, or `nil` when no unused entry has that frame.
    public static func pair<Frame: Equatable>(_ frames: [Frame?], _ shown: [Frame]) -> [Int?] {
        var used = Set<Int>()
        return frames.map { frame in
            guard let frame, let match = shown.indices.first(where: { !used.contains($0) && shown[$0] == frame })
            else { return nil }
            used.insert(match)
            return match
        }
    }
}

/// Lists, raises and closes windows. The app implements it with `CGWindowListCopyWindowInfo` and Accessibility;
/// tests pass a fake. Every call may block.
public protocol WindowSource: Sendable {
    /// Whether windows may be read and raised (Accessibility). Asks nothing.
    func allowed() -> Bool
    /// Open windows, front first; `nil` when they could not be listed.
    func list() -> [WindowInfo]?
    /// Brings a window to the front, restoring it when minimised.
    func focus(pid: Int32, number: Int) throws
    /// Asks a window to close.
    func close(pid: Int32, number: Int) throws
}

/// Window switcher after `@` (`crates/features/src/windows/mod.rs`). Enter brings a window to the front, Cmd+W
/// closes it. The list is refreshed in `prepare` off the keystroke path (at most every 750 ms); `query` only reads
/// that snapshot. Without Accessibility one row says how to allow it.
///
/// Privacy: row ids are process and window numbers (`win:<pid>-<number>`), never titles. The feature is a private
/// frecency source, so picks are not recorded.
public final class WindowsFeature: Feature, @unchecked Sendable {
    /// Rows shown at most.
    static let limit = 16
    /// A snapshot younger than this is reused, in milliseconds.
    static let freshMs: UInt64 = 750
    /// Action name for closing a window.
    static let closeAction = "close"
    /// Id of the row shown while Accessibility is missing.
    static let permissionId = "windows:permission"
    /// The Accessibility pane of System Settings.
    static let accessibilityPane = "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility"

    /// One window with its title and app name prepared for matching.
    private struct Entry {
        let info: WindowInfo
        let keys: [KeywordMatch.Prepared]

        init(_ info: WindowInfo) {
            self.info = info
            keys = [KeywordMatch.Prepared(info.title), KeywordMatch.Prepared(info.app)]
        }
    }

    private struct State {
        var active = false
        /// Front first.
        var list: [Entry] = []
        var takenMs: UInt64?
        /// False once a refresh found Accessibility missing.
        var allowed = true
        /// Text of the last query, so a close keeps the typed filter.
        var text = ""
    }

    private let source: WindowSource
    private let settings: SettingsOpener
    private let clock: MonotonicClock
    private let state = Locked(State())

    /// The feature over `source`, opening the Accessibility pane through `settings`.
    public init(source: WindowSource, settings: SettingsOpener, clock: MonotonicClock = SystemClock()) {
        self.source = source
        self.settings = settings
        self.clock = clock
    }

    /// `windows`.
    public let id = "windows"
    /// Name on the Features page.
    public let title = "Window switcher"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page (Cmd+W where Windows says Ctrl+W).
    public let summary = "After `@`: switch to an open window, or close it with Cmd+W."
    /// On by default.
    public let defaultEnabled = true
    /// Windows only.
    public let modes: [SearchMode] = [.windows]
    /// No options.
    public let settingsSchema = SettingsSchema()

    /// A feature already running with `list`, for tests.
    func install(_ list: [WindowInfo]) {
        state.withLock {
            $0.active = true
            $0.list = list.map(Entry.init)
            $0.takenMs = clock.nowMs()
        }
    }

    public func start(_ ctx: FeatureCtx) throws {
        state.withLock { $0 = State(active: true) }
    }

    public func stop() {
        state.withLock { $0 = State() }
    }

    public func prepare(_ input: Input) async {
        let now = clock.nowMs()
        let due = state.withLock { state in
            state.active && (state.takenMs.map { now &- $0 >= WindowsFeature.freshMs } ?? true)
        }
        guard due else { return }
        let source = self.source
        let (allowed, list) = await onBackground { () -> (Bool, [WindowInfo]?) in
            source.allowed() ? (true, source.list()) : (false, nil)
        }
        state.withLock { state in
            // `stop` may have run while the windows were listed.
            guard state.active else { return }
            state.allowed = allowed
            state.takenMs = clock.nowMs()
            if let list {
                state.list = list.map(Entry.init)
            } else if !allowed {
                state.list = []
            }
        }
    }

    /// "Code", "Mail - Minimised", "Minimised".
    static func subtitle(_ window: WindowInfo) -> String {
        switch (window.app.isEmpty, window.minimised) {
        case (_, false): return window.app
        case (true, true): return "Minimised"
        case (false, true): return "\(window.app) - Minimised"
        }
    }

    private static func item(_ window: WindowInfo, _ score: Float) -> Item {
        Item(
            id: "win:\(window.pid)-\(window.number)", kind: .window, title: window.title, subtitle: subtitle(window),
            score: score, source: "windows", actions: [.primary, .custom(closeAction)],
            payload: .object(["pid": .number(Double(window.pid)), "window": .number(Double(window.number))]))
    }

    private static let permissionRow = Item(
        id: permissionId, kind: .command, title: "Allow Accessibility to switch windows",
        subtitle: "System Settings, Privacy & Security, Accessibility", score: 1000, source: "windows",
        actions: [.primary])

    /// Rows for `text`: every window front first when empty, else ranked by title and app name.
    private static func rows(_ list: [Entry], _ text: String) -> [Item] {
        let typed = KeywordMatch.Typed(text)
        if typed.scalars.isEmpty {
            return list.prefix(limit).enumerated().map { item($0.element.info, 1000 - Float($0.offset)) }
        }
        var hits: [(index: Int, score: Float)] = []
        for (index, entry) in list.enumerated() {
            var best: Float?
            for key in entry.keys {
                if let score = KeywordMatch.score(typed, key), score > (best ?? 0) {
                    best = score
                }
            }
            if let best {
                hits.append((index, best))
            }
        }
        hits.sort { $0.score != $1.score ? $0.score > $1.score : $0.index < $1.index }
        return hits.prefix(limit).map { item(list[$0.index].info, $0.score) }
    }

    public func query(_ input: Input) -> [Item] {
        let (list, allowed) = state.withLock { state -> ([Entry], Bool) in
            state.text = input.text
            return (state.list, state.allowed)
        }
        if !allowed {
            return [WindowsFeature.permissionRow]
        }
        return WindowsFeature.rows(list, input.text)
    }

    /// Drops a window from the snapshot and returns the remaining rows for the last typed text.
    private func forget(pid: Int32, number: Int) -> [Item] {
        let (list, text) = state.withLock { state -> ([Entry], String) in
            state.list.removeAll { $0.info.pid == pid && $0.info.number == number }
            return (state.list, state.text)
        }
        return WindowsFeature.rows(list, text)
    }

    private static func handle(_ payload: JSONValue) -> (pid: Int32, number: Int)? {
        guard case .object(let fields) = payload, case .number(let pid)? = fields["pid"],
            case .number(let number)? = fields["window"], let whole = Int32(exactly: pid),
            let window = Int(exactly: number)
        else { return nil }
        return (whole, window)
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        if item.id == WindowsFeature.permissionId {
            guard action.kind == .primary else { throw FeatureError.other("unsupported action") }
            try settings.open(settingsURL: WindowsFeature.accessibilityPane)
            return .hideLauncher
        }
        guard let target = WindowsFeature.handle(item.payload) else { throw FeatureError.other("no window") }
        let (pid, number) = target
        let closing: Bool
        switch action.kind {
        case .primary: closing = false
        case .custom(let name) where name == WindowsFeature.closeAction: closing = true
        default: throw FeatureError.other("unsupported action")
        }
        let source = self.source
        let failure = await onBackground { () -> WindowError? in
            do {
                if closing {
                    try source.close(pid: pid, number: number)
                } else {
                    try source.focus(pid: pid, number: number)
                }
                return nil
            } catch let error as WindowError {
                return error
            } catch {
                return .failed("The window action failed: \(String(describing: error))")
            }
        }
        if let failure {
            throw FeatureError.other(failure.message)
        }
        return closing ? .showItems(forget(pid: pid, number: number)) : .hideLauncher
    }
}
