import Foundation

/// A monotonic millisecond clock, so tests can move time.
public protocol MonotonicClock: Sendable {
    /// Milliseconds since an arbitrary fixed point.
    func nowMs() -> UInt64
}

/// The real clock: system uptime.
public struct SystemClock: MonotonicClock {
    /// A clock.
    public init() {}

    public func nowMs() -> UInt64 {
        DispatchTime.now().uptimeNanoseconds / 1_000_000
    }
}

/// The double-Enter guard of `syscmd` and `ports`: the first Enter issues a random single-use token bound to one
/// target and valid for 3 s; only the second Enter carrying that token runs the action.
public final class ConfirmGuard: @unchecked Sendable {
    /// Window in which the second Enter must arrive.
    public static let windowMs: UInt64 = 3000

    private struct Pending {
        var key: String
        var expiry: UInt64
    }

    private let clock: MonotonicClock
    private let pending = Locked<[String: Pending]>([:])

    /// A guard reading time from `clock`.
    public init(clock: MonotonicClock = SystemClock()) {
        self.clock = clock
    }

    /// Issues a token for `key` and returns the `needsConfirm` outcome. When `live` is given, a task of that scope
    /// emits `confirm://expired` once the window ends unused.
    public func issue(key: String, live: (events: EventSink, tasks: TaskScope)? = nil) -> Outcome {
        let token = UUID().uuidString + UUID().uuidString
        let now = clock.nowMs()
        pending.withLock { table in
            table = table.filter { $0.value.expiry > now }
            table[token] = Pending(key: key, expiry: now + ConfirmGuard.windowMs)
        }
        if let live {
            live.tasks.spawn { [self] in
                try? await Task.sleep(nanoseconds: ConfirmGuard.windowMs * 1_000_000)
                if !Task.isCancelled && expire(token) {
                    live.events.emit("confirm://expired", payload: .object(["token": .string(token)]))
                }
            }
        }
        return .needsConfirm(token: token, expiresMs: ConfirmGuard.windowMs)
    }

    /// True when `token` was issued for `key` and has not expired. Single use: the token is removed whether or not
    /// it matches.
    public func redeem(_ token: String?, key: String) -> Bool {
        guard let token else { return false }
        let now = clock.nowMs()
        let hit = pending.withLock { $0.removeValue(forKey: token) }
        guard let hit else { return false }
        return hit.key == key && hit.expiry > now
    }

    /// Drops a token that is still pending; true when it was.
    private func expire(_ token: String) -> Bool {
        pending.withLock { $0.removeValue(forKey: token) != nil }
    }

    /// Forgets every token (feature stopped).
    public func clear() {
        pending.withLock { $0.removeAll() }
    }
}
