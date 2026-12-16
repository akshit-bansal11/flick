import Foundation

/// The cached models of every provider (`ModelIndex` in `models.rs`). Garbage or a wrong version loads as an empty
/// index, never an error.
public struct ModelIndex: Equatable, Sendable {
    /// Index file schema version; any other version loads as an empty index.
    public static let version = 1

    /// Records by provider id.
    public private(set) var providers: [String: [ModelRecord]] = [:]
    /// Fetch time (RFC 3339 text) by provider id.
    public private(set) var fetched: [String: String] = [:]

    /// An empty index.
    public init() {}

    /// Parses an index file; an empty index for anything that is not a version 1 index of the expected shape.
    public init(json text: String) {
        guard let data = text.data(using: .utf8),
            let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
            let version = root["version"] as? NSNumber, version.intValue == ModelIndex.version,
            let parsed = ModelIndex.read(root)
        else { return }
        self = parsed
    }

    private static func read(_ root: [String: Any]) -> ModelIndex? {
        var index = ModelIndex()
        if let raw = root["providers"] {
            guard let table = raw as? [String: Any] else { return nil }
            for (provider, list) in table {
                guard let items = list as? [Any] else { return nil }
                var records: [ModelRecord] = []
                for item in items {
                    guard let record = readRecord(item) else { return nil }
                    records.append(record)
                }
                index.providers[provider] = records
            }
        }
        if let raw = root["fetched"] {
            guard let table = raw as? [String: String] else { return nil }
            index.fetched = table
        }
        return index
    }

    private static func readRecord(_ item: Any) -> ModelRecord? {
        guard let fields = item as? [String: Any] else { return nil }
        var record = ModelRecord(id: "")
        if let id = fields["id"] {
            guard let text = id as? String else { return nil }
            record.id = text
        }
        if let efforts = fields["efforts"] {
            guard let list = efforts as? [String] else { return nil }
            record.caps.efforts = list
        }
        for (key, set) in [("image", \ModelCaps.image), ("video", \ModelCaps.video)] {
            if let raw = fields[key] {
                guard let number = raw as? NSNumber, CFGetTypeID(number) == CFBooleanGetTypeID() else { return nil }
                record.caps[keyPath: set] = number.boolValue
            }
        }
        for (key, set) in [("price_in", \ModelCaps.priceIn), ("price_out", \ModelCaps.priceOut)] {
            if let raw = fields[key], !(raw is NSNull) {
                guard let number = raw as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID() else { return nil }
                record.caps[keyPath: set] = number.doubleValue
            }
        }
        return record
    }

    /// The text of the cache file.
    public func toJSON() -> String {
        var table: [String: Any] = [:]
        for (provider, records) in providers {
            table[provider] = records.map(ModelIndex.write)
        }
        let root: [String: Any] = ["version": ModelIndex.version, "providers": table, "fetched": fetched]
        guard let data = try? JSONSerialization.data(withJSONObject: root, options: [.sortedKeys]) else { return "" }
        return String(decoding: data, as: UTF8.self)
    }

    private static func write(_ record: ModelRecord) -> [String: Any] {
        var out: [String: Any] = [
            "id": record.id, "efforts": record.caps.efforts, "image": record.caps.image, "video": record.caps.video,
        ]
        out["price_in"] = record.caps.priceIn
        out["price_out"] = record.caps.priceOut
        return out
    }

    /// The capabilities of `model` under `provider`, when indexed.
    public func caps(_ provider: String, _ model: String) -> ModelCaps? {
        providers[provider]?.first { $0.id == model }?.caps
    }

    /// Replaces one provider's records and stamps the fetch time.
    public mutating func replace(_ provider: String, _ records: [ModelRecord], fetched time: String) {
        providers[provider] = records
        fetched[provider] = time
    }

    /// Forgets one provider.
    public mutating func remove(_ provider: String) {
        providers[provider] = nil
        fetched[provider] = nil
    }
}
