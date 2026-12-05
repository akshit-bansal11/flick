import Foundation
import TOMLDecoder

/// Why a TOML text did not parse. The message names a line or a key, never a value.
public struct TomlError: Error, Equatable, CustomStringConvertible {
    /// What went wrong.
    public let message: String

    /// An error with this message.
    public init(_ message: String) {
        self.message = message
    }

    /// The message.
    public var description: String { message }
}

/// Reads TOML text into a `TomlTable`. The grammar is TOMLDecoder's (TOML 1.1, MIT); this type only turns its
/// result into Flick's value tree so unknown keys can be kept and written back.
public enum TomlParser {
    /// The table `text` holds. A leading byte order mark is skipped.
    public static func parse(_ text: String) throws -> TomlTable {
        let body = text.hasPrefix("\u{FEFF}") ? String(text.dropFirst()) : text
        do {
            let document = try TOMLTable(source: body)
            return table(try [String: Any](document))
        } catch let error as TOMLError {
            throw TomlError(error.description)
        }
    }

    private static func table(_ dictionary: [String: Any]) -> TomlTable {
        var out = TomlTable()
        for (key, value) in dictionary {
            out[key] = convert(value)
        }
        return out
    }

    private static func convert(_ value: Any) -> TomlValue {
        switch value {
        case let value as Bool: return .bool(value)
        case let value as Int64: return .integer(value)
        case let value as Double: return .float(value)
        case let value as String: return .string(value)
        case let value as [String: Any]: return .table(table(value))
        case let value as [Any]: return .array(value.map(convert))
        case let value as CustomStringConvertible: return .datetime(value.description)
        default: return .string(String(describing: value))
        }
    }
}
