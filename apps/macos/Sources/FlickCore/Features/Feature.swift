import Foundation

/// The wire mode a search request carries (`Mode` of `crates/launcher-core/src/types.rs`). The UI mode `Mode` has
/// `translate` too; it maps to `.query` here, as on Windows.
public enum SearchMode: String, CaseIterable, Sendable {
    /// Apps and commands.
    case command
    /// File search.
    case find
    /// Ask a model.
    case query
    /// Calculator and developer utilities.
    case calc
    /// Open windows.
    case windows
    /// Text snippets.
    case snippets
    /// Clipboard history.
    case clipboard
    /// Emoji and symbols.
    case emoji
}

/// One keystroke's worth of input.
public struct Input: Equatable, Sendable {
    /// Text as typed, prefix included.
    public var raw: String
    /// Text with the mode prefix removed.
    public var text: String
    /// Active mode.
    public var mode: SearchMode
    /// Monotonic sequence number, used to drop stale results.
    public var seq: UInt64

    /// An input with these values.
    public init(raw: String, text: String, mode: SearchMode, seq: UInt64) {
        self.raw = raw
        self.text = text
        self.mode = mode
        self.seq = seq
    }
}

/// A request to run an action.
public struct Action: Equatable, Sendable {
    /// Which action.
    public var kind: ActionKind
    /// Token from an earlier `needsConfirm`, when confirming.
    public var confirmToken: String?

    /// An action with these values.
    public init(kind: ActionKind, confirmToken: String? = nil) {
        self.kind = kind
        self.confirmToken = confirmToken
    }
}

/// Result of executing an action.
public enum Outcome: Equatable, Sendable {
    /// Finished, the launcher stays.
    case done
    /// Finished, hide the launcher.
    case hideLauncher
    /// Text copied to the clipboard.
    case copied
    /// Needs a second confirm within the window.
    case needsConfirm(token: String, expiresMs: UInt64)
    /// Type `text` into the window behind the launcher, then press Left `caretBack` times.
    case paste(text: String, caretBack: Int)
    /// Replace the list with these items.
    case showItems([Item])
}

/// Errors a feature or the registry can return.
public enum FeatureError: Error, Equatable, CustomStringConvertible {
    /// `start()` failed.
    case start(id: String, reason: String)
    /// Options failed schema validation.
    case options(String)
    /// A confirm token expired or was reused.
    case confirmExpired
    /// Text looked like a secret and was blocked.
    case secretBlocked(String)
    /// No feature has this id.
    case unknown(String)
    /// Any other failure, with context.
    case other(String)

    /// The message shown to the user.
    public var description: String {
        switch self {
        case .start(let id, let reason): return "feature \(id) failed to start: \(reason)"
        case .options(let message): return "invalid options: \(message)"
        case .confirmExpired: return "confirmation expired"
        case .secretBlocked(let why): return "blocked: text looks like a secret (\(why))"
        case .unknown(let id): return "unknown feature \(id)"
        case .other(let message): return message
        }
    }
}

/// Receives events for the UI.
public protocol EventSink: Sendable {
    /// Emits `name` with `payload`.
    func emit(_ name: String, payload: JSONValue)
}

/// Cancellable set of tasks owned by one feature run. `shutdown` cancels them and waits for them to finish, so
/// `active == 0` afterwards: that is the guarantee "off means stopped".
public final class TaskScope: @unchecked Sendable {
    private let lock = NSLock()
    private var tasks: [UUID: Task<Void, Never>] = [:]
    private var cancelled = false
    private var children: [TaskScope] = []

    /// A new empty scope.
    public init() {}

    /// A scope that is cancelled when this one is. Use once per `start()`.
    public func child() -> TaskScope {
        let scope = TaskScope()
        lock.lock()
        children.append(scope)
        let already = cancelled
        lock.unlock()
        if already {
            scope.cancelAll()
        }
        return scope
    }

    /// True once `shutdown` or `cancelAll` ran.
    public var isCancelled: Bool {
        lock.lock()
        defer { lock.unlock() }
        return cancelled
    }

    /// Runs `body` inside this scope. A scope already cancelled runs nothing. The body should check
    /// `Task.isCancelled` or `Task.checkCancellation()` at its suspension points.
    public func spawn(_ body: @escaping @Sendable () async -> Void) {
        lock.lock()
        defer { lock.unlock() }
        if cancelled {
            return
        }
        let id = UUID()
        tasks[id] = Task { [weak self] in
            await body()
            self?.finished(id)
        }
    }

