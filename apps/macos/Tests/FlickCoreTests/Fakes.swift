import Foundation

@testable import FlickCore

/// Ignores every event.
struct NullEvents: EventSink {
    func emit(_ name: String, payload: JSONValue) {}
}

/// Records what a feature asked the shell to do.
final class FakeOpener: Opener, @unchecked Sendable {
    private let log = Locked<[String]>([])

    var calls: [String] { log.withLock { $0 } }

    func open(path: String) throws { log.withLock { $0.append("open \(path)") } }
    func open(url: String) throws { log.withLock { $0.append("url \(url)") } }
    func reveal(path: String) { log.withLock { $0.append("reveal \(path)") } }
    func copy(_ text: String) { log.withLock { $0.append("copy \(text)") } }
}

/// Polls `condition` for up to `seconds`; true when it held.
func eventually(seconds: Double = 5, _ condition: () -> Bool) async -> Bool {
    let deadline = Date().addingTimeInterval(seconds)
    while Date() < deadline {
        if condition() {
            return true
        }
        try? await Task.sleep(nanoseconds: 10_000_000)
    }
    return condition()
}

/// The 95th percentile of `times`, in the unit they were taken in.
func percentile95(_ times: [Double]) -> Double {
    times.sorted()[max(Int(Double(times.count) * 0.95) - 1, 0)]
}

/// Milliseconds one run of `work` takes.
func milliseconds(_ work: () -> Void) -> Double {
    let start = DispatchTime.now().uptimeNanoseconds
    work()
    return Double(DispatchTime.now().uptimeNanoseconds - start) / 1_000_000
}
