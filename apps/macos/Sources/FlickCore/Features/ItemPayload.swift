import Foundation

extension JSONValue {
    /// The text under `key` when this is an object whose `key` holds a string.
    public func string(_ key: String) -> String? {
        guard case .object(let fields) = self, case .string(let text)? = fields[key] else { return nil }
        return text
    }
}
