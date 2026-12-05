import Foundation

/// A JSON value: the free-form `payload` an item carries for the feature that made it (`serde_json::Value` on
/// Windows).
public indirect enum JSONValue: Equatable, Sendable {
    case null
    case bool(Bool)
    case number(Double)
    case string(String)
    case array([JSONValue])
    case object([String: JSONValue])
}
