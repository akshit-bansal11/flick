import Foundation

/// Why a config file could not be used. Names a key and what was expected, never the value found.
public struct ConfigError: Error, Equatable, CustomStringConvertible {
    /// The message shown in the notice.
    public let description: String

    /// An error with this message.
    public init(_ description: String) {
        self.description = description
    }
}

/// Reads typed values out of one TOML table the way serde reads them on Windows: a missing key keeps the default,
/// a key of the wrong type is an error, unknown keys are ignored.
struct TableReader {
    let table: TomlTable
    let path: String

    init(_ table: TomlTable = TomlTable(), path: String = "") {
        self.table = table
        self.path = path
    }

    private func name(_ key: String) -> String {
        path.isEmpty ? key : "\(path).\(key)"
    }

    private func wrong(_ key: String, _ expected: String) -> ConfigError {
        ConfigError("\(name(key)) must be \(expected)")
    }

    func has(_ key: String) -> Bool {
        table[key] != nil
    }

    func bool(_ key: String, _ fallback: Bool) throws -> Bool {
        guard let value = table[key] else { return fallback }
        guard let flag = value.bool else { throw wrong(key, "true or false") }
        return flag
    }

    func string(_ key: String, _ fallback: String) throws -> String {
        guard let value = table[key] else { return fallback }
        guard let text = value.string else { throw wrong(key, "text") }
        return text
    }

    func optionalString(_ key: String) throws -> String? {
        guard table[key] != nil else { return nil }
        return try string(key, "")
    }

    func integer(_ key: String) throws -> Int64? {
        guard let value = table[key] else { return nil }
        guard let number = value.integer else { throw wrong(key, "a whole number") }
        return number
    }

    func uint32(_ key: String, _ fallback: UInt32) throws -> UInt32 {
        guard let number = try integer(key) else { return fallback }
        guard let narrow = UInt32(exactly: number) else { throw wrong(key, "a number in range") }
        return narrow
    }

    func uint16(_ key: String, _ fallback: UInt16) throws -> UInt16 {
        guard let number = try integer(key) else { return fallback }
        guard let narrow = UInt16(exactly: number) else { throw wrong(key, "a number in range") }
        return narrow
    }

    func optionalUInt64(_ key: String) throws -> UInt64? {
        guard let number = try integer(key) else { return nil }
        guard let narrow = UInt64(exactly: number) else { throw wrong(key, "a number in range") }
        return narrow
    }

    /// A float; a whole number is accepted too, as serde accepts it for an `f64`.
    func double(_ key: String, _ fallback: Double) throws -> Double {
        guard let value = table[key] else { return fallback }
        switch value {
        case .float(let number): return number
        case .integer(let number): return Double(number)
        default: throw wrong(key, "a number")
        }
    }

    func strings(_ key: String, _ fallback: [String]) throws -> [String] {
        guard let value = table[key] else { return fallback }
        guard let items = value.array else { throw wrong(key, "a list of text") }
        return try items.map { item in
            guard let text = item.string else { throw wrong(key, "a list of text") }
            return text
        }
    }

    func requiredStrings(_ key: String) throws -> [String] {
        guard has(key) else { throw ConfigError("\(name(key)) is missing") }
        return try strings(key, [])
    }

    func requiredUInt32(_ key: String) throws -> UInt32 {
        guard has(key) else { throw ConfigError("\(name(key)) is missing") }
        return try uint32(key, 0)
    }

    func requiredDouble(_ key: String) throws -> Double {
        guard has(key) else { throw ConfigError("\(name(key)) is missing") }
        return try double(key, 0)
    }

    /// The table under `key`; an empty one when absent.
    func section(_ key: String) throws -> TableReader {
        guard let value = table[key] else { return TableReader(path: name(key)) }
        guard let inner = value.table else { throw wrong(key, "a table") }
        return TableReader(inner, path: name(key))
    }

    /// The tables of an array of tables under `key`; empty when absent.
    func sections(_ key: String) throws -> [TableReader] {
        guard let value = table[key] else { return [] }
        guard let items = value.array else { throw wrong(key, "a list of tables") }
        return try items.enumerated().map { index, item in
            guard let inner = item.table else { throw wrong(key, "a list of tables") }
            return TableReader(inner, path: "\(name(key))[\(index)]")
        }
    }

    /// Text lists by id (`efforts`): each value must be a list of text.
    func stringLists(_ key: String) throws -> [String: [String]] {
        let inner = try section(key)
        var out: [String: [String]] = [:]
        for id in inner.table.keys {
            out[id] = try inner.strings(id, [])
        }
        return out
    }
}
