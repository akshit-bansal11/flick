import Foundation

/// Runs blocking `work` (disk scans, plist reads) on a utility dispatch queue and returns its result, so it never
/// occupies a thread of the cooperative pool and never runs on the keystroke path.
public func onBackground<Result: Sendable>(_ work: @escaping @Sendable () -> Result) async -> Result {
    await withCheckedContinuation { continuation in
        DispatchQueue.global(qos: .utility).async {
            continuation.resume(returning: work())
        }
    }
}