    private func finished(_ id: UUID) {
        lock.lock()
        tasks[id] = nil
        lock.unlock()
    }

    /// Number of tasks still running.
    public var active: Int {
        lock.lock()
        defer { lock.unlock() }
        return tasks.count
    }

    /// Cancels every task and every child, without waiting.
    public func cancelAll() {
        lock.lock()
        cancelled = true
        let running = Array(tasks.values)
        let nested = children
        lock.unlock()
        for task in running {
            task.cancel()
        }
        for scope in nested {
            scope.cancelAll()
        }
    }

    /// Tasks and children now, read under the lock in a synchronous scope (NSLock is not usable across `await`).
    private func snapshot() -> ([Task<Void, Never>], [TaskScope]) {
        lock.withLock { (Array(tasks.values), children) }
    }

    /// Cancels, then waits until every task of this scope and its children has finished.
    public func shutdown() async {
        cancelAll()
        let (running, nested) = snapshot()
        for task in running {
            await task.value
        }
        for scope in nested {
            await scope.shutdown()
        }
    }
}

/// The live config, readable from any thread and replaced whole.
public final class ConfigBox: @unchecked Sendable {
    private let lock = NSLock()
    private var value: Config

    /// A box holding `config`.
    public init(_ config: Config = Config()) {
        value = config
    }

    /// The current config.
    public var current: Config {
        lock.lock()
        defer { lock.unlock() }
        return value
    }

    /// Edits the config in place and returns the result.
    @discardableResult
    public func update(_ edit: (inout Config) -> Void) -> Config {
        lock.lock()
        defer { lock.unlock() }
        edit(&value)
        return value
    }
}

/// Handles given to `Feature.start`. Cheap to copy.
public struct FeatureCtx: @unchecked Sendable {
    /// Live config.
    public var config: ConfigBox
    /// SQLite store; `nil` in tests that need none.
    public var store: Store?
    /// Event channel to the UI.
    public var events: EventSink
    /// Task scope of this start.
    public var tasks: TaskScope

    /// A context with these handles.
    public init(config: ConfigBox, store: Store?, events: EventSink, tasks: TaskScope) {
        self.config = config
        self.store = store
        self.events = events
        self.tasks = tasks
    }

    /// Copy of `[features.<id>]`, empty when absent.
    public func options(_ id: String) -> TomlTable {
        config.current.features[id] ?? TomlTable()
    }
}

/// A launcher module with a toggle. Off means stopped: no tasks, watchers, timers or clients.
public protocol Feature: AnyObject, Sendable {
    /// Stable id, also the `[features.<id>]` key.
    var id: String { get }
    /// Name on the Features page.
    var title: String { get }
    /// Version tag such as "v0.0.1".
    var versionTag: String { get }
    /// One line for the Features page.
    var summary: String { get }
    /// Whether it starts enabled when config has no entry.
    var defaultEnabled: Bool { get }
    /// Modes in which `query` is called.
    var modes: [SearchMode] { get }
    /// Options, driving the generated options page.
    var settingsSchema: SettingsSchema { get }
    /// Precompute here; spawn background work only through `ctx.tasks`.
    func start(_ ctx: FeatureCtx) throws
    /// Idempotent; drops everything held.
    func stop()
    /// Async hook run before `query` for a selected request in one of `modes`. Does the I/O (window lists, file
    /// mtimes) so `query` stays pure. Throttle yourself; it runs per keystroke.
    func prepare(_ input: Input) async
    /// Sync, cheap, no I/O (budget 0.5 ms).
    func query(_ input: Input) -> [Item]
    /// Runs an action on an item this feature produced.
    func execute(_ item: Item, _ action: Action) async throws -> Outcome
    /// Extra rank score for any item (for example usage history).
    func rankBoost(_ input: Input, _ item: Item) -> Float
    /// Called when the user runs `item` for `input`.
    func onChosen(_ input: Input, _ item: Item)
}

extension Feature {
    /// Default: nothing to prepare.
    public func prepare(_ input: Input) async {}

    /// Default: no boost.
    public func rankBoost(_ input: Input, _ item: Item) -> Float { 0 }

    /// Default: nothing to learn.
    public func onChosen(_ input: Input, _ item: Item) {}

    /// True when a changed key is a `restart: true` field.
    public func needsRestart(for changedKeys: [String]) -> Bool {
        settingsSchema.fields.contains { $0.restart && changedKeys.contains($0.key) }
    }
}
