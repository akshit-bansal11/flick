import Foundation

/// Wall-clock time in Unix milliseconds, so tests can pin it (currency age, time zones, timestamps).
public protocol UnixClock: Sendable {
    /// Milliseconds since 1970-01-01T00:00:00Z.
    func unixMs() -> Int64
}

/// The real wall clock.
public struct SystemUnixClock: UnixClock {
    /// A clock.
    public init() {}

    public func unixMs() -> Int64 {
        Int64(Date().timeIntervalSince1970 * 1000)
    }
}
