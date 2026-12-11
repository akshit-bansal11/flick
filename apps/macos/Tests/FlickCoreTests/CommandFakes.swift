import Foundation

@testable import FlickCore

/// A clock the test moves by hand.
final class FakeClock: MonotonicClock, @unchecked Sendable {
    private let now = Locked<UInt64>(1000)

    func nowMs() -> UInt64 { now.withLock { $0 } }

    func set(_ ms: UInt64) { now.withLock { $0 = ms } }
}

/// Records which system commands ran; `wifi_on` is refused.
final class FakeSysExec: SysExec, @unchecked Sendable {
    private let log = Locked<[String]>([])
    private let missing: Set<String>

    init(missing: Set<String> = []) {
        self.missing = missing
    }

    var ran: [String] { log.withLock { $0 } }

    func available(_ id: String) -> Bool { !missing.contains(id) }

    func run(_ id: String) async throws {
        log.withLock { $0.append(id) }
        if id == "wifi_on" {
            throw SysError.denied("Wi-Fi")
        }
    }
}

/// Two fixed processes; records kills.
final class FakePortsOS: PortsOS, @unchecked Sendable {
    private let log = Locked<[Int]>([])
    private let deny: Bool

    init(deny: Bool = false) {
        self.deny = deny
    }

    var killed: [Int] { log.withLock { $0 } }

    static func row(_ pid: Int, _ name: String) -> ProcRow {
        ProcRow(
            pid: pid, name: name, memBytes: 120 * 1024 * 1024, upSecs: 7300, cmd: String(repeating: "x", count: 200),
            conns: ["TCP 127.0.0.1:3000 LISTEN"])
    }

    func byPort(_ port: Int?) async throws -> [ProcRow] { [FakePortsOS.row(20, "b"), FakePortsOS.row(10, "a")] }

    func byName(_ needle: String) async throws -> [ProcRow] { [FakePortsOS.row(1, "chrome")] }

    func kill(_ pid: Int) async throws {
        if deny {
            throw KillError.denied
        }
        log.withLock { $0.append(pid) }
    }
}

/// Records the media keys pressed; fails when told to.
final class FakeMediaBackend: MediaBackend, @unchecked Sendable {
    struct Refused: Error {}

    private let log = Locked<[MediaCmd]>([])
    private let fail: Bool

    init(fail: Bool = false) {
        self.fail = fail
    }

    var sent: [MediaCmd] { log.withLock { $0 } }

    func control(_ cmd: MediaCmd) async throws {
        if fail {
            throw Refused()
        }
        log.withLock { $0.append(cmd) }
    }
}

/// A command-mode input.
func commandInput(_ text: String) -> Input {
    Input(raw: text, text: text, mode: .command, seq: 1)
}

/// A feature context with no store and a fresh scope.
func makeCtx(_ scope: TaskScope = TaskScope()) -> FeatureCtx {
    FeatureCtx(config: ConfigBox(), store: nil, events: NullEvents(), tasks: scope)
}

/// Answers requests from a closure and records them; a `nil` answer is a network failure.
final class FakeTransport: CaptureTransport, @unchecked Sendable {
    struct Down: Error {}

    private let log = Locked<[CaptureRequest]>([])
    private let answer: @Sendable (CaptureRequest) -> CaptureReply?

    init(_ answer: @escaping @Sendable (CaptureRequest) -> CaptureReply?) {
        self.answer = answer
    }

    var requests: [CaptureRequest] { log.withLock { $0 } }

    func send(_ request: CaptureRequest) async throws -> CaptureReply {
        log.withLock { $0.append(request) }
        guard let reply = answer(request) else { throw Down() }
        return reply
    }
}

/// Secrets from a dictionary keyed `id@host`.
struct FakeSecrets: CaptureSecrets {
    var values: [String: String] = [:]

    func secret(id: String, host: String) async -> String? { values["\(id)@\(host)"] }
}

/// Records settings URLs.
final class FakeSettingsOpener: SettingsOpener, @unchecked Sendable {
    private let log = Locked<[String]>([])

    var opened: [String] { log.withLock { $0 } }

    func open(settingsURL url: String) throws { log.withLock { $0.append(url) } }
}

/// Starts light; applies what it is told.
final class FakeAppearance: DarkAppearance, @unchecked Sendable {
    private let isDark = Locked<Bool>(false)

    func setDark(_ action: DarkModeAction) async throws -> Bool {
        isDark.withLock { dark in
            switch action {
            case .on: dark = true
            case .off: dark = false
            case .toggle: dark.toggle()
            }
            return dark
        }
    }
}
