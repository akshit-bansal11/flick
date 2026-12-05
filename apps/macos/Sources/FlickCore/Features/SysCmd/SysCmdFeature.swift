import Foundation

/// System commands with the double-Enter guard (`crates/features/src/syscmd/mod.rs`). `query` only matches the
/// typed text against aliases; the Mac is touched only in `execute`.
public final class SysCmdFeature: Feature, @unchecked Sendable {
    private struct Live {
        var events: EventSink
        var tasks: TaskScope
    }

    private let exec: SysExec
    private let confirm: ConfirmGuard
    private let supported = Locked<Set<String>>([])
    private let live = Locked<Live?>(nil)

    /// The feature over `exec`, with the confirm window read from `clock`.
    public init(exec: SysExec, clock: MonotonicClock = SystemClock()) {
        self.exec = exec
        self.confirm = ConfirmGuard(clock: clock)
    }

    /// `syscmd`.
    public let id = "syscmd"
    /// Name on the Features page.
    public let title = "System commands"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "Lock, sleep, restart, shut down, Wi-Fi and Bluetooth toggles and more."
    /// On by default.
    public let defaultEnabled = true
    /// Commands.
    public let modes: [SearchMode] = [.command]
    /// No options.
    public let settingsSchema = SettingsSchema()

    public func start(_ ctx: FeatureCtx) throws {
        let ids = Set(SysCommand.all.map(\.id).filter { exec.available($0) })
        supported.withLock { $0 = ids }
        live.withLock { $0 = Live(events: ctx.events, tasks: ctx.tasks) }
    }

    public func stop() {
        live.withLock { $0 = nil }
        supported.withLock { $0 = [] }
        confirm.clear()
    }

    public func query(_ input: Input) -> [Item] {
        let text = input.text.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if text.isEmpty {
            return []
        }
        let offered = supported.withLock { $0 }
        var rows: [Item] = []
        for command in SysCommand.all where offered.contains(command.id) {
            let best = command.aliases.compactMap { KeywordMatch.score(text, $0) }.max() ?? 0
            if best > 0 {
                rows.append(
                    Item(
                        id: "syscmd:\(command.id)", kind: .command, title: command.title,
                        subtitle: command.guarded ? "Press Enter twice to confirm" : "System command", score: best,
                        source: "syscmd", actions: [.primary], payload: .object(["command_id": .string(command.id)])))
            }
        }
        return rows
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard let commandId = item.payload.string("command_id") else { throw FeatureError.other("missing command_id") }
        guard let command = SysCommand.all.first(where: { $0.id == commandId }),
            supported.withLock({ $0.contains(commandId) })
        else { throw FeatureError.other("unknown command") }
        if command.guarded && !confirm.redeem(action.confirmToken, key: command.id) {
            let target = live.withLock { $0 }.map { (events: $0.events, tasks: $0.tasks) }
            return confirm.issue(key: command.id, live: target)
        }
        do {
            try await exec.run(command.id)
        } catch let error as SysError {
            throw FeatureError.other(error.description)
        } catch {
            throw FeatureError.other("The command failed")
        }
        return .hideLauncher
    }
}
