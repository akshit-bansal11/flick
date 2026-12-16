import Foundation

/// The model index in memory and in its cache file (`models.json`). A missing or garbage file is an empty index. A
/// refresh replaces one provider's records and writes the file atomically; nothing here touches the network.
public final class ModelStore: @unchecked Sendable {
    private struct State {
        var index = ModelIndex()
        var inFlight = Set<String>()
    }

    private let file: URL?
    private let state = Locked(State())

    /// A store over `file`, read now; with no file the index lives in memory only (tests, the gallery).
    public init(file: URL? = nil) {
        self.file = file
        if let file, let text = try? String(contentsOf: file, encoding: .utf8) {
            state.withLock { $0.index = ModelIndex(json: text) }
        }
    }

    /// The index as it is now.
    public var index: ModelIndex { state.withLock { $0.index } }

    /// Replaces provider `id`'s records, stamps the time and writes the file. False when the file could not be
    /// written; the index in memory is replaced either way.
    @discardableResult
    public func replace(_ id: String, _ records: [ModelRecord], at time: Date = Date()) -> Bool {
        let text = state.withLock { state -> String in
            state.index.replace(id, records, fetched: ModelStore.stamp(time))
            return state.index.toJSON()
        }
        guard let file else { return true }
        return (try? AtomicFile.write(Data(text.utf8), to: file)) != nil
    }

    /// Claims the refresh of `id`; false when one is already running.
    public func begin(_ id: String) -> Bool {
        state.withLock { $0.inFlight.insert(id).inserted }
    }

    /// Releases the claim of `id`.
    public func end(_ id: String) {
        state.withLock { _ = $0.inFlight.remove(id) }
    }

    /// RFC 3339 text for `time`, in UTC, to the second.
    static func stamp(_ time: Date) -> String {
        ISO8601DateFormatter().string(from: time)
    }

    /// The time in RFC 3339 `text`, with or without fractional seconds; `nil` when it is not one.
    static func parse(_ text: String) -> Date? {
        if let plain = ISO8601DateFormatter().date(from: text) {
            return plain
        }
        let fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return fractional.date(from: text)
    }
}
