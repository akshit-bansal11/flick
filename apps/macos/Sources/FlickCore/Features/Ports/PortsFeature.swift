import Foundation

/// What the typed text asks for.
public enum PortsAsk: Equatable, Sendable {
    /// `port` (all listeners) or `port <n>`.
    case port(Int?)
    /// `proc <name>`, lowercase.
    case proc(String)

    /// Parses the query text. Pure; no I/O.
    public static func parse(_ text: String) -> PortsAsk? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let split = trimmed.firstIndex(where: \.isWhitespace)
        let first = split.map { String(trimmed[..<$0]) } ?? trimmed
        let rest = split.map { String(trimmed[$0...]).trimmingCharacters(in: .whitespacesAndNewlines) } ?? ""
        let word = first.lowercased()
        let head = FuzzyPick.pick(word, ["port", "proc"]) ?? word
        switch head {
        case "port" where rest.isEmpty: return .port(nil)
        case "port": return UInt16(rest).map { .port(Int($0)) }
        case "proc" where !rest.isEmpty: return .proc(rest.lowercased())
        default: return nil
        }
    }
}

/// Reads processes and ends them. The app implements it with `lsof`, `ps` and `kill`; tests pass a fake.
public protocol PortsOS: Sendable {
    /// Processes holding `port`, or every listener when `nil`.
    func byPort(_ port: Int?) async throws -> [ProcRow]
    /// Processes whose name contains `needle` (lowercase).
    func byName(_ needle: String) async throws -> [ProcRow]
    /// Ends a process.
    func kill(_ pid: Int) async throws
}

/// Why ending a process failed.
public enum KillError: Error, Equatable, Sendable {
    /// The process belongs to someone else or to the system.
    case denied
    /// Any other failure.
    case failed(String)
}

/// Ports and processes: `port <n>` and `proc <name>` (`crates/features/src/ports/mod.rs`). `query` only parses the
/// text and returns one cheap row; the OS is read in `execute`. Killing needs a confirm token (3 s, single use)
/// issued by a first `kill` action.
public final class PortsFeature: Feature, @unchecked Sendable {
    /// Most rows one lookup returns.
    static let maxRows = 50

    private let os: PortsOS
    private let confirm: ConfirmGuard
    private let config = Locked<ConfigBox?>(nil)
    private let live = Locked<(events: EventSink, tasks: TaskScope)?>(nil)

    /// The feature over `os`, with the confirm window read from `clock`.
    public init(os: PortsOS, clock: MonotonicClock = SystemClock()) {
        self.os = os
        self.confirm = ConfirmGuard(clock: clock)
    }

    /// `ports`.
    public let id = "ports"
    /// Name on the Features page.
    public let title = "Ports and processes"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary =
        "port 3000 shows what holds a port; proc <name> searches processes; Delete ends one after a confirm."
    /// On by default.
    public let defaultEnabled = true
    /// Commands.
    public let modes: [SearchMode] = [.command]
    /// Show the command line.
    public let settingsSchema = SettingsSchema(fields: [
        Field(
            key: "show_command_line", label: "Show command line",
            help: "Add each process's command line to its row.", kind: .bool, defaultValue: .bool(true))
    ])

    public func start(_ ctx: FeatureCtx) throws {
        config.withLock { $0 = ctx.config }
        live.withLock { $0 = (ctx.events, ctx.tasks) }
    }

    public func stop() {
        config.withLock { $0 = nil }
        live.withLock { $0 = nil }
        confirm.clear()
    }

    private func showCommand() -> Bool {
        config.withLock { $0 }?.current.features[id]?["show_command_line"]?.bool ?? true
    }

    public func query(_ input: Input) -> [Item] {
        guard let ask = PortsAsk.parse(input.text) else { return [] }
        let (rowId, rowTitle, payload) = PortsFeature.row(ask)
        return [
            Item(
                id: rowId, kind: .command, title: rowTitle, subtitle: "Ports and processes", score: 1.0,
                source: "ports", actions: [.primary], payload: payload)
        ]
    }

    private static func row(_ ask: PortsAsk) -> (id: String, title: String, payload: JSONValue) {
        switch ask {
        case .port(let number?):
            let payload = JSONValue.object(["port": .number(Double(number))])
            return ("ports:port:\(number)", "Show what's on port \(number)", payload)
        case .port(nil):
            return ("ports:port", "Show listening ports", .object(["port": .null]))
        case .proc(let name):
            let payload = JSONValue.object(["proc": .string(name)])
            return ("ports:proc:\(name)", "Search processes: \(name)", payload)
        }
    }

    private func processItem(_ row: ProcRow, showCmd: Bool, score: Float) -> Item {
        let text = ProcFormat.row(row, showCmd: showCmd)
        return Item(
            id: "ports:pid:\(row.pid)", kind: .process, title: text.title, subtitle: text.subtitle, score: score,
            source: "ports", actions: [.kill],
            payload: .object(["pid": .number(Double(row.pid)), "name": .string(row.name)]))
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        if item.kind == .process {
            if action.kind == .kill {
                return try await kill(item, action)
            }
            return .done
        }
        var rows: [ProcRow]
        let byName: String? = item.payload.string("proc")
        do {
            if let byName {
                rows = try await os.byName(byName)
            } else {
                rows = try await os.byPort(item.payload.number("port").map { Int($0) })
            }
        } catch {
            throw FeatureError.other("Could not read processes")
        }
        if byName != nil {
            rows.sort { ($0.memBytes, $1.pid) > ($1.memBytes, $0.pid) }
        } else {
            rows.sort { $0.pid < $1.pid }
        }
        let showCmd = showCommand()
        let items = rows.prefix(PortsFeature.maxRows).enumerated().map { at, row in
            processItem(row, showCmd: showCmd, score: 1.0 - Float(at) / 1000.0)
        }
        return .showItems(items)
    }

    private func kill(_ item: Item, _ action: Action) async throws -> Outcome {
        guard let number = item.payload.number("pid") else { throw FeatureError.other("missing pid") }
        let pid = Int(number)
        if !confirm.redeem(action.confirmToken, key: "pid:\(pid)") {
            let target = live.withLock { $0 }
            return confirm.issue(key: "pid:\(pid)", live: target)
        }
        let name = item.payload.string("name") ?? "the process"
        do {
            try await os.kill(pid)
        } catch KillError.denied {
            throw FeatureError.other("Could not end \(name). It belongs to another user or the system.")
        } catch {
            throw FeatureError.other("Could not end \(name)")
        }
        return .done
    }
}

extension JSONValue {
    /// The number under `key` when this is an object whose `key` holds a number.
    func number(_ key: String) -> Double? {
        guard case .object(let fields) = self, case .number(let value)? = fields[key] else { return nil }
        return value
    }
}
